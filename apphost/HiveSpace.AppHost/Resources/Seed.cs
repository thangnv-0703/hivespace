using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using Microsoft.Extensions.DependencyInjection;

namespace HiveSpace.AppHost.Resources;

/// <summary>
/// The catalog seed (FEAT-039 §3.1, §5.4): four operator steps and one dashboard command that runs them in order. Each step is a subcommand of its
/// own service (Identity seeds accounts and shops, Catalog seeds categories and products), started by hand, with its report in its console log.
/// None gets a messaging reference: the running services relay the outbox (as FEAT-014 D-3). All four stay out of the deployed profile.
/// </summary>
internal static class SeedExtensions
{
    public const string DatasetSetting = "Seed:Dataset";

    /// <summary>The category tree directory step 2 loads; the default is <c>data/category-tree</c>. The system test points it at a refused tree.</summary>
    public const string CategoryTreeSetting = "Seed:CategoryTree";

    /// <summary>Overrides <c>.local/dev-secrets/seed-password-pattern.txt</c>; the system test sets a test pattern (or an empty one) here.</summary>
    public const string PatternSetting = "Seed:PasswordPattern";

    private const string Command = "seed-catalog";

    /// <summary>The steps in the order the command runs them (§3.1).</summary>
    private static readonly string[] Steps = ["seed-1-check", "seed-2-categories", "seed-3-shops", "seed-4-products"];

    private static readonly SemaphoreSlim OneRun = new(1, 1);

    public static void AddSeed(this IDistributedApplicationBuilder builder, DotnetResources dotnet)
    {
        var repo = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));
        var configuration = builder.Configuration;

        // Read when a step starts, not when the AppHost builds, so the system test can point one running stack at several datasets and patterns.
        // An operator changes both in the AppHost configuration and restarts, as README.md says. A configured pattern (even an empty one) wins over the file.
        string Dataset() => ResolveDataset(configuration[DatasetSetting], repo);
        string Pattern() => configuration[PatternSetting] ?? DevSecrets.LoadSeedPasswordPattern(builder.AppHostDirectory);
        string Categories() => Path.GetFullPath(configuration[CategoryTreeSetting] ?? Path.Combine("data", "category-tree"), repo);

        IResourceBuilder<DotnetProjectResource> IdentityStep(string name, params string[] args) =>
            builder.AddDotnetProject(name, "../../services/identity/src/Identity.Api/Identity.Api.csproj", o => o.ExcludeLaunchProfile = true)
                .WithArgs(context =>
                {
                    foreach (var arg in args)
                    {
                        context.Args.Add(arg);
                    }

                    context.Args.Add("--source");
                    context.Args.Add(Dataset());
                })
                .WithEnvironment("Identity__BankEncryption__ActiveKeyId", "v1")
                .WithEnvironment("Identity__BankEncryption__Keys__v1", dotnet.IdentitySecrets.BankEncryptionKeyV1)
                .WithEnvironment(context =>
                {
                    // Read now, not at startup (Aspire caches parameter values). No value leaves the setting out and step 1 stops (AC-039-4.5).
                    // Local only: the deployed profile excludes the step, and the value is shown nowhere but this resource's own settings.
                    if (Pattern() is { Length: > 0 } pattern)
                    {
                        context.EnvironmentVariables["Seed__PasswordPattern"] = pattern;
                    }
                })
                .WithReference(dotnet.IdentityDb)
                .WaitFor(dotnet.Identity)
                .WithExplicitStart()
                .ExcludeFromManifest();

        IResourceBuilder<DotnetProjectResource> CatalogStep(string name, params string[] args) =>
            builder.AddDotnetProject(name, "../../services/catalog/src/Catalog.Api/Catalog.Api.csproj", o => o.ExcludeLaunchProfile = true)
                .WithArgs(context =>
                {
                    foreach (var arg in args)
                    {
                        context.Args.Add(arg);
                    }

                    context.Args.Add("--source");
                    context.Args.Add(Dataset());
                    if (name == Steps[1])
                    {
                        context.Args.Add("--categories");
                        context.Args.Add(Categories());
                    }
                })
                .WithReference(dotnet.CatalogDb)
                .WaitFor(dotnet.Catalog)
                .WithExplicitStart()
                .ExcludeFromManifest();

        IdentityStep(Steps[0], "seed-shops", "--check");
        CatalogStep(Steps[1], "seed-categories");
        IdentityStep(Steps[2], "seed-shops");
        CatalogStep(Steps[3], "seed-products");

        dotnet.Catalog.WithCommand(
            Command,
            "Seed catalog",
            RunAsync,
            new CommandOptions
            {
                Description = "Runs the four seed steps in order: check, categories, shops, products. Reports are in each step's console log.",
                IconName = "DatabaseArrowUp",
            });
    }

    /// <summary><c>sample</c> (the default) is the committed set; anything else is a directory, relative paths against the repo root (§5.4).</summary>
    internal static string ResolveDataset(string? setting, string repo)
    {
        var value = string.IsNullOrWhiteSpace(setting) ? "sample" : setting.Trim();
        return value == "sample"
            ? Path.Combine(repo, "data", "catalog-seed", "sample")
            : Path.GetFullPath(value, repo);
    }

    private static async Task<ExecuteCommandResult> RunAsync(ExecuteCommandContext context)
    {
        var notifications = context.Services.GetRequiredService<ResourceNotificationService>();
        var commands = context.Services.GetRequiredService<ResourceCommandService>();

        if (!await OneRun.WaitAsync(0, context.CancellationToken).ConfigureAwait(false))
        {
            return CommandResults.Failure("A seed run is already in progress.");
        }

        try
        {
            if (Steps.FirstOrDefault(s => IsRunning(notifications, s)) is { } running)
            {
                return CommandResults.Failure($"{running} is still running: wait for it to finish.");
            }

            foreach (var step in Steps)
            {
                var exit = await RunStepAsync(step, notifications, commands, context.CancellationToken).ConfigureAwait(false);
                if (exit != 0)
                {
                    return CommandResults.Failure($"{step} exited {exit}: see its console log.");
                }
            }

            return CommandResults.Success("Seed finished: reports in seed-3-shops and seed-4-products.");
        }
        finally
        {
            OneRun.Release();
        }
    }

    private static bool IsRunning(ResourceNotificationService notifications, string step) =>
        notifications.TryGetCurrentState(step, out var current)
        && current.Snapshot.State?.Text is { } state
        && (state == KnownResourceStates.Starting || state == KnownResourceStates.Running || state == KnownResourceStates.Stopping
            || state == KnownResourceStates.Waiting);

    /// <summary>Starts the step and waits for it to finish; a step that ran before still shows its old end state, so the end counts only after the step was seen active.</summary>
    private static async Task<int> RunStepAsync(
        string step, ResourceNotificationService notifications, ResourceCommandService commands, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var subscribed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = Task.Run(
            async () =>
            {
                var active = false;
                await foreach (var change in notifications.WatchAsync(linked.Token).ConfigureAwait(false))
                {
                    subscribed.TrySetResult();
                    if (change.Resource.Name != step || change.Snapshot.State?.Text is not { } state)
                    {
                        continue;
                    }

                    if (KnownResourceStates.TerminalStates.Contains(state))
                    {
                        if (active)
                        {
                            return state == KnownResourceStates.FailedToStart ? -1 : change.Snapshot.ExitCode ?? -1;
                        }
                    }
                    else if (state != KnownResourceStates.NotStarted)
                    {
                        active = true;
                    }
                }

                return -1;
            },
            linked.Token);

        // The watch replays every resource's latest state first; start the step only once it is listening.
        await Task.WhenAny(subscribed.Task, Task.Delay(TimeSpan.FromSeconds(10), cancellationToken)).ConfigureAwait(false);
        var started = await commands.ExecuteCommandAsync(step, "resource-start", cancellationToken).ConfigureAwait(false);
        if (!started.Success)
        {
            await linked.CancelAsync().ConfigureAwait(false);
            return -1;
        }

        var exit = await finished.ConfigureAwait(false);
        await linked.CancelAsync().ConfigureAwait(false);
        return exit;
    }
}
