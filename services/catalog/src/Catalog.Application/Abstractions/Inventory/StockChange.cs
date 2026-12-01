using Catalog.Domain.Products;

namespace Catalog.Application.Abstractions;

/// <summary>
/// New on-hand totals and variants to retire, applied all or nothing. Inventory applies one <paramref name="ChangeId"/>
/// once, so a retry is safe (FEAT-013 §3.7).
/// </summary>
public sealed record StockChange(Guid ChangeId, IReadOnlyList<VariantStockTarget> Targets, IReadOnlyList<Guid> Retire, string Reference);
