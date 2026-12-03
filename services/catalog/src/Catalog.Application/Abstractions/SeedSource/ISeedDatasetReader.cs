namespace Catalog.Application.Abstractions;

/// <summary>
/// Reads a catalog-seed dataset (FEAT-039 §3.2): <c>shops.json</c> and <c>products.jsonl</c>. Products are streamed line by line, so memory does not
/// grow with the dataset (TAC-039-3).
/// </summary>
public interface ISeedDatasetReader
{
    /// <summary>Reads every file in full and lists what makes the dataset unreadable, each with its file and line (AC-039-1.8). Empty means readable.</summary>
    Task<IReadOnlyList<SeedProblem>> CheckAsync(string datasetPath, CancellationToken cancellationToken);

    /// <summary>The dataset's shop ids with their keys (the key is null when the entry has none), in file order.</summary>
    Task<IReadOnlyDictionary<Guid, string?>> ReadShopsAsync(string datasetPath, CancellationToken cancellationToken);

    /// <summary>The products in file order. An entry the format cannot hold comes back with its <see cref="SeedProductEntry.InvalidFields"/>, never throws.</summary>
    IAsyncEnumerable<SeedProductEntry> ReadProductsAsync(string datasetPath, CancellationToken cancellationToken);
}
