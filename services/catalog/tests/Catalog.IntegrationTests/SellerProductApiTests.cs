using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Catalog.Application.Abstractions;
using Catalog.Domain.Categories;
using Catalog.Domain.Products;
using Catalog.Domain.Shops;
using Catalog.Infrastructure.Persistence;
using HiveSpace.BuildingBlocks.Messaging;
using HiveSpace.BuildingBlocks.Money;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Catalog.IntegrationTests;

/// <summary>
/// FEAT-013 T8: the seller routes through the real Api (routing, the seller policy, the readers and the error
/// envelope), with a locally signed token and a stand-in Inventory.
/// </summary>
public sealed class SellerProductApiTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string Issuer = "https://identity.test/";
    private const int CategoryId = 9601;

    private readonly ECDsaSecurityKey _key = new(ECDsa.Create(ECCurve.NamedCurves.nistP256));
    private readonly Guid _seller = Guid.CreateVersion7();
    private readonly ReservedInventory _inventory = new();
    private WebApplicationFactory<Program> _factory = null!;
    private Product _product = null!;
    private string _connection = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var connection = _connection = await postgres.NewDatabaseAsync();
        var shop = Guid.CreateVersion7();
        var now = new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero);
        _product = Product.Create(
            new ValidProduct(CategoryId, "Áo thun cotton cổ tròn", "Mô tả sản phẩm đủ dài.", [], [], [new ValidVariant([], new Money(150_000, "VND"), 25)]),
            shop, Guid.NewGuid(), Guid.CreateVersion7, now);
        await using (var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(connection).Options))
        {
            db.Categories.Add(new Category(CategoryId, null, 0, new LocalizedName("Thời trang", "Fashion"), true, null));
            db.ShopSnapshots.Add(ShopSnapshot.FromChange(shop, _seller, "Tiệm Bánh An", "individual", true, true, 2, now));
            db.Products.Add(_product);
            await db.SaveChangesAsync(Ct);
        }

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseSetting("ConnectionStrings:catalogdb", connection);
            web.UseSetting("ConnectionStrings:messaging", "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=dW51c2Vk;UseDevelopmentEmulator=true");
            web.UseSetting("Auth:Issuer", Issuer);
            web.UseSetting("Auth:MetadataAddress", Issuer + ".well-known/openid-configuration");
            web.UseSetting("Database:MigrateOnStartup", "false");
            web.UseSetting("Platform:ReturnWindowDays", "7");
            web.ConfigureTestServices(services =>
            {
                // No broker here: the outbox relay and the inbox consumer stay off.
                foreach (var worker in services.Where(d => d.ServiceType == typeof(IHostedService)
                    && (d.ImplementationType?.Assembly ?? d.ImplementationFactory?.Method.Module.Assembly) == typeof(OutboxMessage).Assembly).ToList())
                {
                    services.Remove(worker);
                }

                services.AddSingleton<IInventoryClient>(_inventory);
                // The test's key stands in for Identity's published one; every other check is Catalog's own.
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    var configuration = new OpenIdConnectConfiguration();
                    configuration.SigningKeys.Add(_key);
                    options.Configuration = configuration;
                    options.ConfigurationManager = new Microsoft.IdentityModel.Protocols.StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                });
            });
        });
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(
        HttpMethod method, string path, object? body = null, string? language = null, string? role = "Seller",
        Guid? user = null, Guid? idempotencyKey = null)
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(method, path);
        if (role is not null)
        {
            var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Issuer,
                Subject = new ClaimsIdentity([new Claim("sub", (user ?? _seller).ToString()), new Claim("role", role)]),
                Expires = DateTime.UtcNow.AddMinutes(5),
                SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.EcdsaSha256),
            });
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (language is not null)
        {
            request.Headers.AcceptLanguage.ParseAdd(language);
        }

        if (idempotencyKey is { } key)
        {
            request.Headers.Add("Idempotency-Key", key.ToString());
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        var response = await client.SendAsync(request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        return (response.StatusCode, text.Length > 0 ? JsonDocument.Parse(text).RootElement.Clone() : default);
    }

    [Fact]
    public async Task Tac_013_7_another_seller_reaches_none_of_the_five_operations_and_search_text_stays_text()
    {
        // NFR-SEC-006, FR-ROLE-004: the other seller has a shop of their own and the Seller role.
        var other = Guid.CreateVersion7();
        await using var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(_connection).Options);
        db.ShopSnapshots.Add(ShopSnapshot.FromChange(Guid.CreateVersion7(), other, "Tiệm Khác", "individual", true, true, 2, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync(Ct);
        var before = await StoredAsync(db);

        var (listStatus, list) = await SendAsync(HttpMethod.Get, "/v1/seller/products", user: other);
        Assert.Equal((HttpStatusCode.OK, 0), (listStatus, list.GetProperty("page").GetProperty("total").GetInt32()));

        var one = $"/v1/seller/products/{_product.Id}";
        var edit = new
        {
            version = 1,
            categoryId = CategoryId,
            title = "Tên của người khác đặt",
            description = "Mô tả của người khác đặt.",
            attributes = Array.Empty<object>(),
            options = Array.Empty<object>(),
            variants = new[] { new { variantId = _product.Variants[0].Id, optionValues = Array.Empty<string>(), price = new { amount = 1000, currency = "VND" }, stock = 9 } },
        };
        (HttpMethod, string, object?)[] attempts =
        [
            (HttpMethod.Get, one, null), (HttpMethod.Put, one, edit),
            (HttpMethod.Put, one + "/stock", Stock(9)), (HttpMethod.Put, one + "/status", new { status = "inactive" }),
        ];
        foreach (var (method, path, body) in attempts)
        {
            var (status, answer) = await SendAsync(method, path, body, user: other, idempotencyKey: Guid.NewGuid());
            Assert.Equal((HttpStatusCode.NotFound, "common.not_found"), (status, answer.GetProperty("code").GetString()));
        }

        Assert.Empty(_inventory.Changes);
        Assert.Equal(before, await StoredAsync(db));

        // Search text is data: SQL in it matches no title, and the owner's own words still do.
        foreach (var (query, total) in new[] { ("' OR 1=1 --", 0), ("%' OR '1'='1", 0), ("'; DROP TABLE products; --", 0), ("%", 0), ("áo thun", 1) })
        {
            var (status, found) = await SendAsync(HttpMethod.Get, "/v1/seller/products?q=" + Uri.EscapeDataString(query));
            Assert.Equal((HttpStatusCode.OK, total), (status, found.GetProperty("page").GetProperty("total").GetInt32()));
        }

        Assert.Equal(before, await StoredAsync(db));
    }

    /// <summary>The product's row and its variants as the database holds them, and how many events exist.</summary>
    private async Task<string> StoredAsync(CatalogDbContext db)
    {
        db.ChangeTracker.Clear();
        var product = await db.Products.AsNoTracking().Include(p => p.Variants).SingleAsync(p => p.Id == _product.Id, Ct);
        var variants = product.Variants.OrderBy(v => v.Id).Select(v => $"{v.Id}:{v.Price.Amount}:{v.RemovedAt}");
        var events = await db.Set<OutboxMessage>().CountAsync(Ct);
        return $"{product.Title}|{product.Description}|{product.Status}|{product.Version}|{product.UpdatedAt:O}|{string.Join(",", variants)}|{events}";
    }

    private string StockPath => $"/v1/seller/products/{_product.Id}/stock";

    private object Stock(int onHand) => new { variants = new[] { new { variantId = _product.Variants[0].Id, onHand } } };

    [Theory]
    [InlineData("vi", "Đang có 3 sản phẩm được giữ chỗ")]
    [InlineData("en", "3 units are reserved")]
    public async Task Stock_below_the_reserved_quantity_is_a_409_naming_the_count_in_the_requests_language(string language, string expected)
    {
        // AC-013-3.3, §3.5
        var (status, body) = await SendAsync(HttpMethod.Put, StockPath, Stock(1), language);

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("catalog.stock_reserved", body.GetProperty("code").GetString());
        var detail = body.GetProperty("details")[0];
        Assert.Equal("variants[0].onHand", detail.GetProperty("field").GetString());
        Assert.Equal("catalog.stock_below_reserved", detail.GetProperty("code").GetString());
        Assert.Contains(expected, detail.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_list_and_the_detail_have_the_contracts_shape()
    {
        var (listStatus, list) = await SendAsync(HttpMethod.Get, "/v1/seller/products?q=ao+thun");
        var (detailStatus, detail) = await SendAsync(HttpMethod.Get, $"/v1/seller/products/{_product.Id}");

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (listStatus, detailStatus));
        Assert.Equal(20, list.GetProperty("page").GetProperty("pageSize").GetInt32());
        var row = list.GetProperty("items")[0];
        Assert.Equal(
            ["productId", "version", "title", "category", "status", "priceRange", "variantCount", "availableStock", "updatedAt"],
            row.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Fashion", row.GetProperty("category").GetProperty("name").GetProperty("en").GetString());
        Assert.Equal(150_000, row.GetProperty("priceRange").GetProperty("min").GetProperty("amount").GetInt64());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("availableStock").ValueKind);
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("variants")[0].GetProperty("stock").ValueKind);
        Assert.Equal("active", detail.GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("/v1/seller/products?page=abc", HttpStatusCode.BadRequest, "common.validation_failed")]
    [InlineData("/v1/seller/products/not-an-id", HttpStatusCode.NotFound, "common.not_found")]
    [InlineData("/v1/seller/products/01930000-0000-7000-8000-000000000009", HttpStatusCode.NotFound, "common.not_found")]
    public async Task A_bad_query_or_id_uses_the_error_envelope(string path, HttpStatusCode expected, string code)
    {
        var (status, body) = await SendAsync(HttpMethod.Get, path);

        Assert.Equal((expected, code), (status, body.GetProperty("code").GetString()));
    }

    [Fact]
    public async Task Tac_013_12_the_keys_of_an_edit_stay_unknown_when_creating()
    {
        var (status, answer) = await SendAsync(HttpMethod.Post, "/v1/seller/products", new
        {
            version = 1,
            categoryId = CategoryId,
            title = "Áo thun cotton cổ tròn",
            description = "Mô tả sản phẩm đủ dài.",
            attributes = Array.Empty<object>(),
            options = Array.Empty<object>(),
            variants = new[] { new { variantId = _product.Variants[0].Id, optionValues = Array.Empty<string>(), price = new { amount = 150_000, currency = "VND" }, stock = 1 } },
        }, idempotencyKey: Guid.NewGuid());

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(["variants[0].variantId", "version"], answer.GetProperty("details").EnumerateArray().Select(d => d.GetProperty("field").GetString()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Every_route_needs_a_token_with_the_seller_role()
    {
        // AC-013-2.13, D-14
        var one = $"/v1/seller/products/{_product.Id}";
        (HttpMethod, string)[] routes =
        [
            (HttpMethod.Get, "/v1/seller/products"), (HttpMethod.Get, one), (HttpMethod.Put, one),
            (HttpMethod.Put, one + "/stock"), (HttpMethod.Put, one + "/status"),
        ];

        foreach (var (method, path) in routes)
        {
            var body = method == HttpMethod.Put ? new { } : null;
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(method, path, body, role: null)).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(method, path, body, role: "Buyer")).Status);
        }

        Assert.Empty(_inventory.Changes);
    }

    /// <summary>Knows no stock, and has 3 units of everything reserved.</summary>
    private sealed class ReservedInventory : IInventoryClient
    {
        public List<StockChange> Changes { get; } = [];

        public Task<IReadOnlyDictionary<Guid, long>> GetAvailabilityAsync(IReadOnlyList<Guid> variantIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, StockLevel>> GetStockAsync(IReadOnlyList<Guid> variantIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, StockLevel>>(new Dictionary<Guid, StockLevel>());

        public Task<IReadOnlyList<StockLevel>> ApplyStockChangesAsync(StockChange change, CancellationToken cancellationToken)
        {
            Changes.Add(change);
            throw new InventoryConflictException(
                [.. change.Targets.Where(t => t.OnHand < 3).Select(t => new StockConflict(t.VariantId, StockConflictKind.BelowReserved, 3))]);
        }
    }
}
