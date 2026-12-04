using System.Diagnostics;
using Azure.Messaging.ServiceBus;
using HiveSpace.BuildingBlocks.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HiveSpace.BuildingBlocks.Messaging;

/// <summary>A row in a service's <c>outbox</c> table; written in the same transaction as the state change (ADR-0002).</summary>
public sealed class OutboxMessage
{
    public Guid Id { get; set; }

    public required string EventType { get; set; }

    public required string Envelope { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    public static OutboxMessage From(EventEnvelope envelope) => new()
    {
        Id = envelope.EventId,
        EventType = envelope.EventType,
        Envelope = envelope.ToJson(),
        OccurredAt = envelope.OccurredAt,
    };
}

/// <summary>A row in a service's <c>inbox</c> table; its key makes event handling idempotent (NFR-REL-005).</summary>
public sealed class InboxMessage
{
    public Guid EventId { get; set; }

    public required string Consumer { get; set; }

    public DateTimeOffset ProcessedAt { get; set; }
}

/// <summary>Publishes envelopes to the broker. Implementations are chosen by configuration (ADR-0002).</summary>
public interface IEventBus
{
    Task PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken);

    /// <summary>Publishes several envelopes in order. A bus that can send them together overrides this; the default sends them one by one.</summary>
    async Task PublishBatchAsync(IReadOnlyList<EventEnvelope> envelopes, CancellationToken cancellationToken)
    {
        foreach (var envelope in envelopes)
        {
            await PublishAsync(envelope, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>Azure Service Bus implementation: one topic, event type and trace context as application properties.</summary>
public sealed class ServiceBusEventBus(ServiceBusClient client, MessagingOptions options) : IEventBus, IAsyncDisposable
{
    private readonly ServiceBusSender _sender = client.CreateSender(options.Topic);

    public Task PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken) =>
        _sender.SendMessageAsync(ToMessage(envelope), cancellationToken);

    /// <summary>
    /// Sends the envelopes in as few broker calls as the batch size limit allows, in order. A call that sends one message at a time caps a
    /// service at a few dozen events per second, which a bulk load such as the catalog seed (about 100,000 events) cannot live with.
    /// </summary>
    public async Task PublishBatchAsync(IReadOnlyList<EventEnvelope> envelopes, CancellationToken cancellationToken)
    {
        var batch = await _sender.CreateMessageBatchAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var envelope in envelopes)
            {
                var message = ToMessage(envelope);
                if (batch.TryAddMessage(message))
                {
                    continue;
                }

                if (batch.Count == 0)
                {
                    // Larger than a whole batch: send it alone.
                    await _sender.SendMessageAsync(message, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                await _sender.SendMessagesAsync(batch, cancellationToken).ConfigureAwait(false);
                batch.Dispose();
                batch = await _sender.CreateMessageBatchAsync(cancellationToken).ConfigureAwait(false);
                if (!batch.TryAddMessage(message))
                {
                    await _sender.SendMessageAsync(message, cancellationToken).ConfigureAwait(false);
                }
            }

            if (batch.Count > 0)
            {
                await _sender.SendMessagesAsync(batch, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            batch.Dispose();
        }
    }

    private static ServiceBusMessage ToMessage(EventEnvelope envelope)
    {
        var message = new ServiceBusMessage(envelope.ToJson())
        {
            MessageId = envelope.EventId.ToString(),
            ContentType = "application/json",
            CorrelationId = envelope.CorrelationId,
            Subject = envelope.EventType,
        };
        message.ApplicationProperties["eventType"] = envelope.EventType;
        if (envelope.Traceparent is not null)
        {
            message.ApplicationProperties["traceparent"] = envelope.Traceparent;
        }

        return message;
    }

    public ValueTask DisposeAsync() => _sender.DisposeAsync();
}

public sealed record MessagingOptions(string Topic, string Producer);

/// <summary>Polls the outbox and publishes unsent rows (ADR-0002). At-least-once: consumers dedupe by event id.</summary>
public sealed partial class OutboxRelay<TContext>(
    IServiceScopeFactory scopeFactory,
    IEventBus bus,
    ILogger<OutboxRelay<TContext>> logger) : BackgroundService
    where TContext : DbContext
{
    /// <summary>Rows sent per broker round and per save. A pass that comes back full is followed at once by the next.</summary>
    public const int BatchSize = 500;

    private static readonly ActivitySource Source = new("HiveSpace.Outbox");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await DrainAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogRelayFailed(logger, ex);
            }
        }
    }

    /// <summary>Publishes passes until one comes back short, so a backlog drains without waiting a tick between passes.</summary>
    public async Task<int> DrainAsync(CancellationToken cancellationToken)
    {
        var total = 0;
        int sent;
        do
        {
            sent = await PublishPendingAsync(cancellationToken).ConfigureAwait(false);
            total += sent;
        }
        while (sent == BatchSize);

        return total;
    }

    public async Task<int> PublishPendingAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        var pending = await db.Set<OutboxMessage>()
            .Where(m => m.SentAt == null)
            .OrderBy(m => m.OccurredAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (pending.Count == 0)
        {
            return 0;
        }

        var envelopes = pending.Select(m => EventEnvelope.FromJson(m.Envelope)).ToList();
        var activities = envelopes
            .Select(e => Source.StartActivity($"publish {e.EventType}", ActivityKind.Producer, e.Traceparent))
            .ToList();
        try
        {
            await bus.PublishBatchAsync(envelopes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            foreach (var activity in activities)
            {
                activity?.Dispose();
            }
        }

        var sentAt = DateTimeOffset.UtcNow;
        foreach (var message in pending)
        {
            message.SentAt = sentAt;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return pending.Count;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox relay pass failed; will retry")]
    private static partial void LogRelayFailed(ILogger logger, Exception exception);
}

public static class MessagingExtensions
{
    /// <summary>Maps the <c>outbox</c> and <c>inbox</c> tables every service owns (repo-structure §3).</summary>
    public static ModelBuilder AddOutboxAndInbox(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OutboxMessage>(e =>
        {
            e.ToTable("outbox");
            e.HasKey(m => m.Id);
            e.Property(m => m.EventType).HasMaxLength(200);
            e.Property(m => m.Envelope).HasColumnType("jsonb");
            e.HasIndex(m => m.SentAt);
        });
        modelBuilder.Entity<InboxMessage>(e =>
        {
            e.ToTable("inbox");
            e.HasKey(m => new { m.EventId, m.Consumer });
            e.Property(m => m.Consumer).HasMaxLength(200);
        });
        return modelBuilder;
    }

    /// <summary>
    /// Registers the Service Bus event bus, the outbox relay for <typeparamref name="TContext"/> and
    /// <see cref="IEventOutbox"/> writing into <typeparamref name="TContext"/>.
    /// </summary>
    public static IHostApplicationBuilder AddEventBus<TContext>(
        this IHostApplicationBuilder builder,
        string connectionName,
        MessagingOptions options)
        where TContext : DbContext
    {
        builder.AddAzureServiceBusClient(connectionName);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<IEventBus, ServiceBusEventBus>();
        builder.Services.AddHostedService<OutboxRelay<TContext>>();
        builder.Services.AddScoped<IEventOutbox, EfEventOutbox<TContext>>();
        builder.Services.AddOpenTelemetry().WithTracing(t => t.AddSource("HiveSpace.Outbox"));
        return builder;
    }

    /// <summary>
    /// Opt-in: deletes sent outbox rows of <typeparamref name="TContext"/> older than <paramref name="retention"/>
    /// (default <see cref="OutboxCleanupOptions.DefaultRetention"/>).
    /// </summary>
    public static IServiceCollection AddOutboxCleanup<TContext>(this IServiceCollection services, TimeSpan? retention = null)
        where TContext : DbContext
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(new OutboxCleanupOptions(retention ?? OutboxCleanupOptions.DefaultRetention));
        services.AddSingleton<OutboxCleanup<TContext>>();
        services.AddHostedService(sp => sp.GetRequiredService<OutboxCleanup<TContext>>());
        return services;
    }
}
