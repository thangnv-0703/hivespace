using Catalog.Application.Abstractions;
using Catalog.Application.Features.Categories;

namespace Catalog.Application.Features.Seed;

/// <summary>
/// The outcome of step 2. <see cref="Stopped"/> lists why the dataset cannot be read (exit 1, nothing loaded); otherwise
/// <see cref="Report"/> is FEAT-014's report, whose <see cref="LoadOutcome.Refused"/> is exit 2.
/// </summary>
public sealed record SeedCategoriesResult(IReadOnlyList<SeedProblem> Stopped, LoadReport? Report)
{
    public bool IsStopped => Stopped.Count > 0;
}

/// <summary>
/// Step 2 of the catalog seed (FEAT-039 §3.1): reads every file of the dataset in full and stops if any cannot be read, so nothing is loaded
/// from a broken dataset (AC-039-1.8); then runs FEAT-014's category load on the owner's file. A refused load ends the whole seed before any
/// shop or product exists (AC-039-1.9).
/// </summary>
public sealed class SeedCategoriesHandler(ISeedDatasetReader reader, LoadCategoryTreeHandler load)
{
    public async Task<SeedCategoriesResult> HandleAsync(string datasetPath, string categoriesPath, CancellationToken cancellationToken)
    {
        var problems = await reader.CheckAsync(datasetPath, cancellationToken).ConfigureAwait(false);
        if (problems.Count > 0)
        {
            return new SeedCategoriesResult(problems, null);
        }

        return new SeedCategoriesResult([], await load.HandleAsync(categoriesPath, cancellationToken).ConfigureAwait(false));
    }
}
