namespace Catalog.Application.Abstractions;

/// <summary>One category of the whole tree; <paramref name="ParentId"/> is null for a top-level one.</summary>
public sealed record CategoryTreeEntry(int Id, int? ParentId, string NameVi, string NameEn, int Position, string? ImageUrl);

/// <summary>The whole category tree, for the services that keep a copy (FEAT-018 §5.2).</summary>
public interface ICategoryTreeReader
{
    /// <summary>Every category, parents before children, siblings in file order.</summary>
    Task<IReadOnlyList<CategoryTreeEntry>> ListAllAsync(CancellationToken cancellationToken);
}
