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

    /// <summary>
    /// The shop's product with its options, attributes and every variant, removed ones too, for reading only;
    /// <c>null</c> when it is not this shop's (FR-ROLE-004).
    /// </summary>
    Task<Product?> FindAsync(Guid shopId, Guid productId, CancellationToken cancellationToken);

    /// <summary>
    /// As <see cref="FindAsync"/>, tracked and with the product row locked (<c>FOR UPDATE</c>) until the open transaction
    /// ends, so two saves of one product run one after the other (FEAT-013 §3.3).
    /// </summary>
    Task<Product?> FindForUpdateAsync(Guid shopId, Guid productId, CancellationToken cancellationToken);

    /// <summary>
    /// The idempotency keys of every product the shop holds, for the catalog seed to recognise what it already created
    /// (FEAT-039 D-3). Read-only; never tracked.
    /// </summary>
    Task<IReadOnlySet<Guid>> FindIdempotencyKeysAsync(Guid shopId, CancellationToken cancellationToken);

    void Add(Product product);
}
