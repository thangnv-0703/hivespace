using Catalog.Application.Features.Seed;
using Catalog.Infrastructure;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api;

/// <summary>
/// <c>Catalog.Api seed-products --source &lt;dataset&gt;</c>: step 4 of the catalog seed (FEAT-039 §3.1). Waits for Identity's shop events to
/// reach Catalog (the running Catalog service consumes them), then adds the missing products. Exit codes: 0 done (skipped products are
/// reported, not failures), 1 stopped (the dataset cannot be read) or an unexpected failure.
/// </summary>
public static class SeedProductsCommand
{
    public const string Name = "seed-products";

    public static Task<int> RunAsync(string[] args) => RunAsync(args, Console.Out, Console.Error, null, CancellationToken.None);

    /// <param name="configure">Runs before the services register, so a test can set the connection strings and the wait.</param>
    public static async Task<int> RunAsync(
        string[] args, TextWriter output, TextWriter error, Action<IHostApplicationBuilder>? configure, CancellationToken cancellationToken)
    {
        var source = Array.IndexOf(args, "--source") is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        if (source is null)
        {
            await error.WriteLineAsync($"Usage: Catalog.Api {Name} --source <dataset directory>").ConfigureAwait(false);
            return 1;
        }

        try
        {
            // The same host as the service without starting it: the outbox relay and the inbox consumer stay off; the run ends when the step does.
            var builder = WebApplication.CreateBuilder(args);
            configure?.Invoke(builder);
            builder.AddServiceDefaults();
            builder.AddCatalogInfrastructure();
            await using var app = builder.Build();

            await using var scope = app.Services.CreateAsyncScope();
            if (app.Configuration.GetValue("Database:MigrateOnStartup", defaultValue: true))
            {
                await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            }

            var dataset = Path.GetFullPath(source);
            var runId = Guid.CreateVersion7();
            var result = await scope.ServiceProvider.GetRequiredService<SeedProductsHandler>().HandleAsync(dataset, cancellationToken).ConfigureAwait(false);
            if (result.IsStopped)
            {
                SeedReportPrinter.PrintStopped(result.Stopped, error);
                return 1;
            }

            SeedReportPrinter.Print(result.Report!, Path.GetFileName(dataset.TrimEnd(Path.DirectorySeparatorChar)), runId, output);
            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await error.WriteLineAsync($"Product seed failed, committed products stay: {ex}").ConfigureAwait(false);
            return 1;
        }
    }
}
