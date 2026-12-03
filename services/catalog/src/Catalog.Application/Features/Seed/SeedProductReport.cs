using Catalog.Application.Abstractions;

namespace Catalog.Application.Features.Seed;

/// <summary>Added, already there and skipped, for products or for variants (FEAT-039 §3.5).</summary>
public sealed record SeedCount(int Added, int AlreadyThere, int Skipped)
{
    public int Total => Added + AlreadyThere + Skipped;
}

/// <summary>
/// One reason an entry was skipped: a product-rule or <c>seed.*</c> code at a field, with the numbers its message names and, for an
/// attribute, its Vietnamese name (AC-039-3.2). Never a value the seller typed beyond what the rule names.
/// </summary>
public sealed record SeedReason(string Field, string Code, IReadOnlyDictionary<string, long>? Args = null, string? Detail = null);

/// <summary>A skipped product with every reason found at once (AC-039-3.3), named by key, title, line and shop key.</summary>
public sealed record SeedSkippedProduct(int Line, Guid? Key, string? Title, string? ShopKey, IReadOnlyList<SeedReason> Reasons);

public sealed record SeedProductReport(SeedCount Products, SeedCount Variants, IReadOnlyList<SeedSkippedProduct> Skipped);

/// <summary>The outcome of step 4: <see cref="Stopped"/> lists why the dataset cannot be read (exit 1, nothing written); otherwise <see cref="Report"/>.</summary>
public sealed record SeedProductsResult(IReadOnlyList<SeedProblem> Stopped, SeedProductReport? Report)
{
    public bool IsStopped => Stopped.Count > 0;
}

/// <summary>How long step 4 waits for Identity's shop events to reach Catalog (D-9): the poll, the idle limit and the cap.</summary>
public sealed record SeedProductsOptions(TimeSpan PollInterval, TimeSpan ShopWaitIdle, TimeSpan ShopWaitMax)
{
    public static SeedProductsOptions Default { get; } = new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(300));
}
