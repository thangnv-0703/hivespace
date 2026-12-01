using HiveSpace.BuildingBlocks.Abstractions;
using Identity.Application.Abstractions;

namespace Identity.Application.Features.Seed;

/// <summary>The shop step's counts. Each seller account is counted with its shop: they are added and skipped together (FEAT-039 §3.5).</summary>
public sealed record SeedShopCounts(int Added, int AlreadyThere, int Skipped)
{
    public int Total => Added + AlreadyThere + Skipped;
}

/// <summary>A skipped shop with every reason found at once (AC-039-3.3). The reasons never hold a password or the pattern.</summary>
public sealed record SeedSkippedShop(int Line, string? Key, string? Name, IReadOnlyList<Violation> Reasons);

public sealed record SeedShopReport(SeedShopCounts Counts, IReadOnlyList<SeedSkippedShop> Skipped);

/// <summary>
/// The outcome of step 1 or 3. <see cref="Stopped"/> lists why the run stopped before writing anything (exit 1); otherwise
/// <see cref="Report"/> is set (step 1 sets none).
/// </summary>
public sealed record SeedShopsResult(IReadOnlyList<SeedProblem> Stopped, SeedShopReport? Report)
{
    public bool IsStopped => Stopped.Count > 0;
}
