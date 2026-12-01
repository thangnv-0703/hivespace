using Identity.Application.Abstractions;

namespace Identity.Application.Features.Seed;

/// <summary>
/// Step 1 (FEAT-039 §3.1): reads <c>shops.json</c> and the password setting and writes nothing. It stops when the dataset cannot be read
/// (AC-039-1.8) or the pattern is missing or has no placeholder (AC-039-4.5).
/// </summary>
public sealed class CheckSeedShopsHandler(ISeedShopReader reader)
{
    public async Task<SeedShopsResult> HandleAsync(string datasetPath, string? rawPattern, CancellationToken cancellationToken)
    {
        var (_, _, stopped) = await SeedShopPreflight.RunAsync(reader, datasetPath, rawPattern, cancellationToken).ConfigureAwait(false);
        return new SeedShopsResult(stopped, null);
    }
}

/// <summary>The checks that steps 1 and 3 share, so step 3 cannot start on a dataset step 1 would refuse.</summary>
internal static class SeedShopPreflight
{
    public static async Task<(SeedShopFile File, SeedPasswordPattern? Pattern, IReadOnlyList<SeedProblem> Stopped)> RunAsync(
        ISeedShopReader reader, string datasetPath, string? rawPattern, CancellationToken cancellationToken)
    {
        var file = await reader.ReadAsync(datasetPath, cancellationToken).ConfigureAwait(false);
        var stopped = new List<SeedProblem>(file.Problems);
        var (pattern, code) = SeedPasswordPattern.Parse(rawPattern);
        if (code is not null)
        {
            stopped.Add(new SeedProblem(
                code,
                null,
                null,
                code == SeedPasswordPattern.MissingCode
                    ? "Seed:PasswordPattern is not set. Write it to .local/dev-secrets/seed-password-pattern.txt."
                    : "Seed:PasswordPattern has no {name} or {ascii} placeholder."));
        }

        return (file, pattern, stopped);
    }
}
