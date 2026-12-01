using Catalog.Domain.Categories;
using Catalog.Domain.Products;

namespace Catalog.Application.Abstractions;

/// <summary>
/// One page of a shop's products. <paramref name="Search"/> is an already cleaned title term; <paramref name="OnlyIds"/>,
/// when set, limits the result to those products (the Out of stock filter, FEAT-013 D-7).
/// </summary>
public sealed record ProductListQuery(int Page, string? Search, ProductStatus? Status, IReadOnlyList<Guid>? OnlyIds);

/// <summary>A list row. The prices and ids cover the live variants only.</summary>
public sealed record ProductListRow(
    Guid ProductId,
    int Version,
    string Title,
    int CategoryId,
    LocalizedName CategoryName,
    ProductStatus Status,
    long MinPrice,
    long MaxPrice,
    string Currency,
    IReadOnlyList<Guid> LiveVariantIds,
    DateTimeOffset UpdatedAt);

/// <summary>The rows of one page and the count of every matching product.</summary>
public sealed record ProductListPage(IReadOnlyList<ProductListRow> Items, int Total);

public sealed record ProductVariantIds(Guid ProductId, IReadOnlyList<Guid> VariantIds);

/// <summary>The seller's product list (FR-CAT-017), read without tracking.</summary>
public interface IProductReadStore
{
    public const int PageSize = 20;

    /// <summary>Newest change first, then by id, <see cref="PageSize"/> a page (BR-013-12).</summary>
    Task<ProductListPage> ListAsync(Guid shopId, ProductListQuery query, CancellationToken cancellationToken);

    /// <summary>Each of the shop's products matching <paramref name="search"/>, with its live variant ids.</summary>
    Task<IReadOnlyList<ProductVariantIds>> LiveVariantIdsAsync(Guid shopId, string? search, CancellationToken cancellationToken);
}
