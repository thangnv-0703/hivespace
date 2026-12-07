using Catalog.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

internal sealed class EfCategoryTreeReader(CatalogDbContext db) : ICategoryTreeReader
{
    // SqlQuery composes nothing here, so the ORDER BY of the recursive query reaches the caller.
    public async Task<IReadOnlyList<CategoryTreeEntry>> ListAllAsync(CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<CategoryTreeEntry>(
            $"""
            WITH RECURSIVE tree AS (
                SELECT "Id", "ParentId", "NameVi", "NameEn", "Position", "ImageUrl", 0 AS depth FROM categories WHERE "ParentId" IS NULL
                UNION ALL
                SELECT c."Id", c."ParentId", c."NameVi", c."NameEn", c."Position", c."ImageUrl", t.depth + 1
                FROM categories c JOIN tree t ON c."ParentId" = t."Id"
            )
            SELECT "Id", "ParentId", "NameVi", "NameEn", "Position", "ImageUrl" FROM tree ORDER BY depth, "ParentId", "Position", "Id"
            """).ToListAsync(cancellationToken).ConfigureAwait(false);
}
