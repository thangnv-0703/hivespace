using Catalog.Application.Features.Categories;
using Catalog.Application.Features.Seed;
using Catalog.Infrastructure;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api;

/// <summary>
/// <c>Catalog.Api seed-categories --source &lt;dataset&gt; --categories &lt;dir&gt;</c>: step 2 of the catalog seed (FEAT-039 §3.1, D-1).
/// Exit codes: 0 applied or unchanged, 1 stopped (the dataset cannot be read) or an unexpected failure, 2 the category load was refused
/// (every problem listed). Nothing is written in the 1 and 2 cases.
/// </summary>
public static class SeedCategoriesCommand
{
    public const string Name = "seed-categories";

    public static Task<int> RunAsync(string[] args) => RunAsync(args, Console.Out, Console.Error, null, CancellationToken.None);

    /// <param name="configure">Runs before the services register, so a test can set the connection strings; the real run passes none.</param>
    public static async Task<int> RunAsync(
        string[] args, TextWriter output, TextWriter error, Action<IHostApplicationBuilder>? configure, CancellationToken cancellationToken)
    {
        var source = ValueOf(args, "--source");
        var categories = ValueOf(args, "--categories");
        if (source is null || categories is null)
        {
            await error.WriteLineAsync($"Usage: Catalog.Api {Name} --source <dataset directory> --categories <category tree directory>").ConfigureAwait(false);
            return 1;
        }

        try
        {
            // The same host as the service, without endpoints or Kestrel and without starting hosted services, so the outbox relay stays off
            // and the run ends promptly. The event leaves the outbox when Catalog next runs (ADR-0002).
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

            var result = await scope.ServiceProvider.GetRequiredService<SeedCategoriesHandler>()
                .HandleAsync(Path.GetFullPath(source), Path.GetFullPath(categories), cancellationToken).ConfigureAwait(false);
            if (result.IsStopped)
            {
                SeedReportPrinter.PrintStopped(result.Stopped, error);
                return 1;
            }

            LoadReportPrinter.Print(result.Report!, output);
            return result.Report!.Outcome == LoadOutcome.Refused ? 2 : 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await error.WriteLineAsync($"Category seed failed, nothing was committed: {ex}").ConfigureAwait(false);
            return 1;
        }
    }

    private static string? ValueOf(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
