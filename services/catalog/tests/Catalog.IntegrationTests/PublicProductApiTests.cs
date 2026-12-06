using System.Net;
using System.Text.Json;
using Catalog.Application.Abstractions;
using Catalog.Domain.Categories;
using Catalog.Domain.Products;
using Catalog.Domain.Shops;
using Catalog.Infrastructure.Persistence;
using HiveSpace.BuildingBlocks.Messaging;
using HiveSpace.BuildingBlocks.Money;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Catalog.IntegrationTests;

/// <summary>FEAT-015 T5: the two public product routes through the real Api and database, with a stand-in Inventory.</summary>
public sealed class PublicProductApiTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private readonly FakeInventory _inventory = new();
    private WebApplicationFactory<Program> _factory = null!;
    private string _connection = null!;
    private Product _product = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _connection = await postgres.NewDatabaseAsync();
        var shop = Guid.CreateVersion7();
        var now = new DateTimeOffset(2026, 12, 5, 8, 0, 0, TimeSpan.Zero);
        // Attributes 1 and 2 come from the parent (inherited by the leaf, 2 listed first); 3 is no longer linked.
        _product = Product.Create(
            new ValidProduct(
                11,
                "Áo thun cotton cổ tròn",
                "Dòng một\n<b>giảm giá</b> dòng hai",
                [new ValidAttribute(1, [], ["Cotton"]), new ValidAttribute(2, [21], []), new ValidAttribute(3, [], ["Cũ"])],
                [new ValidOption("Màu", ["Đỏ", "Xanh", "Đen"])],
                [
                    new ValidVariant(["Đỏ"], new Money(150_000, "VND"), 25),
                    new ValidVariant(["Xanh"], new Money(180_000, "VND"), 3),
                    new ValidVariant(["Đen"], new Money(160_000, "VND"), 0),
                ]),
            shop, Guid.NewGuid(), Guid.CreateVersion7, now);

        await using (var db = Context())
        {
            db.Categories.AddRange(
                new Category(10, null, 0, new LocalizedName("Thời trang", "Fashion"), false, null),
                new Category(11, 10, 0, new LocalizedName("Áo", "  "), true, null));
            db.Attributes.AddRange(
                new AttributeDefinition(1, new LocalizedName("Chất liệu", "Material"), AttributeKind.Text, false, 1, false),
                new AttributeDefinition(2, new LocalizedName("Xuất xứ", "Origin"), AttributeKind.List, false, 1, false),
                new AttributeDefinition(3, new LocalizedName("Kiểu", "Style"), AttributeKind.Text, false, 1, false));
            db.AttributeValues.Add(new AttributeValue(21, 2, 0, new LocalizedName("Việt Nam", "Vietnam")));
            // AC-015-1.4: attribute 4 is linked and optional, and the seller left it blank, so it must not be listed.
            db.Attributes.Add(new AttributeDefinition(4, new LocalizedName("Mùa", "Season"), AttributeKind.Text, false, 1, false));
            db.CategoryAttributes.AddRange(new CategoryAttribute(10, 2, 0, false), new CategoryAttribute(10, 1, 1, false), new CategoryAttribute(10, 4, 2, false));
            db.ShopSnapshots.Add(ShopSnapshot.FromChange(shop, Guid.CreateVersion7(), "Tiệm Bánh An", "business", true, true, 2, now));
            db.Products.Add(_product);
            await db.SaveChangesAsync(Ct);
        }

        _factory = Factory("7");
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private CatalogDbContext Context() => new(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(_connection).Options);

    private WebApplicationFactory<Program> Factory(string? returnWindowDays) => new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
    {
        web.UseSetting("ConnectionStrings:catalogdb", _connection);
        web.UseSetting("ConnectionStrings:messaging", "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=dW51c2Vk;UseDevelopmentEmulator=true");
        web.UseSetting("Auth:Issuer", "https://identity.test/");
        web.UseSetting("Auth:MetadataAddress", "https://identity.test/.well-known/openid-configuration");
        web.UseSetting("Database:MigrateOnStartup", "false");
        if (returnWindowDays is not null)
        {
            web.UseSetting("Platform:ReturnWindowDays", returnWindowDays);
        }

        web.ConfigureTestServices(services =>
        {
            // No broker here: the outbox relay and the inbox consumer stay off.
            foreach (var worker in services.Where(d => d.ServiceType == typeof(IHostedService)
                && (d.ImplementationType?.Assembly ?? d.ImplementationFactory?.Method.Module.Assembly) == typeof(OutboxMessage).Assembly).ToList())
            {
                services.Remove(worker);
            }

            services.AddSingleton<IInventoryClient>(_inventory);
        });
    });

    private async Task<(HttpStatusCode Status, string Body)> GetAsync(string path)
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private static JsonElement Json(string body) => JsonDocument.Parse(body).RootElement.Clone();

    private static string[] Keys(JsonElement e) => [.. e.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    private string Path => $"/v1/products/{_product.Id}";

    [Fact]
    public async Task A_visitor_reads_the_details_with_both_languages_and_attributes_in_category_order()
    {
        // AC-015-1.1 to 1.5, §3.1
        var (status, text) = await GetAsync(Path);

        Assert.Equal(HttpStatusCode.OK, status);
        var body = Json(text);
        Assert.Equal("Dòng một\n<b>giảm giá</b> dòng hai", body.GetProperty("description").GetString());
        Assert.Equal("Áo", body.GetProperty("category").GetProperty("name").GetProperty("en").GetString());
        Assert.Equal(
            ["2:Xuất xứ/Origin=Việt Nam/Vietnam", "1:Chất liệu/Material=Cotton/Cotton", "3:Kiểu/Style=Cũ/Cũ"],
            body.GetProperty("attributes").EnumerateArray().Select(a =>
                $"{a.GetProperty("attributeId")}:{Pair(a.GetProperty("name"))}={string.Join(",", a.GetProperty("values").EnumerateArray().Select(Pair))}"));
        Assert.Equal(["Đỏ", "Xanh", "Đen"], body.GetProperty("variants").EnumerateArray().Select(v => v.GetProperty("optionValues")[0].GetString()));
        Assert.Equal((150_000, 180_000), (body.GetProperty("priceRange").GetProperty("min").GetProperty("amount").GetInt64(), body.GetProperty("priceRange").GetProperty("max").GetProperty("amount").GetInt64()));
        Assert.Equal(7, body.GetProperty("returnWindowDays").GetInt32());

        static string Pair(JsonElement t) => $"{t.GetProperty("vi").GetString()}/{t.GetProperty("en").GetString()}";
    }

    [Fact]
    public async Task Tac_015_1_the_response_says_nothing_more_about_the_shop_or_stock()
    {
        var body = Json((await GetAsync(Path)).Body);

        Assert.Equal(["name", "sellerType"], Keys(body.GetProperty("shop")));
        Assert.Equal("business", body.GetProperty("shop").GetProperty("sellerType").GetString());
        Assert.Equal(
            ["attributes", "category", "description", "options", "priceRange", "productId", "returnWindowDays", "shop", "title", "variants"],
            Keys(body));
        Assert.All(body.GetProperty("variants").EnumerateArray(), v => Assert.Equal(["optionValues", "price", "variantId"], Keys(v)));
    }

    [Fact]
    public async Task Availability_follows_the_rule_and_publishes_the_quantity_only_when_low()
    {
        var ids = _product.Variants.OrderBy(v => v.Position).Select(v => v.Id).ToList();
        _inventory.Available = new() { [ids[0]] = 11, [ids[1]] = 3 };

        var (status, body) = await GetAsync(Path + "/availability");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            [$"{ids[0]}:in_stock:", $"{ids[1]}:low_stock:3", $"{ids[2]}:unknown:"],
            Json(body).GetProperty("items").EnumerateArray()
                .Select(i => $"{i.GetProperty("variantId").GetString()}:{i.GetProperty("state").GetString()}:{i.GetProperty("remaining")}"));
    }

    [Fact]
    public async Task Inventory_down_fails_only_the_availability()
    {
        // AC-015-2.11
        _inventory.Down = true;

        var (status, body) = await GetAsync(Path + "/availability");

        Assert.Equal((HttpStatusCode.ServiceUnavailable, "common.dependency_unavailable"), (status, Json(body).GetProperty("code").GetString()));
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(Path)).Status);
    }

    [Fact]
    public async Task A_removed_variant_is_in_neither_response()
    {
        // AC-015-2.12
        var removed = _product.Variants.Single(v => v.Position == 1).Id;
        await using (var db = Context())
        {
            await db.Database.ExecuteSqlAsync($"""UPDATE variants SET "RemovedAt" = now() WHERE "Id" = {removed}""", Ct);
        }

        Assert.DoesNotContain(removed.ToString(), (await GetAsync(Path)).Body, StringComparison.Ordinal);
        Assert.DoesNotContain(removed.ToString(), (await GetAsync(Path + "/availability")).Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/availability")]
    public async Task Inactive_unknown_and_malformed_ids_are_the_same_404(string suffix)
    {
        // AC-015-3.1, 3.2, BR-015-2
        await using (var db = Context())
        {
            await db.Database.ExecuteSqlAsync($"""UPDATE products SET "Status" = 'inactive' WHERE "Id" = {_product.Id}""", Ct);
        }

        var answers = new List<string>();
        foreach (var id in new[] { _product.Id.ToString(), Guid.CreateVersion7().ToString(), "not-an-id" })
        {
            var (status, body) = await GetAsync($"/v1/products/{id}{suffix}");
            Assert.Equal(HttpStatusCode.NotFound, status);
            var error = Json(body);
            answers.Add($"{error.GetProperty("code").GetString()}|{error.GetProperty("message").GetString()}");
        }

        Assert.StartsWith("common.not_found|", Assert.Single(answers.Distinct()), StringComparison.Ordinal);
        Assert.Empty(_inventory.Asked);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    public async Task Tac_015_6_the_web_host_does_not_start_without_a_return_window(string? configured)
    {
        await using var factory = Factory(configured);

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Platform:ReturnWindowDays", ex.ToString(), StringComparison.Ordinal);
    }

    private sealed class FakeInventory : IInventoryClient
    {
        public Dictionary<Guid, long> Available { get; set; } = [];

        public bool Down { get; set; }

        public List<Guid> Asked { get; } = [];

        public Task<IReadOnlyDictionary<Guid, long>> GetAvailabilityAsync(IReadOnlyList<Guid> variantIds, CancellationToken cancellationToken)
        {
            Asked.AddRange(variantIds);
            return Down
                ? throw new InventoryUnavailableException(new TimeoutException())
                : Task.FromResult<IReadOnlyDictionary<Guid, long>>(Available);
        }

        public Task<IReadOnlyDictionary<Guid, StockLevel>> GetStockAsync(IReadOnlyList<Guid> variantIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<StockLevel>> ApplyStockChangesAsync(StockChange change, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
