using System.Text.Json;
using Catalog.Api.Endpoints;
using Catalog.Application.Abstractions;
using Catalog.Application.Features.Products;
using Catalog.Domain.Products;
using Catalog.Domain.Shops;
using Xunit;

namespace Catalog.UnitTests;

/// <summary>FEAT-013 T8: how the seller requests are read, and the list query that arrives as text (§3.2, §5.5).</summary>
public sealed class SellerProductRequestTests
{
    private static readonly Guid Id = Guid.Parse("01930000-0000-7000-8000-000000000001");

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    private static string Update(string variant, string top = "\"version\":3,") =>
        "{" + top + "\"categoryId\":1795,\"title\":\"t\",\"description\":\"d\",\"attributes\":[],\"options\":[],\"variants\":[" + variant + "]}";

    [Fact]
    public void An_update_reads_the_version_and_each_kept_variants_id()
    {
        var (version, draft, invalid) = ProductBodyReader.ReadUpdate(
            Json(Update($$$"""{"variantId":"{{{Id}}}","optionValues":[],"price":{"amount":5000,"currency":"VND"}}""")));

        Assert.Empty(invalid);
        Assert.Equal(3, version);
        var variant = Assert.Single(draft.Variants);
        Assert.Equal(((Guid?)Id, (decimal?)null, 5000m), (variant.VariantId, variant.Stock, variant.PriceAmount));
    }

    [Theory]
    [InlineData("""{"optionValues":[],"stock":null}""", null)]
    [InlineData("""{"optionValues":[]}""", null)]
    [InlineData("""{"optionValues":[],"stock":2.5}""", "2.5")]
    [InlineData("""{"optionValues":[],"stock":0}""", "0")]
    public void In_an_update_a_stock_left_out_or_null_means_unchanged(string variant, string? stock)
    {
        var (_, draft, _) = ProductBodyReader.ReadUpdate(Json(Update(variant)));

        Assert.Equal(stock, draft.Variants[0].Stock?.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void A_fraction_reaches_the_rules_as_stock_invalid()
    {
        var (_, draft, invalid) = ProductBodyReader.ReadUpdate(
            Json(Update("""{"optionValues":[],"price":{"amount":5000,"currency":"VND"},"stock":2.5}""")));

        Assert.Empty(invalid);
        var errors = ProductValidator.Validate(draft, new CategoryFacts(true, true, [])).Errors;
        Assert.Contains(errors, e => e is { Field: "variants[0].stock", Code: "catalog.stock_invalid" });
    }

    [Fact]
    public void An_unknown_or_mistyped_key_is_named()
    {
        var (version, draft, invalid) = ProductBodyReader.ReadUpdate(Json(Update(
            """{"optionValues":[],"colour":1,"variantId":7,"stock":"many"}""", "\"version\":\"3\",\"status\":\"inactive\",")));

        Assert.Equal(["status", "variants[0].colour", "variants[0].stock", "variants[0].variantId", "version"], invalid.Order(StringComparer.Ordinal));
        Assert.Null(version);
        // A mistyped stock never reads as a value to set.
        Assert.Equal((-1m, (Guid?)null), (draft.Variants[0].Stock, draft.Variants[0].VariantId));
    }

    [Fact]
    public void Text_that_is_not_an_id_reads_as_a_variant_that_does_not_exist()
    {
        var (_, draft, invalid) = ProductBodyReader.ReadUpdate(Json(Update("""{"variantId":"abc","optionValues":[]}""")));

        Assert.Empty(invalid);
        Assert.Equal(Guid.Empty, draft.Variants[0].VariantId);
    }

    [Fact]
    public void A_create_knows_neither_version_nor_variant_id_and_still_needs_stock()
    {
        var (draft, invalid) = ProductBodyReader.Read(Json(Update($$"""{"variantId":"{{Id}}","optionValues":[]}""")));

        Assert.Equal(["variants[0].variantId", "version"], invalid.Order(StringComparer.Ordinal));
        Assert.Equal(((Guid?)null, (decimal?)-1m), (draft.Variants[0].VariantId, draft.Variants[0].Stock));
    }

    [Fact]
    public void The_stock_reader_keeps_every_entry_in_its_place()
    {
        var (entries, invalid) = StockBodyReader.Read(Json(
            $$"""{"variants":[5,{"variantId":"{{Id}}","onHand":2.5,"stock":1},{"variantId":"x"}],"note":"n"}"""));

        Assert.Equal(["note", "variants[0]", "variants[1].stock"], invalid.Order(StringComparer.Ordinal));
        Assert.Equal([new StockEntry(null, null), new StockEntry(Id, 2.5m), new StockEntry(Guid.Empty, null)], entries);
    }

    [Theory]
    [InlineData("""{}""", 0, "")]
    [InlineData("""{"variants":null}""", 0, "")]
    [InlineData("""{"variants":{}}""", 0, "variants")]
    [InlineData("""[]""", 0, "body")]
    public void The_stock_reader_copes_with_a_missing_or_wrong_list(string body, int count, string invalid)
    {
        var read = StockBodyReader.Read(Json(body));

        Assert.Equal(count, read.Entries.Count);
        Assert.Equal(invalid, string.Join(",", read.Invalid));
    }

    [Theory]
    [InlineData("""{"status":"inactive"}""", "inactive", "")]
    [InlineData("""{"status":1}""", null, "status")]
    [InlineData("""{"status":"active","why":"x"}""", "active", "why")]
    [InlineData("""{}""", null, "")]
    [InlineData("""null""", null, "body")]
    public void The_status_reader_reads_the_one_key(string body, string? status, string invalid)
    {
        var read = StatusBodyReader.Read(Json(body));

        Assert.Equal(status, read.Status);
        Assert.Equal(invalid, string.Join(",", read.Invalid));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData(" 2")]
    [InlineData("")]
    public async Task A_page_that_is_not_a_positive_whole_number_is_a_field_error(string page)
    {
        // The query is refused before the products or Inventory are touched.
        var handler = new ListMyProductsHandler(new OneShop(), null!, null!);

        var result = await handler.HandleAsync(new ListMyProductsQuery(Guid.NewGuid(), page, null, null), TestContext.Current.CancellationToken);

        var violation = Assert.Single(result.Failure!.Violations!);
        Assert.Equal(("page", "catalog.page_invalid"), (violation.Field, violation.Code));
    }

    private sealed class OneShop : IShopSnapshotStore
    {
        public Task<ShopSnapshot?> FindByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken) =>
            Task.FromResult<ShopSnapshot?>(ShopSnapshot.Registered(Guid.NewGuid(), ownerUserId, "Tiệm", "individual", DateTimeOffset.UtcNow));

        public Task<ShopSnapshot?> FindAsync(Guid shopId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Add(ShopSnapshot snapshot) => throw new NotSupportedException();
    }
}
