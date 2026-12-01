namespace Catalog.Application.Features.Products;

/// <summary>The conflict codes of FEAT-013 §3.3 and §3.5.</summary>
public static class ProductErrors
{
    public const string ProductChanged = "catalog.product_changed";
    public const string StockReserved = "catalog.stock_reserved";
    public const string VariantHasReservations = "catalog.variant_has_reservations";
    public const string StockBelowReserved = "catalog.stock_below_reserved";
}
