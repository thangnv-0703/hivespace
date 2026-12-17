using System.Diagnostics;
using Catalog.Application.Abstractions;
using Catalog.Application.Features.Products;
using Catalog.Application.Features.Seed;
using Catalog.Domain.Categories;
using Catalog.Domain.Products;
using Catalog.Domain.Shops;
using Xunit;

namespace Catalog.UnitTests;

/// <summary>Step 4 with fakes (FEAT-039 §3.3 products, §5.3; FR-CAT-016, FR-CAT-017, FR-CAT-024, BR-039-3, BR-039-4; AC-039-3.1..3.3).</summary>
public sealed class SeedProductsHandlerTests
{
    private const int Leaf = 10;
    private const int OptionalBrandLeaf = 11;
    private const int Brand = 603;
    private const int AppleValue = 100000008;

    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid ShopA = Guid.CreateVersion7();
    private static readonly Guid ShopB = Guid.CreateVersion7();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SeedProductsOptions Fast(int idleMs = 30, int maxMs = 1000) =>
        new(TimeSpan.FromMilliseconds(2), TimeSpan.FromMilliseconds(idleMs), TimeSpan.FromMilliseconds(maxMs));

    private static ShopSnapshot Ready(Guid shop) => ShopSnapshot.FromChange(shop, Guid.NewGuid(), "Tiệm", "individual", true, true, 3, Now);

    private static ShopSnapshot NoPayout(Guid shop) => ShopSnapshot.FromChange(shop, Guid.NewGuid(), "Tiệm", "individual", true, false, 2, Now);

    private static int _line;

    private static SeedProductEntry Entry(
        Guid? shop = null, string title = "Áo thun cotton cổ tròn", Guid? key = null, bool withBrand = true, long price = 199000, int variants = 1,
        int category = Leaf)
    {
        var attributes = withBrand ? new[] { new AttributeDraft(Brand, [AppleValue], []) } : [];
        var draft = new ProductDraft(
            category,
            title,
            "Mô tả sản phẩm mẫu đủ dài để qua luật",
            attributes,
            variants == 1 ? [] : [new OptionDraft("Màu", [.. Enumerable.Range(1, variants).Select(i => (string?)$"Màu {i}")])],
            [.. Enumerable.Range(1, variants).Select(i => new VariantDraft(variants == 1 ? [] : [$"Màu {i}"], price, "VND", 10 * i))]);
        return new SeedProductEntry(++_line, key ?? Guid.CreateVersion7(), shop ?? ShopA, title, draft, []);
    }

    private sealed class Rig
    {
        public Rig(params SeedProductEntry[] entries)
        {
            Entries = [.. entries];
            Reader = new FakeReader(Entries, new Dictionary<Guid, string?> { [ShopA] = "s001", [ShopB] = "s002" });
            Store = new FakeStore();
            Categories = new FakeCategories();
            Snapshots = new FakeSnapshots(_ => new Dictionary<Guid, ShopSnapshot> { [ShopA] = Ready(ShopA), [ShopB] = Ready(ShopB) });
            Hold = new FakeHold(Store);
        }

        public List<SeedProductEntry> Entries { get; }

        public FakeReader Reader { get; }

        public FakeStore Store { get; }

        public FakeCategories Categories { get; }

        public FakeSnapshots Snapshots { get; set; }

        public FakeHold Hold { get; }

        public SeedProductsOptions Options { get; set; } = Fast();

        public Task<SeedProductsResult> RunAsync() =>
            new SeedProductsHandler(
                Reader, Snapshots, Store, Categories, Hold, Store, new ProductEventStager(Store), new FixedClock(), Options).HandleAsync("data/x", Ct);
    }

    private static async Task<SeedProductReport> ReportAsync(Rig rig)
    {
        var result = await rig.RunAsync();
        Assert.False(result.IsStopped);
        return result.Report!;
    }

    [Fact]
    public async Task A_product_is_added_active_in_its_shop_with_its_events_and_its_stock_in_them()
    {
        var key = Guid.CreateVersion7();
        var rig = new Rig(Entry(key: key, variants: 3));

        var report = await ReportAsync(rig);

        Assert.Equal(new SeedCount(1, 0, 0), report.Products);
        Assert.Equal(new SeedCount(3, 0, 0), report.Variants);
        var product = Assert.Single(rig.Store.Products);
        Assert.Equal((ShopA, key, ProductStatus.Active), (product.ShopId, product.IdempotencyKey, product.Status));
        Assert.Equal(["ProductChanged", "VariantCreated", "VariantCreated", "VariantCreated"], rig.Store.Outbox.Select(o => o.Type));
        Assert.Equal([10, 20, 30], rig.Store.Outbox.Where(o => o.Type == "VariantCreated").Select(o => ((VariantCreatedData)o.Data).OnHand));
        Assert.Equal(1, rig.Store.Commits.Count(c => c == "product"));
    }

    [Fact]
    public async Task Each_product_is_its_own_transaction()
    {
        var rig = new Rig(Entry(), Entry(), Entry());

        await ReportAsync(rig);

        Assert.Equal(3, rig.Store.Transactions);
    }

    [Fact]
    public async Task A_product_already_there_is_counted_with_its_variants_and_nothing_is_written()
    {
        var key = Guid.CreateVersion7();
        var rig = new Rig(Entry(key: key, variants: 2));
        rig.Store.ExistingKeys[ShopA] = new HashSet<Guid> { key };

        var report = await ReportAsync(rig);

        Assert.Equal(new SeedCount(0, 1, 0), report.Products);
        Assert.Equal(new SeedCount(0, 2, 0), report.Variants);
        Assert.Empty(rig.Store.Products);
        Assert.Empty(rig.Store.Outbox);
        Assert.Equal(0, rig.Store.Transactions);
    }

    [Fact]
    public async Task An_unknown_shop_skips_the_product_with_seed_shop_unknown()
    {
        var rig = new Rig(Entry(shop: Guid.CreateVersion7()), Entry());

        var report = await ReportAsync(rig);

        Assert.Equal(new SeedCount(1, 0, 1), report.Products);
        Assert.Equal([("shopId", "seed.shop_unknown")], report.Skipped[0].Reasons.Select(r => (r.Field, r.Code)));
        Assert.Null(report.Skipped[0].ShopKey);
    }

    [Fact]
    public async Task A_shop_whose_snapshot_never_arrived_skips_all_its_products_and_the_other_shop_loads()
    {
        var rig = new Rig(Entry(shop: ShopB), Entry(shop: ShopB), Entry(shop: ShopA));
        rig.Snapshots = new FakeSnapshots(_ => new Dictionary<Guid, ShopSnapshot> { [ShopA] = Ready(ShopA) });

        var report = await ReportAsync(rig);

        Assert.Equal(new SeedCount(1, 0, 2), report.Products);
        Assert.All(report.Skipped, s => Assert.Equal(("seed.shop_not_loaded", "s002"), (s.Reasons.Single().Code, s.ShopKey)));
        Assert.Equal(ShopA, Assert.Single(rig.Store.Products).ShopId);
    }

    [Fact]
    public async Task A_shop_that_is_not_ready_skips_all_its_products_with_its_missing_parts()
    {
        var rig = new Rig(Entry(), Entry());
        rig.Snapshots = new FakeSnapshots(_ => new Dictionary<Guid, ShopSnapshot> { [ShopA] = NoPayout(ShopA), [ShopB] = Ready(ShopB) });

        var report = await ReportAsync(rig);

        Assert.Equal(new SeedCount(0, 0, 2), report.Products);
        var codes = report.Skipped[0].Reasons.Select(r => r.Code).ToArray();
        Assert.Equal(["catalog.shop_not_ready", "catalog.shop_payout_missing"], codes);
        Assert.Empty(rig.Store.Products);
    }

    [Fact]
    public async Task Ac_3_1_a_five_character_title_is_skipped_with_its_limit_and_the_others_load()
    {
        var rig = new Rig(Entry(), Entry(title: "Bút bi"), Entry());

        var report = await ReportAsync(rig);

        Assert.Equal(new SeedCount(2, 0, 1), report.Products);
        var skipped = Assert.Single(report.Skipped);
        var reason = Assert.Single(skipped.Reasons);
        Assert.Equal(("title", "catalog.title_too_short", 10L), (reason.Field, reason.Code, reason.Args!["min"]));
        Assert.Equal((rig.Entries[1].Line, rig.Entries[1].Key, "Bút bi", "s001"), (skipped.Line, skipped.Key, skipped.Title, skipped.ShopKey));
    }

    [Fact]
    public async Task Ac_3_2_a_missing_required_attribute_is_named_with_its_vietnamese_name()
    {
        var rig = new Rig(Entry(withBrand: false));

        var report = await ReportAsync(rig);

        var reason = Assert.Single(Assert.Single(report.Skipped).Reasons);
        Assert.Equal(($"attributes[{Brand}]", "catalog.attribute_required", "Thương hiệu"), (reason.Field, reason.Code, reason.Detail));
    }

    [Fact]
    public async Task Ac_3_3_several_reasons_on_one_line()
    {
        var rig = new Rig(Entry(title: "Bút bi", withBrand: false, price: 5));

        var report = await ReportAsync(rig);

        var reasons = Assert.Single(report.Skipped).Reasons;
        Assert.Equal(
            ["catalog.title_too_short", "catalog.attribute_required", "catalog.price_out_of_range"],
            reasons.Select(r => r.Code));
    }

    [Fact]
    public async Task A_repeated_key_is_a_duplicate_and_the_first_wins()
    {
        var key = Guid.CreateVersion7();
        var rig = new Rig(Entry(key: key), Entry(key: key));

        var report = await ReportAsync(rig);

        Assert.Equal(new SeedCount(1, 0, 1), report.Products);
        Assert.Equal("seed.duplicate_entry", Assert.Single(Assert.Single(report.Skipped).Reasons).Code);
    }

    [Fact]
    public async Task An_entry_of_the_wrong_shape_is_skipped_with_each_field()
    {
        var bad = new SeedProductEntry(7, Guid.CreateVersion7(), ShopA, "Tiêu đề", null, ["colour", "variants[0].price.amount"]);
        var rig = new Rig(bad, Entry());

        var report = await ReportAsync(rig);

        Assert.Equal(new SeedCount(1, 0, 1), report.Products);
        Assert.Equal(["colour", "variants[0].price.amount"], report.Skipped[0].Reasons.Select(r => r.Field));
        Assert.All(report.Skipped[0].Reasons, r => Assert.Equal("seed.entry_invalid", r.Code));
    }

    [Fact]
    public async Task A_title_in_the_report_is_cut_to_forty_characters()
    {
        var rig = new Rig(Entry(title: new string('x', 60), withBrand: false));

        var report = await ReportAsync(rig);

        Assert.Equal(40, Assert.Single(report.Skipped).Title!.Length);
    }

    [Fact]
    public async Task A_concurrent_run_that_committed_first_counts_as_already_there()
    {
        var rig = new Rig(Entry(variants: 2));
        rig.Store.ThrowDuplicateOnSave = true;

        var report = await ReportAsync(rig);

        Assert.Equal(new SeedCount(0, 1, 0), report.Products);
        Assert.Equal(new SeedCount(0, 2, 0), report.Variants);
        Assert.Empty(rig.Store.Outbox);
    }

    [Fact]
    public async Task Category_rules_are_read_once_per_category_and_existing_keys_once_per_shop()
    {
        var rig = new Rig(Entry(), Entry(), Entry(), Entry(shop: ShopB));

        await ReportAsync(rig);

        Assert.Equal(1, rig.Categories.FindCalls);
        Assert.Equal(1, rig.Categories.AttributeCalls);
        Assert.Equal(2, rig.Store.KeyReads);
    }

    [Fact]
    public async Task An_attribute_shared_by_two_categories_keeps_each_categorys_required_flag()
    {
        // The brand's values are built once for the run and shared (TAC-039-3); "required" still comes from each category's link.
        var rig = new Rig(Entry(), Entry(withBrand: false), Entry(withBrand: false, category: OptionalBrandLeaf), Entry(category: OptionalBrandLeaf));

        var report = await ReportAsync(rig);

        Assert.Equal(new SeedCount(3, 0, 1), report.Products);
        var reason = Assert.Single(Assert.Single(report.Skipped).Reasons);
        Assert.Equal(($"attributes[{Brand}]", "catalog.attribute_required"), (reason.Field, reason.Code));
        Assert.Equal(2, rig.Categories.AttributeCalls);
    }

    [Fact]
    public async Task The_tree_lock_is_held_for_the_whole_run_and_released_after()
    {
        var rig = new Rig(Entry(), Entry());

        await ReportAsync(rig);

        Assert.Equal(["acquired", "product", "product", "released"], rig.Store.Commits.Prepend("acquired").Append("released").Where(c => c != "tx").ToArray());
        Assert.True(rig.Hold.Acquired && rig.Hold.Released);
        Assert.Equal(2, rig.Hold.ProductsWhileHeld);
    }

    [Fact]
    public async Task An_unreadable_dataset_stops_before_anything_is_waited_for_or_written()
    {
        var rig = new Rig(Entry());
        rig.Reader.Problems = [new SeedProblem("seed.dataset_unreadable", "products.jsonl", 3, "invalid JSON")];

        var result = await rig.RunAsync();

        Assert.True(result.IsStopped);
        Assert.Null(result.Report);
        Assert.Equal(0, rig.Snapshots.Calls);
        Assert.False(rig.Hold.Acquired);
    }

    [Fact]
    public async Task A_cancelled_run_throws_and_keeps_the_products_committed_so_far()
    {
        using var cts = new CancellationTokenSource();
        var rig = new Rig(Entry(), Entry(), Entry());
        rig.Store.OnTransaction = n =>
        {
            if (n == 2)
            {
                cts.Cancel();
            }
        };
        var handler = new SeedProductsHandler(
            rig.Reader, rig.Snapshots, rig.Store, rig.Categories, rig.Hold, rig.Store, new ProductEventStager(rig.Store), new FixedClock(), rig.Options);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handler.HandleAsync("data/x", cts.Token));

        Assert.Equal(2, rig.Store.Products.Count);
    }

    // ---- the wait for Identity's events (D-9) ----

    [Fact]
    public async Task The_wait_stops_as_soon_as_every_shop_is_ready()
    {
        var rig = new Rig(Entry());
        rig.Options = Fast(idleMs: 5000, maxMs: 10000);
        rig.Snapshots = new FakeSnapshots(call => call < 3
            ? new Dictionary<Guid, ShopSnapshot> { [ShopA] = Ready(ShopA) }
            : new Dictionary<Guid, ShopSnapshot> { [ShopA] = Ready(ShopA), [ShopB] = Ready(ShopB) });
        var watch = Stopwatch.StartNew();

        var report = await ReportAsync(rig);

        Assert.Equal(3, rig.Snapshots.Calls);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3));
        Assert.Equal(1, report.Products.Added);
    }

    [Fact]
    public async Task The_wait_stops_when_no_further_shop_became_ready_for_the_idle_time()
    {
        var rig = new Rig(Entry(shop: ShopB));
        rig.Options = Fast(idleMs: 40, maxMs: 10000);
        rig.Snapshots = new FakeSnapshots(_ => new Dictionary<Guid, ShopSnapshot> { [ShopA] = Ready(ShopA) });
        var watch = Stopwatch.StartNew();

        var report = await ReportAsync(rig);

        Assert.True(rig.Snapshots.Calls > 2);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"waited {watch.Elapsed}");
        Assert.Equal("seed.shop_not_loaded", Assert.Single(Assert.Single(report.Skipped).Reasons).Code);
    }

    [Fact]
    public async Task The_wait_stops_at_the_cap_even_while_shops_keep_arriving()
    {
        var shops = Enumerable.Range(0, 400).Select(_ => Guid.CreateVersion7()).ToList();
        var rig = new Rig(Entry());
        rig.Reader.Shops = shops.ToDictionary(s => s, s => (string?)null);
        rig.Options = new SeedProductsOptions(TimeSpan.FromMilliseconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(120));
        // One more shop is ready on every poll, so progress never stalls.
        rig.Snapshots = new FakeSnapshots(call => shops.Take(call).ToDictionary(s => s, Ready));
        var watch = Stopwatch.StartNew();

        await rig.RunAsync();

        Assert.True(rig.Snapshots.Calls < 400, $"{rig.Snapshots.Calls} polls");
        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(100) && watch.Elapsed < TimeSpan.FromSeconds(5), $"waited {watch.Elapsed}");
    }

    // ---- fakes ----

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeReader(List<SeedProductEntry> entries, Dictionary<Guid, string?> shops) : ISeedDatasetReader
    {
        public IReadOnlyList<SeedProblem> Problems { get; set; } = [];

        public Dictionary<Guid, string?> Shops { get; set; } = shops;

        public Task<IReadOnlyList<SeedProblem>> CheckAsync(string datasetPath, CancellationToken cancellationToken) => Task.FromResult(Problems);

        public Task<IReadOnlyDictionary<Guid, string?>> ReadShopsAsync(string datasetPath, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string?>>(Shops);

        public async IAsyncEnumerable<SeedProductEntry> ReadProductsAsync(
            string datasetPath, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var entry in entries)
            {
                yield return entry;
                await Task.Yield();
            }
        }
    }

    private sealed class FakeSnapshots(Func<int, IReadOnlyDictionary<Guid, ShopSnapshot>> byCall) : ISeedShopSnapshots
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyDictionary<Guid, ShopSnapshot>> FindManyAsync(IReadOnlyCollection<Guid> shopIds, CancellationToken cancellationToken) =>
            Task.FromResult(byCall(++Calls));
    }

    private sealed class FakeCategories : ICategoryReadStore
    {
        private static readonly Category LeafCategory = new(Leaf, null, 0, new LocalizedName("Lá", "Leaf"), true, null);
        private static readonly Category OptionalBrandCategory = new(OptionalBrandLeaf, null, 1, new LocalizedName("Lá khác", "Other leaf"), true, null);

        public int FindCalls { get; private set; }

        public int AttributeCalls { get; private set; }

        public Task<Category?> FindAsync(int id, CancellationToken cancellationToken)
        {
            FindCalls++;
            return Task.FromResult<Category?>(id switch { Leaf => LeafCategory, OptionalBrandLeaf => OptionalBrandCategory, _ => null });
        }

        public Task<IReadOnlyList<AttributeData>> GetEffectiveAttributesAsync(int categoryId, CancellationToken cancellationToken)
        {
            AttributeCalls++;
            IReadOnlyList<AttributeData> data =
            [
                new AttributeData(
                    new CategoryAttribute(categoryId, Brand, 0, categoryId == Leaf),
                    new AttributeDefinition(Brand, new LocalizedName("Thương hiệu", "Brand"), AttributeKind.List, false, 1, true),
                    [new AttributeValue(AppleValue, Brand, 0, new LocalizedName("Apple", "Apple"))]),
            ];
            return Task.FromResult(data);
        }

        public Task<IReadOnlyList<Category>?> ListChildrenAsync(int? parentId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CategoryDetailData?> GetDetailAsync(int id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeHold(FakeStore store) : ICategoryTreeHold
    {
        public bool Acquired { get; private set; }

        public bool Released { get; private set; }

        public int ProductsWhileHeld { get; private set; }

        public Task<IAsyncDisposable> HoldSharedAsync(CancellationToken cancellationToken)
        {
            Acquired = true;
            store.Held = this;
            return Task.FromResult<IAsyncDisposable>(new Handle(this));
        }

        public void ProductCommitted() => ProductsWhileHeld++;

        private sealed class Handle(FakeHold hold) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                hold.Released = true;
                return ValueTask.CompletedTask;
            }
        }
    }

    /// <summary>The product store, unit of work and outbox of one Catalog database, with staged and committed rows.</summary>
    private sealed class FakeStore : IProductStore, ICatalogUnitOfWork, IEventOutbox
    {
        private readonly List<Product> _stagedProducts = [];
        private readonly List<(string Type, object Data)> _stagedOutbox = [];

        public List<Product> Products { get; } = [];

        public List<(string Type, object Data)> Outbox { get; } = [];

        public List<string> Commits { get; } = [];

        public Dictionary<Guid, IReadOnlySet<Guid>> ExistingKeys { get; } = [];

        public int Transactions { get; private set; }

        public int KeyReads { get; private set; }

        public bool ThrowDuplicateOnSave { get; set; }

        public Action<int>? OnTransaction { get; set; }

        public FakeHold? Held { get; set; }

        public Task<IReadOnlySet<Guid>> FindIdempotencyKeysAsync(Guid shopId, CancellationToken cancellationToken)
        {
            KeyReads++;
            return Task.FromResult(ExistingKeys.TryGetValue(shopId, out var keys) ? keys : new HashSet<Guid>());
        }

        public void Add(Product product) => _stagedProducts.Add(product);

        public Guid Stage<T>(string eventType, int version, string correlationId, T data)
        {
            _stagedOutbox.Add((eventType, data!));
            return Guid.NewGuid();
        }

        public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
        {
            Transactions++;
            _stagedProducts.Clear();
            _stagedOutbox.Clear();
            OnTransaction?.Invoke(Transactions);
            return await work(cancellationToken);
        }

        public Task LockCategoryTreeSharedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            if (ThrowDuplicateOnSave)
            {
                _stagedProducts.Clear();
                _stagedOutbox.Clear();
                throw new DuplicateIdempotencyKeyException(new InvalidOperationException());
            }

            Products.AddRange(_stagedProducts);
            Outbox.AddRange(_stagedOutbox);
            Commits.Add("product");
            Held?.ProductCommitted();
            _stagedProducts.Clear();
            _stagedOutbox.Clear();
            return Task.CompletedTask;
        }

        // Not used by the seed.
        public Task<ProductCreatedSummary?> FindByIdempotencyKeyAsync(Guid shopId, Guid idempotencyKey, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Product?> FindAsync(Guid shopId, Guid productId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Product?> FindForUpdateAsync(Guid shopId, Guid productId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Guid> WriteAsync<T>(string eventType, int version, string correlationId, T data, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
