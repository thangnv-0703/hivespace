namespace Catalog.Application.Abstractions;

/// <summary>Inventory refused a stock change and applied nothing.</summary>
public sealed class InventoryConflictException(IReadOnlyList<StockConflict> conflicts)
    : Exception("Inventory refused the stock change.")
{
    public IReadOnlyList<StockConflict> Conflicts { get; } = conflicts;
}
