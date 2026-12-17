using System.Text;
using System.Text.Json;
using Catalog.Api;
using Catalog.Application.Abstractions;
using Catalog.Application.Features.Categories;
using Catalog.Application.Features.Products;
using Catalog.Domain.Products;
using Catalog.Domain.Shops;
using Catalog.Infrastructure;
using Catalog.Infrastructure.Persistence;
using HiveSpace.BuildingBlocks.Abstractions;
using HiveSpace.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Catalog.IntegrationTests;

/// <summary><c>seed-products</c> (step 4) against a real Postgres: FEAT-039 T6; AC-039-1.4, 1.6, 1.7, 2.1, 2.2, 2.3, 3.5; TAC-039-4, TAC-039-5.</summary>
public sealed class SeedProductsCommandTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IDisposable
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly Guid ShopId = Guid.CreateVersion7();
    private static readonly Guid Owner = Guid.CreateVersion7();

    private readonly string _root = Path.Combine(Path.GetTempPath(), "hs-seedprod-" + Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "category-tree", name);

    /// <summary>One line of <c>products.jsonl</c> on the valid-v1 tree: leaf 1795 with its required attribute.</summary>
    private static object Line(Guid key, string title = "Áo thun cotton cổ tròn", Guid? shop = null, params (string Value, long Price, int Stock)[] variants) => new
    {
        key,
        shopId = shop ?? ShopId,
        categoryId = 1795,
        title,
        description = "Chất vải cotton mềm, thấm hút tốt.",
        attributes = new[] { new { attributeId = 1001, valueIds = new[] { 5002 }, texts = Array.Empty<string>(), aiFilled = true } },
        options = variants.Length == 0 ? [] : new[] { new { name = "Màu", values = variants.Select(v => v.Value).ToArray() } },
        variants = variants.Length == 0
            ? [new { optionValues = Array.Empty<string>(), price = new { amount = 150_000L, currency = "VND" }, stock = 25 }]
            : variants.Select(v => new { optionValues = new[] { v.Value }, price = new { amount = v.Price, currency = "VND" }, stock = v.Stock }).ToArray(),
        imageUrls = new[] { "https://example.invalid/a.jpg" },
    };

    private string Dataset(params object[] lines)
    {
        var dir = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(
            Path.Combine(dir, "shops.json"),
            $$"""{ "formatVersion": 1, "shops": [ { "id": "{{ShopId}}", "key": "s001", "name": "Tiệm Mẫu" } ] }""",
            new UTF8Encoding(false));
        File.WriteAllText(
            Path.Combine(dir, "products.jsonl"),
            string.Concat(lines.Select(l => JsonSerializer.Serialize(l, Web) + "\n")),
            new UTF8Encoding(false));
        return dir;
    }

    private sealed class Rig : IAsyncDisposable
    {
        private readonly IHost _host;

        private Rig(string connection)
        {
            Connection = connection;
            var builder = Host.CreateApplicationBuilder();
            builder.Configuration["ConnectionStrings:catalogdb"] = connection;
            builder.Configuration["ConnectionStrings:messaging"] = "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=dW51c2Vk;UseDevelopmentEmulator=true";
            builder.AddCatalogInfrastructure();
            _host = builder.Build();
        }

        public string Connection { get; }

        public static async Task<Rig> StartAsync(PostgresFixture postgres, bool shopReady = true)
        {
            var rig = new Rig(await postgres.NewDatabaseAsync());
            Assert.Equal(LoadOutcome.Applied, (await rig.LoadAsync(Fixture("valid-v1"))).Outcome);
            await using var db = rig.Db();
            db.ShopSnapshots.Add(ShopSnapshot.FromChange(ShopId, Owner, "Tiệm Mẫu", "individual", shopReady, shopReady, 3, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync(Ct);
            return rig;
        }

        public CatalogDbContext Db() => new(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(Connection).Options);

        public async Task<LoadReport> LoadAsync(string tree)
        {
            await using var scope = _host.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<LoadCategoryTreeHandler>().HandleAsync(tree, Ct);
        }

        public async Task<(int Exit, string Out, string Err)> SeedAsync(string dataset, CancellationToken? ct = null)
        {
            var output = new StringWriter();
            var error = new StringWriter();
            var exit = await SeedProductsCommand.RunAsync(
                [SeedProductsCommand.Name, "--source", dataset],
                output,
                error,
                builder => builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:catalogdb"] = Connection,
                    ["ConnectionStrings:messaging"] = "Endpoint=sb://localhost;SharedAccessKeyName=test;SharedAccessKey=test;UseDevelopmentEmulator=true;",
                    ["Database:MigrateOnStartup"] = "false",
                    ["Seed:PollIntervalSeconds"] = "0.05",
                    ["Seed:ShopWaitIdleSeconds"] = "0.3",
                    ["Seed:ShopWaitMaxSeconds"] = "5",
                }),
                ct ?? Ct);
            return (exit, output.ToString(), error.ToString());
        }

        public async Task<List<EventEnvelope>> OutboxAsync(string type)
        {
            await using var db = Db();
            var rows = await db.Set<OutboxMessage>().Where(m => m.EventType == type).OrderBy(m => m.OccurredAt).ToListAsync(Ct);
            return [.. rows.Select(r => EventEnvelope.FromJson(r.Envelope))];
        }

        public async Task<int> OutboxCountAsync()
        {
            await using var db = Db();
            return await db.Set<OutboxMessage>().CountAsync(Ct);
        }

        /// <summary>Rows, in any table of the database, whose text form holds <paramref name="needle"/>.</summary>
        public async Task<long> RowsMentioningAsync(string needle)
        {
            await using var connection = new Npgsql.NpgsqlConnection(Connection);
            await connection.OpenAsync(Ct);
            var tables = new List<string>();
            await using (var list = new Npgsql.NpgsqlCommand("SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'", connection))
            await using (var reader = await list.ExecuteReaderAsync(Ct))
            {
                while (await reader.ReadAsync(Ct))
                {
                    tables.Add(reader.GetString(0));
                }
            }

            Assert.NotEmpty(tables);
            var total = 0L;
            foreach (var table in tables)
            {
                await using var count = new Npgsql.NpgsqlCommand($"SELECT count(*) FROM \"{table}\" AS t WHERE t::text LIKE @needle", connection);
                count.Parameters.AddWithValue("needle", "%" + needle + "%");
                total += (long)(await count.ExecuteScalarAsync(Ct))!;
            }

            return total;
        }

        public async Task<int> ProductCountAsync()
        {
            await using var db = Db();
            return await db.Products.CountAsync(Ct);
        }

        public async Task<TResult> RunAsync<THandler, TResult>(Func<THandler, Task<TResult>> work)
            where THandler : notnull
        {
            await using var scope = _host.Services.CreateAsyncScope();
            return await work(scope.ServiceProvider.GetRequiredService<THandler>());
        }

        public AsyncServiceScope ServiceScope() => _host.Services.CreateAsyncScope();

        public async ValueTask DisposeAsync() => await ((IAsyncDisposable)_host).DisposeAsync();
    }

    [Fact]
    public async Task A_seeded_product_matches_its_entry_is_active_in_its_shop_and_its_events_carry_the_dataset_stock()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var key = Guid.CreateVersion7();
        var run = await rig.SeedAsync(Dataset(Line(key, variants: [("Đỏ", 150_000, 10), ("Xanh", 160_000, 20)])));

        Assert.Equal(0, run.Exit);
        Assert.Contains("products", run.Out, StringComparison.Ordinal);
        Assert.Equal(string.Empty, run.Err);
        await using var db = rig.Db();
        var product = await db.Products.Include(p => p.Variants).Include(p => p.Attributes).Include(p => p.Options).SingleAsync(Ct);
        Assert.Equal((ShopId, 1795, "Áo thun cotton cổ tròn", ProductStatus.Active, key), (product.ShopId, product.CategoryId, product.Title, product.Status, product.IdempotencyKey));
        Assert.Equal([150_000L, 160_000L], product.Variants.Select(v => v.Price.Amount).Order());
        Assert.Equal("Chất vải cotton mềm, thấm hút tốt.", product.Description);
        Assert.Equal([(1001, (int?)5002)], product.Attributes.Select(a => (a.AttributeId, a.ValueId)));
        var option = Assert.Single(product.Options);
        Assert.Equal("Màu", option.Name);
        Assert.Equal(["Đỏ", "Xanh"], option.Values);
        Assert.Matches(@"products\s+1\s+0\s+0\s+1\b", run.Out);
        Assert.Matches(@"variants\s+2\s+0\s+0\s+2\b", run.Out);

        // AC-039-1.6: the dataset's image link is stored nowhere in Catalog, in any table or in an outbox envelope.
        Assert.Equal(0, await rig.RowsMentioningAsync("example.invalid"));

        var changed = await rig.OutboxAsync("ProductChanged");
        var created = await rig.OutboxAsync("VariantCreated");
        Assert.Single(changed);
        Assert.Equal([10, 20], created.Select(e => e.Data.GetProperty("onHand").GetInt32()).Order());
        Assert.All(created, e => Assert.Equal(product.Id.ToString(), e.CorrelationId));
    }

    [Fact]
    public async Task Running_twice_adds_no_rows_and_no_events()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var dataset = Dataset(Line(Guid.CreateVersion7()), Line(Guid.CreateVersion7(), "Áo khoác gió chống nước"));
        await rig.SeedAsync(dataset);
        var products = await rig.ProductCountAsync();
        var events = await rig.OutboxCountAsync();

        var again = await rig.SeedAsync(dataset);

        Assert.Equal(0, again.Exit);
        Assert.Equal((2, products), (2, await rig.ProductCountAsync()));
        Assert.Equal(events, await rig.OutboxCountAsync());
        Assert.Matches(@"products\s+0\s+2\s+0\s+2\b", again.Out);
        Assert.Matches(@"variants\s+0\s+2\s+0\s+2\b", again.Out);
    }

    [Fact]
    public async Task A_run_cancelled_part_way_and_run_again_equals_one_uninterrupted_run()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var lines = Enumerable.Range(0, 120).Select(i => Line(Guid.CreateVersion7(), $"Áo thun cotton mẫu số {i:000}")).ToArray();
        var dataset = Dataset(lines);
        using var cts = new CancellationTokenSource();
        var watcher = Task.Run(
            async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    if (await rig.ProductCountAsync() >= 5)
                    {
                        await cts.CancelAsync();
                    }

                    await Task.Delay(5, CancellationToken.None);
                }
            },
            CancellationToken.None);

        try
        {
            await rig.SeedAsync(dataset, cts.Token);
        }
        catch (OperationCanceledException)
        {
            // the expected way a cancelled run ends
        }

        await cts.CancelAsync();
        await watcher;
        var partial = await rig.ProductCountAsync();
        Assert.InRange(partial, 5, 120);

        var rerun = await rig.SeedAsync(dataset);

        Assert.Equal(0, rerun.Exit);
        await using var db = rig.Db();
        Assert.Equal(120, await db.Products.CountAsync(Ct));
        Assert.Equal(120, await db.Products.Select(p => p.IdempotencyKey).Distinct().CountAsync(Ct));
        Assert.Equal(120, (await rig.OutboxAsync("ProductChanged")).Count);
        Assert.Equal(120, (await rig.OutboxAsync("VariantCreated")).Count);
    }

    [Fact]
    public async Task A_product_edited_through_the_seller_handlers_is_left_as_changed()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var dataset = Dataset(Line(Guid.CreateVersion7()));
        await rig.SeedAsync(dataset);
        Guid productId;
        await using (var db = rig.Db())
        {
            productId = (await db.Products.SingleAsync(Ct)).Id;
        }

        var detail = (await rig.RunAsync<GetMyProductHandler, Result<ProductDetailDto>>(h => h.HandleAsync(Owner, productId, Ct))).Value!;
        var edited = await rig.RunAsync<UpdateMyProductHandler, Result<ProductDetailDto>>(h => h.HandleAsync(
            new UpdateMyProductCommand(
                Owner,
                productId,
                Guid.NewGuid().ToString(),
                detail.Version,
                new ProductDraft(1795, "Áo thun đã đổi tên", "Chất vải cotton mềm, thấm hút tốt.", [new AttributeDraft(1001, [5002], [])], [], [new VariantDraft([], 175_000, "VND", null, detail.Variants[0].VariantId)]),
                []),
            Ct));
        Assert.True(edited.IsSuccess);

        var again = await rig.SeedAsync(dataset);

        Assert.Equal(0, again.Exit);
        await using var check = rig.Db();
        var product = await check.Products.Include(p => p.Variants).SingleAsync(Ct);
        Assert.Equal(("Áo thun đã đổi tên", 175_000L), (product.Title, product.Variants.Single().Price.Amount));
    }

    [Fact]
    public async Task A_corrected_entry_is_added_on_the_next_run()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var key = Guid.CreateVersion7();
        var first = await rig.SeedAsync(Dataset(Line(key, "Bút bi")));
        Assert.Equal(0, first.Exit);
        Assert.Contains("catalog.title_too_short", first.Out, StringComparison.Ordinal);
        Assert.Equal(0, await rig.ProductCountAsync());

        var second = await rig.SeedAsync(Dataset(Line(key, "Bút bi Thiên Long 0.5mm")));

        Assert.Equal(0, second.Exit);
        Assert.Equal(1, await rig.ProductCountAsync());
    }

    [Fact]
    public async Task A_skipped_product_is_reported_with_every_reason_and_the_others_still_load()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var bad = Guid.CreateVersion7();

        var run = await rig.SeedAsync(Dataset(Line(Guid.CreateVersion7()), Line(bad, "Bút bi"), Line(Guid.CreateVersion7(), "Áo khoác gió chống nước")));

        Assert.Equal(0, run.Exit);
        Assert.Equal(2, await rig.ProductCountAsync());
        Assert.Contains(bad.ToString(), run.Out, StringComparison.Ordinal);
        Assert.Contains("[catalog.title_too_short] title min=10", run.Out, StringComparison.Ordinal);
        Assert.Matches(@"products\s+2\s+0\s+1\s+3\b", run.Out);
        Assert.Matches(@"variants\s+2\s+0\s+1\s+3\b", run.Out);
    }

    [Fact]
    public async Task A_shop_that_never_became_ready_skips_its_products_after_the_wait()
    {
        await using var rig = await Rig.StartAsync(postgres, shopReady: false);

        var run = await rig.SeedAsync(Dataset(Line(Guid.CreateVersion7()), Line(Guid.CreateVersion7(), "Áo khoác gió chống nước")));

        Assert.Equal(0, run.Exit);
        Assert.Equal(0, await rig.ProductCountAsync());
        Assert.Contains("catalog.shop_not_ready", run.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_broken_dataset_exits_1_and_writes_nothing()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var dataset = Dataset();
        File.WriteAllText(Path.Combine(dataset, "products.jsonl"), "{ broken\n", new UTF8Encoding(false));

        var run = await rig.SeedAsync(dataset);

        Assert.Equal(1, run.Exit);
        Assert.Contains("seed.dataset_unreadable", run.Err, StringComparison.Ordinal);
        Assert.Equal(0, await rig.ProductCountAsync());
    }

    [Fact]
    public async Task Missing_arguments_print_the_usage_and_exit_1()
    {
        var error = new StringWriter();

        var exit = await SeedProductsCommand.RunAsync(["seed-products"], new StringWriter(), error, null, Ct);

        Assert.Equal(1, exit);
        Assert.Contains("Usage:", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tac_039_5_a_category_load_waits_while_the_product_step_holds_the_tree_and_proceeds_after()
    {
        await using var rig = await Rig.StartAsync(postgres);
        IAsyncDisposable hold;
        await using (var scope = rig.ServiceScope())
        {
            hold = await scope.ServiceProvider.GetRequiredService<ICategoryTreeHold>().HoldSharedAsync(Ct);
        }

        var load = Task.Run(() => rig.LoadAsync(Fixture("v2-rename")), Ct);
        await Task.Delay(1500, Ct);
        Assert.False(load.IsCompleted, "the load must wait for the held shared lock");

        await hold.DisposeAsync();

        Assert.Equal(LoadOutcome.Applied, (await load.WaitAsync(TimeSpan.FromSeconds(30), Ct)).Outcome);
    }
}
