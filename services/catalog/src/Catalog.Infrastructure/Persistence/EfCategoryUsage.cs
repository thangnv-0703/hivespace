using Catalog.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

/// <summary>The categories that have products, so a load cannot reshape a used leaf (FEAT-014 §8, TAC-012-7).</summary>
public sealed class EfCategoryUsage(CatalogDbContext db) : ICategoryUsage
{
    public async Task<IReadOnlySet<int>> CategoriesWithProductsAsync(CancellationToken cancellationToken) =>
        (await db.Products.Select(p => p.CategoryId).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();
}
