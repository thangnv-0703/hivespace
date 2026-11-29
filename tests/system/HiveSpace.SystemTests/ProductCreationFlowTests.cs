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
