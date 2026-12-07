using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Gateway.Tests;

/// <summary>Routes /v1/categories to the catalog cluster and owns the identity headers (FR-AUTH-016).</summary>
public sealed class RoutingTests : IClassFixture<GatewayTestHost>
{
    private readonly GatewayTestHost _host;

    public RoutingTests(GatewayTestHost host) => _host = host;

    [Fact]
    public async Task Anonymous_route_forwards_with_correlation_and_never_a_client_supplied_identity()
    {
        using var client = _host.NewClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/categories");
        request.Headers.Add("X-User-Id", "spoofed");
        request.Headers.Add("X-User-Roles", "Seller");
        request.Headers.Add("Authorization", "Bearer spoofed");
        request.Headers.Add("X-Correlation-ID", "corr-123");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.EnsureSuccessStatusCode();
        var echoed = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        // The dev-user stub is gone: with no session nothing is asserted on the user's behalf.
        Assert.Equal(string.Empty, echoed.GetProperty("userId").GetString());
        Assert.Equal(string.Empty, echoed.GetProperty("roles").GetString());
        Assert.Equal(string.Empty, echoed.GetProperty("authorization").GetString());
        Assert.Equal("corr-123", echoed.GetProperty("correlationId").GetString());
    }

    [Fact]
    public async Task Seller_product_create_needs_a_session_and_reaches_catalog_with_the_bearer_token()
    {
        // FEAT-012 §5.10: route catalog-seller, default authenticated policy and the token relay.
        using var anonymous = _host.NewClient(GatewayTestHost.SellerOrigin);
        using var unauthenticated = Post();
        using var refused = await anonymous.SendAsync(unauthenticated, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);

        var token = _host.CreateAccessToken(DateTimeOffset.UtcNow.AddMinutes(10), subject: "seller-1", roles: ["Buyer", "Seller"]);
        using var seller = _host.NewClient(GatewayTestHost.SellerOrigin);
        await _host.SignInAsync(seller, token, "good-refresh");
        using var authenticated = Post();
        using var forwarded = await seller.SendAsync(authenticated, TestContext.Current.CancellationToken);

        forwarded.EnsureSuccessStatusCode();
        var echoed = await forwarded.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("Bearer " + token, echoed.GetProperty("authorization").GetString());
        Assert.Equal("/catalog-cluster/v1/seller/products", echoed.GetProperty("path").GetString());

        static HttpRequestMessage Post()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/v1/seller/products") { Content = JsonContent.Create(new { title = "x" }) };
            request.Headers.Add("X-HS-CSRF", "1");
            return request;
        }
    }

    [Theory]
    [InlineData("/v1/products/0193")]
    [InlineData("/v1/products/0193/availability")]
    public async Task Product_reads_reach_the_catalog_cluster_anonymously(string path)
    {
        using var client = _host.NewClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.EnsureSuccessStatusCode();
        var echoed = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("/catalog-cluster" + path, echoed.GetProperty("path").GetString());
        Assert.Equal(string.Empty, echoed.GetProperty("authorization").GetString());
    }

    [Fact]
    public async Task Tac_015_5_a_write_under_products_is_not_forwarded_anonymously()
    {
        using var client = _host.NewClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/products/0193/reviews") { Content = JsonContent.Create(new { text = "x" }) };
        request.Headers.Add("X-HS-CSRF", "1");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.False(response.IsSuccessStatusCode);
        Assert.DoesNotContain("catalog-cluster", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/v1/search", "/search-ai-cluster/v1/search")]
    [InlineData("/v1/search?q=ao&page=2", "/search-ai-cluster/v1/search")]
    [InlineData("/v1/search/categories/top", "/search-ai-cluster/v1/search/categories/top")]
    public async Task Tac_018_6_search_reads_reach_search_ai_anonymously(string path, string forwarded)
    {
        using var client = _host.NewClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.EnsureSuccessStatusCode();
        var echoed = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(forwarded, echoed.GetProperty("path").GetString());
        Assert.Equal(string.Empty, echoed.GetProperty("authorization").GetString());
    }

    [Theory]
    [InlineData("/v1/search")]
    [InlineData("/v1/search/nl")]
    [InlineData("/hivespace.catalog.v1.CatalogService/ListProducts")]
    [InlineData("/hivespace.catalog.v1.CatalogService/ListCategoryTree")]
    public async Task Tac_018_6_a_post_to_search_or_the_catalog_grpc_service_is_not_forwarded(string path)
    {
        using var client = _host.NewClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(new { q = "x" }) };
        request.Headers.Add("X-HS-CSRF", "1");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.False(response.IsSuccessStatusCode, body);
        Assert.DoesNotContain("-cluster", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Tac_018_6_no_gateway_cluster_addresses_a_grpc_endpoint()
    {
        var clusters = _host.ShippedClusterAddresses();

        Assert.Contains("http://catalog", clusters);
        Assert.DoesNotContain(clusters, a => a.Contains("grpc", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("/v1/categories?parentId=1789")]
    [InlineData("/v1/categories/1795")]
    public async Task Category_reads_reach_the_catalog_cluster_anonymously(string path)
    {
        using var client = _host.NewClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.EnsureSuccessStatusCode();
        var echoed = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(string.Empty, echoed.GetProperty("userId").GetString());
    }
}
