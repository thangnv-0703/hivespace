namespace Catalog.Application.Abstractions;

public enum StockConflictKind
{
    /// <summary>The new on-hand total is below what is reserved.</summary>
    BelowReserved,

    /// <summary>A variant to retire has reserved stock.</summary>
    HasReservations,

    /// <summary>A variant to set is already retired.</summary>
    Retired,
}
