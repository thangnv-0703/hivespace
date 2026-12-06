namespace Catalog.Domain.Products;

public enum AvailabilityState
{
    InStock,
    LowStock,
    SoldOut,
    Unknown,
}

/// <summary>What a buyer may know about a variant's stock (FR-CAT-014, BR-015-4): the quantity only when it is low.</summary>
public sealed record Availability(AvailabilityState State, long? Remaining)
{
    /// <summary>The largest quantity still shown as low stock.</summary>
    public const long LowStockThreshold = 10;

    /// <summary><paramref name="available"/> is null when Inventory has no record, which is not the same as sold out (BR-015-7).</summary>
    public static Availability From(long? available) => available switch
    {
        null => new(AvailabilityState.Unknown, null),
        <= 0 => new(AvailabilityState.SoldOut, null),
        <= LowStockThreshold => new(AvailabilityState.LowStock, available),
        _ => new(AvailabilityState.InStock, null),
    };
}
