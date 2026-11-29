using Catalog.Application.Abstractions;
using Catalog.Domain.Products;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

internal sealed class EfProductStore(CatalogDbContext db) : IProductStore
{
    public async Task<ProductCreatedSummary?> FindByIdempotencyKeyAsync(Guid shopId, Guid idempotencyKey, CancellationToken cancellationToken)
    {
        var product = await db.Products.AsNoTracking()
            .Where(p => p.ShopId == shopId && p.IdempotencyKey == idempotencyKey)
            .Select(p => new { p.Id, p.Title, p.CreatedAt, Variants = p.Variants.Count })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (product is null)
        {
            return null;
        }

        // Catalog keeps no stock (D-9): the initial stock lives only in the product's VariantCreated outbox rows.
        var totalStock = await db.Database.SqlQuery<int>(
                $"""
                SELECT coalesce(sum(("Envelope" -> 'data' ->> 'onHand')::int), 0)::int AS "Value"
                FROM outbox
                WHERE "EventType" = 'VariantCreated' AND "Envelope" ->> 'correlationId' = {product.Id.ToString()}
                """)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        return new ProductCreatedSummary(product.Id, product.Title, "active", product.Variants, totalStock, product.CreatedAt);
    }

    public void Add(Product product) => db.Products.Add(product);
}
