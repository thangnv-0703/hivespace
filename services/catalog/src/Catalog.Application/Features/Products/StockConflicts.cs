using Catalog.Application.Abstractions;
using HiveSpace.BuildingBlocks.Abstractions;

namespace Catalog.Application.Features.Products;

/// <summary>Turns Inventory's refusal into the response's failure (FEAT-013 §3.5, §3.6).</summary>
internal static class StockConflicts
{
    /// <summary>
    /// A retired variant means the stored product moved under the caller. Otherwise one detail per conflict: a removed
    /// variant is named by id, a kept one by the request field <paramref name="stockField"/> gives for it.
    /// </summary>
    public static Failure ToFailure(IReadOnlyList<StockConflict> conflicts, Func<Guid, string> stockField)
    {
        if (conflicts.Any(c => c.Kind == StockConflictKind.Retired))
        {
            return new Failure(ProductErrors.ProductChanged);
        }

        return new Failure(ProductErrors.StockReserved, [.. conflicts.Select(c =>
        {
            var args = new Dictionary<string, long> { ["reserved"] = c.Reserved };
            return c.Kind == StockConflictKind.HasReservations
                ? new Violation($"variants[{c.VariantId}]", ProductErrors.VariantHasReservations, args)
                : new Violation(stockField(c.VariantId), ProductErrors.StockBelowReserved, args);
        })]);
    }
}
