using Catalog.Domain.Categories;
using Catalog.Domain.Products;
using Catalog.Domain.Shops;

namespace Catalog.Application.Abstractions;

/// <summary>
/// An Active product with what its public page needs. <paramref name="AttributeOrder"/> is the category's effective
/// attribute ids in order; the names cover only the attributes and picked values the product uses.
/// </summary>
public sealed record PublicProductData(
    Product Product,
    ShopSnapshot Shop,
    Category Category,
    IReadOnlyList<int> AttributeOrder,
    IReadOnlyDictionary<int, LocalizedName> AttributeNames,
    IReadOnlyDictionary<int, LocalizedName> ValueNames);

/// <summary>Anonymous reads of products on sale (FEAT-015). An unknown or Inactive product is <c>null</c> (BR-015-2).</summary>
public interface IPublicProductReadStore
{
    Task<PublicProductData?> FindActiveAsync(Guid productId, CancellationToken cancellationToken);

    /// <summary>The live variant ids in grid order.</summary>
    Task<IReadOnlyList<Guid>?> FindActiveVariantIdsAsync(Guid productId, CancellationToken cancellationToken);
}
