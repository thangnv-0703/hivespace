using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace HiveSpace.SystemTests;

/// <summary>
/// FEAT-039 T10 (AC-039-1.2, TAC-039-1, TAC-039-3): the full-size run, for measurements. It runs only when
/// <c>HIVESPACE_FULL_SEED_DATASET</c> names a generated dataset (10 shops, 1,000 products, 10 planted bad products; see
/// <c>docs/features/FEAT-039-catalog-seed/seed-run.md</c> and task T10 for the command) and wants empty databases, so it stays out of ordinary runs.
/// Timings and sizes go to the file named by <c>HIVESPACE_FULL_SEED_OUT</c>.
/// </summary>
[Collection("Seed catalog")] // one Seed catalog run at a time: the dashboard command refuses a second, and the settings are shared
public sealed partial class CatalogSeedFullSizeTests(StackFixture stack)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [GeneratedRegex(@"product ([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})")]
    private static partial Regex SkippedProduct();

    [Fact]
    public async Task The_full_size_seed_adds_every_valid_entry_and_reports_only_the_planted_ones()
    {
        var dataset = Environment.GetEnvironmentVariable("HIVESPACE_FULL_SEED_DATASET");
        if (string.IsNullOrEmpty(dataset))
        {
            Assert.Skip("Set HIVESPACE_FULL_SEED_DATASET to a generated full-size dataset to run this measurement.");
        }

        var planted = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataset, "..", "planted.json"))).RootElement.GetProperty("products")
            .EnumerateObject().Select(p => Guid.Parse(p.Name)).ToHashSet();
        var shopIds = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataset, "shops.json"))).RootElement.GetProperty("shops")
            .EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).ToArray();
        var lines = File.ReadLines(Path.Combine(dataset, "products.jsonl")).Where(l => l.Length > 0).Select(l => JsonDocument.Parse(l).RootElement).ToList();
        var valid = lines.Where(l => !planted.Contains(l.GetProperty("key").GetGuid())).ToList();
        var validVariants = valid.Sum(l => l.GetProperty("variants").GetArrayLength());

        // A re-run on seeded databases adds nothing and would still pass every check below, so refuse to measure one.
        Assert.True(await ScalarAsync<long>("catalogdb", """SELECT count(*) FROM products WHERE "ShopId" = ANY(@p)""", shopIds) == 0, "The dataset's products are already seeded: reset the data first (scaffold-notes §7).");
        Assert.True(await ScalarAsync<long>("inventorydb", "SELECT count(*) FROM stock") == 0, "inventorydb already holds stock rows: reset the data first (scaffold-notes §7).");

        var configuration = stack.App.Services.GetRequiredService<IConfiguration>();
        configuration["Seed:Dataset"] = dataset;
        configuration["Seed:PasswordPattern"] = "pw-{ascii}-9";

        var peak = 0L;
        using var stopSampling = new CancellationTokenSource();
        var sampler = Task.Run(async () =>
        {
            var notifications = stack.App.Services.GetRequiredService<ResourceNotificationService>();
            while (!stopSampling.IsCancellationRequested)
            {
                if (notifications.TryGetCurrentState("seed-4-products", out var current)
                    && current.Snapshot.Properties.FirstOrDefault(p => p.Name == "executable.pid")?.Value is { } pid
                    && int.TryParse(pid.ToString(), out var id))
                {
                    try
                    {
                        using var process = Process.GetProcessById(id);
                        peak = Math.Max(peak, process.PeakWorkingSet64);
                    }
                    catch (ArgumentException)
                    {
                        // the step has not started yet or has ended
                    }
                }

                await Task.Delay(500, CancellationToken.None);
            }
        }, CancellationToken.None);

        var clock = Stopwatch.StartNew();
        var commands = stack.App.Services.GetRequiredService<ResourceCommandService>();
        var result = await commands.ExecuteCommandAsync("catalog", "seed-catalog", Ct);
        var commandTime = clock.Elapsed;
        await stopSampling.CancelAsync();
        await sampler;
        Assert.True(result.Success, result.Message);
        if (Environment.GetEnvironmentVariable("HIVESPACE_FULL_SEED_OUT") is { Length: > 0 } early)
        {
            File.WriteAllText(early + ".partial", JsonSerializer.Serialize(new { commandSeconds = commandTime.TotalSeconds, seed4PeakWorkingSetMb = peak / 1024 / 1024, endedAt = DateTimeOffset.UtcNow }));
        }

        // Every valid entry exists; the reports hold exactly the planted ones (AC-039-1.2).
        var products = await ScalarAsync<long>("catalogdb", """SELECT count(*) FROM products WHERE "ShopId" = ANY(@p)""", shopIds);
        Assert.Equal(valid.Count, products);
        var skipped = stack.LogsOf("seed-4-products").SelectMany(l => SkippedProduct().Matches(l).Select(m => Guid.Parse(m.Groups[1].Value))).ToHashSet();
        Assert.Equal(planted.OrderBy(g => g), skipped.OrderBy(g => g));
        Assert.DoesNotContain(stack.LogsOf("seed-3-shops"), l => l.Contains("Skipped:", StringComparison.Ordinal));

        // All stock rows arrive; the time to the last one is measured from the end of the command.
        var untilStock = Stopwatch.StartNew();
        var rows = 0L;
        while (untilStock.Elapsed < TimeSpan.FromMinutes(240) && (rows = await ScalarAsync<long>("inventorydb", "SELECT count(*) FROM stock")) < validVariants)
        {
            await Task.Delay(2000, Ct);
        }

        var stockTime = untilStock.Elapsed;
        Assert.Equal(validVariants, rows);

        var notificationService = stack.App.Services.GetRequiredService<ResourceNotificationService>();
        var steps = new Dictionary<string, double>();
        foreach (var step in new[] { "seed-1-check", "seed-2-categories", "seed-3-shops", "seed-4-products" })
        {
            Assert.True(notificationService.TryGetCurrentState(step, out var state));
            steps[step] = (state.Snapshot.StopTimeStamp - state.Snapshot.StartTimeStamp)?.TotalSeconds ?? -1;
        }

        var report = new
        {
            products,
            variants = validVariants,
            planted = planted.Count,
            commandSeconds = commandTime.TotalSeconds,
            stepSeconds = steps,
            secondsFromCommandEndToLastStockRow = stockTime.TotalSeconds,
            seed4PeakWorkingSetMb = peak / 1024 / 1024,
            databaseMb = new
            {
                catalogdb = await ScalarAsync<long>("catalogdb", "SELECT pg_database_size(current_database())") / 1024 / 1024,
                inventorydb = await ScalarAsync<long>("inventorydb", "SELECT pg_database_size(current_database())") / 1024 / 1024,
                identitydb = await ScalarAsync<long>("identitydb", "SELECT pg_database_size(current_database())") / 1024 / 1024,
            },
        };
        if (Environment.GetEnvironmentVariable("HIVESPACE_FULL_SEED_OUT") is { Length: > 0 } output)
        {
            File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        }

        Assert.True(peak < 500L * 1024 * 1024, $"seed-4-products peaked at {peak / 1024 / 1024} MB");
    }

    private async Task<T> ScalarAsync<T>(string database, string sql, object? parameter = null)
    {
        await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync(database, Ct));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        if (parameter is not null)
        {
            command.Parameters.AddWithValue("p", parameter);
        }

        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }
}
