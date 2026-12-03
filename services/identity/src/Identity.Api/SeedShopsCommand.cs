using Identity.Application.Features.Seed;
using Identity.Infrastructure;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Api;

/// <summary>
/// <c>Identity.Api seed-shops [--check] --source &lt;dir&gt;</c>: steps 1 and 3 of the catalog seed (FEAT-039 §3.1, D-1).
/// Exit codes: 0 ready or finished (skipped shops allowed), 1 stopped before writing anything or an unexpected failure.
/// The pattern is read from <c>Seed:PasswordPattern</c> and is never printed or logged.
/// </summary>
public static class SeedShopsCommand
{
    public const string Name = "seed-shops";
    public const string PatternSetting = "Seed:PasswordPattern";

    public static Task<int> RunAsync(string[] args) => RunAsync(args, Console.Out, Console.Error, null, CancellationToken.None);

    /// <param name="configure">Runs before the services register, so a test can set the connection strings and capture logs; the real run passes none.</param>
    public static async Task<int> RunAsync(
        string[] args, TextWriter output, TextWriter error, Action<IHostApplicationBuilder>? configure, CancellationToken cancellationToken)
    {
        var source = ValueOf(args, "--source");
        var check = args.Contains("--check", StringComparer.Ordinal);
        if (source is null)
        {
            await error.WriteLineAsync($"Usage: Identity.Api {Name} [--check] --source <directory>").ConfigureAwait(false);
            return 1;
        }

        try
        {
            // The same host as the service, without endpoints or Kestrel and without starting hosted services, so the outbox relay and
            // the sweepers stay off. The rows leave the outbox when the running identity service relays them (ADR-0002).
            var builder = WebApplication.CreateBuilder(args);
            configure?.Invoke(builder);
            builder.AddServiceDefaults();
            builder.AddIdentityInfrastructure();
            await using var app = builder.Build();

            await using var scope = app.Services.CreateAsyncScope();
            var dataset = Path.GetFullPath(source);
            var pattern = app.Configuration[PatternSetting];

            if (check)
            {
                var checkResult = await scope.ServiceProvider.GetRequiredService<CheckSeedShopsHandler>()
                    .HandleAsync(dataset, pattern, cancellationToken).ConfigureAwait(false);
                if (checkResult.IsStopped)
                {
                    SeedReportPrinter.PrintStopped(checkResult.Stopped, error);
                    return 1;
                }

                await output.WriteLineAsync($"Seed check · shops · dataset {dataset}: ready").ConfigureAwait(false);
                return 0;
            }

            if (app.Configuration.GetValue("Database:MigrateOnStartup", defaultValue: true))
            {
                await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            }

            var result = await scope.ServiceProvider.GetRequiredService<SeedShopsHandler>()
                .HandleAsync(dataset, pattern, cancellationToken).ConfigureAwait(false);
            if (result.IsStopped)
            {
                SeedReportPrinter.PrintStopped(result.Stopped, error);
                return 1;
            }

            SeedReportPrinter.Print(result.Report!, dataset, Guid.CreateVersion7(), output);
            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await error.WriteLineAsync($"Shop seed failed: {ex}").ConfigureAwait(false);
            return 1;
        }
    }

    private static string? ValueOf(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
