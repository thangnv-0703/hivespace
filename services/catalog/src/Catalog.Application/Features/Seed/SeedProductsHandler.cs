using System.Text.RegularExpressions;
using Catalog.Application.Abstractions;
using Catalog.Application.Features.Products;
using Catalog.Domain.Products;
using Catalog.Domain.Shops;

namespace Catalog.Application.Features.Seed;

/// <summary>
/// Step 4 of the catalog seed (FEAT-039 §3.1, §3.3, D-4, D-5, D-8, D-9): waits for the shop snapshots, then adds the missing products. Each
/// product goes through <see cref="ProductValidator"/>, <see cref="Product.Create"/> and <see cref="ProductEventStager"/> in its own
/// transaction, exactly as a seller's create does (BR-039-3), so an interruption leaves no half product and a re-run adds only what is missing.
/// Stock is never written here: each product commits one <c>VariantCreated</c> per variant and Inventory creates the stock row from it (D-5).
/// </summary>
public sealed partial class SeedProductsHandler(
    ISeedDatasetReader reader,
    ISeedShopSnapshots snapshots,
    IProductStore products,
    ICategoryReadStore categories,
    ICategoryTreeHold treeHold,
    ICatalogUnitOfWork unitOfWork,
    ProductEventStager events,
    TimeProvider clock,
    SeedProductsOptions options)
{
    private const int TitleInReport = 40;

    public async Task<SeedProductsResult> HandleAsync(string datasetPath, CancellationToken cancellationToken)
    {
        var problems = await reader.CheckAsync(datasetPath, cancellationToken).ConfigureAwait(false);
        if (problems.Count > 0)
        {
            return new SeedProductsResult(problems, null);
        }

        var shops = await reader.ReadShopsAsync(datasetPath, cancellationToken).ConfigureAwait(false);
        var ready = await WaitForShopsAsync(shops.Keys.ToList(), cancellationToken).ConfigureAwait(false);

        // Held for the whole run: the category rules cached below stay true, and a category load waits until this step ends.
        await using var hold = await treeHold.HoldSharedAsync(cancellationToken).ConfigureAwait(false);

        var run = new Run(shops, ready);
        await foreach (var entry in reader.ReadProductsAsync(datasetPath, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await HandleEntryAsync(entry, run, cancellationToken).ConfigureAwait(false);
        }

        return new SeedProductsResult(
            [],
            new SeedProductReport(
                new SeedCount(run.ProductsAdded, run.ProductsThere, run.Skipped.Count),
                new SeedCount(run.VariantsAdded, run.VariantsThere, run.SkippedVariants),
                run.Skipped));
    }

    /// <summary>
    /// Polls until every shop is ready, or no further shop became ready for the idle time, or the cap passes. Returns the snapshots seen last
    /// (a shop missing from the result never arrived).
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, ShopSnapshot>> WaitForShopsAsync(IReadOnlyCollection<Guid> shopIds, CancellationToken cancellationToken)
    {
        var started = clock.GetTimestamp();
        var lastProgress = started;
        var readyBefore = -1;
        while (true)
        {
            var seen = await snapshots.FindManyAsync(shopIds, cancellationToken).ConfigureAwait(false);
            var ready = seen.Values.Count(s => s.MissingParts().Count == 0);
            if (ready >= shopIds.Count)
            {
                return seen;
            }

            var now = clock.GetTimestamp();
            if (ready > readyBefore)
            {
                readyBefore = ready;
                lastProgress = now;
            }

            if (clock.GetElapsedTime(lastProgress, now) >= options.ShopWaitIdle || clock.GetElapsedTime(started, now) >= options.ShopWaitMax)
            {
                return seen;
            }

            await Task.Delay(options.PollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task HandleEntryAsync(SeedProductEntry entry, Run run, CancellationToken cancellationToken)
    {
        var shopKey = entry.ShopId is { } id && run.Shops.TryGetValue(id, out var key) ? key : null;
        var variants = entry.Draft?.Variants.Count ?? 0;

        if (entry.InvalidFields.Count > 0)
        {
            run.Skip(entry, shopKey, variants, [.. entry.InvalidFields.Select(f => new SeedReason(f, "seed.entry_invalid"))]);
            return;
        }

        var productKey = entry.Key!.Value;
        var shopId = entry.ShopId!.Value;
        if (!run.SeenKeys.Add(productKey))
        {
            run.Skip(entry, shopKey, variants, [new SeedReason("key", "seed.duplicate_entry")]);
            return;
        }

        if (!run.Shops.ContainsKey(shopId))
        {
            run.Skip(entry, shopKey, variants, [new SeedReason("shopId", "seed.shop_unknown")]);
            return;
        }

        if (!run.ExistingKeys.TryGetValue(shopId, out var existing))
        {
            existing = await products.FindIdempotencyKeysAsync(shopId, cancellationToken).ConfigureAwait(false);
            run.ExistingKeys[shopId] = existing;
        }

        if (existing.Contains(productKey))
        {
            run.ProductsThere++;
            run.VariantsThere += variants;
            return;
        }

        if (!run.Snapshots.TryGetValue(shopId, out var snapshot))
        {
            run.Skip(entry, shopKey, variants, [new SeedReason("shopId", "seed.shop_not_loaded")]);
            return;
        }

        var notReady = ShopReadiness.Violations(snapshot);
        if (notReady.Count > 0)
        {
            run.Skip(entry, shopKey, variants, [new SeedReason("shopId", ShopReadiness.NotReady), .. notReady.Select(v => new SeedReason(v.Field, v.Code, v.Args))]);
            return;
        }

        var rules = await RulesAsync(run, entry.Draft!.CategoryId, cancellationToken).ConfigureAwait(false);
        var validation = ProductValidator.Validate(entry.Draft, rules.Facts);
        if (!validation.IsValid)
        {
            run.Skip(entry, shopKey, variants, [.. validation.Errors.Select(e => new SeedReason(e.Field, e.Code, e.Args, rules.NameOf(e.Field)))]);
            return;
        }

        try
        {
            await unitOfWork.ExecuteInTransactionAsync(ct => AddAsync(validation.Product!, shopId, productKey, ct), cancellationToken).ConfigureAwait(false);
        }
        catch (DuplicateIdempotencyKeyException)
        {
            // A concurrent run committed it first: it is there.
            run.ProductsThere++;
            run.VariantsThere += variants;
            return;
        }

        run.ProductsAdded++;
        run.VariantsAdded += variants;
    }

    private async Task<bool> AddAsync(ValidProduct valid, Guid shopId, Guid key, CancellationToken cancellationToken)
    {
        await unitOfWork.LockCategoryTreeSharedAsync(cancellationToken).ConfigureAwait(false);
        var now = clock.GetStoredNow();
        var product = Product.Create(valid, shopId, key, () => Guid.CreateVersion7(now), now);
        products.Add(product);
        events.ProductChanged(product, now);
        events.VariantsCreated(product, product.LiveVariants, now);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>A category's rules and attribute names, read once for the run (D-8) through the same read port a seller's create uses.</summary>
    private async Task<CategoryRules> RulesAsync(Run run, int? categoryId, CancellationToken cancellationToken)
    {
        if (categoryId is not { } id)
        {
            return CategoryRules.Missing;
        }

        if (run.Rules.TryGetValue(id, out var cached))
        {
            return cached;
        }

        CategoryRules rules;
        if (await categories.FindAsync(id, cancellationToken).ConfigureAwait(false) is not { } category)
        {
            rules = CategoryRules.Missing;
        }
        else if (!category.IsLeaf)
        {
            rules = new CategoryRules(new CategoryFacts(true, false, []), new Dictionary<int, string>());
        }
        else
        {
            var attributes = await categories.GetEffectiveAttributesAsync(id, cancellationToken).ConfigureAwait(false);
            rules = new CategoryRules(
                new CategoryFacts(true, true, [.. attributes.Select(a => SharedRule(run, a))]),
                attributes.ToDictionary(a => a.Definition.Id, a => a.Definition.Name.Vi));
        }

        run.Rules[id] = rules;
        return rules;
    }

    /// <summary>
    /// An attribute's values belong to the attribute, not the category, so its value lookup is built once for the run and shared by every
    /// category that links it; only "required" comes from the category's link. Otherwise each cached category holds its own copy of lists
    /// of up to 1,000 values, and memory grows with the categories a dataset touches (TAC-039-3).
    /// </summary>
    private static AttributeRule SharedRule(Run run, AttributeData attribute)
    {
        if (!run.AttributeRules.TryGetValue(attribute.Definition.Id, out var shared))
        {
            shared = AttributeRule.From(attribute.Link, attribute.Definition, attribute.Values);
            run.AttributeRules[attribute.Definition.Id] = shared;
        }

        return shared.Required == attribute.Link.IsRequired ? shared : shared with { Required = attribute.Link.IsRequired };
    }

    [GeneratedRegex(@"^attributes\[(\d+)\]")]
    private static partial Regex AttributeField();

    private sealed record CategoryRules(CategoryFacts Facts, IReadOnlyDictionary<int, string> AttributeNames)
    {
        public static CategoryRules Missing { get; } = new(CategoryFacts.Missing, new Dictionary<int, string>());

        /// <summary>The Vietnamese name of the attribute a field names, so the operator reads "Thương hiệu" and not an id (AC-039-3.2).</summary>
        public string? NameOf(string field) =>
            AttributeField().Match(field) is { Success: true } m && AttributeNames.TryGetValue(int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), out var name)
                ? name
                : null;
    }

    /// <summary>The state of one run: counts, the skipped list and the caches that keep the work per product small.</summary>
    private sealed class Run(IReadOnlyDictionary<Guid, string?> shops, IReadOnlyDictionary<Guid, ShopSnapshot> snapshots)
    {
        public IReadOnlyDictionary<Guid, string?> Shops { get; } = shops;

        public IReadOnlyDictionary<Guid, ShopSnapshot> Snapshots { get; } = snapshots;

        public HashSet<Guid> SeenKeys { get; } = [];

        public Dictionary<Guid, IReadOnlySet<Guid>> ExistingKeys { get; } = [];

        public Dictionary<int, CategoryRules> Rules { get; } = [];

        public Dictionary<int, AttributeRule> AttributeRules { get; } = [];

        public List<SeedSkippedProduct> Skipped { get; } = [];

        public int ProductsAdded { get; set; }

        public int ProductsThere { get; set; }

        public int VariantsAdded { get; set; }

        public int VariantsThere { get; set; }

        public int SkippedVariants { get; private set; }

        public void Skip(SeedProductEntry entry, string? shopKey, int variants, IReadOnlyList<SeedReason> reasons)
        {
            SkippedVariants += variants;
            var title = entry.Title is { Length: > TitleInReport } t ? t[..TitleInReport] : entry.Title;
            Skipped.Add(new SeedSkippedProduct(entry.Line, entry.Key, title, shopKey, reasons));
        }
    }
}
