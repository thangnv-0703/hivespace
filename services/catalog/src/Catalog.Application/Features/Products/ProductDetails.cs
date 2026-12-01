using Catalog.Application.Abstractions;
using Catalog.Application.Features.Categories;
using Catalog.Domain.Products;

namespace Catalog.Application.Features.Products;

/// <summary><c>StockLevel</c> in catalog.yaml.</summary>
public sealed record StockDto(long OnHand, long Reserved, long Available)
{
    internal static StockDto From(StockLevel level) => new(level.OnHand, level.Reserved, level.Available);
}

/// <summary><paramref name="Stock"/> is <c>null</c> when Inventory cannot answer or has no record yet.</summary>
public sealed record VariantDetailDto(Guid VariantId, IReadOnlyList<string> OptionValues, MoneyData Price, StockDto? Stock);

/// <summary>What the editor opens with (<c>ProductDetail</c> in catalog.yaml): the live variants in grid order.</summary>
public sealed record ProductDetailDto(
    Guid ProductId,
    int Version,
    string Status,
    CategoryRefDto Category,
    int CategoryId,
    string Title,
    string Description,
    IReadOnlyList<ProductChangedAttribute> Attributes,
    IReadOnlyList<ProductChangedOption> Options,
    IReadOnlyList<VariantDetailDto> Variants,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>Builds the detail of a stored product for the read, the save and the replay of a save.</summary>
internal static class ProductDetails
{
    /// <summary>
    /// <paramref name="known"/> is stock already in hand; the rest is asked from Inventory, and stays unknown if it
    /// cannot answer (D-7).
    /// </summary>
    public static async Task<ProductDetailDto> BuildAsync(
        Product product,
        ICategoryReadStore categories,
        IInventoryClient inventory,
        IReadOnlyList<StockLevel> known,
        CancellationToken cancellationToken)
    {
        var live = product.LiveVariants;
        var stock = known.ToDictionary(s => s.VariantId);
        var unknown = live.Select(v => v.Id).Where(id => !stock.ContainsKey(id)).ToList();
        if (unknown.Count > 0)
        {
            try
            {
                foreach (var level in (await inventory.GetStockAsync(unknown, cancellationToken).ConfigureAwait(false)).Values)
                {
                    stock[level.VariantId] = level;
                }
            }
            catch (InventoryUnavailableException)
            {
                // The product still opens; those variants show no stock.
            }
        }

        var category = await categories.FindAsync(product.CategoryId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Category {product.CategoryId} of product {product.Id} is missing.");
        return new ProductDetailDto(
            product.Id,
            product.Version,
            ProductMapping.Status(product.Status),
            new CategoryRefDto(category.Id, LocalizedText.From(category.Name)),
            product.CategoryId,
            product.Title,
            product.Description,
            ProductMapping.Attributes(product),
            ProductMapping.Options(product),
            [.. live.Select(v => new VariantDetailDto(
                v.Id, v.OptionValues, ProductMapping.Money(v.Price), stock.TryGetValue(v.Id, out var s) ? StockDto.From(s) : null))],
            product.CreatedAt,
            product.UpdatedAt);
    }
}
