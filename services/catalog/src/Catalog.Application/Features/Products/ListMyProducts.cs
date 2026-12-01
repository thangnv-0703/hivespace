using System.Globalization;
using Catalog.Application.Abstractions;
using Catalog.Application.Features.Categories;
using Catalog.Domain.Categories;
using Catalog.Domain.Products;
using HiveSpace.BuildingBlocks.Abstractions;

namespace Catalog.Application.Features.Products;

/// <summary>The query as sent, so a bad value is a field error (FEAT-013 §3.2).</summary>
public sealed record ListMyProductsQuery(Guid UserId, string? Page, string? Search, string? Status);

public sealed record PriceRangeDto(MoneyData Min, MoneyData Max);

/// <summary><paramref name="AvailableStock"/> is <c>null</c> when it is not known for every live variant.</summary>
public sealed record ProductSummaryDto(
    Guid ProductId,
    int Version,
    string Title,
    CategoryRefDto Category,
    string Status,
    PriceRangeDto PriceRange,
    int VariantCount,
    long? AvailableStock,
    DateTimeOffset UpdatedAt);

public sealed record PageMetaDto(int Page, int PageSize, int Total);

public sealed record ProductSummaryPageDto(IReadOnlyList<ProductSummaryDto> Items, PageMetaDto Page);

/// <summary>
/// FR-CAT-017: the seller's own products, 20 a page, with price range and available stock. Only the Out of stock filter
/// needs Inventory to answer (FEAT-013 D-7).
/// </summary>
public sealed class ListMyProductsHandler(IShopSnapshotStore shops, IProductReadStore products, IInventoryClient inventory)
{
    public const int MaxSearchLength = 120;
    private const string OutOfStock = "out_of_stock";

    public async Task<Result<ProductSummaryPageDto>> HandleAsync(ListMyProductsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await shops.FindByOwnerAsync(query.UserId, cancellationToken).ConfigureAwait(false) is not { } shop)
        {
            return Result<ProductSummaryPageDto>.Fail(ErrorCodes.NotFound);
        }

        var errors = new List<Violation>();
        var page = 1;
        if (query.Page is not null && (!int.TryParse(query.Page, NumberStyles.None, CultureInfo.InvariantCulture, out page) || page < 1))
        {
            errors.Add(new Violation("page", "catalog.page_invalid"));
        }

        var search = NameCleaner.Clean(query.Search);
        if (search is not null && TextCleaner.CodePoints(search) > MaxSearchLength)
        {
            errors.Add(new Violation("q", "catalog.search_too_long", new Dictionary<string, long> { ["max"] = MaxSearchLength }));
        }

        if (query.Status is not (null or "all" or "active" or "inactive" or OutOfStock))
        {
            errors.Add(new Violation("status", "catalog.product_filter_invalid"));
        }

        if (errors.Count > 0)
        {
            return Result<ProductSummaryPageDto>.Fail(ErrorCodes.ValidationFailed, errors);
        }

        IReadOnlyDictionary<Guid, StockLevel>? stock = null;
        IReadOnlyList<Guid>? onlyIds = null;
        if (query.Status == OutOfStock)
        {
            // Inventory owns stock, so the whole matching shop is asked before paging.
            var candidates = await products.LiveVariantIdsAsync(shop.ShopId, search, cancellationToken).ConfigureAwait(false);
            try
            {
                stock = await inventory.GetStockAsync([.. candidates.SelectMany(c => c.VariantIds)], cancellationToken).ConfigureAwait(false);
            }
            catch (InventoryUnavailableException)
            {
                return Result<ProductSummaryPageDto>.Fail(ErrorCodes.DependencyUnavailable);
            }

            // A variant without a stock record is unknown, not sold out.
            onlyIds = [.. candidates.Where(c => c.VariantIds.All(id => stock.TryGetValue(id, out var s) && s.Available == 0)).Select(c => c.ProductId)];
        }

        ProductStatus? status = query.Status switch
        {
            "active" => ProductStatus.Active,
            "inactive" => ProductStatus.Inactive,
            _ => null,
        };
        var result = await products.ListAsync(shop.ShopId, new ProductListQuery(page, search, status, onlyIds), cancellationToken).ConfigureAwait(false);

        if (stock is null && result.Items.Count > 0)
        {
            try
            {
                stock = await inventory.GetStockAsync([.. result.Items.SelectMany(r => r.LiveVariantIds)], cancellationToken).ConfigureAwait(false);
            }
            catch (InventoryUnavailableException)
            {
                // The list still opens, with unknown stock.
            }
        }

        return Result<ProductSummaryPageDto>.Ok(new ProductSummaryPageDto(
            [.. result.Items.Select(r => Summary(r, stock))],
            new PageMetaDto(page, IProductReadStore.PageSize, result.Total)));
    }

    private static ProductSummaryDto Summary(ProductListRow row, IReadOnlyDictionary<Guid, StockLevel>? stock)
    {
        var known = stock is not null && row.LiveVariantIds.All(stock.ContainsKey);
        return new ProductSummaryDto(
            row.ProductId,
            row.Version,
            row.Title,
            new CategoryRefDto(row.CategoryId, LocalizedText.From(row.CategoryName)),
            ProductMapping.Status(row.Status),
            new PriceRangeDto(new MoneyData(row.MinPrice, row.Currency), new MoneyData(row.MaxPrice, row.Currency)),
            row.LiveVariantIds.Count,
            known ? row.LiveVariantIds.Sum(id => stock![id].Available) : null,
            row.UpdatedAt);
    }
}
