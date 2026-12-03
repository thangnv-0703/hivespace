namespace Identity.Application.Abstractions;

/// <summary>Reads the shops of a catalog-seed dataset (<c>shops.json</c>, FEAT-039 §3.2). It keeps each entry's line, never judges its values.</summary>
public interface ISeedShopReader
{
    /// <summary>Entries and problems; a problem that makes the file unreadable stops the run before anything is written (AC-039-1.8).</summary>
    Task<SeedShopFile> ReadAsync(string datasetPath, CancellationToken cancellationToken);
}
