using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Identity.IntegrationTests;

/// <summary>The session cookie never stands in for a valid bearer token (AC-9). Everything else about /v1/me/profile is in profile.feature.</summary>
public sealed class ProfileApiTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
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

    [Fact]
    public async Task Ac9_no_token_a_tampered_token_a_wrong_audience_token_and_the_session_cookie_alone_are_all_401()
    {
        var user = await SignedInAsync();
        var parts = user.AccessToken.Split('.');
        var lastChar = parts[2][^1] == 'A' ? 'B' : 'A';
        var tampered = $"{parts[0]}.{parts[1]}.{parts[2][..^1]}{lastChar}";
        var wrongAudience = Resign(user.AccessToken, aud: "other-api");

        foreach (var (name, token) in new[] { ("none", (string?)null), ("tampered", tampered), ("wrong audience", wrongAudience), ("garbage", "not-a-jwt") })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/me/profile");
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await user.CookieClient.SendAsync(request, Ct); // the hs.idp cookie rides along and must not count
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{name}: {response.StatusCode}");
            Assert.Equal("common.unauthenticated", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        }

        // Control: the unmodified token works through the same client, so the failures above are about the token.
        using var good = new HttpRequestMessage(HttpMethod.Get, "/v1/me/profile");
        good.Headers.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        using var ok = await user.CookieClient.SendAsync(good, Ct);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    // ---- helpers ----

    /// <summary>A freshly re-signed copy of the access token with another audience, using the server's own key.</summary>
    private string Resign(string jwt, string aud)
    {
        var parts = jwt.Split('.');
        var payload = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Convert.FromBase64String(Pad(parts[1])))!;
        var changed = payload.ToDictionary(p => p.Key, p => (object)p.Value);
        changed["aud"] = aud;
        var signingInput = parts[0] + "." + Base64Url(JsonSerializer.SerializeToUtf8Bytes(changed));
        var signature = _factory!.SigningKey.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return signingInput + "." + Base64Url(signature);
    }

    private static string Pad(string segment)
    {
        var padded = segment.Replace('-', '+').Replace('_', '/');
        return padded.PadRight(padded.Length + ((4 - (padded.Length % 4)) % 4), '=');
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private async Task<Session> SignedInAsync()
    {
        var client = _factory!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var email = $"{Guid.NewGuid():N}@example.com";
        using var register = await client.PostAsJsonAsync("/v1/users", new { email, displayName = "An", password = "hello1234" }, Ct);
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        using var signIn = await client.PostAsJsonAsync("/v1/users/sign-in", new { email, password = "hello1234" }, Ct);
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);

        var verifier = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var authorize = "/connect/authorize?client_id=hivespace-storefront&response_type=code&state=xyz"
            + $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}&scope={Uri.EscapeDataString("openid email profile roles offline_access")}"
            + $"&code_challenge={challenge}&code_challenge_method=S256";
        using var redirect = await client.GetAsync(authorize, Ct);
        var code = System.Web.HttpUtility.ParseQueryString(redirect.Headers.Location!.Query)["code"]!;
        using var tokenResponse = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["redirect_uri"] = RedirectUri,
            ["client_id"] = "hivespace-storefront",
            ["client_secret"] = IdentityApiFactory.ClientSecret,
        }), Ct);
        var accessToken = (await tokenResponse.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("access_token").GetString()!;

        return new Session(client, accessToken);
    }

    private sealed record Session(HttpClient CookieClient, string AccessToken);
}
