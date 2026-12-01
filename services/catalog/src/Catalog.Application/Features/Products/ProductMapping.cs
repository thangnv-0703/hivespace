using Catalog.Domain.Products;
using HiveSpace.BuildingBlocks.Money;

namespace Catalog.Application.Features.Products;

/// <summary>The parts of a product that the events and the responses write the same way.</summary>
internal static class ProductMapping
{
    public static string Status(ProductStatus status) => status == ProductStatus.Inactive ? "inactive" : "active";

    public static MoneyData Money(Money money) => new(money.Amount, money.Currency);

    /// <summary>One entry per attribute: its picked value ids, then its typed texts, in stored order.</summary>
    public static IReadOnlyList<ProductChangedAttribute> Attributes(Product product) =>
    [
        .. product.Attributes
            .GroupBy(a => a.AttributeId)
            .Select(g => new ProductChangedAttribute(
                g.Key,
                [.. g.OrderBy(a => a.Position).Where(a => a.ValueId is not null).Select(a => a.ValueId!.Value)],
                [.. g.OrderBy(a => a.Position).Where(a => a.Text is not null).Select(a => a.Text!)])),
    ];

    public static IReadOnlyList<ProductChangedOption> Options(Product product) =>
        [.. product.Options.OrderBy(o => o.Position).Select(o => new ProductChangedOption(o.Name, o.Values))];
}
