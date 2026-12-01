using Catalog.Application.Abstractions;
using Catalog.Domain.Products;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

internal sealed class EfProductReadStore(CatalogDbContext db) : IProductReadStore
{
    public async Task<ProductListPage> ListAsync(Guid shopId, ProductListQuery query, CancellationToken cancellationToken)
    {
        var products = Matching(shopId, query.Search);
        if (query.Status is { } status)
        {
            products = products.Where(p => p.Status == status);
        }

        if (query.OnlyIds is { } ids)
        {
            products = products.Where(p => ids.Contains(p.Id));
        }

        var total = await products.CountAsync(cancellationToken).ConfigureAwait(false);
        var skip = (query.Page - 1L) * IProductReadStore.PageSize;
        if (skip >= total)
        {
            return new ProductListPage([], total);
        }

        var rows = await products
            .OrderByDescending(p => p.UpdatedAt).ThenByDescending(p => p.Id)
            .Skip((int)skip).Take(IProductReadStore.PageSize)
            .Select(p => new
            {
                p.Id,
                p.Version,
                p.Title,
                p.CategoryId,
                p.Status,
                p.UpdatedAt,
                MinPrice = p.Variants.Where(v => v.RemovedAt == null).Min(v => v.Price.Amount),
                MaxPrice = p.Variants.Where(v => v.RemovedAt == null).Max(v => v.Price.Amount),
                Currency = p.Variants.Where(v => v.RemovedAt == null).Select(v => v.Price.Currency).First(),
                VariantIds = p.Variants.Where(v => v.RemovedAt == null).Select(v => v.Id).ToList(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var categoryIds = rows.Select(r => r.CategoryId).Distinct().ToList();
        var categories = await db.Categories.AsNoTracking().Where(c => categoryIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken).ConfigureAwait(false);

        return new ProductListPage(
            [.. rows.Select(r => new ProductListRow(
                r.Id, r.Version, r.Title, r.CategoryId, categories[r.CategoryId], r.Status,
                r.MinPrice, r.MaxPrice, r.Currency, r.VariantIds, r.UpdatedAt))],
            total);
    }

    public async Task<IReadOnlyList<ProductVariantIds>> LiveVariantIdsAsync(Guid shopId, string? search, CancellationToken cancellationToken)
    {
        var rows = await Matching(shopId, search)
            .Select(p => new { p.Id, VariantIds = p.Variants.Where(v => v.RemovedAt == null).Select(v => v.Id).ToList() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new ProductVariantIds(r.Id, r.VariantIds))];
    }

    private IQueryable<Product> Matching(Guid shopId, string? search)
    {
        var products = db.Products.AsNoTracking().Where(p => p.ShopId == shopId);
        if (search is null)
        {
            return products;
        }

        // Ignoring case and accents (D-8). Contains escapes the term in SQL, after unaccent, so "%" and "_" stay literal
        // even when unaccent itself produces them from a look-alike character.
        var term = search.ToLowerInvariant();
#pragma warning disable CA1304, CA1311 // ToLower runs in the database, as lower().
        return products.Where(p => EF.Functions.Unaccent(p.Title.ToLower()).Contains(EF.Functions.Unaccent(term)));
#pragma warning restore CA1304, CA1311
    }
}
