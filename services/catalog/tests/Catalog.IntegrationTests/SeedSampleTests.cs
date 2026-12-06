using System.Runtime.CompilerServices;
using System.Text.Json;
using Catalog.Api;
using Catalog.Application.Features.Categories;
using Catalog.Domain.Shops;
using Catalog.Infrastructure;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Catalog.IntegrationTests;

/// <summary>
/// The committed sample (data/catalog-seed/sample) loads on the real category tree (data/category-tree) with nothing skipped:
/// FEAT-039 T8; AC-039-1.3, AC-039-5.2.
/// </summary>
public sealed class SeedSampleTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Messaging = "Endpoint=sb://localhost;SharedAccessKeyName=test;SharedAccessKey=test;UseDevelopmentEmulator=true;";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string RepoPath(string relative, [CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "..", "..", relative));

    [Fact]
    public async Task The_committed_sample_loads_on_the_real_category_tree_with_nothing_skipped()
    {
        var sample = RepoPath(Path.Combine("data", "catalog-seed", "sample"));
        var connection = await postgres.NewDatabaseAsync();

        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["ConnectionStrings:catalogdb"] = connection;
        builder.Configuration["ConnectionStrings:messaging"] = Messaging;
        builder.AddCatalogInfrastructure();
        using var host = builder.Build();
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var load = await scope.ServiceProvider.GetRequiredService<LoadCategoryTreeHandler>().HandleAsync(RepoPath(Path.Combine("data", "category-tree")), Ct);
            Assert.Equal(LoadOutcome.Applied, load.Outcome);
        }

        // Step 3 (Identity) is not part of this test: the sample's shops arrive as ready snapshots, as the shop events would leave them.
        using var shops = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(sample, "shops.json"), Ct));
        var shopIds = new List<Guid>();
        await using (var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(connection).Options))
        {
            foreach (var shop in shops.RootElement.GetProperty("shops").EnumerateArray())
            {
                var id = shop.GetProperty("id").GetGuid();
                shopIds.Add(id);
                db.ShopSnapshots.Add(ShopSnapshot.FromChange(id, Guid.CreateVersion7(), shop.GetProperty("name").GetString()!, shop.GetProperty("sellerType").GetString()!, true, true, 3, DateTimeOffset.UtcNow));
            }

            await db.SaveChangesAsync(Ct);
        }

        var lines = (await File.ReadAllLinesAsync(Path.Combine(sample, "products.jsonl"), Ct)).Count(l => !string.IsNullOrWhiteSpace(l));
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = await SeedProductsCommand.RunAsync(
            [SeedProductsCommand.Name, "--source", sample],
            output,
            error,
            b => b.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:catalogdb"] = connection,
                ["ConnectionStrings:messaging"] = Messaging,
                ["Database:MigrateOnStartup"] = "false",
                ["Seed:PollIntervalSeconds"] = "0.05",
                ["Seed:ShopWaitIdleSeconds"] = "0.3",
                ["Seed:ShopWaitMaxSeconds"] = "5",
            }),
            Ct);

        Assert.True(exit == 0, error.ToString() + output);
        Assert.DoesNotContain("Skipped:", output.ToString(), StringComparison.Ordinal);
        Assert.InRange(lines, 40, 2000);
        await using var check = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(connection).Options);
        Assert.Equal(lines, await check.Products.CountAsync(Ct));
        Assert.Equal(shopIds.Count, await check.Products.Select(p => p.ShopId).Distinct().CountAsync(Ct));
        Assert.All(await check.Products.Include(p => p.Variants).ToListAsync(Ct), p => Assert.NotEmpty(p.Variants));
    }
}
