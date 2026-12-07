using Catalog.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

internal sealed class EfProductSnapshotReader(CatalogDbContext db) : IProductSnapshotReader
{
    public async Task<IReadOnlyList<ProductSnapshotData>> ListAsync(Guid? after, int size, CancellationToken cancellationToken)
    {
        var products = db.Products.AsNoTracking();
        if (after is { } id)
        {
            products = products.Where(p => p.Id.CompareTo(id) > 0);
        }

        return await products
            .OrderBy(p => p.Id)
            .Take(size)
            .Select(p => new ProductSnapshotData(
                p.Id,
                p.ShopId,
                p.CategoryId,
                p.Title,
                p.Description,
                p.Status,
                p.Variants.Where(v => v.RemovedAt == null).OrderBy(v => v.Position)
                    .Select(v => new VariantPriceData(v.Id, v.Price.Amount, v.Price.Currency)).ToList(),
                p.Version,
                p.CreatedAt,
                db.ShopSnapshots.Where(s => s.ShopId == p.ShopId).Select(s => new ShopRefData(s.Name, s.Version)).FirstOrDefault()))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }
}
