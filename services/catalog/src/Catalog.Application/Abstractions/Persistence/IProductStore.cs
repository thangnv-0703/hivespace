using Catalog.Domain.Products;

namespace Catalog.Application.Abstractions;

/// <summary>What the create confirmation shows (AC-012-1.2), and what a replay of the same key returns (D-3).</summary>
public sealed record ProductCreatedSummary(Guid ProductId, string Title, string Status, int VariantCount, int TotalStock, DateTimeOffset CreatedAt);

/// <summary>Products (FEAT-012). Changes are saved by <see cref="ICatalogUnitOfWork"/>.</summary>
public interface IProductStore
{
    /// <summary>
    /// The summary of the product this shop created with this key, or <c>null</c>. Its total stock is the sum of the
    /// initial stock of the product's <c>VariantCreated</c> events, since Catalog does not store stock (D-9).
    /// </summary>
    Task<ProductCreatedSummary?> FindByIdempotencyKeyAsync(Guid shopId, Guid idempotencyKey, CancellationToken cancellationToken);

    void Add(Product product);
}
