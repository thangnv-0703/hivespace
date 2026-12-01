using Catalog.Domain.Shops;
using HiveSpace.BuildingBlocks.Abstractions;

namespace Catalog.Application.Features.Products;

/// <summary>What a shop must have before it can offer a product (FR-SHOP-011), at create and at reactivation.</summary>
public static class ShopReadiness
{
    public const string NotReady = "catalog.shop_not_ready";

    /// <summary>One entry per missing part; no snapshot yet means neither part has arrived (FEAT-012 D-2).</summary>
    public static IReadOnlyList<Violation> Violations(ShopSnapshot? shop) =>
    [
        .. (shop?.MissingParts() ?? [ShopPart.PickupAddress, ShopPart.Payout]).Select(part => part == ShopPart.PickupAddress
            ? new Violation("shop.pickupAddress", "catalog.shop_pickup_address_missing")
            : new Violation("shop.payout", "catalog.shop_payout_missing")),
    ];
}
