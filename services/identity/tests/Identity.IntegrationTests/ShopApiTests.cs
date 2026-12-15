using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HiveSpace.BuildingBlocks.Messaging;
using Identity.Application.Abstractions;
using Identity.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Xunit;
using static Identity.IntegrationTests.Oidc;

namespace Identity.IntegrationTests;

/// <summary>What the Gherkin features cannot see: the payout digits in the logs (AC-11). Statuses, codes and authorization are in register-shop.feature and shop-settings.feature.</summary>
public sealed class ShopApiTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private IdentityApiFactory? _factory;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _factory = new IdentityApiFactory(postgres);
        await _factory.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
    }

    private static readonly object PayoutBody = new { bankName = "Vietcombank", accountNumber = "0071001234567", accountHolder = "NGUYEN VAN AN" };

    [Fact]
    public async Task Ac11_the_payout_response_and_the_logs_never_carry_the_account_digits()
    {
        using var client = await SignedInAsync();
        (await SendAsync(client, HttpMethod.Post, "/v1/shops", new { name = $"Shop {Guid.NewGuid():N}", sellerType = "individual" })).Dispose();

        using var response = await SendAsync(client, HttpMethod.Put, "/v1/shops/me/payout", PayoutBody);
        var text = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("0071001234567", text, StringComparison.Ordinal);
        Assert.DoesNotContain("accountNumber\"", text, StringComparison.Ordinal);
        Assert.Contains("\"accountNumberLast4\":\"4567\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("0071001234567", _factory!.Logs.Text, StringComparison.Ordinal);
        Assert.Contains("section payout", _factory.Logs.Text, StringComparison.Ordinal);
    }

    // ---- FEAT-011: the public read ----

    private static readonly object AddressBody = new
    {
        contactName = "An Nguyen",
        phone = "0912345678",
        provinceCode = "79",
        district = "Quận 1",
        ward = "Bến Nghé",
        street = "12 Lê Lợi",
    };

    [Fact]
    public async Task Tac_011_1_the_public_read_selects_no_contact_address_or_payout_column_and_the_body_has_only_the_public_keys()
    {
        using var client = await SignedInAsync();
        using var registered = await SendAsync(client, HttpMethod.Post, "/v1/shops", new { name = $"Tiệm {Guid.NewGuid():N}", sellerType = "business" });
        var shopId = (await registered.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("shopId").GetGuid();
        (await SendAsync(client, HttpMethod.Put, "/v1/shops/me/profile", new { name = $"Tiệm {Guid.NewGuid():N}", description = "Dòng 1\n<b>giảm giá</b>" })).Dispose();
        (await SendAsync(client, HttpMethod.Put, "/v1/shops/me/pickup-address", AddressBody)).Dispose();
        (await SendAsync(client, HttpMethod.Put, "/v1/shops/me/payout", PayoutBody)).Dispose();

        // The exact SQL the store sends.
        var capture = new CommandCapture();
        await using (var db = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
                         .UseNpgsql(_factory!.Services.GetRequiredService<IConfiguration>().GetConnectionString("identitydb")).UseOpenIddict().AddInterceptors(capture).Options))
        {
            var found = await new EfPublicShopReadStore(db).FindAsync(shopId, Ct);
            Assert.Equal("79", found!.ProvinceCode);
        }

        var sql = capture.Text;
        Assert.Contains("pickup_province_code", sql, StringComparison.Ordinal);
        foreach (var column in new[] { "pickup_contact_name", "pickup_phone", "pickup_district", "pickup_ward", "pickup_street", "payout_", "owner_user_id", "normalized_name" })
        {
            Assert.DoesNotContain(column, sql, StringComparison.Ordinal);
        }

        // Anonymous, and the same body for the owner.
        using var anonymous = _factory.CreateClient();
        using var asAnonymous = await anonymous.GetAsync($"/v1/shops/{shopId}", Ct);
        var anonymousText = await asAnonymous.Content.ReadAsStringAsync(Ct);
        using var asOwner = new HttpRequestMessage(HttpMethod.Get, $"/v1/shops/{shopId}");
        asOwner.Headers.Authorization = new AuthenticationHeaderValue("Bearer", (await CodeFlowAsync(client)).GetProperty("access_token").GetString());
        using var ownerResponse = await client.SendAsync(asOwner, Ct);
        var ownerText = await ownerResponse.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, asAnonymous.StatusCode);
        Assert.Equal(anonymousText, ownerText);
        var body = JsonDocument.Parse(anonymousText).RootElement;
        Assert.Equal(["shopId", "name", "description", "sellerType", "province", "joinedAt"], body.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("Dòng 1\n<b>giảm giá</b>", body.GetProperty("description").GetString());
        Assert.Equal("business", body.GetProperty("sellerType").GetString());
        Assert.Equal("79", body.GetProperty("province").GetProperty("code").GetString());
        Assert.Equal("TP Hồ Chí Minh", body.GetProperty("province").GetProperty("name").GetProperty("vi").GetString());
        Assert.Equal("Ho Chi Minh City", body.GetProperty("province").GetProperty("name").GetProperty("en").GetString());
        foreach (var private_ in new[] { "An Nguyen", "0912345678", "+84912345678", "Quận 1", "Bến Nghé", "Lê Lợi", "Vietcombank", "4567", "NGUYEN VAN AN" })
        {
            Assert.DoesNotContain(private_, anonymousText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_shop_without_a_pickup_address_has_a_null_province_and_a_null_description()
    {
        using var client = await SignedInAsync();
        using var registered = await SendAsync(client, HttpMethod.Post, "/v1/shops", new { name = $"Mới {Guid.NewGuid():N}", sellerType = "individual" });
        var shopId = (await registered.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("shopId").GetGuid();

        using var anonymous = _factory!.CreateClient();
        using var response = await anonymous.GetAsync($"/v1/shops/{shopId}", Ct);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("province").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("description").ValueKind);
    }

    [Fact]
    public async Task An_unknown_and_a_malformed_shop_id_give_the_same_404()
    {
        using var anonymous = _factory!.CreateClient();

        using var unknown = await anonymous.GetAsync($"/v1/shops/{Guid.CreateVersion7()}", Ct);
        using var malformed = await anonymous.GetAsync("/v1/shops/not-a-uuid", Ct);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(Ct), await malformed.Content.ReadAsStringAsync(Ct));
        Assert.Contains("common.not_found", await malformed.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("N", "", "")]
    [InlineData("B", "", "")]
    [InlineData("P", "", "")]
    [InlineData("D", " ", "")]
    [InlineData("D", "", "\n")]
    public async Task A_real_shop_id_written_other_than_with_dashes_is_malformed_like_in_search(string format, string before, string after)
    {
        using var client = await SignedInAsync();
        using var registered = await SendAsync(client, HttpMethod.Post, "/v1/shops", new { name = $"Mới {Guid.NewGuid():N}", sellerType = "individual" });
        var shopId = (await registered.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("shopId").GetGuid();

        using var anonymous = _factory!.CreateClient();
        using var response = await anonymous.GetAsync($"/v1/shops/{Uri.EscapeDataString(before + shopId.ToString(format) + after)}", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Provinces_are_public_and_list_34_with_both_names()
    {
        using var anonymous = _factory!.CreateClient();

        using var response = await anonymous.GetAsync("/v1/provinces", Ct);
        var items = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items").EnumerateArray().ToArray();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(34, items.Length);
        Assert.Equal(34, items.Select(i => i.GetProperty("code").GetString()).Distinct().Count());
        Assert.All(items, i => Assert.False(string.IsNullOrEmpty(i.GetProperty("name").GetProperty("en").GetString())));
        Assert.Equal("Hà Nội", items[0].GetProperty("name").GetProperty("vi").GetString());
    }

    private sealed class CommandCapture : DbCommandInterceptor
    {
        private readonly List<string> _commands = [];

        public string Text => string.Join("\n", _commands);

        public override ValueTask<InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command, CommandEventData eventData, InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            _commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    // ---- helpers ----

    private async Task<HttpClient> SignedInAsync()
    {
        var client = _factory!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var email = $"{Guid.NewGuid():N}@example.com";
        using var register = await client.PostAsJsonAsync("/v1/users", new { email, displayName = "An", password = "hello1234" }, Ct);
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        var userId = (await register.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("userId").GetGuid();
        using var verify = await client.PostAsJsonAsync("/v1/users/verify-email", new { token = await TokenFromOutboxAsync(userId) }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, verify.StatusCode);
        using var signIn = await client.PostAsJsonAsync("/v1/users/sign-in", new { email, password = "hello1234" }, Ct);
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        return client;
    }

    private async Task<string> TokenFromOutboxAsync(Guid userId)
    {
        using var scope = _factory!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        foreach (var row in await db.Set<OutboxMessage>().Where(m => m.EventType == "UserRegistered").ToListAsync(Ct))
        {
            var data = EventEnvelope.FromJson(row.Envelope).Data;
            if (data.GetProperty("userId").GetGuid() == userId)
            {
                return data.GetProperty("verificationToken").GetString()!;
            }
        }

        throw new InvalidOperationException("No UserRegistered event for the user.");
    }

    /// <summary>Sends with a new access token each time, so a role granted by the previous call is in it.</summary>
    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object body)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", (await CodeFlowAsync(client)).GetProperty("access_token").GetString());
        return await client.SendAsync(request, Ct);
    }
}
