using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Identity.IntegrationTests;

/// <summary>The gateway's side of the authorization code flow with PKCE, for tests that need a real access token.</summary>
internal static class Oidc
{
    public const string StorefrontClient = "hivespace-storefront";
    public const string StorefrontRedirect = IdentityApiFactory.Issuer + "/bff/callback";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static (string Verifier, string Challenge) Pkce()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        return (verifier, Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }

    public static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string AuthorizeUrl(string challenge, string clientId = StorefrontClient, string redirectUri = StorefrontRedirect) =>
        $"/connect/authorize?client_id={clientId}&response_type=code&state=xyz"
        + $"&redirect_uri={Uri.EscapeDataString(redirectUri)}&scope={Uri.EscapeDataString("openid email profile roles offline_access")}"
        + $"&code_challenge={challenge}&code_challenge_method=S256";

    /// <summary>Exchanges a code for tokens and returns the token response.</summary>
    public static async Task<JsonElement> ExchangeAsync(
        HttpClient client, string code, string verifier,
        string clientId = StorefrontClient, string secret = IdentityApiFactory.ClientSecret, string redirectUri = StorefrontRedirect)
    {
        using var response = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["redirect_uri"] = redirectUri,
            ["client_id"] = clientId,
            ["client_secret"] = secret,
        }), Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, body);
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    /// <summary>The whole flow for a client that already holds a signed-in <c>hs.idp</c> cookie.</summary>
    public static async Task<JsonElement> CodeFlowAsync(
        HttpClient client, string clientId = StorefrontClient, string secret = IdentityApiFactory.ClientSecret, string redirectUri = StorefrontRedirect)
    {
        var (verifier, challenge) = Pkce();
        using var authorize = await client.GetAsync(AuthorizeUrl(challenge, clientId, redirectUri), Ct);
        var code = System.Web.HttpUtility.ParseQueryString(authorize.Headers.Location!.Query)["code"]
            ?? throw new InvalidOperationException("authorize did not return a code: " + authorize.Headers.Location);
        return await ExchangeAsync(client, code, verifier, clientId, secret, redirectUri);
    }
}
