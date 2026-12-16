using Catalog.Application.Abstractions;
using Catalog.Application.Features.Categories;
using HiveSpace.BuildingBlocks.Abstractions;

namespace Catalog.Application.Features.Products;

/// <summary>The platform's return window in days (FR-CAT-015, BR-015-3); one value, set by the AppHost (D-6).</summary>
public sealed record ReturnWindow(int Days);

public sealed record PublicAttributeDto(int AttributeId, LocalizedText Name, IReadOnlyList<LocalizedText> Values);

public sealed record PublicVariantDto(Guid VariantId, IReadOnlyList<string> OptionValues, MoneyData Price);

/// <summary>The only two things a buyer learns about a seller (BR-015-8, FR-SHOP-009).</summary>
public sealed record PublicShopDto(Guid Id, string Name, string SellerType);

/// <summary><c>PublicProduct</c> in catalog.yaml.</summary>
public sealed record PublicProductDto(
    Guid ProductId,
    string Title,
    string Description,
    CategoryRefDto Category,
    IReadOnlyList<PublicAttributeDto> Attributes,
    IReadOnlyList<ProductChangedOption> Options,
    IReadOnlyList<PublicVariantDto> Variants,
    PriceRangeDto PriceRange,
    PublicShopDto Shop,
    int ReturnWindowDays);

/// <summary>FR-CAT-012, FR-CAT-013, FR-CAT-015: what any visitor sees of a product on sale (FEAT-015 §3.1).</summary>
public sealed class GetPublicProductHandler(IPublicProductReadStore products, ReturnWindow returnWindow)
{
    public async Task<Result<PublicProductDto>> HandleAsync(Guid productId, CancellationToken cancellationToken)
    {
        if (await products.FindActiveAsync(productId, cancellationToken).ConfigureAwait(false) is not { } data)
        {
            return Result<PublicProductDto>.Fail(ErrorCodes.NotFound);
        }

        var product = data.Product;
        var live = product.LiveVariants;
        var currency = live[0].Price.Currency;
        return Result<PublicProductDto>.Ok(new PublicProductDto(
            product.Id,
            product.Title,
            product.Description,
            new CategoryRefDto(data.Category.Id, LocalizedText.From(data.Category.Name)),
            Attributes(data),
            ProductMapping.Options(product),
            [.. live.Select(v => new PublicVariantDto(v.Id, v.OptionValues, ProductMapping.Money(v.Price)))],
            new PriceRangeDto(new MoneyData(live.Min(v => v.Price.Amount), currency), new MoneyData(live.Max(v => v.Price.Amount), currency)),
            new PublicShopDto(data.Shop.ShopId, data.Shop.Name, data.Shop.SellerType),
            returnWindow.Days));
    }

    /// <summary>The filled attributes in the category's order; one the category no longer links goes last, by id.</summary>
    private static List<PublicAttributeDto> Attributes(PublicProductData data)
    {
        var order = data.AttributeOrder.Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
        return
        [
            .. data.Product.Attributes
                .GroupBy(a => a.AttributeId)
                .OrderBy(g => order.GetValueOrDefault(g.Key, int.MaxValue))
                .ThenBy(g => g.Key)
                .Select(g => new PublicAttributeDto(
                    g.Key,
                    LocalizedText.From(data.AttributeNames[g.Key]),
                    [.. g.OrderBy(a => a.Position).Select(a => a.ValueId is { } id
                        ? LocalizedText.From(data.ValueNames[id])
                        : new LocalizedText(a.Text!, a.Text!))])),
        ];
    }
}
