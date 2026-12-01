using System.Net;
using System.Text.Json;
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

    [Fact]
    public async Task A_seller_manages_a_product_and_inventory_follows_every_stock_change()
    {
        // FEAT-013 T13: Catalog and Inventory together behind the gateway. Every stock read and change below is a gRPC call
        // that Inventory accepts only with the seller's own token, which Catalog passes on (TAC-013-6).
        var (seller, _, ownerId) = await NewSellerAsync();
        await SetUpShopAsync(seller);
        var shopId = await ScalarAsync<Guid>("identitydb", "SELECT id FROM shops WHERE owner_user_id = @p", ownerId);
        await WaitForSnapshotAsync(shopId, s => s is { Address: true, Payout: true });
        var (categoryId, attributes) = await LeafAsync(seller);

        // 1. Create Màu {Đỏ, Xanh} with stock 10 and 5.
        var title = $"Áo kiểm thử hệ thống {Guid.NewGuid():N}";
        var created = await JsonAsync(seller, HttpMethod.Post, "/v1/seller/products", HttpStatusCode.Created, new
        {
            categoryId,
            title,
            description = "Mô tả cho bài kiểm thử hệ thống FEAT-013.",
            attributes,
            options = new[] { new { name = "Màu", values = new[] { "Đỏ", "Xanh" } } },
            variants = new[]
            {
                new { optionValues = new[] { "Đỏ" }, price = new { amount = 150000, currency = "VND" }, stock = 10 },
                new { optionValues = new[] { "Xanh" }, price = new { amount = 160000, currency = "VND" }, stock = 5 },
            },
        }, Guid.NewGuid());
        var productId = created.GetProperty("productId").GetGuid();
        var ids = await VariantIdsAsync(productId);
        var (red, blue) = (ids[0], ids[1]);
        await WaitForStockAsync(ids);
        await AssertStockAsync((red, 10, 0), (blue, 5, 0));
        await AssertMovementsAsync(red, (10, 10));
        await AssertMovementsAsync(blue, (5, 5));
        var path = $"/v1/seller/products/{productId}";

        // 2. The list shows it with Inventory's available stock.
        var listed = await ListedAsync(seller, productId);
        Assert.Equal((15, 2, "active"), (listed.GetProperty("availableStock").GetInt32(), listed.GetProperty("variantCount").GetInt32(), listed.GetProperty("status").GetString()));

        // 3. Đỏ to 40 through /stock.
        var set = await JsonAsync(seller, HttpMethod.Put, $"{path}/stock", HttpStatusCode.OK, new { variants = new[] { new { variantId = red, onHand = 40 } } });
        Assert.Equal(40, set.GetProperty("variants").EnumerateArray().Single(v => v.GetProperty("variantId").GetGuid() == red).GetProperty("stock").GetProperty("onHand").GetInt32());
        await AssertStockAsync((red, 40, 0), (blue, 5, 0));
        await AssertMovementsAsync(red, (10, 10), (30, 40));
        Assert.Equal($"product:{productId}", await ScalarAsync<string>("inventorydb", "SELECT reference FROM stock_movements WHERE variant_id = @p AND on_hand_after = 40", red));

        // 4. 4 units of Xanh get reserved (FEAT-017 has no Reserve yet); Xanh cannot be set to 3.
        await ExecuteAsync("inventorydb", "UPDATE stock SET reserved = 4 WHERE variant_id = @p", blue);
        var below = await JsonAsync(seller, HttpMethod.Put, $"{path}/stock", HttpStatusCode.Conflict, new { variants = new[] { new { variantId = blue, onHand = 3 } } });
        AssertRefusal(below, "variants[0].onHand", "catalog.stock_below_reserved", "4");
        await AssertStockAsync((red, 40, 0), (blue, 5, 4));
        await AssertMovementsAsync(blue, (5, 5));

        // 5. Xanh cannot be removed either, and nothing else of that save is kept.
        var before = await JsonAsync(seller, HttpMethod.Get, path, HttpStatusCode.OK);
        var removal = await JsonAsync(seller, HttpMethod.Put, path, HttpStatusCode.Conflict,
            Update(before, ["Đỏ"], [Kept(red, "Đỏ", 150000)]), Guid.NewGuid());
        AssertRefusal(removal, $"variants[{blue}]", "catalog.variant_has_reservations", "4");
        var unchanged = await JsonAsync(seller, HttpMethod.Get, path, HttpStatusCode.OK);
        Assert.Equal(before.GetRawText(), unchanged.GetRawText());
        await AssertStockAsync((red, 40, 0), (blue, 5, 4));

        // 6. Add Vàng with stock 7; the editor's read shows it.
        await JsonAsync(seller, HttpMethod.Put, path, HttpStatusCode.OK,
            Update(before, ["Đỏ", "Xanh", "Vàng"],
            [
                Kept(red, "Đỏ", 150000),
                Kept(blue, "Xanh", 160000),
                new { optionValues = new[] { "Vàng" }, price = new { amount = 170000, currency = "VND" }, stock = 7 },
            ]), Guid.NewGuid());
        var editor = await JsonAsync(seller, HttpMethod.Get, path, HttpStatusCode.OK);
        var shown = editor.GetProperty("variants").EnumerateArray().ToList();
        Assert.Equal(["Đỏ", "Xanh", "Vàng"], shown.Select(v => v.GetProperty("optionValues")[0].GetString()));
        Assert.Equal([(40, 0, 40), (5, 4, 1), (7, 0, 7)], shown.Select(v => StockOf(v.GetProperty("stock"))));
        var yellow = shown[2].GetProperty("variantId").GetGuid();
        await AssertStockAsync((red, 40, 0), (blue, 5, 4), (yellow, 7, 0));
        // The VariantCreated event arrives after the synchronous change and must not record Vàng twice.
        await Task.Delay(TimeSpan.FromSeconds(5), Ct);
        await AssertStockAsync((red, 40, 0), (blue, 5, 4), (yellow, 7, 0));
        await AssertMovementsAsync(yellow, (7, 7));

        // 7. Deactivate and reactivate; stock is untouched.
        foreach (var status in new[] { "inactive", "active" })
        {
            var changed = await JsonAsync(seller, HttpMethod.Put, $"{path}/status", HttpStatusCode.OK, new { status });
            Assert.Equal(status, changed.GetProperty("status").GetString());
            Assert.Equal(status, (await ListedAsync(seller, productId)).GetProperty("status").GetString());
        }

        await AssertStockAsync((red, 40, 0), (blue, 5, 4), (yellow, 7, 0));
        await AssertMovementsAsync(red, (10, 10), (30, 40));
        await AssertMovementsAsync(blue, (5, 5));
        await AssertMovementsAsync(yellow, (7, 7));
    }

    private static object Kept(Guid variantId, string value, int price) =>
        new { variantId, optionValues = new[] { value }, price = new { amount = price, currency = "VND" } };

    /// <summary>The <c>updateMyProduct</c> body that keeps the read product's details and replaces its Màu values and variants.</summary>
    private static object Update(JsonElement product, string[] values, object[] variants) => new
    {
        version = product.GetProperty("version").GetInt32(),
        categoryId = product.GetProperty("categoryId").GetInt32(),
        title = product.GetProperty("title").GetString(),
        description = product.GetProperty("description").GetString(),
        attributes = product.GetProperty("attributes"),
        options = new[] { new { name = "Màu", values } },
        variants,
    };

    private static (int OnHand, int Reserved, int Available) StockOf(JsonElement stock) =>
        (stock.GetProperty("onHand").GetInt32(), stock.GetProperty("reserved").GetInt32(), stock.GetProperty("available").GetInt32());

    private static void AssertRefusal(JsonElement error, string field, string code, string named)
    {
        Assert.Equal("catalog.stock_reserved", error.GetProperty("code").GetString());
        var detail = Assert.Single(error.GetProperty("details").EnumerateArray().ToList());
        Assert.Equal((field, code), (detail.GetProperty("field").GetString(), detail.GetProperty("code").GetString()));
        Assert.Contains(named, detail.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    private static async Task<JsonElement> JsonAsync(Browser browser, HttpMethod method, string path, HttpStatusCode expected, object? body = null, Guid? key = null)
    {
        using var response = await browser.SendAsync(SellerHost, method, path, body,
            headers: key is null ? null : new() { ["Idempotency-Key"] = key.Value.ToString() });
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == expected, $"{method} {path} answered {response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<JsonElement> ListedAsync(Browser seller, Guid productId)
    {
        var page = await JsonAsync(seller, HttpMethod.Get, "/v1/seller/products", HttpStatusCode.OK);
        return page.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("productId").GetGuid() == productId);
    }

    private async Task AssertStockAsync(params (Guid Variant, int OnHand, int Reserved)[] expected)
    {
        var found = await WaitForStockAsync([.. expected.Select(e => e.Variant)]);
        Assert.Equal(expected.Select(e => (e.OnHand, e.Reserved)), expected.Select(e => found[e.Variant]));
    }

    /// <summary>The variant's <c>stock_movements</c> in order, as (change, on hand after).</summary>
    private async Task AssertMovementsAsync(Guid variant, params (int Change, int OnHandAfter)[] expected)
    {
        await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync("inventorydb", Ct));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            "SELECT change, on_hand_after FROM stock_movements WHERE variant_id = @p AND reason = 'adjust' ORDER BY created_at, on_hand_after", connection);
        command.Parameters.AddWithValue("p", variant);
        var found = new List<(int, int)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            found.Add((reader.GetInt32(0), reader.GetInt32(1)));
        }

        Assert.Equal(expected, found);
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
