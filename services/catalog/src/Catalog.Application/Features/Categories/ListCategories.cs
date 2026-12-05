using Catalog.Application.Abstractions;
using Catalog.Domain.Categories;
using HiveSpace.BuildingBlocks.Abstractions;

namespace Catalog.Application.Features.Categories;

public sealed record LocalizedText(string Vi, string En)
{
    /// <summary>FR-LOC-008: a blank English name falls back to the Vietnamese one. The loader never stores a blank (BR-014-4).</summary>
    public static LocalizedText From(LocalizedName name) =>
        new(name.Vi, string.IsNullOrWhiteSpace(name.En) ? name.Vi : name.En);
}

public sealed record CategorySummaryDto(int Id, int? ParentId, LocalizedText Name, bool IsLeaf, int Position, string? ImageUrl)
{
    public static CategorySummaryDto From(Category c) => new(c.Id, c.ParentId, LocalizedText.From(c.Name), c.IsLeaf, c.Position, c.ImageUrl);
}

public sealed record CategoryListDto(IReadOnlyList<CategorySummaryDto> Items);

/// <summary>Lists the roots, or the children of one category (one level per request).</summary>
public sealed class ListCategoriesHandler(ICategoryReadStore store)
{
    public async Task<Result<CategoryListDto>> HandleAsync(int? parentId, CancellationToken cancellationToken)
    {
        var categories = await store.ListChildrenAsync(parentId, cancellationToken).ConfigureAwait(false);
        return categories is null
            ? Result<CategoryListDto>.Fail(ErrorCodes.NotFound)
            : Result<CategoryListDto>.Ok(new CategoryListDto([.. categories.Select(CategorySummaryDto.From)]));
    }
}
