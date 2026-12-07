using Catalog.Application.Features.Categories;
using Catalog.Domain.Products;
using Catalog.Domain.Shops;
using Catalog.Infrastructure.Persistence;
using Google.Rpc;
using Grpc.Core;
using Grpc.Net.Client;
using HiveSpace.BuildingBlocks.Messaging;
using HiveSpace.BuildingBlocks.Money;
using HiveSpace.Contracts.Catalog.V1;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Catalog.IntegrationTests;

/// <summary>FEAT-018 T2: <c>CatalogService</c> through the real Api and database (TAC-018-9).</summary>
public sealed class CatalogGrpcTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private GrpcChannel _channel = null!;
    private CatalogService.CatalogServiceClient _client = null!;
    private string _connection = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _connection = await postgres.NewDatabaseAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseSetting("ConnectionStrings:catalogdb", _connection);
            web.UseSetting("ConnectionStrings:messaging", "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=dW51c2Vk;UseDevelopmentEmulator=true");
            web.UseSetting("Auth:Issuer", "https://identity.test/");
            web.UseSetting("Auth:MetadataAddress", "https://identity.test/.well-known/openid-configuration");
            web.UseSetting("Database:MigrateOnStartup", "false");
            web.UseSetting("Platform:ReturnWindowDays", "7");
            web.ConfigureTestServices(services =>
            {
                // No broker here: the outbox relay and the inbox consumer stay off.
                foreach (var worker in services.Where(d => d.ServiceType == typeof(IHostedService)
                    && (d.ImplementationType?.Assembly ?? d.ImplementationFactory?.Method.Module.Assembly) == typeof(OutboxMessage).Assembly).ToList())
                {
                    services.Remove(worker);
                }
            });
        });
        _channel = GrpcChannel.ForAddress(_factory.Server.BaseAddress, new GrpcChannelOptions { HttpHandler = _factory.Server.CreateHandler() });
        _client = new CatalogService.CatalogServiceClient(_channel);
    }

    public async ValueTask DisposeAsync()
    {
        _channel.Dispose();
        await _factory.DisposeAsync();
    }

    private CatalogDbContext Context() => new(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(_connection).Options);

    private async Task LoadTreeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<LoadCategoryTreeHandler>()
            .HandleAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "category-tree", "valid-v1"), Ct);
    }

    [Fact]
    public async Task ListCategoryTree_streams_every_category_parents_first_siblings_by_position()
    {
        await LoadTreeAsync();
        var nodes = new List<ListCategoryTreeResponse>();
        using var call = _client.ListCategoryTree(new ListCategoryTreeRequest(), cancellationToken: Ct);
        await foreach (var node in call.ResponseStream.ReadAllAsync(Ct))
        {
            nodes.Add(node);
        }

        await using var db = Context();
        var stored = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, Ct);
        Assert.NotEmpty(stored);
        Assert.Equal(stored.Keys.Order(), nodes.Select(n => n.Id).Order());
        var seen = new HashSet<int>();
        foreach (var node in nodes)
        {
            var category = stored[node.Id];
            Assert.Equal(
                (category.ParentId, category.Position, category.Name.Vi, category.Name.En, category.ImageUrl),
                (node.HasParentId ? node.ParentId : (int?)null, node.Position, node.NameVi, node.NameEn, node.HasImageUrl ? node.ImageUrl : null));
            if (node.HasParentId)
            {
                Assert.Contains(node.ParentId, seen);
            }

            seen.Add(node.Id);
        }

        Assert.All(nodes.GroupBy(n => n.HasParentId ? n.ParentId : 0), g => Assert.Equal(g.Select(n => n.Position).Order(), g.Select(n => n.Position)));
        Assert.Contains(nodes, n => n.HasImageUrl);
        Assert.Contains(nodes, n => n.HasParentId);
    }

    [Fact]
    public async Task Tac_018_9_ListProducts_pages_every_product_exactly_once()
    {
        await LoadTreeAsync();
        var shop = Guid.CreateVersion7();
        var now = new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);
        var products = Enumerable.Range(0, 1203).Select(i => Product.Create(
            new ValidProduct(
                1795, $"Sản phẩm số {i:D4}", "Mô tả đủ dài cho sản phẩm.", [], [new ValidOption("Màu", ["Đỏ", "Xanh"])],
                [new ValidVariant(["Đỏ"], new Money(150_000, "VND"), 1), new ValidVariant(["Xanh"], new Money(180_000, "VND"), 1)]),
            shop, Guid.NewGuid(), Guid.CreateVersion7, now.AddSeconds(i))).ToList();
        var inactive = products[0];
        inactive.Deactivate(now);
        var removed = products[1].Variants[1];
        // A product whose shop Catalog has not seen yet.
        var orphan = Product.Create(
            new ValidProduct(1795, "Không có cửa hàng", "Mô tả đủ dài cho sản phẩm.", [], [], [new ValidVariant([], new Money(1, "VND"), 1)]),
            Guid.CreateVersion7(), Guid.NewGuid(), Guid.CreateVersion7, now);
        await using (var db = Context())
        {
            db.ShopSnapshots.Add(ShopSnapshot.FromChange(shop, Guid.CreateVersion7(), "Tiệm Bánh An", "business", true, true, 3, now));
            db.Products.AddRange(products);
            await db.SaveChangesAsync(Ct);
            await db.Database.ExecuteSqlAsync($"""UPDATE variants SET "RemovedAt" = {now} WHERE "Id" = {removed.Id}""", Ct);
        }

        var all = new List<ProductSnapshot>();
        var pages = new List<int>();
        var cursor = string.Empty;
        do
        {
            var page = await _client.ListProductsAsync(new ListProductsRequest { AfterProductId = cursor, PageSize = 500 }, cancellationToken: Ct);
            pages.Add(page.Products.Count);
            all.AddRange(page.Products);
            cursor = page.NextAfterProductId;
        }
        while (cursor.Length > 0);

        Assert.Equal([500, 500, 203], pages);
        Assert.Equal(products.Select(p => p.Id.ToString()).Order(StringComparer.Ordinal), all.Select(p => p.ProductId));

        var first = all.Single(p => p.ProductId == inactive.Id.ToString());
        Assert.Equal(("inactive", 2, 1795, inactive.Title, inactive.Description), (first.Status, first.Version, first.CategoryId, first.Title, first.Description));
        Assert.Equal(inactive.CreatedAt, first.CreatedAt.ToDateTimeOffset());
        Assert.Equal((shop.ToString(), "Tiệm Bánh An", 3), (first.Shop.ShopId, first.Shop.Name, first.Shop.Version));
        Assert.Equal([150_000L, 180_000L], first.Variants.Select(v => v.Price.Amount));
        Assert.All(first.Variants, v => Assert.Equal("VND", v.Price.Currency));
        var live = all.Single(p => p.ProductId == products[1].Id.ToString()).Variants;
        Assert.Equal(products[1].Variants[0].Id.ToString(), Assert.Single(live).VariantId);

        await using (var db = Context())
        {
            db.Products.Add(orphan);
            await db.SaveChangesAsync(Ct);
        }

        var tail = await _client.ListProductsAsync(new ListProductsRequest { AfterProductId = products.Max(p => p.Id.ToString())! }, cancellationToken: Ct);
        Assert.All(tail.Products.Where(p => p.ProductId == orphan.Id.ToString()), p => Assert.Null(p.Shop));
        var everything = await _client.ListProductsAsync(new ListProductsRequest(), cancellationToken: Ct);
        Assert.Equal(500, everything.Products.Count);
    }

    [Theory]
    [InlineData(501, "")]
    [InlineData(-1, "")]
    [InlineData(10, "not-a-uuid")]
    public async Task Tac_018_9_a_bad_page_size_or_cursor_is_invalid_argument(int pageSize, string after)
    {
        var error = await Assert.ThrowsAsync<RpcException>(async () =>
            await _client.ListProductsAsync(new ListProductsRequest { PageSize = pageSize, AfterProductId = after }, cancellationToken: Ct));

        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
        Assert.Equal("catalog.invalid_argument", error.GetRpcStatus()!.GetDetail<ErrorInfo>()!.Reason);
    }
}
