namespace Catalog.Application.Abstractions;

/// <summary>Port to the Inventory service (gRPC, architecture §5.3).</summary>
public interface IInventoryClient
{
    /// <summary>Skeleton probe: proves the Catalog → Inventory gRPC call. Replaced by real availability in FEAT-015.</summary>
    Task<string> ProbeAsync(CancellationToken cancellationToken);

    /// <summary>The stock of the variants by id; one without a stock record is left out.</summary>
    /// <exception cref="InventoryUnavailableException">Inventory could not answer.</exception>
    Task<IReadOnlyDictionary<Guid, StockLevel>> GetStockAsync(IReadOnlyList<Guid> variantIds, CancellationToken cancellationToken);

    /// <summary>Applies the change and returns the stock of every target and retired variant.</summary>
    /// <exception cref="InventoryConflictException">Nothing was applied.</exception>
    /// <exception cref="InventoryUnavailableException">Inventory could not answer; the change may or may not be applied.</exception>
    Task<IReadOnlyList<StockLevel>> ApplyStockChangesAsync(StockChange change, CancellationToken cancellationToken);
}
