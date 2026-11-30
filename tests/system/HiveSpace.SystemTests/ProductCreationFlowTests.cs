using System.Net;
using Aspire.Hosting.Testing;
using Npgsql;
using Xunit;
using Browser = HiveSpace.SystemTests.ShopRegistrationFlowTests.Browser;

namespace HiveSpace.SystemTests;

/// <summary>
/// FEAT-012 on the running stack: Identity's shop events reach Catalog's snapshot through the broker (T7), and later steps
/// of the product flow build on the seller this sets up.
/// </summary>
public sealed class ProductCreationFlowTests(StackFixture stack)
{
    private const string StorefrontHost = "localhost:5080";
    private const string SellerHost = "seller.localhost:5080";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_shop_registration_and_its_setup_are_projected_into_the_catalog_snapshot()
    {
        // FEAT-012 T7 (D-2, D-5): ShopRegistered, then one ShopChanged per readiness part, through the outbox, broker and inbox.
        var (browser, _, ownerId) = await NewSellerAsync();
        var shopId = await ScalarAsync<Guid>("identitydb", "SELECT id FROM shops WHERE owner_user_id = @p", ownerId);

        Assert.Equal((false, false), await WaitForSnapshotAsync(shopId, s => s is { Address: false, Payout: false }));

        await SetUpShopAsync(browser);

        Assert.Equal((true, true), await WaitForSnapshotAsync(shopId, s => s is { Address: true, Payout: true }));
    }

    [Fact]
    public async Task Catalog_accepts_the_token_the_gateway_relays_for_a_seller_centre_session()
    {
        // FEAT-012 T8 (D-4): Catalog validates Identity's real token by discovery and JWKS. Only the seller policy is checked
        // here, so any answer other than 401/403 shows the token was accepted; a session without the Seller role is 403.
        var (seller, _, _) = await NewSellerAsync();
        using (var accepted = await seller.SendAsync(SellerHost, HttpMethod.Post, "/v1/seller/products", new { }))
        {
            Assert.NotEqual(HttpStatusCode.Unauthorized, accepted.StatusCode);
            Assert.NotEqual(HttpStatusCode.Forbidden, accepted.StatusCode);
        }

        // A buyer without a shop: the same relayed token type, no Seller role.
        var email = $"system-buyer-{Guid.NewGuid():N}@example.com";
        using var gateway = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { BaseAddress = stack.App.GetEndpoint("gateway") };
        var buyer = new Browser(gateway);
        (await buyer.SendAsync(StorefrontHost, HttpMethod.Post, "/v1/users", new { email, displayName = "Buyer", password = "correct-horse-1" })).Dispose();
        (await buyer.SendAsync(StorefrontHost, HttpMethod.Post, "/v1/users/sign-in", new { email, password = "correct-horse-1" })).Dispose();
        await buyer.FollowAsync(SellerHost, "/bff/login?returnUrl=/");
        using var forbidden = await buyer.SendAsync(SellerHost, HttpMethod.Post, "/v1/seller/products", new { });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Contains("common.forbidden", await forbidden.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_product_created_through_the_gateway_gets_its_stock_rows_in_inventory()
    {
        // FEAT-012 T9 + T11 (FR-INV-001, D-9): Catalog's VariantCreated reaches Inventory through the broker within seconds.
        var (seller, _, ownerId) = await NewSellerAsync();
        await SetUpShopAsync(seller);
        var shopId = await ScalarAsync<Guid>("identitydb", "SELECT id FROM shops WHERE owner_user_id = @p", ownerId);
        await WaitForSnapshotAsync(shopId, s => s is { Address: true, Payout: true });
        var (categoryId, attributes) = await LeafAsync(seller);

        var product = new
        {
            categoryId,
            title = "Sản phẩm kiểm thử hệ thống",
            description = "Mô tả cho bài kiểm thử hệ thống FEAT-012.",
            attributes,
            options = new[] { new { name = "Màu", values = new[] { "Đỏ", "Xanh" } } },
            variants = new[]
            {
                new { optionValues = new[] { "Đỏ" }, price = new { amount = 150000, currency = "VND" }, stock = 25 },
                new { optionValues = new[] { "Xanh" }, price = new { amount = 160000, currency = "VND" }, stock = 0 },
            },
        };
        using var created = await seller.SendAsync(SellerHost, HttpMethod.Post, "/v1/seller/products", product, headers: new() { ["Idempotency-Key"] = Guid.NewGuid().ToString() });
        var body = await created.Content.ReadAsStringAsync(Ct);
        Assert.True(created.StatusCode == HttpStatusCode.Created, $"{created.StatusCode}: {body}");
        var productId = System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("productId").GetGuid();

        var variants = await VariantIdsAsync(productId);
        Assert.Equal(2, variants.Count);
        var stock = await WaitForStockAsync(variants);
        Assert.Equal([(25, 0), (0, 0)], variants.Select(v => stock[v]));
    }

    /// <summary>A leaf of the loaded tree with its required attributes filled, or a seeded test leaf when no tree is loaded.</summary>
    private async Task<(int CategoryId, object[] Attributes)> LeafAsync(Browser browser)
    {
        await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync("catalogdb", Ct));
        await connection.OpenAsync(Ct);
        await using (var find = new NpgsqlCommand("""SELECT "Id" FROM categories WHERE "IsLeaf" ORDER BY "Id" LIMIT 1""", connection))
        {
            if (await find.ExecuteScalarAsync(Ct) is int leaf)
            {
                using var detail = await browser.SendAsync(StorefrontHost, HttpMethod.Get, $"/v1/categories/{leaf}");
                var json = System.Text.Json.JsonDocument.Parse(await detail.Content.ReadAsStringAsync(Ct)).RootElement;
                var required = json.GetProperty("attributes").EnumerateArray().Where(a => a.GetProperty("required").GetBoolean());
                return (leaf, [.. required.Select(a => a.GetProperty("kind").GetString() == "text"
                    ? (object)new { attributeId = a.GetProperty("id").GetInt32(), valueIds = Array.Empty<int>(), texts = new[] { "Kiểm thử" } }
                    : new { attributeId = a.GetProperty("id").GetInt32(), valueIds = new[] { a.GetProperty("values")[0].GetProperty("id").GetInt32() }, texts = Array.Empty<string>() })]);
            }
        }

        // No tree loaded in this database: one root leaf, named so it is easy to find and remove.
        await using var seed = new NpgsqlCommand(
            """INSERT INTO categories ("Id","ParentId","Position","IsLeaf","NameVi","NameEn") VALUES (999000001, NULL, 999, true, 'Kiểm thử hệ thống', 'System test') ON CONFLICT DO NOTHING""",
            connection);
        await seed.ExecuteNonQueryAsync(Ct);
        return (999000001, []);
    }

    private async Task<List<Guid>> VariantIdsAsync(Guid productId)
    {
        await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync("catalogdb", Ct));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""SELECT "Id" FROM variants WHERE "ProductId" = @p ORDER BY "Position" """, connection);
        command.Parameters.AddWithValue("p", productId);
        var ids = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    /// <summary>Polls Inventory's <c>stock</c> table until every variant has a row (on hand, reserved).</summary>
    private async Task<Dictionary<Guid, (int OnHand, int Reserved)>> WaitForStockAsync(List<Guid> variants)
    {
        var found = new Dictionary<Guid, (int, int)>();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline && found.Count < variants.Count)
        {
            await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync("inventorydb", Ct));
            await connection.OpenAsync(Ct);
            await using var command = new NpgsqlCommand("SELECT variant_id, on_hand, reserved FROM stock WHERE variant_id = ANY(@p)", connection);
            command.Parameters.AddWithValue("p", variants.ToArray());
            await using var reader = await command.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct))
            {
                found[reader.GetGuid(0)] = (reader.GetInt32(1), reader.GetInt32(2));
            }

            if (found.Count < variants.Count)
            {
                await Task.Delay(500, Ct);
            }
        }

        Assert.True(found.Count == variants.Count, $"stock rows for {found.Count} of {variants.Count} variants after 30 s");
        return found;
    }

    /// <summary>A verified buyer who registered a shop on the seller host and holds a refreshed (Seller) session.</summary>
    internal async Task<(Browser Browser, HttpClient Gateway, Guid UserId)> NewSellerAsync()
    {
        var email = $"system-product-{Guid.NewGuid():N}@example.com";
        var gateway = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { BaseAddress = stack.App.GetEndpoint("gateway") };
        var browser = new Browser(gateway);
        using (var registered = await browser.SendAsync(StorefrontHost, HttpMethod.Post, "/v1/users", new { email, displayName = "Product Test", password = "correct-horse-1" }))
        {
            Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        }

        await ExecuteAsync("identitydb", "UPDATE users SET email_verified_at = now() WHERE email = @p", email);
        (await browser.SendAsync(StorefrontHost, HttpMethod.Post, "/v1/users/sign-in", new { email, password = "correct-horse-1" })).Dispose();
        await browser.FollowAsync(SellerHost, "/bff/login?returnUrl=/");
        using (var created = await browser.SendAsync(SellerHost, HttpMethod.Post, "/v1/shops", new { name = $"Tiệm {Guid.NewGuid():N}", sellerType = "individual" }))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        (await browser.SendAsync(SellerHost, HttpMethod.Post, "/bff/session/refresh")).Dispose();
        var userId = await ScalarAsync<Guid>("identitydb", "SELECT id FROM users WHERE email = @p", email);
        return (browser, gateway, userId);
    }

    internal static async Task SetUpShopAsync(Browser browser)
    {
        var address = new { contactName = "An", phone = "0912 345 678", province = "Hà Nội", district = "Ba Đình", ward = "Phúc Xá", street = "12 Lê Lợi" };
        var payout = new { bankName = "Vietcombank", accountNumber = "0071 0012 34567", accountHolder = "NGUYEN VAN AN" };
        foreach (var (path, body) in new (string, object)[] { ("/v1/shops/me/pickup-address", address), ("/v1/shops/me/payout", payout) })
        {
            using var saved = await browser.SendAsync(SellerHost, HttpMethod.Put, path, body);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        }
    }

    /// <summary>Polls <c>shop_snapshots</c> until <paramref name="done"/> holds (the projection trails Identity by seconds, §8).</summary>
    private async Task<(bool Address, bool Payout)> WaitForSnapshotAsync(Guid shopId, Func<(bool Address, bool Payout)?, bool> done)
    {
        (bool Address, bool Payout)? last = null;
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync("catalogdb", Ct));
            await connection.OpenAsync(Ct);
            await using var command = new NpgsqlCommand("""SELECT "PickupAddressSet", "PayoutSet" FROM shop_snapshots WHERE "ShopId" = @p""", connection);
            command.Parameters.AddWithValue("p", shopId);
            await using var reader = await command.ExecuteReaderAsync(Ct);
            last = await reader.ReadAsync(Ct) ? (reader.GetBoolean(0), reader.GetBoolean(1)) : null;
            if (done(last))
            {
                return last!.Value;
            }

            await Task.Delay(500, Ct);
        }

        Assert.Fail($"shop_snapshots for {shopId} did not reach the expected state; last seen: {last?.ToString() ?? "no row"}");
        return default;
    }

    private async Task<T> ScalarAsync<T>(string database, string sql, object parameter)
    {
        await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync(database, Ct));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("p", parameter);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }

    private async Task ExecuteAsync(string database, string sql, object parameter)
    {
        await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync(database, Ct));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("p", parameter);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }
}
