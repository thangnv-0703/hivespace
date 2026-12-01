using Catalog.Domain.Products;
using HiveSpace.BuildingBlocks.Money;
using Xunit;

namespace Catalog.UnitTests;

/// <summary>FEAT-013 §3.4 and §5.2: <see cref="ProductEdit"/>, <see cref="Product.ApplyEdit"/> and the status changes.</summary>
public sealed class ProductEditTests
{
    private static readonly DateTimeOffset Created = new(2026, 11, 30, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = Created.AddHours(1);

    private static Money Vnd(long amount) => new(amount, "VND");

    /// <summary>"Màu" (Đỏ, Xanh, Vàng) at 100,000 / 110,000 / 120,000.</summary>
    private static Product Shirt() => Product.Create(
        Next([new ValidOption("Màu", ["Đỏ", "Xanh", "Vàng"])],
            New(["Đỏ"], 100_000, 5), New(["Xanh"], 110_000, 6), New(["Vàng"], 120_000, 7)),
        Guid.CreateVersion7(),
        Guid.NewGuid(),
        Guid.CreateVersion7,
        Created);

    private static ValidVariant New(string[] values, long price, int stock) => new(values, Vnd(price), stock);

    private static ValidVariant Keep(Variant variant, long price, int? stock = null, int index = 0) =>
        new(variant.OptionValues, Vnd(price), stock, variant.Id, index);

    private static ValidProduct Next(ValidOption[] options, params ValidVariant[] variants) =>
        new(1795, "Áo thun cotton cổ tròn", "Mô tả sản phẩm đủ dài.", [], options, variants);

    private static ValidProduct Colors(string[] values, params ValidVariant[] variants) =>
        Next([new ValidOption("Màu", values)], variants);

    private static EditPlan Planned(Product product, ValidProduct next, params Guid[] newIds)
    {
        var ids = new Queue<Guid>(newIds);
        var result = ProductEdit.Plan(product, next, () => ids.Count > 0 ? ids.Dequeue() : Guid.CreateVersion7());
        Assert.Empty(result.Errors);
        return result.Plan!;
    }

    private static (string Field, string Code) Refused(Product product, ValidProduct next)
    {
        var result = ProductEdit.Plan(product, next, Guid.CreateVersion7);
        Assert.Null(result.Plan);
        var error = Assert.Single(result.Errors);
        return (error.Field, error.Code);
    }

    [Fact]
    public void A_new_value_is_added_and_kept_variants_keep_their_ids()
    {
        // AC-013-2.4
        var product = Shirt();
        var (red, blue, yellow) = (product.Variants[0], product.Variants[1], product.Variants[2]);
        var added = Guid.CreateVersion7();

        var plan = Planned(
            product,
            Colors(["Đỏ", "Xanh", "Vàng", "Tím"],
                Keep(red, 100_000), Keep(blue, 115_000, 9, 1), Keep(yellow, 120_000, index: 2), New(["Tím"], 130_000, 3)),
            added);

        Assert.Equal([red.Id, blue.Id, yellow.Id], plan.Kept.Select(k => k.Variant.Id));
        Assert.Equal((added, 3, 3), Assert.Single(plan.Added.Select(a => (a.Id, a.Position, a.Stock))));
        Assert.Empty(plan.Removed);
        // Only the changed kept stock and the new variant are sent to Inventory (D-4).
        Assert.Equal([new VariantStockTarget(blue.Id, 9), new VariantStockTarget(added, 3)], plan.Targets);
        Assert.Empty(plan.Retire);
    }

    [Fact]
    public void A_value_left_out_removes_its_variant_and_renumbers_the_rest()
    {
        // AC-013-2.5
        var product = Shirt();
        var (red, blue, yellow) = (product.Variants[0], product.Variants[1], product.Variants[2]);

        var plan = Planned(product, Colors(["Đỏ", "Vàng"], Keep(red, 100_000), Keep(yellow, 120_000, index: 1)));

        Assert.Equal([blue.Id], plan.Retire);
        Assert.Equal([(red.Id, 0), (yellow.Id, 1)], plan.Kept.Select(k => (k.Variant.Id, k.Position)));
        Assert.Empty(plan.Added);
        Assert.Empty(plan.Targets);
    }

    [Fact]
    public void Adding_an_option_removes_every_old_variant()
    {
        // AC-013-2.7, BR-013-4
        var product = Shirt();

        var plan = Planned(
            product,
            Next([new ValidOption("Màu", ["Đỏ"]), new ValidOption("Size", ["M", "L"])],
                New(["Đỏ", "M"], 100_000, 1), New(["Đỏ", "L"], 100_000, 2)));

        Assert.Equal(product.Variants.Select(v => v.Id), plan.Retire);
        Assert.Empty(plan.Kept);
        Assert.Equal([0, 1], plan.Added.Select(a => a.Position));
    }

    [Fact]
    public void A_kept_id_with_a_changed_combination_is_refused()
    {
        // D-5: after the option "Size" is added, an old id cannot carry its stock to a new combination.
        var product = Shirt();
        var next = Next(
            [new ValidOption("Màu", ["Đỏ"]), new ValidOption("Size", ["M"])],
            new ValidVariant(["Đỏ", "M"], Vnd(100_000), null, product.Variants[0].Id, 0));

        Assert.Equal(("variants[0].optionValues", "catalog.variant_combination_changed"), Refused(product, next));
    }

    [Fact]
    public void A_respelled_value_is_a_changed_combination()
    {
        var product = Shirt();
        var next = Colors(["đỏ"], new ValidVariant(["đỏ"], Vnd(100_000), null, product.Variants[0].Id, 0));

        Assert.Equal(("variants[0].optionValues", "catalog.variant_combination_changed"), Refused(product, next));
    }

    [Fact]
    public void An_unknown_id_is_refused_at_its_request_index()
    {
        var product = Shirt();
        var next = Colors(["Đỏ"], new ValidVariant(["Đỏ"], Vnd(100_000), null, Guid.NewGuid(), 2));

        Assert.Equal(("variants[2].variantId", "catalog.variant_not_found"), Refused(product, next));
    }

    [Fact]
    public void A_repeated_id_is_refused()
    {
        var product = Shirt();
        var red = product.Variants[0];
        var next = Colors(["Đỏ", "Xanh"], Keep(red, 100_000), new ValidVariant(["Xanh"], Vnd(1000), null, red.Id, 1));

        Assert.Equal(("variants[1].variantId", "catalog.variant_not_found"), Refused(product, next));
    }

    [Fact]
    public void A_removed_variant_cannot_be_named_again()
    {
        var product = Shirt();
        var yellow = product.Variants[2];
        var without = Colors(["Đỏ", "Xanh"], Keep(product.Variants[0], 100_000), Keep(product.Variants[1], 110_000, index: 1));
        product.ApplyEdit(without, Planned(product, without), Guid.NewGuid(), Later);

        Assert.Equal(
            ("variants[0].variantId", "catalog.variant_not_found"),
            Refused(product, Colors(["Vàng"], Keep(yellow, 120_000))));
    }

    [Fact]
    public void Check_reports_every_edit_rule_on_the_request_as_sent()
    {
        // §3.3 step 7: the edit rules are collected with the validator's failures, even when the product is refused.
        var product = Shirt();
        var red = product.Variants[0];
        var draft = new ProductDraft(
            1795, "x", null, [], [new OptionDraft("Màu", ["Đỏ", "xanh lá"])],
            [
                new VariantDraft([" đỏ "], 1m, "VND", null, red.Id),
                new VariantDraft(["xanh lá"], 1m, "VND", null, product.Variants[1].Id),
                new VariantDraft(["Đỏ"], 1m, "VND", null, Guid.NewGuid()),
                new VariantDraft(["Đỏ"], 1m, "VND", 1m),
            ]);

        var errors = ProductEdit.Check(product, draft);

        // The first entry is cleaned and spelled as the submitted option, so it equals the stored "Đỏ".
        Assert.Equal(
            [("variants[1].optionValues", "catalog.variant_combination_changed"), ("variants[2].variantId", "catalog.variant_not_found")],
            errors.Select(e => (e.Field, e.Code)));
    }

    [Fact]
    public void ApplyEdit_saves_the_new_details_and_raises_the_version_by_one()
    {
        // AC-013-2.14, AC-013-2.9
        var product = Shirt();
        product.Deactivate(Created);
        var (red, blue, yellow) = (product.Variants[0], product.Variants[1], product.Variants[2]);
        var next = Colors(["Vàng", "Đỏ", "Tím"],
            Keep(yellow, 125_000), Keep(red, 100_000, 8, 1), New(["Tím"], 130_000, 3)) with
        {
            Title = "Tên mới của sản phẩm",
            Attributes = [new ValidAttribute(1001, [5002], [])],
        };
        var plan = Planned(product, next);
        var key = Guid.NewGuid();

        product.ApplyEdit(next, plan, key, Later);

        Assert.Equal((3, ProductStatus.Inactive, key, Later), (product.Version, product.Status, product.LastEditKey, product.UpdatedAt));
        Assert.Equal(("Tên mới của sản phẩm", 5002), (product.Title, Assert.Single(product.Attributes).ValueId));
        Assert.Equal(["Vàng", "Đỏ", "Tím"], Assert.Single(product.Options).Values);
        Assert.Equal([yellow.Id, red.Id, plan.Added[0].Id], product.LiveVariants.Select(v => v.Id));
        Assert.Equal([125_000L, 100_000L, 130_000L], product.LiveVariants.Select(v => v.Price.Amount));
        // The removed variant stays, with the price and combination an earlier order shows.
        Assert.Equal(4, product.Variants.Count);
        Assert.Equal((Later, 110_000L, "Xanh"), (blue.RemovedAt, blue.Price.Amount, Assert.Single(blue.OptionValues)));
    }

    [Fact]
    public void A_status_change_raises_the_version_only_when_the_status_changes()
    {
        // AC-013-4.2, AC-013-4.4, §3.6
        var product = Shirt();

        Assert.False(product.Reactivate(Later));
        Assert.Equal((ProductStatus.Active, 1, Created), (product.Status, product.Version, product.UpdatedAt));

        Assert.True(product.Deactivate(Later));
        Assert.False(product.Deactivate(Later.AddHours(1)));
        Assert.Equal((ProductStatus.Inactive, 2, Later), (product.Status, product.Version, product.UpdatedAt));

        Assert.True(product.Reactivate(Later.AddHours(2)));
        Assert.Equal((ProductStatus.Active, 3), (product.Status, product.Version));
    }

    [Fact]
    public void The_validator_lets_only_a_kept_variant_leave_its_stock_out()
    {
        // §3.4: a new variant needs its stock.
        var facts = new CategoryFacts(true, true, []);
        var draft = new ProductDraft(
            1795, "Áo thun cotton cổ tròn", "Mô tả sản phẩm đủ dài.", [], [new OptionDraft("Màu", ["Đỏ", "Xanh"])],
            [new VariantDraft(["Đỏ"], 1000m, "VND", null, Guid.NewGuid()), new VariantDraft(["Xanh"], 1000m, "VND", null)]);

        var error = Assert.Single(ProductValidator.Validate(draft, facts).Errors);

        Assert.Equal(("variants[1].stock", "catalog.stock_invalid"), (error.Field, error.Code));
    }

    [Fact]
    public void The_validator_carries_each_id_and_request_index_into_grid_order()
    {
        var id = Guid.NewGuid();
        var draft = new ProductDraft(
            1795, "Áo thun cotton cổ tròn", "Mô tả sản phẩm đủ dài.", [], [new OptionDraft("Màu", ["Đỏ", "Xanh"])],
            [new VariantDraft(["Xanh"], 1000m, "VND", 2m), new VariantDraft(["Đỏ"], 1000m, "VND", null, id)]);

        var variants = ProductValidator.Validate(draft, new CategoryFacts(true, true, [])).Product!.Variants;

        Assert.Equal([((Guid?)id, 1, (int?)null), (null, 0, 2)], variants.Select(v => (v.VariantId, v.RequestIndex, v.Stock)));
    }
}
