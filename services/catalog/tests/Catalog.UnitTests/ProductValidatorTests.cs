using System.Text;
using Catalog.Domain.Categories;
using Catalog.Domain.Products;
using Xunit;

namespace Catalog.UnitTests;

/// <summary>FEAT-012 design §3.2: every rule of <see cref="ProductValidator"/>, traced to its acceptance criterion.</summary>
public sealed class ProductValidatorTests
{
    // Leaf 1795 in the shape of the valid-v1 fixture: Brand (required single list), Color (optional multiple, max 3),
    // Material (optional free text), and an open multiple list (max 5) for the mixed-entry rules.
    private const int Brand = 1001;
    private const int Color = 1003;
    private const int Material = 1005;
    private const int Maker = 1008;

    private static readonly AttributeRule BrandRule = Rule(Brand, required: true, AttributeKind.List, multiple: false, max: 1, open: false,
        (5001, "Apple", "Apple"), (5002, "Samsung", "Samsung"), (5003, "Xiaomi", "Xiaomi"));

    private static readonly AttributeRule ColorRule = Rule(Color, required: false, AttributeKind.List, multiple: true, max: 3, open: false,
        (5201, "Đen", "Black"), (5202, "Trắng", "White"), (5203, "Xanh", "Blue"), (5204, "Đỏ", "Red"));

    private static readonly AttributeRule MaterialRule = Rule(Material, required: false, AttributeKind.Text, multiple: false, max: 1, open: false);

    private static readonly AttributeRule MakerRule = Rule(Maker, required: false, AttributeKind.List, multiple: true, max: 5, open: true,
        (6001, "Samsung", "Samsung"), (6002, "LG", "LG"), (6003, "Sony", "Sony"), (6004, "Sharp", "Sharp"));

    private static readonly CategoryFacts Leaf = new(true, true, [BrandRule, ColorRule, MaterialRule, MakerRule]);

    private static ProductDraft Valid() => new(
        1795,
        "Điện thoại Samsung Galaxy A55",
        "Màn hình 6,6 inch, pin 5000 mAh, bảo hành 12 tháng.",
        [new AttributeDraft(Brand, [5002], [])],
        [],
        [new VariantDraft([], 150_000m, "VND", 25m)]);

    private static ProductDraft WithOptions(params (string Name, string[] Values)[] options)
    {
        var grid = new List<string[]> { Array.Empty<string>() };
        foreach (var (_, values) in options)
        {
            grid = [.. grid.SelectMany(prefix => values.Select(v => (string[])[.. prefix, v]))];
        }

        return Valid() with
        {
            Options = [.. options.Select(o => new OptionDraft(o.Name, o.Values))],
            Variants = [.. grid.Select(c => new VariantDraft(c, 150_000m, "VND", 10m))],
        };
    }

    private static AttributeRule Rule(int id, bool required, AttributeKind kind, bool multiple, int max, bool open, params (int Id, string Vi, string En)[] values)
    {
        var definition = new AttributeDefinition(id, new LocalizedName($"A{id}", $"A{id}"), kind, multiple, max, open);
        var link = new CategoryAttribute(1795, id, 0, required);
        return AttributeRule.From(link, definition, values.Select((v, i) => new AttributeValue(v.Id, id, i, new LocalizedName(v.Vi, v.En))));
    }

    private static IReadOnlyList<DomainError> Errors(ProductDraft draft, CategoryFacts? facts = null)
    {
        var result = ProductValidator.Validate(draft, facts ?? Leaf);
        Assert.False(result.IsValid, "expected the draft to be refused");
        return result.Errors;
    }

    private static ValidProduct Accepted(ProductDraft draft, CategoryFacts? facts = null)
    {
        var result = ProductValidator.Validate(draft, facts ?? Leaf);
        Assert.True(result.IsValid, string.Join(", ", result.Errors.Select(e => $"{e.Field}:{e.Code}")));
        return result.Product!;
    }

    private static DomainError Single(ProductDraft draft, string field, string code, CategoryFacts? facts = null)
    {
        var errors = Errors(draft, facts);
        var error = Assert.Single(errors, e => e.Field == field);
        Assert.Equal(code, error.Code);
        return error;
    }

    [Fact]
    public void A_valid_product_with_one_variant_is_accepted_cleaned()
    {
        // AC-012-2.1, AC-012-2.4
        var product = Accepted(Valid() with { Title = "  Điện thoại   Samsung Galaxy A55 " });

        Assert.Equal("Điện thoại Samsung Galaxy A55", product.Title);
        var variant = Assert.Single(product.Variants);
        Assert.Empty(variant.OptionValues);
        Assert.Equal((150_000L, "VND"), (variant.Price.Amount, variant.Price.Currency));
        Assert.Equal(25, variant.Stock);
    }

    // ---- category ----

    [Theory]
    [InlineData(null, true, true, "catalog.category_required")]
    [InlineData(0, true, true, "catalog.category_required")]
    [InlineData(999999, false, false, "catalog.category_not_found")]
    [InlineData(1789, true, false, "catalog.category_not_leaf")]
    public void The_category_must_be_an_existing_leaf(int? id, bool exists, bool isLeaf, string code)
    {
        // AC-012-1.3 (FR-CAT-003)
        Single(Valid() with { CategoryId = id }, "categoryId", code, new CategoryFacts(exists, isLeaf, Leaf.Attributes));
    }

    // ---- attributes ----

    [Fact]
    public void A_required_attribute_missing_is_named_and_optional_ones_may_be_blank()
    {
        // AC-012-1.4, AC-012-1.5
        Single(Valid() with { Attributes = [] }, $"attributes[{Brand}]", "catalog.attribute_required");
        Single(Valid() with { Attributes = [new AttributeDraft(Brand, [], [])] }, $"attributes[{Brand}]", "catalog.attribute_required");
        Accepted(Valid() with { Attributes = [new AttributeDraft(Brand, [5001], []), new AttributeDraft(Color, [], [])] });
    }

    [Fact]
    public void A_single_list_takes_one_value_a_multiple_list_up_to_its_maximum_and_text_takes_free_text()
    {
        // AC-012-1.4, AC-012-1.9 (the fixture's multiple list allows 3)
        Accepted(Valid() with { Attributes = [new AttributeDraft(Brand, [5001], []), new AttributeDraft(Color, [5201, 5202, 5203], []), new AttributeDraft(Material, [], ["Nhựa"])] });

        var single = Single(Valid() with { Attributes = [new AttributeDraft(Brand, [5001, 5002], [])] }, $"attributes[{Brand}]", "catalog.attribute_too_many_values");
        Assert.Equal(1, single.Args!["max"]);

        var multiple = Single(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Color, [5201, 5202, 5203, 5204], [])] }, $"attributes[{Color}]", "catalog.attribute_too_many_values");
        Assert.Equal(3, multiple.Args!["max"]);
    }

    [Fact]
    public void A_multiple_list_with_maximum_five_refuses_six_values_naming_five()
    {
        // AC-012-1.9
        var rule = Rule(2001, false, AttributeKind.List, true, 5, false, [.. Enumerable.Range(1, 6).Select(i => (7000 + i, $"V{i}", $"V{i}"))]);
        var facts = new CategoryFacts(true, true, [BrandRule, rule]);

        var error = Single(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(2001, [7001, 7002, 7003, 7004, 7005, 7006], [])] }, "attributes[2001]", "catalog.attribute_too_many_values", facts);
        Assert.Equal(5, error.Args!["max"]);
    }

    [Fact]
    public void A_closed_list_refuses_another_attributes_value_and_typed_text()
    {
        // AC-012-1.10
        Single(Valid() with { Attributes = [new AttributeDraft(Brand, [5201], [])] }, $"attributes[{Brand}]", "catalog.attribute_value_invalid");
        Single(Valid() with { Attributes = [new AttributeDraft(Brand, [], ["Hãng Nhỏ ABC"])] }, $"attributes[{Brand}]", "catalog.attribute_value_invalid");
        Single(Valid() with { Attributes = [new AttributeDraft(Brand, [], ["Samsung"])] }, $"attributes[{Brand}]", "catalog.attribute_value_invalid");
    }

    [Fact]
    public void An_attribute_outside_the_category_or_given_twice_is_refused()
    {
        Single(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(4242, [1], [])] }, "attributes[4242]", "catalog.attribute_not_in_category");
        Single(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Color, [5201], []), new AttributeDraft(Color, [5202], [])] }, $"attributes[{Color}]", "catalog.attribute_not_in_category");
    }

    [Fact]
    public void An_open_list_keeps_a_picked_id_and_a_typed_text_as_cleaned()
    {
        // AC-012-1.11
        var product = Accepted(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Maker, [6002], ["  Hãng   Nhỏ ABC "])] });

        var maker = Assert.Single(product.Attributes, a => a.AttributeId == Maker);
        Assert.Equal([6002], maker.ValueIds);
        Assert.Equal(["Hãng Nhỏ ABC"], maker.Texts);
    }

    [Fact]
    public void Typed_text_equal_to_a_list_value_ignoring_case_and_spaces_is_that_value()
    {
        // AC-012-1.12
        var product = Accepted(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Maker, [], ["samsung "])] });

        var maker = Assert.Single(product.Attributes, a => a.AttributeId == Maker);
        Assert.Equal([6001], maker.ValueIds);
        Assert.Empty(maker.Texts);
    }

    [Fact]
    public void Typed_text_matches_a_value_by_its_vietnamese_or_english_name()
    {
        // D-8 (ValuesByName holds both languages)
        var rule = Rule(2002, false, AttributeKind.List, true, 3, true, (7101, "Đỏ", "Red"), (7102, "Trắng", "White"));
        var facts = new CategoryFacts(true, true, [BrandRule, rule]);

        var product = Accepted(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(2002, [], ["đỏ", "WHITE"])] }, facts);

        Assert.Equal([7101, 7102], Assert.Single(product.Attributes, a => a.AttributeId == 2002).ValueIds);
    }

    [Theory]
    [InlineData("   ", "catalog.attribute_text_required")]
    [InlineData("​\u0007", "catalog.attribute_text_required")]
    public void Typed_text_that_cleans_to_nothing_is_refused(string text, string code)
    {
        // AC-012-1.13, AC-012-1.16
        Single(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Maker, [], [text])] }, $"attributes[{Maker}]", code);
        Single(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Material, [], [text])] }, $"attributes[{Material}]", code);
    }

    [Fact]
    public void Typed_text_over_100_code_points_is_refused_with_its_maximum()
    {
        // AC-012-1.13, AC-012-1.16
        var longText = new string('ệ', 101);
        var open = Single(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Maker, [], [longText])] }, $"attributes[{Maker}]", "catalog.attribute_text_too_long");
        Assert.Equal(100, open.Args!["max"]);
        Single(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Material, [], [longText])] }, $"attributes[{Material}]", "catalog.attribute_text_too_long");
        Accepted(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Material, [], [new string('ệ', 100)])] });
    }

    [Fact]
    public void A_free_text_attribute_keeps_text_without_surrounding_spaces_and_takes_no_ids_or_second_text()
    {
        // AC-012-1.16
        var product = Accepted(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Material, [], [" Cotton "])] });
        Assert.Equal(["Cotton"], Assert.Single(product.Attributes, a => a.AttributeId == Material).Texts);

        Single(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Material, [5001], [])] }, $"attributes[{Material}]", "catalog.attribute_value_invalid");
        var two = Single(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Material, [], ["Cotton", "Lụa"])] }, $"attributes[{Material}]", "catalog.attribute_too_many_values");
        Assert.Equal(1, two.Args!["max"]);
    }

    [Fact]
    public void Picked_and_typed_entries_count_together_and_duplicates_ignoring_case_count_once()
    {
        // AC-012-1.15
        Accepted(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Maker, [6001, 6002, 6003], ["Hãng A", "Hãng B"])] });

        var error = Single(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Maker, [6001, 6002, 6003], ["Hãng A", "Hãng B", "Hãng C"])] }, $"attributes[{Maker}]", "catalog.attribute_too_many_values");
        Assert.Equal(5, error.Args!["max"]);

        var merged = Accepted(Valid() with { Attributes = [.. Valid().Attributes, new AttributeDraft(Maker, [6001, 6002, 6003], ["SONY", "hãng a", "Hãng A", "Hãng B"])] });
        var maker = Assert.Single(merged.Attributes, a => a.AttributeId == Maker);
        Assert.Equal([6001, 6002, 6003], maker.ValueIds);
        Assert.Equal(["hãng a", "Hãng B"], maker.Texts);
    }

    [Fact]
    public void An_inheriting_leaf_uses_its_ancestors_attributes_and_required_flags()
    {
        // AC-012-1.14 (FR-CAT-023): the read store hands the ancestor's attributes as the leaf's effective ones.
        var origin = Rule(1006, true, AttributeKind.List, false, 1, false, (5401, "Việt Nam", "Vietnam"));
        var facts = new CategoryFacts(true, true, [origin]);

        Single(Valid() with { CategoryId = 1883, Attributes = [] }, "attributes[1006]", "catalog.attribute_required", facts);
        Accepted(Valid() with { CategoryId = 1883, Attributes = [new AttributeDraft(1006, [5401], [])] }, facts);
    }

    // ---- description ----

    [Fact]
    public void A_description_keeps_its_paragraphs_with_newlines_and_markup_as_text()
    {
        // AC-012-1.17, BR-012-12
        var product = Accepted(Valid() with { Description = "Đoạn một rất dài.\r\n\r\nĐoạn hai <b>giảm giá</b>   \rĐoạn ba.\r\n\r\n" });

        Assert.Equal("Đoạn một rất dài.\n\nĐoạn hai <b>giảm giá</b>\nĐoạn ba.", product.Description);
    }

    // ---- limits (AC-012-3.2) ----

    public static TheoryData<string, string, string, long> Limits()
    {
        var data = new TheoryData<string, string, string, long>
        {
            { "title", "catalog.title_too_short", "min", ProductLimits.TitleMin },
            { "title", "catalog.title_too_long", "max", ProductLimits.TitleMax },
            { "description", "catalog.description_too_short", "min", ProductLimits.DescriptionMin },
            { "description", "catalog.description_too_long", "max", ProductLimits.DescriptionMax },
            { "options", "catalog.too_many_options", "max", ProductLimits.MaxOptions },
            { "options[0].name", "catalog.option_name_too_long", "max", ProductLimits.OptionNameMax },
            { "options[0].values", "catalog.option_too_many_values", "max", ProductLimits.OptionValuesMax },
            { "options[0].values[0]", "catalog.option_value_too_long", "max", ProductLimits.OptionValueMax },
            { "variants", "catalog.too_many_variants", "max", ProductLimits.MaxVariants },
            { "variants[0].price", "catalog.price_out_of_range", "min", ProductLimits.PriceMin },
            { "variants[0].price", "catalog.price_out_of_range", "max", ProductLimits.PriceMax },
            { "variants[0].stock", "catalog.stock_invalid", "max", ProductLimits.StockMax },
        };
        return data;
    }

    [Theory]
    [MemberData(nameof(Limits))]
    public void Every_limit_refuses_one_past_it_and_accepts_the_limit_itself(string field, string code, string arg, long limit)
    {
        // AC-012-3.2: min−1 / max+1 is refused with the limit as the message argument; the limit itself passes.
        var outside = arg == "min" ? limit - 1 : limit + 1;
        var error = Single(At(field, code, outside), field, code);
        Assert.Equal(limit, error.Args![arg]);

        Accepted(At(field, code, limit));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void Stock_below_zero_is_refused_and_zero_is_accepted(int stock)
    {
        // AC-012-2.6, AC-012-3.1
        var draft = Valid() with { Variants = [new VariantDraft([], 150_000m, "VND", stock)] };
        if (stock < 0)
        {
            Single(draft, "variants[0].stock", "catalog.stock_invalid");
        }
        else
        {
            Assert.Equal(0, Assert.Single(Accepted(draft).Variants).Stock);
        }
    }

    /// <summary>A valid draft with the one value behind <paramref name="field"/> set to <paramref name="size"/>.</summary>
    private static ProductDraft At(string field, string code, long size)
    {
        var n = (int)Math.Min(size, 10_000);
        return field switch
        {
            "title" => Valid() with { Title = new string('ả', n) },
            "description" => Valid() with { Description = new string('ả', n) },
            "options" => WithOptions([.. Enumerable.Range(0, n).Select(i => ($"O{i}", new[] { "a" }))]),
            "options[0].name" => WithOptions((new string('m', n), ["a"])),
            "options[0].values" => WithOptions(("Màu", [.. Enumerable.Range(0, n).Select(i => $"v{i}")])),
            "options[0].values[0]" => WithOptions(("Màu", [new string('đ', n)])),
            "variants" => size == ProductLimits.MaxVariants
                ? WithOptions(("A", [.. Enumerable.Range(0, 10).Select(i => $"a{i}")]), ("B", [.. Enumerable.Range(0, 5).Select(i => $"b{i}")]))
                : WithOptions(("A", [.. Enumerable.Range(0, 17).Select(i => $"a{i}")]), ("B", ["b0", "b1", "b2"])),
            "variants[0].price" => Valid() with { Variants = [new VariantDraft([], size, "VND", 1m)] },
            "variants[0].stock" => Valid() with { Variants = [new VariantDraft([], 150_000m, "VND", size)] },
            _ => throw new ArgumentOutOfRangeException(nameof(field), $"{field} {code}"),
        };
    }

    [Fact]
    public void Lengths_are_code_points_after_nfc()
    {
        // D-6: a decomposed Vietnamese title of 10 letters is 10 code points once composed, not 20 UTF-16 units of NFD.
        var decomposed = "Điện thoại".Normalize(NormalizationForm.FormD);
        Assert.True(decomposed.Length > 10);
        Assert.Equal("Điện thoại", Accepted(Valid() with { Title = decomposed }).Title);

        // An astral character is one code point but two UTF-16 units: 120 of them fit the title.
        Accepted(Valid() with { Title = string.Concat(Enumerable.Repeat("😀", ProductLimits.TitleMax)) });
        Single(Valid() with { Title = string.Concat(Enumerable.Repeat("😀", ProductLimits.TitleMax + 1)) }, "title", "catalog.title_too_long");
    }

    [Fact]
    public void Empty_texts_are_required()
    {
        Single(Valid() with { Title = "   " }, "title", "catalog.title_required");
        Single(Valid() with { Description = "\r\n \n" }, "description", "catalog.description_required");
        Single(WithOptions(("  ", ["a"])), "options[0].name", "catalog.option_name_required");
        Single(Valid() with { Options = [new OptionDraft("Màu", [])], Variants = [] }, "options[0].values", "catalog.option_values_required");
        Single(WithOptions(("Màu", ["Đỏ", " "])), "options[0].values[1]", "catalog.option_value_required");
    }

    // ---- variants ----

    [Fact]
    public void Two_options_give_six_variants_in_grid_order()
    {
        // AC-012-2.2
        var draft = WithOptions(("Màu", ["Đỏ", "Xanh"]), ("Size", ["M", "L", "XL"]));
        var reversed = draft with { Variants = [.. draft.Variants.Reverse()] };

        var product = Accepted(reversed);

        Assert.Equal(6, product.Variants.Count);
        Assert.Equal(
            ["Đỏ/M", "Đỏ/L", "Đỏ/XL", "Xanh/M", "Xanh/L", "Xanh/XL"],
            product.Variants.Select(v => string.Join('/', v.OptionValues)));
    }

    [Fact]
    public void A_grid_missing_or_repeating_a_combination_is_refused()
    {
        // AC-012-2.3, BR-012-4
        var draft = WithOptions(("Màu", ["Đỏ", "Xanh"]), ("Size", ["M", "L", "XL"]));
        Single(draft with { Variants = [.. draft.Variants.Take(5)] }, "variants", "catalog.variant_grid_mismatch");
        Single(draft with { Variants = [.. draft.Variants.Take(5), draft.Variants[0]] }, "variants", "catalog.variant_grid_mismatch");
        Single(draft with { Variants = [.. draft.Variants.Take(5), new VariantDraft(["Đỏ"], 150_000m, "VND", 1m)] }, "variants", "catalog.variant_grid_mismatch");
        Single(draft with { Variants = [.. draft.Variants.Take(5), new VariantDraft(["Tím", "M"], 150_000m, "VND", 1m)] }, "variants", "catalog.variant_grid_mismatch");
        Single(Valid() with { Variants = [] }, "variants", "catalog.variant_grid_mismatch");
        Single(Valid() with { Variants = [new VariantDraft(["Đỏ"], 150_000m, "VND", 1m)] }, "variants", "catalog.variant_grid_mismatch");
    }

    [Fact]
    public void Option_values_equal_ignoring_case_are_a_duplicate()
    {
        // AC-012-3.4, BR-012-5
        Single(WithOptions(("Màu", ["Đỏ", "đỏ"])), "options[0].values[1]", "catalog.variant_duplicate");
    }

    [Fact]
    public void Fifty_six_combinations_are_refused_naming_fifty()
    {
        // AC-012-3.5
        var error = Single(
            WithOptions(("Màu", [.. Enumerable.Range(1, 8).Select(i => $"M{i}")]), ("Size", [.. Enumerable.Range(1, 7).Select(i => $"S{i}")])),
            "variants",
            "catalog.too_many_variants");
        Assert.Equal(50, error.Args!["max"]);
    }

    [Fact]
    public void Three_options_are_refused_naming_two()
    {
        // AC-012-3.7
        var error = Single(WithOptions(("Màu", ["Đỏ"]), ("Size", ["M"]), ("Chất liệu", ["Cotton"])), "options", "catalog.too_many_options");
        Assert.Equal(2, error.Args!["max"]);
    }

    [Fact]
    public void A_price_that_is_not_whole_dong_is_refused()
    {
        // AC-012-3.3
        Single(Valid() with { Variants = [new VariantDraft([], 1500.5m, "VND", 1m)] }, "variants[0].price", "catalog.price_not_whole");
        Single(Valid() with { Variants = [new VariantDraft([], 150_000m, "VND", 1.5m)] }, "variants[0].stock", "catalog.stock_invalid");
    }

    [Fact]
    public void A_currency_that_is_not_enabled_is_refused()
    {
        // FR-CUR-002, BR-012-6
        Single(Valid() with { Variants = [new VariantDraft([], 150_000m, "USD", 1m)] }, "variants[0].price", "catalog.price_currency_unsupported");
        Single(Valid() with { Variants = [new VariantDraft([], 150_000m, null, 1m)] }, "variants[0].price", "catalog.price_currency_unsupported");
    }

    [Fact]
    public void Several_invalid_values_are_all_reported_at_their_fields()
    {
        // AC-012-3.1
        var errors = Errors(Valid() with { Title = "Short", Variants = [new VariantDraft([], 0m, "VND", -1m)] });

        Assert.Equal(
            [("title", "catalog.title_too_short"), ("variants[0].price", "catalog.price_out_of_range"), ("variants[0].stock", "catalog.stock_invalid")],
            errors.Select(e => (e.Field, e.Code)).OrderBy(x => x.Field, StringComparer.Ordinal));
    }

    [Fact]
    public void A_fraction_is_reported_with_the_other_errors()
    {
        // AC-012-3.3 with AC-012-3.1 (D-14)
        var errors = Errors(Valid() with { Title = "Short", Variants = [new VariantDraft([], 1500.5m, "VND", 1m)] });

        Assert.Contains(errors, e => (e.Field, e.Code) == ("variants[0].price", "catalog.price_not_whole"));
        Assert.Contains(errors, e => (e.Field, e.Code) == ("title", "catalog.title_too_short"));
    }
}
