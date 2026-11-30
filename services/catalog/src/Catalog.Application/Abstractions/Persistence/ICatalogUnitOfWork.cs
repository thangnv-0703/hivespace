namespace Catalog.Application.Abstractions;

/// <summary>
/// One Catalog transaction for a product create (FEAT-012 §3.1 steps 6–7): the shared category-tree lock, the reads, the
/// insert and the outbox rows commit together (ADR-0002), or nothing does.
/// </summary>
public interface ICatalogUnitOfWork
{
    /// <summary>
    /// Runs <paramref name="work"/> in a transaction and commits it unless it throws. A retry by the execution strategy
    /// starts the work again on a clean change tracker.
    /// </summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);

    /// <summary>
    /// Takes <c>pg_advisory_xact_lock_shared</c> on the category tree inside the open transaction, so a running load finishes
    /// first and no load starts until the commit (FEAT-014 D-7, D-13).
    /// </summary>
    Task LockCategoryTreeSharedAsync(CancellationToken cancellationToken);

    /// <summary>Saves the tracked changes. A second product with the same shop and key throws <see cref="DuplicateIdempotencyKeyException"/>.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>A concurrent create with the same shop and <c>Idempotency-Key</c> committed first (D-3).</summary>
public sealed class DuplicateIdempotencyKeyException(Exception inner)
    : Exception("A product with this shop and idempotency key already exists.", inner);
