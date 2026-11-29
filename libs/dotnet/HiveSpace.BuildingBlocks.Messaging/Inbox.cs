using System.Diagnostics;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HiveSpace.BuildingBlocks.Messaging;

/// <summary>
/// Handles one or more event types for a consuming service. Its state changes go to the scope's DbContext and commit
/// with the inbox row (ADR-0002); it must not save or commit itself.
/// </summary>
public interface IInboxHandler
{
    bool Handles(string eventType);

    Task HandleAsync(EventEnvelope envelope, CancellationToken cancellationToken);
}

/// <summary>The consumer's name in the <c>inbox</c> table (its key with the event id, NFR-REL-005).</summary>
public sealed record InboxOptions(string Consumer);

public enum InboxOutcome
{
    /// <summary>The handlers ran (or none matched) and the inbox row committed with their changes.</summary>
    Processed,

    /// <summary>The event id was already in the inbox for this consumer; nothing ran.</summary>
    Duplicate,
}

/// <summary>
/// The processing core of <see cref="InboxConsumer{TContext}"/>, public so tests drive it without a broker: in one transaction it
/// inserts the inbox row, runs every handler for the event type and saves. A duplicate event id runs nothing; a handler that
/// throws leaves neither the inbox row nor its changes (the transaction rolls back) and the exception surfaces.
/// </summary>
public sealed class InboxDispatcher<TContext>(TContext db, IEnumerable<IInboxHandler> handlers, InboxOptions options)
    where TContext : DbContext
{
    public Task<InboxOutcome> ProcessAsync(EventEnvelope envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var inserted = await InsertInboxRowAsync(envelope.EventId, ct).ConfigureAwait(false);
            if (inserted == 0)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return InboxOutcome.Duplicate;
            }

            foreach (var handler in handlers.Where(h => h.Handles(envelope.EventType)))
            {
                await handler.HandleAsync(envelope, ct).ConfigureAwait(false);
            }

            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return InboxOutcome.Processed;
        }, cancellationToken);
    }

    private Task<int> InsertInboxRowAsync(Guid eventId, CancellationToken cancellationToken)
    {
        // Table and column names come from the model, so every service's naming of the shared inbox mapping works.
        var entity = db.Model.FindEntityType(typeof(InboxMessage))
            ?? throw new InvalidOperationException($"{typeof(TContext).Name} does not map the inbox (call AddOutboxAndInbox).");
        var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
        string Column(string property) => Quote(entity.FindProperty(property)!.GetColumnName(table)!);
        var tableName = entity.GetSchema() is { } schema ? $"{Quote(schema)}.{Quote(table.Name)}" : Quote(table.Name);

#pragma warning disable EF1003 // identifiers come from the EF model, the values are parameters
        return db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO {tableName} ({Column(nameof(InboxMessage.EventId))}, {Column(nameof(InboxMessage.Consumer))}, {Column(nameof(InboxMessage.ProcessedAt))}) " +
            "VALUES ({0}, {1}, {2}) ON CONFLICT DO NOTHING",
            [eventId, options.Consumer, DateTimeOffset.UtcNow],
            cancellationToken);
#pragma warning restore EF1003
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}

/// <summary>Where <see cref="InboxConsumer{TContext}"/> reads from: a subscription of the shared topic.</summary>
public sealed record InboxSubscription(string Topic, string Subscription);

/// <summary>
/// Receives events from a Service Bus subscription and hands each to <see cref="InboxDispatcher{TContext}"/> in its own scope
/// (ADR-0002, D-5). Completes on success or duplicate, abandons when a handler throws (the broker retries, then dead-letters
/// after its max delivery count), and dead-letters a malformed envelope at once. The envelope's <c>traceparent</c> is
/// continued, so one flow is one trace (NFR-OBS-001).
/// </summary>
public sealed partial class InboxConsumer<TContext>(
    ServiceBusClient client,
    InboxSubscription subscription,
    IServiceScopeFactory scopeFactory,
    ILogger<InboxConsumer<TContext>> logger) : BackgroundService
    where TContext : DbContext
{
    public const string ActivitySourceName = "HiveSpace.Inbox";

    private static readonly ActivitySource Source = new(ActivitySourceName);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var processor = client.CreateProcessor(
            subscription.Topic,
            subscription.Subscription,
            new ServiceBusProcessorOptions { AutoCompleteMessages = false, MaxConcurrentCalls = 1 });
        processor.ProcessMessageAsync += OnMessageAsync;
        processor.ProcessErrorAsync += args =>
        {
            LogReceiveFailed(logger, args.Exception, args.ErrorSource.ToString());
            return Task.CompletedTask;
        };

        await processor.StartProcessingAsync(stoppingToken).ConfigureAwait(false);
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }

        await processor.StopProcessingAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private async Task OnMessageAsync(ProcessMessageEventArgs args)
    {
        EventEnvelope envelope;
        try
        {
            envelope = EventEnvelope.FromJson(args.Message.Body.ToString());
        }
        catch (JsonException ex)
        {
            LogMalformed(logger, ex, args.Message.MessageId);
            await args.DeadLetterMessageAsync(args.Message, "malformed-envelope", ex.Message, args.CancellationToken).ConfigureAwait(false);
            return;
        }

        using var activity = Source.StartActivity($"consume {envelope.EventType}", ActivityKind.Consumer, envelope.Traceparent);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var dispatcher = scope.ServiceProvider.GetRequiredService<InboxDispatcher<TContext>>();
            await dispatcher.ProcessAsync(envelope, args.CancellationToken).ConfigureAwait(false);
            await args.CompleteMessageAsync(args.Message, args.CancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            LogHandlerFailed(logger, ex, envelope.EventType, envelope.EventId);
            await args.AbandonMessageAsync(args.Message, cancellationToken: args.CancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Service Bus receive failed ({Source}); the processor retries")]
    private static partial void LogReceiveFailed(ILogger logger, Exception exception, string source);

    [LoggerMessage(Level = LogLevel.Error, Message = "Message {MessageId} is not an event envelope; dead-lettered")]
    private static partial void LogMalformed(ILogger logger, Exception exception, string messageId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Handling {EventType} {EventId} failed; abandoned for retry")]
    private static partial void LogHandlerFailed(ILogger logger, Exception exception, string eventType, Guid eventId);
}

public static class InboxExtensions
{
    /// <summary>
    /// Registers <see cref="InboxDispatcher{TContext}"/> and <see cref="InboxConsumer{TContext}"/> on <paramref name="subscription"/> of
    /// the topic in <see cref="MessagingOptions"/> (call <see cref="MessagingExtensions.AddEventBus{TContext}"/> first). Handlers are
    /// registered separately as scoped <see cref="IInboxHandler"/>s.
    /// </summary>
    public static IHostApplicationBuilder AddInboxConsumer<TContext>(
        this IHostApplicationBuilder builder,
        string connectionName,
        string subscription,
        string consumerName)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!builder.Services.Any(d => d.ServiceType == typeof(ServiceBusClient)))
        {
            builder.AddAzureServiceBusClient(connectionName);
        }

        builder.Services.AddSingleton(new InboxOptions(consumerName));
        builder.Services.AddSingleton(sp => new InboxSubscription(sp.GetRequiredService<MessagingOptions>().Topic, subscription));
        builder.Services.AddScoped<InboxDispatcher<TContext>>();
        builder.Services.AddHostedService<InboxConsumer<TContext>>();
        builder.Services.AddOpenTelemetry().WithTracing(t => t.AddSource(InboxConsumer<TContext>.ActivitySourceName));
        return builder;
    }
}
