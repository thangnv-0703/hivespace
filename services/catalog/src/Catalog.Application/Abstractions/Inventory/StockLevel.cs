namespace Catalog.Application.Abstractions;

/// <summary>A variant's stock as Inventory reports it; <paramref name="Available"/> is 0 once retired.</summary>
public sealed record StockLevel(Guid VariantId, long OnHand, long Reserved, long Available, bool Retired);
