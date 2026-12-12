using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FakeIdp;
using HiveSpace.BuildingBlocks.Messaging;
using Identity.Infrastructure.Persistence;
using Json.Schema;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using OpenIddict.EntityFrameworkCore.Models;
using Xunit;

namespace Identity.IntegrationTests;

/// <summary>
/// FEAT-005 T7: PUT /v1/me/password/initial over the real Google flow against the fake IdP, with a fake clock: AC-10, AC-11, AC-15.
/// </summary>
public sealed class SetPasswordApiTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string Redirect = IdentityApiFactory.Issuer + "/bff/callback";
    private const string NewPassword = "world5678";

    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private FakeIdpServer _idp = null!;
    private IdentityApiFactory _factory = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _idp = await FakeIdpServer.StartAsync(IdentityApiFactory.GoogleClientId, IdentityApiFactory.GoogleClientSecret, IdentityApiFactory.GoogleCallback);
        _factory = new IdentityApiFactory(postgres, _idp.Authority, _clock);
        await _factory.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _idp.DisposeAsync();
    }

    [Fact]
    public async Task Ac10_a_recent_google_sign_in_sets_the_first_password()
    {
        using var user = await GoogleOnlyAsync();
        var other = await CodeFlowAsync(user.Browser);
        _clock.Advance(TimeSpan.FromMinutes(5));

        using var response = await PutAsync(user.Browser.Identity, user.Access, NewPassword);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using (var db = Db())
        {
            Assert.True(await db.Credentials.AnyAsync(c => c.UserId == user.UserId, Ct));
            var events = await PasswordChangedEventsAsync(db, user.UserId);
            var data = Assert.Single(events);
            var schema = JsonSchema.FromText(await File.ReadAllTextAsync(SchemaPath(), Ct), new BuildOptions { SchemaRegistry = new SchemaRegistry() });
            Assert.True(schema.Evaluate(data).IsValid, "PasswordChanged data does not match its schema");
            Assert.DoesNotContain(NewPassword, data.GetRawText(), StringComparison.Ordinal);
        }

        // The other authorization is revoked, the current one keeps working.
        Assert.Equal(HttpStatusCode.BadRequest, (await RefreshAsync(user.Browser.Identity, other.Refresh)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(user.Browser.Identity, user.Refresh)).StatusCode);

        // The reissued hs.idp (in the browser's jar) signs in silently, and the new password signs in.
        var (verifier, challenge) = Pkce();
        using var authorize = await user.Browser.Identity.GetAsync(AuthorizeUrl(challenge), Ct);
        Assert.StartsWith(Redirect + "?code=", authorize.Headers.Location!.OriginalString, StringComparison.Ordinal);
        using var anonymous = _factory.CreateClient();
        using var signIn = await anonymous.PostAsJsonAsync("/v1/users/sign-in", new { email = user.Email, password = NewPassword }, Ct);
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        Assert.NotEmpty(verifier);
    }

    [Fact]
    public async Task Ac19_a_set_password_run_logs_the_user_id_and_never_an_email_password_or_token()
    {
        using var user = await GoogleOnlyAsync();
        // Generated per run so no password literal sits in source (secret scanners).
        var secret = "Pw1-" + Guid.NewGuid().ToString("N");
        using var response = await PutAsync(user.Browser.Identity, user.Access, secret);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var logs = _factory.Logs.Text;
        Assert.Contains($"Password set: user {user.UserId}", logs, StringComparison.Ordinal);
        Assert.DoesNotContain(user.Email, logs, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(secret, logs, StringComparison.Ordinal);
        Assert.DoesNotContain(user.Access, logs, StringComparison.Ordinal);
        Assert.DoesNotContain("eyJ", logs, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ac11_a_sign_in_exactly_at_ten_minutes_still_counts()
    {
        using var user = await GoogleOnlyAsync();
        _clock.Advance(TimeSpan.FromMinutes(10));

        using var response = await PutAsync(user.Browser.Identity, user.Access, NewPassword);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Ac11_two_parallel_calls_give_one_204_and_one_409()
    {
        using var user = await GoogleOnlyAsync();

        var statuses = await Task.WhenAll(
            Task.Run(async () => (await PutAsync(user.Browser.Identity, user.Access, NewPassword)).StatusCode, Ct),
            Task.Run(async () => (await PutAsync(user.Browser.Identity, user.Access, "other9999x")).StatusCode, Ct));

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], statuses.OrderBy(s => s).ToArray());
        await using var db = Db();
        Assert.Single(await PasswordChangedEventsAsync(db, user.UserId));
    }

    // ---- helpers ----

    private sealed record Session(string Access, string Refresh);

    private sealed class GoogleUser(GoogleBrowser browser, Guid userId, string email, Session session) : IDisposable
    {
        public GoogleBrowser Browser => browser;

        public Guid UserId => userId;

        public string Email => email;

        public string Access => session.Access;

        public string Refresh => session.Refresh;

        public void Dispose() => browser.Dispose();
    }

    private async Task<GoogleUser> GoogleOnlyAsync()
    {
        var email = $"{Guid.NewGuid():N}@gmail.com";
        _idp.State.Next = new NextSignIn(Outcomes.Ok, "sub-" + Guid.NewGuid().ToString("N"), email, "An");
        var browser = new GoogleBrowser(_factory, _idp);
        var (_, challenge) = Pkce();
        var run = await browser.SignInAsync(AuthorizeUrl(challenge));
        Assert.StartsWith("/connect/authorize", run.FinalLocation, StringComparison.Ordinal);
        var session = await CodeFlowAsync(browser);
        await using var db = Db();
        var userId = (await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email, Ct)).Id;
        return new GoogleUser(browser, userId, email, session);
    }

    private static async Task<Session> CodeFlowAsync(GoogleBrowser browser)
    {
        var (verifier, challenge) = Pkce();
        using var authorize = await browser.Identity.GetAsync(AuthorizeUrl(challenge), Ct);
        var code = System.Web.HttpUtility.ParseQueryString(authorize.Headers.Location!.Query)["code"]
            ?? throw new InvalidOperationException("authorize did not return a code: " + authorize.Headers.Location);
        using var response = await browser.Identity.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["redirect_uri"] = Redirect,
            ["client_id"] = "hivespace-storefront",
            ["client_secret"] = IdentityApiFactory.ClientSecret,
        }), Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, body);
        var json = JsonDocument.Parse(body).RootElement;
        return new Session(json.GetProperty("access_token").GetString()!, json.GetProperty("refresh_token").GetString()!);
    }

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refresh) =>
        client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refresh,
            ["client_id"] = "hivespace-storefront",
            ["client_secret"] = IdentityApiFactory.ClientSecret,
        }), Ct);

    private static async Task<HttpResponseMessage> PutAsync(HttpClient client, string bearer, string newPassword)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, "/v1/me/password/initial") { Content = JsonContent.Create(new { newPassword }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<List<JsonElement>> PasswordChangedEventsAsync(IdentityDbContext db, Guid userId)
    {
        var rows = await db.Set<OutboxMessage>().Where(m => m.EventType == "PasswordChanged").ToListAsync(Ct);
        return rows.Select(r => EventEnvelope.FromJson(r.Envelope).Data).Where(d => d.GetProperty("userId").GetGuid() == userId).ToList();
    }

    private IdentityDbContext Db() => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<IdentityDbContext>();

    private static string AuthorizeUrl(string challenge) =>
        "/connect/authorize?client_id=hivespace-storefront&response_type=code&state=xyz"
        + $"&redirect_uri={Uri.EscapeDataString(Redirect)}&scope={Uri.EscapeDataString("openid email profile roles offline_access")}"
        + $"&code_challenge={challenge}&code_challenge_method=S256";

    private static (string Verifier, string Challenge) Pkce()
    {
        var verifier = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return (verifier, challenge);
    }

    private static string SchemaPath([System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(source)!);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "HiveSpace.slnx")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("Repository root not found."), "contracts", "events", "PasswordChanged", "v1.schema.json");
    }
}
