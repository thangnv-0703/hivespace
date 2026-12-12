using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HiveSpace.BuildingBlocks.Messaging;
using Identity.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Identity.IntegrationTests;

/// <summary>What the Gherkin features cannot see: the payout digits in the logs (AC-11). Statuses, codes and authorization are in register-shop.feature and shop-settings.feature.</summary>
public sealed class ShopApiTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string RedirectUri = IdentityApiFactory.Issuer + "/bff/callback";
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
        var user = await SignedInAsync();
        (await user.SendAsync(HttpMethod.Post, "/v1/shops", new { name = $"Shop {Guid.NewGuid():N}", sellerType = "individual" })).Dispose();
        var seller = await user.WithFreshTokenAsync(this);

        using var response = await seller.SendAsync(HttpMethod.Put, "/v1/shops/me/payout", PayoutBody);
        var text = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("0071001234567", text, StringComparison.Ordinal);
        Assert.DoesNotContain("accountNumber\"", text, StringComparison.Ordinal);
        Assert.Contains("\"accountNumberLast4\":\"4567\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("0071001234567", _factory!.Logs.Text, StringComparison.Ordinal);
        Assert.Contains("section payout", _factory.Logs.Text, StringComparison.Ordinal);
    }

    // ---- helpers ----

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private async Task<Session> SignedInAsync()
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
        return await ExchangeAsync(client);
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

    /// <summary>Authorization-code exchange with the signed-in cookie client; a new exchange re-reads the roles from the database.</summary>
    private async Task<Session> ExchangeAsync(HttpClient cookieClient)
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var authorize = "/connect/authorize?client_id=hivespace-storefront&response_type=code&state=xyz"
            + $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}&scope={Uri.EscapeDataString("openid email profile roles offline_access")}"
            + $"&code_challenge={challenge}&code_challenge_method=S256";
        using var redirect = await cookieClient.GetAsync(authorize, Ct);
        var code = System.Web.HttpUtility.ParseQueryString(redirect.Headers.Location!.Query)["code"]!;
        using var tokenResponse = await cookieClient.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["redirect_uri"] = RedirectUri,
            ["client_id"] = "hivespace-storefront",
            ["client_secret"] = IdentityApiFactory.ClientSecret,
        }), Ct);
        var accessToken = (await tokenResponse.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("access_token").GetString()!;
        var bearer = _factory!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        return new Session(bearer, cookieClient, accessToken);
    }

    private sealed record Session(HttpClient Client, HttpClient CookieClient, string AccessToken)
    {
        public Task<Session> WithFreshTokenAsync(ShopApiTests test) => test.ExchangeAsync(CookieClient);

        public Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object body)
        {
            var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
            return Client.SendAsync(request, TestContext.Current.CancellationToken);
        }
    }
}
