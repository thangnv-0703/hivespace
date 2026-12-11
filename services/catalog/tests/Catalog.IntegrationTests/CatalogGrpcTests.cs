using Catalog.Application.Features.Categories;
using Catalog.Infrastructure.Persistence;
using Grpc.Core;
using Grpc.Net.Client;
using HiveSpace.BuildingBlocks.Messaging;
using HiveSpace.Contracts.Catalog.V1;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Catalog.IntegrationTests;

/// <summary>FEAT-018 T2: <c>CatalogService</c> through the real Api and database.</summary>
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
}
