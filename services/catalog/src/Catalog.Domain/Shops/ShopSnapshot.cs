namespace Catalog.Domain.Shops;

/// <summary>A readiness part a shop must have before it lists products (FR-SHOP-011, BR-012-2).</summary>
public enum ShopPart
{
    PickupAddress,
    Payout,
}

/// <summary>
/// Catalog's copy of a shop, projected from Identity's <c>ShopRegistered</c> and <c>ShopChanged</c> (architecture §5.2,
/// FEAT-012 D-2). It answers which shop a seller owns and whether it is ready to sell.
/// </summary>
public sealed class ShopSnapshot
{
    private ShopSnapshot()
    {
        Name = string.Empty;
        SellerType = string.Empty;
    }

    public Guid ShopId { get; private set; }

    public Guid OwnerUserId { get; private set; }

    public string Name { get; private set; }

    /// <summary><c>individual</c> or <c>business</c>, as Identity sends it; buyers see it with the name (BR-015-8).</summary>
    public string SellerType { get; private set; }

    public bool PickupAddressSet { get; private set; }

    public bool PayoutSet { get; private set; }

    /// <summary>The producer's version: 1 from <c>ShopRegistered</c>, then the <c>version</c> of <c>ShopChanged</c>.</summary>
    public int Version { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>A just-registered shop: version 1, neither part set.</summary>
    public static ShopSnapshot Registered(Guid shopId, Guid ownerUserId, string name, string sellerType, DateTimeOffset now) =>
        new() { ShopId = shopId, OwnerUserId = ownerUserId, Name = name, SellerType = sellerType, Version = 1, UpdatedAt = now };

    /// <summary>A snapshot first seen through a <c>ShopChanged</c>, before its <c>ShopRegistered</c> was applied.</summary>
    public static ShopSnapshot FromChange(Guid shopId, Guid ownerUserId, string name, string sellerType, bool pickupAddressSet, bool payoutSet, int version, DateTimeOffset now) =>
        new()
        {
            ShopId = shopId,
            OwnerUserId = ownerUserId,
            Name = name,
            SellerType = sellerType,
            PickupAddressSet = pickupAddressSet,
            PayoutSet = payoutSet,
            Version = version,
            UpdatedAt = now,
        };

    /// <summary>
    /// Applies a <c>ShopChanged</c>. A version not higher than the one held is ignored (a duplicate or stale delivery,
    /// NFR-REL-005); returns whether it was applied.
    /// </summary>
    public bool Apply(int version, string name, string sellerType, bool pickupAddressSet, bool payoutSet, DateTimeOffset now)
    {
        if (version <= Version)
        {
            return false;
        }

        Version = version;
        Name = name;
        SellerType = sellerType;
        PickupAddressSet = pickupAddressSet;
        PayoutSet = payoutSet;
        UpdatedAt = now;
        return true;
    }

    /// <summary>The parts still missing, address first; empty when the shop is ready (BR-012-2).</summary>
    public IReadOnlyList<ShopPart> MissingParts()
    {
        var missing = new List<ShopPart>(2);
        if (!PickupAddressSet)
        {
            missing.Add(ShopPart.PickupAddress);
        }

        if (!PayoutSet)
        {
            missing.Add(ShopPart.Payout);
        }

        return missing;
    }
}
