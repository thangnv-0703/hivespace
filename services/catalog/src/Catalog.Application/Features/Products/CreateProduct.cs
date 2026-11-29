using Catalog.Application.Abstractions;
using Catalog.Domain.Products;
using Catalog.Domain.Shops;
using HiveSpace.BuildingBlocks.Abstractions;
using IEventOutbox = Catalog.Application.Abstractions.IEventOutbox;

namespace Catalog.Application.Features.Products;

/// <summary>
/// A create request (FEAT-012 §3.1). The user is the token's <c>sub</c> (FR-ROLE-004); <paramref name="IdempotencyKey"/> is the
/// raw header; <paramref name="InvalidKeys"/> are body keys that are unknown or of the wrong JSON type.
/// </summary>
public sealed record CreateProductCommand(Guid UserId, string? IdempotencyKey, ProductDraft Draft, IReadOnlyList<string> InvalidKeys);

/// <summary>Payload of <c>ProductChanged/v1</c>, a full snapshot (§3.4).</summary>
public sealed record ProductChangedData(
    Guid ProductId,
    Guid ShopId,
    int CategoryId,
    string Title,
    string Description,
    string Status,
    IReadOnlyList<ProductChangedAttribute> Attributes,
    IReadOnlyList<ProductChangedOption> Options,
    IReadOnlyList<ProductChangedVariant> Variants,
    int Version,
    DateTimeOffset ChangedAt);

public sealed record ProductChangedAttribute(int AttributeId, IReadOnlyList<int> ValueIds, IReadOnlyList<string> Texts);

public sealed record ProductChangedOption(string Name, IReadOnlyList<string> Values);

public sealed record ProductChangedVariant(Guid VariantId, IReadOnlyList<string> OptionValues, MoneyData Price);

public sealed record MoneyData(long Amount, string Currency);

/// <summary>Payload of <c>VariantCreated/v1</c>, one per variant; Inventory creates the stock row from it (D-9).</summary>
public sealed record VariantCreatedData(Guid VariantId, Guid ProductId, Guid ShopId, int OnHand, DateTimeOffset CreatedAt);

/// <summary>
/// FR-CAT-001, FR-CAT-002, FR-SHOP-011: creates a product in the seller's shop in one transaction with its outbox rows, in the
/// order of checks of §3.1: idempotency key, shop readiness, replay, body shape, then every rule of §3.2 under the shared tree
/// lock (D-3, D-12, D-13).
/// </summary>
public sealed class CreateProductHandler(
    IShopSnapshotStore shops,
    IProductStore products,
    ICategoryReadStore categories,
    ICatalogUnitOfWork unitOfWork,
    IEventOutbox outbox,
    TimeProvider clock)
{
    public const string ProductChangedEvent = "ProductChanged";
    public const string VariantCreatedEvent = "VariantCreated";
    public const string ShopNotReady = "catalog.shop_not_ready";

    public async Task<Result<ProductCreatedSummary>> HandleAsync(CreateProductCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // 2. The key must be a UUID.
        if (!Guid.TryParse(command.IdempotencyKey, out var key))
        {
            return Result<ProductCreatedSummary>.Fail(ErrorCodes.ValidationFailed, [new Violation("Idempotency-Key", "catalog.idempotency_key_invalid")]);
        }

        // 3. The shop is the one the caller owns; no snapshot yet means neither part has arrived (D-2).
        var shop = await shops.FindByOwnerAsync(command.UserId, cancellationToken).ConfigureAwait(false);
        var missing = shop?.MissingParts() ?? [ShopPart.PickupAddress, ShopPart.Payout];
        if (missing.Count > 0)
        {
            return Result<ProductCreatedSummary>.Fail(ShopNotReady, [.. missing.Select(part => part == ShopPart.PickupAddress
                ? new Violation("shop.pickupAddress", "catalog.shop_pickup_address_missing")
                : new Violation("shop.payout", "catalog.shop_payout_missing"))]);
        }

        // 4. A replay returns the first result, whatever the body says now (D-3).
        if (await products.FindByIdempotencyKeyAsync(shop!.ShopId, key, cancellationToken).ConfigureAwait(false) is { } first)
        {
            return Result<ProductCreatedSummary>.Ok(first);
        }

        // 5. Unknown keys and wrong JSON types.
        if (command.InvalidKeys.Count > 0)
        {
            return Result<ProductCreatedSummary>.Fail(
                ErrorCodes.ValidationFailed, [.. command.InvalidKeys.Distinct().Select(k => new Violation(k, ErrorCodes.ValidationFailed))]);
        }

        try
        {
            return await unitOfWork.ExecuteInTransactionAsync(ct => CreateAsync(command.Draft, shop.ShopId, key, ct), cancellationToken).ConfigureAwait(false);
        }
        catch (DuplicateIdempotencyKeyException)
        {
            // Two submits with one key raced; the other committed first, so this one answers with its result.
            var winner = await products.FindByIdempotencyKeyAsync(shop.ShopId, key, cancellationToken).ConfigureAwait(false);
            return Result<ProductCreatedSummary>.Ok(winner ?? throw new InvalidOperationException("The winning create is not readable."));
        }
    }

    /// <summary>Steps 6 and 7: lock, read the category, validate everything, then insert and stage the events.</summary>
    private async Task<Result<ProductCreatedSummary>> CreateAsync(ProductDraft draft, Guid shopId, Guid key, CancellationToken cancellationToken)
    {
        await unitOfWork.LockCategoryTreeSharedAsync(cancellationToken).ConfigureAwait(false);
        var facts = await FactsAsync(draft.CategoryId, cancellationToken).ConfigureAwait(false);
        var validation = ProductValidator.Validate(draft, facts);
        if (!validation.IsValid)
        {
            return Result<ProductCreatedSummary>.Fail(
                ErrorCodes.ValidationFailed, [.. validation.Errors.Select(e => new Violation(e.Field, e.Code, e.Args))]);
        }

        // Microseconds, as timestamptz stores them, so a replay returns exactly the first response's createdAt (TAC-012-1).
        var now = clock.GetUtcNow();
        now = now.AddTicks(-(now.Ticks % 10));
        var product = Product.Create(validation.Product!, shopId, key, () => Guid.CreateVersion7(now), now);
        products.Add(product);
        Stage(product, now);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Result<ProductCreatedSummary>.Ok(new ProductCreatedSummary(
            product.Id, product.Title, "active", product.Variants.Count, product.TotalStock, product.CreatedAt));
    }

    private async Task<CategoryFacts> FactsAsync(int? categoryId, CancellationToken cancellationToken)
    {
        if (categoryId is not { } id || await categories.FindAsync(id, cancellationToken).ConfigureAwait(false) is not { } category)
        {
            return CategoryFacts.Missing;
        }

        if (!category.IsLeaf)
        {
            return new CategoryFacts(true, false, []);
        }

        var attributes = await categories.GetEffectiveAttributesAsync(id, cancellationToken).ConfigureAwait(false);
        return new CategoryFacts(true, true, [.. attributes.Select(a => AttributeRule.From(a.Link, a.Definition, a.Values))]);
    }

    /// <summary>One <c>ProductChanged</c> (version 1) and one <c>VariantCreated</c> per variant, correlated by the product id (§3.4).</summary>
    private void Stage(Product product, DateTimeOffset now)
    {
        var correlation = product.Id.ToString();
        var attributes = product.Attributes
            .GroupBy(a => a.AttributeId)
            .Select(g => new ProductChangedAttribute(
                g.Key,
                [.. g.OrderBy(a => a.Position).Where(a => a.ValueId is not null).Select(a => a.ValueId!.Value)],
                [.. g.OrderBy(a => a.Position).Where(a => a.Text is not null).Select(a => a.Text!)]))
            .ToList();
        outbox.Stage(ProductChangedEvent, 1, correlation, new ProductChangedData(
            product.Id,
            product.ShopId,
            product.CategoryId,
            product.Title,
            product.Description,
            "active",
            attributes,
            [.. product.Options.OrderBy(o => o.Position).Select(o => new ProductChangedOption(o.Name, o.Values))],
            [.. product.Variants.Select(v => new ProductChangedVariant(v.Id, v.OptionValues, new MoneyData(v.Price.Amount, v.Price.Currency)))],
            product.Version,
            now));

        foreach (var variant in product.Variants)
        {
            outbox.Stage(VariantCreatedEvent, 1, correlation, new VariantCreatedData(variant.Id, product.Id, product.ShopId, variant.InitialStock, now));
        }
    }
}
