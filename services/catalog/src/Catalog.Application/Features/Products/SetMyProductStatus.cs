using Catalog.Application.Abstractions;
using HiveSpace.BuildingBlocks.Abstractions;

namespace Catalog.Application.Features.Products;

public sealed record SetMyProductStatusCommand(Guid UserId, Guid ProductId, string? Status, IReadOnlyList<string> InvalidKeys);

/// <summary><c>ProductStatusResult</c> in catalog.yaml; the editor keeps the version.</summary>
public sealed record ProductStatusDto(Guid ProductId, string Status, int Version, DateTimeOffset UpdatedAt);

/// <summary>
/// FR-CAT-008, FR-CAT-009, FR-SHOP-011: takes a product off sale or puts it back (§3.6). Asking for the status it has
/// changes nothing and sends nothing.
/// </summary>
public sealed class SetMyProductStatusHandler(
    IShopSnapshotStore shops,
    IProductStore products,
    ICatalogUnitOfWork unitOfWork,
    ProductEventStager events,
    TimeProvider clock)
{
    public async Task<Result<ProductStatusDto>> HandleAsync(SetMyProductStatusCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var shop = await shops.FindByOwnerAsync(command.UserId, cancellationToken).ConfigureAwait(false);
        if (shop is null || await products.FindAsync(shop.ShopId, command.ProductId, cancellationToken).ConfigureAwait(false) is null)
        {
            return Result<ProductStatusDto>.Fail(ErrorCodes.NotFound);
        }

        var errors = command.InvalidKeys.Distinct().Select(k => new Violation(k, ErrorCodes.ValidationFailed)).ToList();
        if (command.Status is not ("active" or "inactive") && !command.InvalidKeys.Contains("status"))
        {
            errors.Add(new Violation("status", "catalog.status_invalid"));
        }

        if (errors.Count > 0)
        {
            return Result<ProductStatusDto>.Fail(ErrorCodes.ValidationFailed, errors);
        }

        var activate = command.Status == "active";
        return await unitOfWork.ExecuteInTransactionAsync(
            async ct =>
            {
                var product = await products.FindForUpdateAsync(shop.ShopId, command.ProductId, ct).ConfigureAwait(false);
                if (product is null)
                {
                    return Result<ProductStatusDto>.Fail(ErrorCodes.NotFound);
                }

                if (ProductMapping.Status(product.Status) != command.Status)
                {
                    var now = clock.GetStoredNow();
                    if (activate)
                    {
                        // Read again inside the transaction, in case the shop changed meanwhile.
                        var notReady = ShopReadiness.Violations(await shops.FindByOwnerAsync(command.UserId, ct).ConfigureAwait(false));
                        if (notReady.Count > 0)
                        {
                            return Result<ProductStatusDto>.Fail(ShopReadiness.NotReady, notReady);
                        }

                        product.Reactivate(now);
                    }
                    else
                    {
                        product.Deactivate(now);
                    }

                    events.ProductChanged(product, now);
                    await unitOfWork.SaveChangesAsync(ct).ConfigureAwait(false);
                }

                return Result<ProductStatusDto>.Ok(new ProductStatusDto(
                    product.Id, ProductMapping.Status(product.Status), product.Version, product.UpdatedAt));
            },
            cancellationToken).ConfigureAwait(false);
    }
}
