using Catalog.Application.Abstractions;
using Catalog.Domain.Products;
using HiveSpace.BuildingBlocks.Abstractions;

namespace Catalog.Application.Features.Products;

/// <summary>
/// A create request (FEAT-012 §3.1). The user is the token's <c>sub</c> (FR-ROLE-004); <paramref name="IdempotencyKey"/> is the
/// raw header; <paramref name="InvalidKeys"/> are body keys that are unknown or of the wrong JSON type.
/// </summary>
public sealed record CreateProductCommand(Guid UserId, string? IdempotencyKey, ProductDraft Draft, IReadOnlyList<string> InvalidKeys);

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
    ProductEventStager events,
    TimeProvider clock)
{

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
        var notReady = ShopReadiness.Violations(shop);
        if (notReady.Count > 0)
        {
            return Result<ProductCreatedSummary>.Fail(ShopReadiness.NotReady, notReady);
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
        var facts = await CategoryFactsReader.ReadAsync(categories, draft.CategoryId, cancellationToken).ConfigureAwait(false);
        var validation = ProductValidator.Validate(draft, facts);
        if (!validation.IsValid)
        {
            return Result<ProductCreatedSummary>.Fail(
                ErrorCodes.ValidationFailed, [.. validation.Errors.Select(e => new Violation(e.Field, e.Code, e.Args))]);
        }

        // A replay returns exactly the first response's createdAt (TAC-012-1).
        var now = clock.GetStoredNow();
        var product = Product.Create(validation.Product!, shopId, key, () => Guid.CreateVersion7(now), now);
        products.Add(product);
        events.ProductChanged(product, now);
        events.VariantsCreated(product, product.LiveVariants, now);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return Result<ProductCreatedSummary>.Ok(new ProductCreatedSummary(
            product.Id, product.Title, "active", product.Variants.Count, product.TotalStock, product.CreatedAt));
    }
}
