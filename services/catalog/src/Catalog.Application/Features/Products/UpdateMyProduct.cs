using Catalog.Application.Abstractions;
using Catalog.Domain.Products;
using HiveSpace.BuildingBlocks.Abstractions;

namespace Catalog.Application.Features.Products;

/// <summary>
/// The full editable product (FEAT-013 §3.2). <paramref name="Version"/> is the one the editor opened and
/// <paramref name="InvalidKeys"/> are body keys that are unknown or of the wrong JSON type.
/// </summary>
public sealed record UpdateMyProductCommand(
    Guid UserId, Guid ProductId, string? IdempotencyKey, int? Version, ProductDraft Draft, IReadOnlyList<string> InvalidKeys);

/// <summary>
/// FR-CAT-006: saves an edit in the order of §3.3. Inventory is the gate for stock and removals: it answers before
/// Catalog commits, and a retry heals a commit that failed after it. Each attempt sends a new change id, because a retry may
/// carry a changed body that Inventory must check again (D-1, D-3, D-6). An edit of details and prices alone never calls it.
/// </summary>
public sealed class UpdateMyProductHandler(
    IShopSnapshotStore shops,
    IProductStore products,
    ICategoryReadStore categories,
    IInventoryClient inventory,
    ICatalogUnitOfWork unitOfWork,
    ProductEventStager events,
    TimeProvider clock)
{
    public async Task<Result<ProductDetailDto>> HandleAsync(UpdateMyProductCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!Guid.TryParse(command.IdempotencyKey, out var key))
        {
            return Result<ProductDetailDto>.Fail(ErrorCodes.ValidationFailed, [new Violation("Idempotency-Key", "catalog.idempotency_key_invalid")]);
        }

        var shop = await shops.FindByOwnerAsync(command.UserId, cancellationToken).ConfigureAwait(false);
        var current = shop is null ? null : await products.FindAsync(shop.ShopId, command.ProductId, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return Result<ProductDetailDto>.Fail(ErrorCodes.NotFound);
        }

        if (current.LastEditKey == key)
        {
            return await DetailAsync(current, [], cancellationToken).ConfigureAwait(false);
        }

        var shape = command.InvalidKeys.Distinct().Select(k => new Violation(k, ErrorCodes.ValidationFailed)).ToList();
        if (command.Version is null && !command.InvalidKeys.Contains("version"))
        {
            shape.Add(new Violation("version", "catalog.version_required"));
        }

        if (shape.Count > 0)
        {
            return Result<ProductDetailDto>.Fail(ErrorCodes.ValidationFailed, shape);
        }

        var saved = await unitOfWork.ExecuteInTransactionAsync(
            ct => SaveAsync(command, current.ShopId, key, ct), cancellationToken).ConfigureAwait(false);
        return saved.Failure is { } failure
            ? Result<ProductDetailDto>.Fail(failure.Code, failure.Violations)
            // After the commit, so no row stays locked while the untouched variants' stock is read.
            : await DetailAsync(saved.Value!.Product, saved.Value.Stock, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Steps 6 to 9. Every refusal returns before anything is saved.</summary>
    private async Task<Result<Saved>> SaveAsync(UpdateMyProductCommand command, Guid shopId, Guid key, CancellationToken cancellationToken)
    {
        await unitOfWork.LockCategoryTreeSharedAsync(cancellationToken).ConfigureAwait(false);
        var product = await products.FindForUpdateAsync(shopId, command.ProductId, cancellationToken).ConfigureAwait(false);
        if (product is null)
        {
            return Result<Saved>.Fail(ErrorCodes.NotFound);
        }

        // The same save, submitted twice at once: the other one committed while this one waited for the row (D-6).
        if (product.LastEditKey == key)
        {
            return Result<Saved>.Ok(new Saved(product, []));
        }

        if (product.Version != command.Version)
        {
            return Result<Saved>.Fail(ProductErrors.ProductChanged);
        }

        var facts = await CategoryFactsReader.ReadAsync(categories, command.Draft.CategoryId, cancellationToken).ConfigureAwait(false);
        var validation = ProductValidator.Validate(command.Draft, facts);
        if (!validation.IsValid)
        {
            return Invalid([.. validation.Errors, .. ProductEdit.Check(product, command.Draft)]);
        }

        var now = clock.GetStoredNow();
        var planned = ProductEdit.Plan(product, validation.Product!, () => Guid.CreateVersion7(now));
        if (planned.Plan is not { } plan)
        {
            return Invalid(planned.Errors);
        }

        IReadOnlyList<StockLevel> applied = [];
        if (plan.Targets.Count > 0 || plan.Retire.Count > 0)
        {
            try
            {
                applied = await inventory.ApplyStockChangesAsync(
                    new StockChange(Guid.CreateVersion7(now), plan.Targets, plan.Retire, $"product:{product.Id}"), cancellationToken).ConfigureAwait(false);
            }
            catch (InventoryConflictException ex)
            {
                var failure = StockConflicts.ToFailure(ex.Conflicts, id => $"variants[{RequestIndex(command.Draft, id)}].stock");
                return Result<Saved>.Fail(failure.Code, failure.Violations);
            }
            catch (InventoryUnavailableException)
            {
                return Result<Saved>.Fail(ErrorCodes.DependencyUnavailable);
            }
        }

        product.ApplyEdit(validation.Product!, plan, key, now);
        events.ProductChanged(product, now);
        var addedIds = plan.Added.Select(a => a.Id).ToHashSet();
        events.VariantsCreated(product, product.LiveVariants.Where(v => addedIds.Contains(v.Id)), now);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result<Saved>.Ok(new Saved(product, applied));
    }

    private async Task<Result<ProductDetailDto>> DetailAsync(Product product, IReadOnlyList<StockLevel> known, CancellationToken cancellationToken) =>
        Result<ProductDetailDto>.Ok(
            await ProductDetails.BuildAsync(product, categories, inventory, known, cancellationToken).ConfigureAwait(false));

    private static Result<Saved> Invalid(IEnumerable<DomainError> errors) =>
        Result<Saved>.Fail(ErrorCodes.ValidationFailed, [.. errors.Select(e => new Violation(e.Field, e.Code, e.Args))]);

    private static int RequestIndex(ProductDraft draft, Guid variantId)
    {
        var index = 0;
        while (index < draft.Variants.Count && draft.Variants[index].VariantId != variantId)
        {
            index++;
        }

        return index;
    }

    private sealed record Saved(Product Product, IReadOnlyList<StockLevel> Stock);
}
