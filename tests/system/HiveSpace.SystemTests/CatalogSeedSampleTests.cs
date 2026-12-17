using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace HiveSpace.SystemTests;

/// <summary>
/// FEAT-039 AC-039-1.3 on the running stack: with only what is in the repository (the committed sample, the default <c>Seed:Dataset</c>),
/// <b>Seed catalog</b> adds at least 40 products with their shops, variants and stock, and skips nothing. Written at acceptance because
/// <see cref="CatalogSeedFlowTests"/> seeds a generated dataset, not the committed sample.
/// </summary>
[Collection("Seed catalog")] // one Seed catalog run at a time: the dashboard command refuses a second, and the settings are shared
public sealed class CatalogSeedSampleTests(StackFixture stack)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Sample([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "") =>
        Path.Combine(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "..")), "data", "catalog-seed", "sample");

    [Fact]
    public async Task Seed_catalog_with_the_committed_sample_adds_at_least_40_products_with_shops_variants_and_stock()
    {
        var sample = Sample();
        var shopIds = JsonDocument.Parse(File.ReadAllText(Path.Combine(sample, "shops.json"))).RootElement.GetProperty("shops")
            .EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).ToArray();
        var lines = File.ReadLines(Path.Combine(sample, "products.jsonl")).Where(l => l.Length > 0).Select(l => JsonDocument.Parse(l).RootElement).ToList();
        var expectedVariants = lines.Sum(l => l.GetProperty("variants").GetArrayLength());
        var expectedPairs = lines.SelectMany(l => l.GetProperty("variants").EnumerateArray())
            .Select(v => (v.GetProperty("price").GetProperty("amount").GetInt64(), v.GetProperty("stock").GetInt32())).Order().ToArray();
        Assert.True(lines.Count >= 40, $"the committed sample holds {lines.Count} products");

        // The default dataset: no Seed:Dataset setting at all.
        var configuration = stack.App.Services.GetRequiredService<IConfiguration>();
        configuration["Seed:Dataset"] = null;
        configuration["Seed:PasswordPattern"] = "pw-{ascii}-9";
        var productLogs = stack.LogsOf("seed-4-products").Count;
        var shopLogs = stack.LogsOf("seed-3-shops").Count;

        var result = await stack.App.Services.GetRequiredService<ResourceCommandService>().ExecuteCommandAsync("catalog", "seed-catalog", Ct);
        Assert.True(result.Success, result.Message);

        // Nothing was skipped, in either report of this run.
        Assert.DoesNotContain(stack.LogsOf("seed-4-products").Skip(productLogs), l => l.Contains("Skipped:", StringComparison.Ordinal));
        Assert.DoesNotContain(stack.LogsOf("seed-3-shops").Skip(shopLogs), l => l.Contains("Skipped:", StringComparison.Ordinal));

        Assert.Equal(shopIds.Length, await ScalarAsync<long>("identitydb", "SELECT count(*) FROM shops WHERE id = ANY(@p)", shopIds));
        Assert.Equal(lines.Count, await ScalarAsync<long>("catalogdb", """SELECT count(*) FROM products WHERE "ShopId" = ANY(@p)""", shopIds));
        Assert.Equal(0, await ScalarAsync<long>("catalogdb", """SELECT count(*) FROM products p WHERE p."ShopId" = ANY(@p) AND NOT EXISTS (SELECT 1 FROM variants v WHERE v."ProductId" = p."Id")""", shopIds));

        var variants = new List<(Guid Id, long Price)>();
        await using (var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync("catalogdb", Ct)))
        {
            await connection.OpenAsync(Ct);
            await using var command = new NpgsqlCommand("""SELECT v."Id", v."PriceAmount" FROM variants v JOIN products p ON p."Id" = v."ProductId" WHERE p."ShopId" = ANY(@p)""", connection);
            command.Parameters.AddWithValue("p", shopIds);
            await using var reader = await command.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct))
            {
                variants.Add((reader.GetGuid(0), reader.GetInt64(1)));
            }
        }

        Assert.Equal(expectedVariants, variants.Count);

        // Inventory trails Catalog by the broker: wait for every variant's stock row, then compare with the sample.
        var ids = variants.Select(v => v.Id).ToArray();
        var stock = new Dictionary<Guid, (int OnHand, int Reserved)>();
        var deadline = DateTime.UtcNow.AddSeconds(120);
        while (stock.Count < ids.Length && DateTime.UtcNow < deadline)
        {
            stock = await StockAsync(ids);
            if (stock.Count < ids.Length)
            {
                await Task.Delay(1000, Ct);
            }
        }

        Assert.Equal(ids.Length, stock.Count);
        Assert.All(stock, s => Assert.Equal(0, s.Value.Reserved));
        Assert.Equal(expectedPairs, variants.Select(v => (v.Price, stock[v.Id].OnHand)).Order().ToArray());
    }

    private async Task<Dictionary<Guid, (int OnHand, int Reserved)>> StockAsync(Guid[] variants)
    {
        await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync("inventorydb", Ct));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("SELECT variant_id, on_hand, reserved FROM stock WHERE variant_id = ANY(@p)", connection);
        command.Parameters.AddWithValue("p", variants);
        var found = new Dictionary<Guid, (int, int)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            found[reader.GetGuid(0)] = (reader.GetInt32(1), reader.GetInt32(2));
        }

        return found;
    }

    private async Task<T> ScalarAsync<T>(string database, string sql, object parameter)
    {
        await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync(database, Ct));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("p", parameter);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }
}
