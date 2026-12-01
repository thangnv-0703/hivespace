using Catalog.Application.Abstractions;
using HiveSpace.BuildingBlocks.Abstractions;

namespace Catalog.Application.Features.Products;

/// <summary>One of the caller's products as the editor shows it (FEAT-013 §3.2); another shop's is not found.</summary>
public sealed class GetMyProductHandler(
    IShopSnapshotStore shops, IProductStore products, ICategoryReadStore categories, IInventoryClient inventory)
{
    public async Task<Result<ProductDetailDto>> HandleAsync(Guid userId, Guid productId, CancellationToken cancellationToken)
    {
        var shop = await shops.FindByOwnerAsync(userId, cancellationToken).ConfigureAwait(false);
        var product = shop is null ? null : await products.FindAsync(shop.ShopId, productId, cancellationToken).ConfigureAwait(false);
        return product is null
            ? Result<ProductDetailDto>.Fail(ErrorCodes.NotFound)
            : Result<ProductDetailDto>.Ok(
                await ProductDetails.BuildAsync(product, categories, inventory, [], cancellationToken).ConfigureAwait(false));
    }
}
