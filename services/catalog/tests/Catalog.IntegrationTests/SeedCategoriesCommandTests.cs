using System.Runtime.CompilerServices;
using System.Text;
using Catalog.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Catalog.IntegrationTests;

/// <summary><c>seed-categories</c> (step 2) against a real Postgres: FEAT-039 T4; AC-039-1.1, 1.8, 1.9.</summary>
public sealed class SeedCategoriesCommandTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "hs-seedcat-" + Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>The owner's hand-made tree (data/category-tree/test), the one the seed tests load into an empty database.</summary>
    private static string TestTree([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "..", "..", "data", "category-tree", "test"));

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "category-tree", name);

    private string Dataset(string? products = null, bool withShops = true)
    {
        var dir = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        if (withShops)
        {
            File.WriteAllText(
                Path.Combine(dir, "shops.json"),
                $$"""{ "formatVersion": 1, "shops": [ { "id": "{{Guid.CreateVersion7()}}", "key": "s001", "name": "Tiệm Mẫu" } ] }""",
                new UTF8Encoding(false));
        }

        File.WriteAllText(Path.Combine(dir, "products.jsonl"), products ?? "{ \"key\": \"x\" }\n", new UTF8Encoding(false));
        return dir;
    }

    private async Task<(int Exit, string Out, string Err, string Connection)> RunAsync(string dataset, string categories)
    {
        var connection = await postgres.NewDatabaseAsync();
        return await RunAsync(dataset, categories, connection);
    }

    private static async Task<(int Exit, string Out, string Err, string Connection)> RunAsync(string dataset, string categories, string connection)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = await SeedCategoriesCommand.RunAsync(
            [SeedCategoriesCommand.Name, "--source", dataset, "--categories", categories],
            output,
            error,
            builder => builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:catalogdb"] = connection,
                ["ConnectionStrings:messaging"] = "Endpoint=sb://localhost;SharedAccessKeyName=test;SharedAccessKey=test;UseDevelopmentEmulator=true;",
                ["Database:MigrateOnStartup"] = "false",
            }),
            Ct);
        return (exit, output.ToString(), error.ToString(), connection);
    }

    private static async Task<int> CategoryCountAsync(string connection)
    {
        await using var db = new Catalog.Infrastructure.Persistence.CatalogDbContext(
            new DbContextOptionsBuilder<Catalog.Infrastructure.Persistence.CatalogDbContext>().UseNpgsql(connection).Options);
        return await db.Categories.CountAsync(Ct);
    }

    [Fact]
    public async Task An_empty_database_and_the_test_tree_gives_applied_and_exit_0()
    {
        var run = await RunAsync(Dataset(), TestTree());

        Assert.Equal(0, run.Exit);
        Assert.Contains("Result: APPLIED", run.Out, StringComparison.Ordinal);
        Assert.Contains("categories", run.Out, StringComparison.Ordinal);
        Assert.True(await CategoryCountAsync(run.Connection) > 0);
        Assert.Equal(string.Empty, run.Err);
    }

    [Fact]
    public async Task A_second_run_is_unchanged_and_still_exit_0()
    {
        var first = await RunAsync(Dataset(), TestTree());
        var again = await RunAsync(Dataset(), TestTree(), first.Connection);

        Assert.Equal(0, again.Exit);
        Assert.Contains("Result: UNCHANGED", again.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_category_file_exits_2_and_lists_every_problem()
    {
        var run = await RunAsync(Dataset(), Fixture("invalid-names"));

        Assert.Equal(2, run.Exit);
        Assert.Contains("Result: REFUSED, 3 problems", run.Out, StringComparison.Ordinal);
        Assert.Equal(3, run.Out.Split('\n').Count(l => l.Contains("name.missing", StringComparison.Ordinal)));
        Assert.Equal(0, await CategoryCountAsync(run.Connection));
    }

    [Theory]
    [InlineData("missing-directory")]
    [InlineData("missing-products")]
    [InlineData("broken-line")]
    public async Task A_broken_dataset_exits_1_before_any_category_is_written(string kind)
    {
        var dataset = kind switch
        {
            "missing-directory" => Path.Combine(_root, "nope"),
            "missing-products" => MissingProducts(),
            _ => Dataset(products: "{ \"key\": \"a\" }\n{ broken\n"),
        };

        var run = await RunAsync(dataset, TestTree());

        Assert.Equal(1, run.Exit);
        Assert.Contains("seed.dataset_unreadable", run.Err, StringComparison.Ordinal);
        Assert.Equal(0, await CategoryCountAsync(run.Connection));
        Assert.Equal(string.Empty, run.Out);
        if (kind == "broken-line")
        {
            Assert.Contains("products.jsonl line 2", run.Err, StringComparison.Ordinal);
        }
    }

    private string MissingProducts()
    {
        var dir = Dataset();
        File.Delete(Path.Combine(dir, "products.jsonl"));
        return dir;
    }

    [Fact]
    public async Task Missing_arguments_print_the_usage_and_exit_1()
    {
        var error = new StringWriter();

        var exit = await SeedCategoriesCommand.RunAsync(["seed-categories", "--source", "x"], new StringWriter(), error, null, Ct);

        Assert.Equal(1, exit);
        Assert.Contains("Usage:", error.ToString(), StringComparison.Ordinal);
    }
}
