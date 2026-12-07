using Catalog.Domain.Products;

namespace Catalog.Application.Abstractions;

public sealed record VariantPriceData(Guid VariantId, long Amount, string Currency);

/// <summary>Catalog's copy of a shop's name and its version.</summary>
public sealed record ShopRefData(string Name, int Version);

/// <summary>A product as its latest <c>ProductChanged</c> describes it, with its live variants only.</summary>
public sealed record ProductSnapshotData(
    Guid ProductId,
    Guid ShopId,
    int CategoryId,
    string Title,
    string Description,
    ProductStatus Status,
    IReadOnlyList<VariantPriceData> Variants,
    int Version,
    DateTimeOffset CreatedAt,
    ShopRefData? Shop);

/// <summary>Pages every product, Active and Inactive, to rebuild a read model (FEAT-018 D-13).</summary>
public interface IProductSnapshotReader
{
    /// <summary>Up to <paramref name="size"/> products ordered by id, those after <paramref name="after"/> when it is set.</summary>
    Task<IReadOnlyList<ProductSnapshotData>> ListAsync(Guid? after, int size, CancellationToken cancellationToken);
}
