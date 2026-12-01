using System.Text;
using Catalog.Application.Abstractions;
using Catalog.Infrastructure.SeedSource;
using Xunit;

namespace Catalog.UnitTests;

/// <summary>The dataset reader (FEAT-039 §3.2): what "cannot be read" means (AC-039-1.8) and how an entry maps to a draft (D-2).</summary>
public sealed class SeedDatasetReaderTests : IDisposable
{
    private static readonly Guid Shop = Guid.CreateVersion7();

    private readonly string _root = Path.Combine(Path.GetTempPath(), "hs-reader-" + Guid.NewGuid().ToString("N"));
    private readonly JsonlSeedDatasetReader _reader = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static string GoodShops => $$"""{ "formatVersion": 1, "shops": [ { "id": "{{Shop}}", "key": "s001", "name": "Tiệm Mẫu" } ] }""";

    private static string Product(string extra = "", string? variants = null) =>
        $$"""
        { "key": "{{Guid.CreateVersion7()}}", "shopId": "{{Shop}}", "categoryId": 8322, "title": "Áo thun cotton cổ tròn", "description": "Mô tả sản phẩm mẫu đủ dài",
          "attributes": [ { "attributeId": 603, "valueIds": [100000008], "texts": [], "aiFilled": true } ],
          "options": [ { "name": "Màu", "values": ["Đen", "Trắng"] } ],
          "variants": {{variants ?? """[ { "optionValues": ["Đen"], "price": { "amount": 199000, "currency": "VND" }, "stock": 25 }, { "optionValues": ["Trắng"], "price": { "amount": 99000.5, "currency": "VND" }, "stock": 7.5 } ]"""}},
          "imageUrls": [ "https://example.com/a.jpg" ]{{extra}} }
        """.ReplaceLineEndings(" ");

    private string Dataset(string? shops = null, string[]? products = null, bool withShops = true, bool withProducts = true)
    {
        Directory.CreateDirectory(_root);
        var dir = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        if (withShops)
        {
            File.WriteAllText(Path.Combine(dir, "shops.json"), shops ?? GoodShops, new UTF8Encoding(false));
        }

        if (withProducts)
        {
            File.WriteAllText(Path.Combine(dir, "products.jsonl"), string.Join('\n', products ?? [Product()]) + "\n", new UTF8Encoding(false));
        }

        return dir;
    }

    private async Task<List<SeedProductEntry>> ReadAllAsync(string dir)
    {
        var entries = new List<SeedProductEntry>();
        await foreach (var entry in _reader.ReadProductsAsync(dir, Ct))
        {
            entries.Add(entry);
        }

        return entries;
    }

    // ---- cannot be read ----

    [Fact]
    public async Task A_readable_dataset_has_no_problems()
    {
        Assert.Empty(await _reader.CheckAsync(Dataset(), Ct));
    }

    [Fact]
    public async Task A_missing_directory_is_a_problem()
    {
        var problems = await _reader.CheckAsync(Path.Combine(_root, "nope"), Ct);

        Assert.Equal("seed.dataset_unreadable", Assert.Single(problems).Code);
    }

    [Fact]
    public async Task A_missing_shops_file_and_a_missing_products_file_are_each_listed_with_their_file()
    {
        var problems = await _reader.CheckAsync(Dataset(withShops: false, withProducts: false), Ct);

        Assert.Equal(["shops.json", "products.jsonl"], problems.Select(p => p.File));
    }

    [Theory]
    [InlineData("[1, 2]", 1, "must be a JSON object")]
    [InlineData("""{ "formatVersion": 2, "shops": [] }""", null, "formatVersion must be 1")]
    [InlineData("""{ "shops": [] }""", null, "formatVersion must be 1")]
    [InlineData("""{ "formatVersion": 1 }""", null, "\"shops\" array")]
    public async Task A_shops_file_that_is_not_the_format_is_a_problem(string shops, int? line, string message)
    {
        var problem = Assert.Single(await _reader.CheckAsync(Dataset(shops: shops), Ct));

        Assert.Equal(("shops.json", line), (problem.File, problem.Line));
        Assert.Contains(message, problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_shops_file_with_broken_json_names_its_line()
    {
        var problem = Assert.Single(await _reader.CheckAsync(Dataset(shops: "{ \"formatVersion\": 1,\n  \"shops\": [ { \"id\": }\n"), Ct));

        Assert.Equal(("shops.json", 2), (problem.File, problem.Line));
    }

    [Fact]
    public async Task A_product_line_that_is_not_json_or_not_an_object_is_listed_with_its_line_and_every_one_is_found()
    {
        var dir = Dataset(products: [Product(), "{ not json", "[1,2]", "", Product(), "\"text\""]);

        var problems = await _reader.CheckAsync(dir, Ct);

        Assert.Equal([2, 3, 6], problems.Select(p => p.Line));
        Assert.All(problems, p => Assert.Equal("products.jsonl", p.File));
    }

    [Fact]
    public async Task A_file_that_is_not_utf8_is_a_problem_for_each_file()
    {
        var dir = Dataset();
        File.WriteAllBytes(Path.Combine(dir, "shops.json"), [0x7B, 0xFF, 0xFE, 0x7D]);
        File.WriteAllBytes(Path.Combine(dir, "products.jsonl"), [.. Encoding.UTF8.GetBytes(Product() + "\n"), 0xC3, 0x28, 0x0A]);

        var problems = await _reader.CheckAsync(dir, Ct);

        Assert.True(problems.Count == 2, string.Join(" | ", problems));
        Assert.All(problems, p => Assert.Contains("UTF-8", p.Message, StringComparison.Ordinal));
        Assert.Equal(2, problems.Single(p => p.File == "products.jsonl").Line);
    }

    // ---- shops ----

    [Fact]
    public async Task The_shop_ids_come_with_their_keys_and_an_unparseable_id_is_left_for_identity_to_report()
    {
        var other = Guid.CreateVersion7();
        var shops = $$"""{ "formatVersion": 1, "shops": [ { "id": "{{Shop}}", "key": "s001" }, { "id": "nope", "key": "s002" }, { "id": "{{other}}" } ] }""";

        var read = await _reader.ReadShopsAsync(Dataset(shops: shops), Ct);

        Assert.Equal(2, read.Count);
        Assert.Equal("s001", read[Shop]);
        Assert.Null(read[other]);
    }

    // ---- products ----

    [Fact]
    public async Task A_product_maps_to_a_draft_with_decimal_amounts_and_stock_and_drops_ai_flags_and_image_links()
    {
        var entry = Assert.Single(await ReadAllAsync(Dataset()));

        Assert.Empty(entry.InvalidFields);
        Assert.Equal(Shop, entry.ShopId);
        Assert.Equal("Áo thun cotton cổ tròn", entry.Title);
        var draft = entry.Draft!;
        Assert.Equal(8322, draft.CategoryId);
        var attribute = Assert.Single(draft.Attributes);
        Assert.Equal(603, attribute.AttributeId);
        Assert.Equal([100000008], attribute.ValueIds);
        Assert.Empty(attribute.Texts);
        var option = Assert.Single(draft.Options);
        Assert.Equal("Màu", option.Name);
        Assert.Equal(["Đen", "Trắng"], option.Values);
        Assert.Equal(2, draft.Variants.Count);
        Assert.Equal((199000m, "VND", 25m), (draft.Variants[0].PriceAmount, draft.Variants[0].PriceCurrency, draft.Variants[0].Stock));
        Assert.Equal((99000.5m, 7.5m), (draft.Variants[1].PriceAmount, draft.Variants[1].Stock));
        Assert.Equal(["Đen"], draft.Variants[0].OptionValues);
    }

    [Fact]
    public async Task Line_numbers_count_blank_lines_and_every_entry_keeps_its_own()
    {
        var entries = await ReadAllAsync(Dataset(products: [Product(), "", Product(), Product()]));

        Assert.Equal([1, 3, 4], entries.Select(e => e.Line));
    }

    [Theory]
    [InlineData(""", "colour": "red" """, "colour")]
    [InlineData(""", "title2": "x" """, "title2")]
    public async Task A_key_outside_the_format_skips_only_that_product(string extra, string field)
    {
        var entries = await ReadAllAsync(Dataset(products: [Product(), Product(extra), Product()]));

        Assert.Equal([true, false, true], entries.Select(e => e.Draft is not null));
        Assert.Equal([field], entries[1].InvalidFields);
        Assert.Equal("Áo thun cotton cổ tròn", entries[1].Title);
    }

    [Theory]
    [InlineData("""[ { "optionValues": ["Đen"], "price": { "amount": "199000", "currency": "VND" }, "stock": 1 } ]""", "variants[0].price.amount")]
    [InlineData("""[ { "optionValues": ["Đen"], "price": { "amount": 5, "currency": "VND", "tax": 1 }, "stock": 1 } ]""", "variants[0].price.tax")]
    [InlineData("""[ { "optionValues": ["Đen"], "price": { "amount": 5, "currency": "VND" }, "stock": "many" } ]""", "variants[0].stock")]
    [InlineData("""[ { "optionValues": ["Đen"], "stock": 1 } ]""", "variants[0].price")]
    [InlineData("""[ { "optionValues": ["Đen"], "price": { "amount": 5, "currency": "VND" }, "stock": 1, "sku": "x" } ]""", "variants[0].sku")]
    [InlineData("""[ "not an object" ]""", "variants[0]")]
    [InlineData("""{ "a": 1 }""", "variants")]
    public async Task A_field_of_the_wrong_type_or_an_unknown_nested_key_skips_only_that_product_and_names_the_field(string variants, string field)
    {
        var entries = await ReadAllAsync(Dataset(products: [Product(variants: variants), Product()]));

        Assert.Null(entries[0].Draft);
        Assert.Contains(field, entries[0].InvalidFields);
        Assert.NotNull(entries[1].Draft);
    }

    [Theory]
    [InlineData("""{ "key": "x", "shopId": "{shop}", "title": "T" }""", "key")]
    [InlineData("""{ "key": "{key}", "title": "T" }""", "shopId")]
    [InlineData("""{ "key": "{key}", "shopId": "{shop}", "categoryId": "8322" }""", "categoryId")]
    [InlineData("""{ "key": "{key}", "shopId": "{shop}", "title": 42 }""", "title")]
    [InlineData("""{ "key": "{key}", "shopId": "{shop}", "attributes": [ { "valueIds": [1] } ] }""", "attributes[0].attributeId")]
    [InlineData("""{ "key": "{key}", "shopId": "{shop}", "attributes": [ { "attributeId": 1, "valueIds": ["a"] } ] }""", "attributes[0].valueIds[0]")]
    [InlineData("""{ "key": "{key}", "shopId": "{shop}", "attributes": [ { "attributeId": 1, "aiFilled": "yes" } ] }""", "attributes[0].aiFilled")]
    [InlineData("""{ "key": "{key}", "shopId": "{shop}", "options": [ { "name": "Màu", "values": "Đen" } ] }""", "options[0].values")]
    public async Task A_missing_key_or_shop_and_other_wrong_types_are_named(string line, string field)
    {
        var text = line.Replace("{shop}", Shop.ToString(), StringComparison.Ordinal).Replace("{key}", Guid.CreateVersion7().ToString(), StringComparison.Ordinal);

        var entry = Assert.Single(await ReadAllAsync(Dataset(products: [text])));

        Assert.Contains(field, entry.InvalidFields);
        Assert.Null(entry.Draft);
    }

    [Fact]
    public async Task Missing_optional_parts_become_empty_lists_for_the_validator_to_judge()
    {
        var line = $$"""{ "key": "{{Guid.CreateVersion7()}}", "shopId": "{{Shop}}", "categoryId": 8322, "title": "Tiêu đề", "description": "Mô tả" }""";

        var entry = Assert.Single(await ReadAllAsync(Dataset(products: [line])));

        Assert.Empty(entry.InvalidFields);
        Assert.Empty(entry.Draft!.Attributes);
        Assert.Empty(entry.Draft.Options);
        Assert.Empty(entry.Draft.Variants);
    }

    [Fact]
    public async Task A_null_text_in_a_value_list_stays_null_so_the_validator_reports_it()
    {
        var variants = """[ { "optionValues": [null], "price": { "amount": 5000, "currency": "VND" }, "stock": 1 } ]""";

        var entry = Assert.Single(await ReadAllAsync(Dataset(products: [Product(variants: variants)])));

        Assert.Null(Assert.Single(entry.Draft!.Variants[0].OptionValues));
    }
}
