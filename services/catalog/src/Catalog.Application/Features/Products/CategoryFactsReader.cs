using Catalog.Application.Abstractions;
using Catalog.Domain.Products;

namespace Catalog.Application.Features.Products;

/// <summary>What the validator needs to know about the chosen category; read under the shared tree lock.</summary>
internal static class CategoryFactsReader
{
    public static async Task<CategoryFacts> ReadAsync(ICategoryReadStore categories, int? categoryId, CancellationToken cancellationToken)
    {
        if (categoryId is not { } id || await categories.FindAsync(id, cancellationToken).ConfigureAwait(false) is not { } category)
        {
            return CategoryFacts.Missing;
        }

        if (!category.IsLeaf)
        {
            return new CategoryFacts(true, false, []);
        }

        var attributes = await categories.GetEffectiveAttributesAsync(id, cancellationToken).ConfigureAwait(false);
        return new CategoryFacts(true, true, [.. attributes.Select(a => AttributeRule.From(a.Link, a.Definition, a.Values))]);
    }
}
