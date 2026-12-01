namespace Catalog.Application.Abstractions;

/// <summary>
/// Holds the shared category-tree lock for a whole run, so a category load waits until the run ends and no leaf's rules change under
/// the rules the run has cached (FEAT-039 D-8, FEAT-014 D-7). Dispose the result to release it.
/// </summary>
public interface ICategoryTreeHold
{
    Task<IAsyncDisposable> HoldSharedAsync(CancellationToken cancellationToken);
}
