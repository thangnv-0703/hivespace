using HiveSpace.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using Xunit;

namespace HiveSpace.BuildingBlocks.Messaging.Tests;

/// <summary>FEAT-012 D-5 (ADR-0002, NFR-REL-005): the handler's change and the inbox row commit together, once per event id.</summary>
public sealed class InboxDispatcherTests(InboxDispatcherTests.Postgres postgres) : IClassFixture<InboxDispatcherTests.Postgres>
{
    private const string Consumer = "test";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_event_runs_its_handler_and_writes_the_inbox_row_in_one_commit()
    {
        var envelope = Envelope("NoteAdded", "first");

        await using (var db = postgres.CreateContext())
        {
            var outcome = await Dispatcher(db, new NoteHandler(db)).ProcessAsync(envelope, Ct);
            Assert.Equal(InboxOutcome.Processed, outcome);
        }

        await using var read = postgres.CreateContext();
        Assert.Equal(["first"], await NotesAsync(read, envelope.EventId));
        Assert.True(await InboxRowAsync(read, envelope.EventId));
    }

    [Fact]
    public async Task A_duplicate_event_id_runs_nothing()
    {
        var envelope = Envelope("NoteAdded", "once");
        await using (var db = postgres.CreateContext())
        {
            await Dispatcher(db, new NoteHandler(db)).ProcessAsync(envelope, Ct);
        }

        await using (var db = postgres.CreateContext())
        {
            var handler = new NoteHandler(db);
            var outcome = await Dispatcher(db, handler).ProcessAsync(envelope, Ct);
            Assert.Equal(InboxOutcome.Duplicate, outcome);
            Assert.Equal(0, handler.Calls);
        }

        await using var read = postgres.CreateContext();
        Assert.Equal(["once"], await NotesAsync(read, envelope.EventId));
    }

    [Fact]
    public async Task A_handler_that_throws_leaves_neither_the_inbox_row_nor_its_change()
    {
        var envelope = Envelope("NoteAdded", "doomed");

        await using (var db = postgres.CreateContext())
        {
            var dispatcher = Dispatcher(db, new NoteHandler(db), new ThrowingHandler());
            await Assert.ThrowsAsync<InvalidOperationException>(() => dispatcher.ProcessAsync(envelope, Ct));
        }

        await using (var read = postgres.CreateContext())
        {
            Assert.Empty(await NotesAsync(read, envelope.EventId));
            Assert.False(await InboxRowAsync(read, envelope.EventId));
        }

        // The broker redelivers; with the fault gone the event is processed normally.
        await using (var db = postgres.CreateContext())
        {
            Assert.Equal(InboxOutcome.Processed, await Dispatcher(db, new NoteHandler(db)).ProcessAsync(envelope, Ct));
        }
    }

    [Fact]
    public async Task An_event_type_with_no_handler_writes_only_the_inbox_row()
    {
        var envelope = Envelope("SomethingElse", "ignored");

        await using (var db = postgres.CreateContext())
        {
            var handler = new NoteHandler(db);
            Assert.Equal(InboxOutcome.Processed, await Dispatcher(db, handler).ProcessAsync(envelope, Ct));
            Assert.Equal(0, handler.Calls);
        }

        await using var read = postgres.CreateContext();
        Assert.True(await InboxRowAsync(read, envelope.EventId));
        Assert.Empty(await NotesAsync(read, envelope.EventId));
    }

    [Fact]
    public async Task The_same_event_id_is_processed_once_per_consumer()
    {
        var envelope = Envelope("NoteAdded", "shared");
        await using var db = postgres.CreateContext();

        Assert.Equal(InboxOutcome.Processed, await new InboxDispatcher<TestDbContext>(db, [], new InboxOptions("a")).ProcessAsync(envelope, Ct));
        Assert.Equal(InboxOutcome.Processed, await new InboxDispatcher<TestDbContext>(db, [], new InboxOptions("b")).ProcessAsync(envelope, Ct));
        Assert.Equal(InboxOutcome.Duplicate, await new InboxDispatcher<TestDbContext>(db, [], new InboxOptions("a")).ProcessAsync(envelope, Ct));
    }

    private static InboxDispatcher<TestDbContext> Dispatcher(TestDbContext db, params IInboxHandler[] handlers) =>
        new(db, handlers, new InboxOptions(Consumer));

    private static EventEnvelope Envelope(string type, string text) =>
        EventEnvelope.Create(type, 1, "tests", Guid.NewGuid().ToString(), new { text });

    private static Task<List<string>> NotesAsync(TestDbContext db, Guid eventId) =>
        db.Notes.Where(n => n.EventId == eventId).Select(n => n.Text).ToListAsync(Ct);

    private static Task<bool> InboxRowAsync(TestDbContext db, Guid eventId) =>
        db.Set<InboxMessage>().AnyAsync(m => m.EventId == eventId && m.Consumer == Consumer, Ct);

    private sealed class NoteHandler(TestDbContext db) : IInboxHandler
    {
        public int Calls { get; private set; }

        public bool Handles(string eventType) => eventType == "NoteAdded";

        public Task HandleAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            Calls++;
            db.Notes.Add(new Note { Id = Guid.NewGuid(), EventId = envelope.EventId, Text = envelope.Data.GetProperty("text").GetString()! });
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingHandler : IInboxHandler
    {
        public bool Handles(string eventType) => true;

        public Task HandleAsync(EventEnvelope envelope, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("handler failed");
    }

    public sealed class Note
    {
        public Guid Id { get; set; }

        public Guid EventId { get; set; }

        public required string Text { get; set; }
    }

    /// <summary>A consuming service's context in miniature: its own table plus the shared outbox and inbox mapping.</summary>
    public sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
    {
        public DbSet<Note> Notes => Set<Note>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Note>().ToTable("notes");
            modelBuilder.AddOutboxAndInbox();
        }
    }

    public sealed class Postgres : IAsyncLifetime
    {
        private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("pgvector/pgvector:pg17").Build();

        // A retrying execution strategy, as Aspire's AddNpgsqlDbContext configures it in the services.
        public TestDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<TestDbContext>().UseNpgsql(_container.GetConnectionString(), o => o.EnableRetryOnFailure()).Options);

        public async ValueTask InitializeAsync()
        {
            await _container.StartAsync();
            await using var db = CreateContext();
            await db.Database.EnsureCreatedAsync();
        }

        public ValueTask DisposeAsync() => _container.DisposeAsync();
    }
}
