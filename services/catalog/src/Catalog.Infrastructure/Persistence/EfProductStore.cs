using Catalog.Application.Abstractions;
using Catalog.Domain.Products;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

internal sealed class EfProductStore(CatalogDbContext db) : IProductStore
{
    public async Task<IReadOnlySet<Guid>> FindIdempotencyKeysAsync(Guid shopId, CancellationToken cancellationToken) =>
        (await db.Products.AsNoTracking().Where(p => p.ShopId == shopId).Select(p => p.IdempotencyKey).ToListAsync(cancellationToken).ConfigureAwait(false))
        .ToHashSet();

    public async Task<ProductCreatedSummary?> FindByIdempotencyKeyAsync(Guid shopId, Guid idempotencyKey, CancellationToken cancellationToken)
    {
        var product = await db.Products.AsNoTracking()
            .Where(p => p.ShopId == shopId && p.IdempotencyKey == idempotencyKey)
            .Select(p => new { p.Id, p.Title, p.CreatedAt })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (product is null)
        {
            return null;
        }

        // Catalog keeps no stock (D-9): the initial stock lives only in the VariantCreated outbox rows. Those of the create
        // carry its own time, which leaves out the variants a later edit added (FEAT-013).
        var created = await db.Database.SqlQuery<CreatedVariants>(
                $"""
                SELECT count(*)::int AS "Count", coalesce(sum(("Envelope" -> 'data' ->> 'onHand')::int), 0)::int AS "TotalStock"
                FROM outbox
                WHERE "EventType" = 'VariantCreated' AND "Envelope" ->> 'correlationId' = {product.Id.ToString()}
                  AND ("Envelope" -> 'data' ->> 'createdAt')::timestamptz = {product.CreatedAt}
                """)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        return new ProductCreatedSummary(product.Id, product.Title, "active", created.Count, created.TotalStock, product.CreatedAt);
    }

    public Task<Product?> FindAsync(Guid shopId, Guid productId, CancellationToken cancellationToken) =>
        db.Products.AsNoTracking()
            .Include(p => p.Options).Include(p => p.Variants).Include(p => p.Attributes)
            .AsSplitQuery()
            .SingleOrDefaultAsync(p => p.Id == productId && p.ShopId == shopId, cancellationToken);

    public async Task<Product?> FindForUpdateAsync(Guid shopId, Guid productId, CancellationToken cancellationToken)
    {
        // Not composed further, so FOR UPDATE stays on the outer statement. The values are parameters.
        var locked = await db.Products
            .FromSql($"""SELECT * FROM products WHERE "Id" = {productId} AND "ShopId" = {shopId} FOR UPDATE""")
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (locked.SingleOrDefault() is not { } product)
        {
            return null;
        }

        var entry = db.Entry(product);
        await entry.Collection(p => p.Options).LoadAsync(cancellationToken).ConfigureAwait(false);
        await entry.Collection(p => p.Variants).LoadAsync(cancellationToken).ConfigureAwait(false);
        await entry.Collection(p => p.Attributes).LoadAsync(cancellationToken).ConfigureAwait(false);
        return product;
    }

    public void Add(Product product) => db.Products.Add(product);

    private sealed record CreatedVariants(int Count, int TotalStock);
}
