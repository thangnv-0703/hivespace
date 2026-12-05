using Catalog.Application.Abstractions;
using Catalog.Domain.Categories;
using Catalog.Domain.Products;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

internal sealed class EfPublicProductReadStore(CatalogDbContext db) : IPublicProductReadStore
{
    public async Task<PublicProductData?> FindActiveAsync(Guid productId, CancellationToken cancellationToken)
    {
        var product = await db.Products.AsNoTracking()
            .Include(p => p.Options).Include(p => p.Variants).Include(p => p.Attributes).AsSplitQuery()
            .SingleOrDefaultAsync(p => p.Id == productId && p.Status == ProductStatus.Active, cancellationToken).ConfigureAwait(false);
        if (product is null)
        {
            return null;
        }

        var shop = await db.ShopSnapshots.AsNoTracking().SingleOrDefaultAsync(s => s.ShopId == product.ShopId, cancellationToken).ConfigureAwait(false);
        if (shop is null)
        {
            return null;
        }

        var category = await db.Categories.AsNoTracking().SingleAsync(c => c.Id == product.CategoryId, cancellationToken).ConfigureAwait(false);
        var attributeIds = product.Attributes.Select(a => a.AttributeId).Distinct().ToList();
        IReadOnlyList<int> order = [];
        var attributeNames = new Dictionary<int, LocalizedName>();
        if (attributeIds.Count > 0)
        {
            order = await EffectiveAttributeIdsAsync(category.Id, cancellationToken).ConfigureAwait(false);
            attributeNames = await db.Attributes.AsNoTracking().Where(a => attributeIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Name, cancellationToken).ConfigureAwait(false);
        }

        // Only the picked values: a list can hold thousands (NFR-PERF-001).
        var valueIds = product.Attributes.Where(a => a.ValueId is not null).Select(a => a.ValueId!.Value).ToList();
        var valueNames = valueIds.Count == 0
            ? []
            : await db.AttributeValues.AsNoTracking().Where(v => valueIds.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, v => v.Name, cancellationToken).ConfigureAwait(false);

        return new PublicProductData(product, shop, category, order, attributeNames, valueNames);
    }

    public async Task<IReadOnlyList<Guid>?> FindActiveVariantIdsAsync(Guid productId, CancellationToken cancellationToken)
    {
        // An Active product always has a live variant, so no rows means there is no such product on sale.
        var ids = await db.Products.AsNoTracking()
            .Where(p => p.Id == productId && p.Status == ProductStatus.Active)
            .SelectMany(p => p.Variants)
            .Where(v => v.RemovedAt == null)
            .OrderBy(v => v.Position)
            .Select(v => v.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return ids.Count == 0 ? null : ids;
    }

    /// <summary>The ids of <see cref="EffectiveAttributes"/>, from the category's lineage read in one recursive query.</summary>
    private async Task<IReadOnlyList<int>> EffectiveAttributeIdsAsync(int categoryId, CancellationToken cancellationToken)
    {
        var lineage = await db.Database.SqlQuery<CategoryNode>(
            $"""
            WITH RECURSIVE lineage AS (
                SELECT "Id", "ParentId" FROM categories WHERE "Id" = {categoryId}
                UNION ALL
                SELECT c."Id", c."ParentId" FROM categories c JOIN lineage l ON c."Id" = l."ParentId"
            )
            SELECT "Id", "ParentId" FROM lineage
            """).ToListAsync(cancellationToken).ConfigureAwait(false);
        var ids = lineage.Select(n => n.Id).ToList();
        var links = await db.CategoryAttributes.AsNoTracking().Where(l => ids.Contains(l.CategoryId)).OrderBy(l => l.Position)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<int, IReadOnlyList<CategoryAttribute>> linksByCategory =
            links.GroupBy(l => l.CategoryId).ToDictionary(g => g.Key, g => (IReadOnlyList<CategoryAttribute>)[.. g]);
        return [.. EffectiveAttributes.For(categoryId, lineage.ToDictionary(n => n.Id, n => n.ParentId), linksByCategory).Links.Select(l => l.AttributeId)];
    }

    private sealed record CategoryNode(int Id, int? ParentId);
}
