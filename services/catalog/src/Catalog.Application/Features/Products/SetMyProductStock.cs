using Catalog.Application.Abstractions;
using Catalog.Domain.Products;
using HiveSpace.BuildingBlocks.Abstractions;

namespace Catalog.Application.Features.Products;

/// <summary>One entry as sent; a missing or mistyped part is <c>null</c>.</summary>
public sealed record StockEntry(Guid? VariantId, decimal? OnHand);

public sealed record SetMyProductStockCommand(Guid UserId, Guid ProductId, IReadOnlyList<StockEntry> Variants, IReadOnlyList<string> InvalidKeys);

public sealed record VariantStockDto(Guid VariantId, StockDto Stock);

public sealed record StockListDto(IReadOnlyList<VariantStockDto> Variants);

/// <summary>
/// FR-CAT-007, FR-INV-010: sets on-hand totals of some of the product's variants (§3.6). Inventory keeps stock, so
/// Catalog writes nothing: the product's version and change time stay (D-4, D-12). A total is safe to send twice.
/// </summary>
public sealed class SetMyProductStockHandler(IShopSnapshotStore shops, IProductStore products, IInventoryClient inventory)
{
    public async Task<Result<StockListDto>> HandleAsync(SetMyProductStockCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var shop = await shops.FindByOwnerAsync(command.UserId, cancellationToken).ConfigureAwait(false);
        var product = shop is null ? null : await products.FindAsync(shop.ShopId, command.ProductId, cancellationToken).ConfigureAwait(false);
        if (product is null)
        {
            return Result<StockListDto>.Fail(ErrorCodes.NotFound);
        }

        var errors = command.InvalidKeys.Distinct().Select(k => new Violation(k, ErrorCodes.ValidationFailed)).ToList();
        var targets = Targets(product, command, errors);
        if (errors.Count > 0)
        {
            return Result<StockListDto>.Fail(ErrorCodes.ValidationFailed, errors);
        }

        try
        {
            var applied = (await inventory.ApplyStockChangesAsync(
                    new StockChange(Guid.CreateVersion7(), targets, [], $"product:{product.Id}"), cancellationToken).ConfigureAwait(false))
                .ToDictionary(s => s.VariantId);
            return Result<StockListDto>.Ok(new StockListDto(
                [.. targets.Select(t => new VariantStockDto(t.VariantId, StockDto.From(applied[t.VariantId])))]));
        }
        catch (InventoryConflictException ex)
        {
            var failure = StockConflicts.ToFailure(
                ex.Conflicts, id => $"variants[{targets.FindIndex(t => t.VariantId == id)}].onHand");
            return Result<StockListDto>.Fail(failure.Code, failure.Violations);
        }
        catch (InventoryUnavailableException)
        {
            return Result<StockListDto>.Fail(ErrorCodes.DependencyUnavailable);
        }
    }

    /// <summary>Checks every entry; with no errors the targets are the entries in request order.</summary>
    private static List<VariantStockTarget> Targets(Product product, SetMyProductStockCommand command, List<Violation> errors)
    {
        if (command.Variants.Count == 0 && !command.InvalidKeys.Contains("variants"))
        {
            errors.Add(new Violation("variants", "catalog.stock_variants_required"));
        }

        var live = product.LiveVariants.Select(v => v.Id).ToHashSet();
        var targets = new List<VariantStockTarget>();
        for (var k = 0; k < command.Variants.Count; k++)
        {
            var (id, onHand) = command.Variants[k];

            // Removing it from the set also refuses the same variant a second time.
            if ((id is not { } known || !live.Remove(known)) && !command.InvalidKeys.Contains($"variants[{k}].variantId"))
            {
                errors.Add(new Violation($"variants[{k}].variantId", "catalog.variant_not_found"));
            }

            var valid = onHand is { } n && n == decimal.Truncate(n) && n >= 0 && n <= ProductLimits.StockMax;
            if (!valid && !command.InvalidKeys.Contains($"variants[{k}].onHand"))
            {
                errors.Add(new Violation(
                    $"variants[{k}].onHand", "catalog.stock_invalid", new Dictionary<string, long> { ["max"] = ProductLimits.StockMax }));
            }

            if (valid && id is { } target)
            {
                targets.Add(new VariantStockTarget(target, (int)onHand!.Value));
            }
        }

        return targets;
    }
}
