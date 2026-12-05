using Catalog.Domain.Categories;
using Catalog.Domain.Products;
using Catalog.Domain.Shops;
using HiveSpace.BuildingBlocks.Money;
using Xunit;

namespace Catalog.UnitTests;

/// <summary>FEAT-012 §5.2: <see cref="Product.Create"/>, <see cref="TextCleaner"/> and the shop snapshot's version rule.</summary>
public sealed class ProductAndShopSnapshotTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_makes_an_active_version_one_product_with_its_rows()
    {
        // AC-012-1.1, AC-012-1.11, BR-012-1
        var valid = new ValidProduct(
            1795,
            "Áo thun cotton cổ tròn",
            "Mô tả sản phẩm đủ dài.",
            [new ValidAttribute(1001, [5002], []), new ValidAttribute(1008, [6001], ["Hãng Nhỏ ABC"])],
            [new ValidOption("Màu", ["Đỏ", "Xanh"])],
            [new ValidVariant(["Đỏ"], new Money(150_000, "VND"), 25), new ValidVariant(["Xanh"], new Money(160_000, "VND"), 0)]);
        var ids = new Queue<Guid>(Enumerable.Range(1, 3).Select(_ => Guid.CreateVersion7()));
        var shopId = Guid.NewGuid();
        var key = Guid.NewGuid();

        var product = Product.Create(valid, shopId, key, ids.Dequeue, Now);

        Assert.Equal((ProductStatus.Active, 1, shopId, key, 1795), (product.Status, product.Version, product.ShopId, product.IdempotencyKey, product.CategoryId));
        Assert.Equal(25, product.TotalStock);
        Assert.Equal(["Đỏ", "Xanh"], Assert.Single(product.Options).Values);
        Assert.Equal([0, 1], product.Variants.Select(v => v.Position));
        Assert.All(product.Variants, v => Assert.Equal(product.Id, v.ProductId));
        Assert.Equal(2, product.Variants.Select(v => v.Id).Distinct().Count());
        Assert.Equal(new Money(150_000, "VND"), product.Variants[0].Price);
        Assert.Equal(
            [(1001, (short)0, (int?)5002, (string?)null), (1008, (short)0, 6001, null), (1008, (short)1, null, "Hãng Nhỏ ABC")],
            product.Attributes.Select(a => (a.AttributeId, a.Position, a.ValueId, a.Text)));
    }

    [Theory]
    [InlineData("a\r\nb\rc", "a\nb\nc")]
    [InlineData("\n\n  \nĐầu\n\nCuối  \n\n", "Đầu\n\nCuối")]
    [InlineData("tab\there", "tab here")]
    [InlineData("zero​width\u0007bell", "zerowidthbell")]
    [InlineData("  thụt đầu dòng", "  thụt đầu dòng")]
    [InlineData("<b>giảm giá</b>", "<b>giảm giá</b>")]
    public void CleanMultiline_keeps_line_breaks_and_trims_blank_edges(string raw, string expected)
    {
        // AC-012-1.17, BR-012-12
        Assert.Equal(expected, TextCleaner.CleanMultiline(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \r\n\t\n ")]
    public void CleanMultiline_of_nothing_is_missing(string? raw) => Assert.Null(TextCleaner.CleanMultiline(raw));

    [Fact]
    public void A_registered_shop_has_neither_part()
    {
        // AC-012-4.3
        var shop = ShopSnapshot.Registered(Guid.NewGuid(), Guid.NewGuid(), "Tiệm Bánh An", "individual", Now);

        Assert.Equal(1, shop.Version);
        Assert.Equal([ShopPart.PickupAddress, ShopPart.Payout], shop.MissingParts());
    }

    [Fact]
    public void Tac_012_5_only_a_higher_version_is_applied()
    {
        var shop = ShopSnapshot.Registered(Guid.NewGuid(), Guid.NewGuid(), "Tiệm Bánh An", "individual", Now);

        Assert.True(shop.Apply(3, "Tiệm Bánh An", "individual", pickupAddressSet: true, payoutSet: true, Now));
        Assert.Empty(shop.MissingParts());

        // Duplicate and stale deliveries keep the highest version's values.
        Assert.False(shop.Apply(3, "Tên khác", "individual", false, false, Now));
        Assert.False(shop.Apply(2, "Tên cũ", "individual", true, false, Now));
        Assert.Equal((3, "Tiệm Bánh An", true, true), (shop.Version, shop.Name, shop.PickupAddressSet, shop.PayoutSet));
    }

    [Theory]
    [InlineData(false, true, new[] { ShopPart.PickupAddress })]
    [InlineData(true, false, new[] { ShopPart.Payout })]
    [InlineData(false, false, new[] { ShopPart.PickupAddress, ShopPart.Payout })]
    public void Missing_parts_name_each_part(bool address, bool payout, ShopPart[] expected)
    {
        // AC-012-4.1, AC-012-4.2, AC-012-4.3
        var shop = ShopSnapshot.FromChange(Guid.NewGuid(), Guid.NewGuid(), "Tiệm", "individual", address, payout, 2, Now);

        Assert.Equal(expected, shop.MissingParts());
    }
}
