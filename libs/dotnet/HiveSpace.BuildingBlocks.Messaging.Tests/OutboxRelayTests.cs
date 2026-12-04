using HiveSpace.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HiveSpace.BuildingBlocks.Messaging.Tests;

/// <summary>
/// The outbox relay publishes in batches and keeps going while passes come back full (found by the FEAT-039 full-size run: one message per call
/// and one pass per second capped a service at about 50 events per second). ADR-0002: at-least-once, in order, each row marked sent once.
/// </summary>
public sealed class OutboxRelayTests(InboxDispatcherTests.Postgres postgres) : IClassFixture<InboxDispatcherTests.Postgres>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_backlog_drains_in_batches_in_order_and_every_row_is_marked_sent()
    {
        var count = (OutboxRelay<InboxDispatcherTests.TestDbContext>.BatchSize * 2) + 37;
        var envelopes = await AddAsync(count);
        var bus = new RecordingBus();

        var sent = await Relay(bus).DrainAsync(Ct);

        Assert.Equal(count, sent);
        Assert.Equal([500, 500, 37], bus.Batches);
        Assert.Equal(envelopes.Select(e => e.EventId), bus.Published.Select(e => e.EventId));
        await using var db = postgres.CreateContext();
        Assert.Equal(0, await db.Set<OutboxMessage>().CountAsync(m => m.SentAt == null, Ct));
    }

    [Fact]
    public async Task A_second_drain_with_nothing_pending_publishes_nothing()
    {
        await AddAsync(3);
        var bus = new RecordingBus();
        var relay = Relay(bus);
        await relay.DrainAsync(Ct);

        var sent = await relay.DrainAsync(Ct);

        Assert.Equal(0, sent);
        Assert.Equal(1, bus.Batches.Count(b => b == 3));
    }

    [Fact]
    public async Task A_bus_that_fails_leaves_the_rows_pending_for_the_next_pass()
    {
        await AddAsync(5);
        var relay = Relay(new RecordingBus { Fail = true });

        await Assert.ThrowsAsync<InvalidOperationException>(() => relay.DrainAsync(Ct));

        await using var db = postgres.CreateContext();
        Assert.Equal(5, await db.Set<OutboxMessage>().CountAsync(m => m.SentAt == null, Ct));
        var bus = new RecordingBus();
        Assert.Equal(5, await Relay(bus).DrainAsync(Ct));
    }

    [Fact]
    public async Task A_bus_without_batch_support_still_gets_every_envelope_in_order()
    {
        var envelopes = await AddAsync(4);
        var bus = new SingleBus();

        await Relay(bus).DrainAsync(Ct);

        Assert.Equal(envelopes.Select(e => e.EventId), bus.Published.Select(e => e.EventId));
    }

    private OutboxRelay<InboxDispatcherTests.TestDbContext> Relay(IEventBus bus)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => postgres.CreateContext());
        return new OutboxRelay<InboxDispatcherTests.TestDbContext>(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            bus,
            NullLogger<OutboxRelay<InboxDispatcherTests.TestDbContext>>.Instance);
    }

    /// <summary>Rows with strictly increasing times after everything already in the table, so the relay's order is the insertion order.</summary>
    private async Task<List<EventEnvelope>> AddAsync(int count)
    {
        await using var db = postgres.CreateContext();
        await db.Set<OutboxMessage>().ExecuteDeleteAsync(Ct);
        var start = DateTimeOffset.UtcNow;
        var envelopes = new List<EventEnvelope>();
        for (var i = 0; i < count; i++)
        {
            var envelope = EventEnvelope.Create("NoteAdded", 1, "tests", Guid.NewGuid().ToString(), new { i }) with { OccurredAt = start.AddMilliseconds(i) };
            envelopes.Add(envelope);
            db.Set<OutboxMessage>().Add(OutboxMessage.From(envelope));
        }

        await db.SaveChangesAsync(Ct);
        return envelopes;
    }

    private sealed class RecordingBus : IEventBus
    {
        public List<int> Batches { get; } = [];

        public List<EventEnvelope> Published { get; } = [];

        public bool Fail { get; set; }

        public Task PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken) => PublishBatchAsync([envelope], cancellationToken);

        public Task PublishBatchAsync(IReadOnlyList<EventEnvelope> envelopes, CancellationToken cancellationToken)
        {
            if (Fail)
            {
                throw new InvalidOperationException("broker down");
            }

            Batches.Add(envelopes.Count);
            Published.AddRange(envelopes);
            return Task.CompletedTask;
        }
    }

    private sealed class SingleBus : IEventBus
    {
        public List<EventEnvelope> Published { get; } = [];

        public Task PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            Published.Add(envelope);
            return Task.CompletedTask;
        }
    }
}
