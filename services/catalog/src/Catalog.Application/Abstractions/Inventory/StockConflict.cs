namespace Catalog.Application.Abstractions;

/// <summary>Why one variant could not be changed, with its reserved quantity.</summary>
public sealed record StockConflict(Guid VariantId, StockConflictKind Kind, long Reserved);
