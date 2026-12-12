using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HiveSpace.BuildingBlocks.Messaging;
using Identity.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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
