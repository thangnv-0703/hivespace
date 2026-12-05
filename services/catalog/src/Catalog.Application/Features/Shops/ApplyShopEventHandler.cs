using Catalog.Application.Abstractions;
using Catalog.Domain.Shops;

namespace Catalog.Application.Features.Shops;

/// <summary>The fields of <c>ShopRegistered/v1</c> the snapshot keeps.</summary>
public sealed record ShopRegisteredFacts(Guid ShopId, Guid OwnerUserId, string Name, string SellerType);

/// <summary>The fields of <c>ShopChanged/v1</c> the snapshot keeps (FEAT-012 §3.5).</summary>
public sealed record ShopChangedFacts(Guid ShopId, Guid OwnerUserId, string Name, string SellerType, bool PickupAddressSet, bool PayoutSet, int Version);

/// <summary>
/// Projects Identity's shop events into the snapshot (FEAT-012 §5.3, D-2). Runs inside the inbox transaction; it does not save.
/// A duplicate or stale version leaves the snapshot as it is (TAC-012-5).
/// </summary>
public sealed class ApplyShopEventHandler(IShopSnapshotStore snapshots, TimeProvider clock)
{
    /// <summary>A new shop: version 1 with neither part, unless a snapshot already exists (a later change arrived first).</summary>
    public async Task ApplyAsync(ShopRegisteredFacts registered, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(registered);
        if (await snapshots.FindAsync(registered.ShopId, cancellationToken).ConfigureAwait(false) is null)
        {
            snapshots.Add(ShopSnapshot.Registered(registered.ShopId, registered.OwnerUserId, registered.Name, registered.SellerType, clock.GetUtcNow()));
        }
    }

    /// <summary>Upserts the snapshot when the version is higher than the one held.</summary>
    public async Task ApplyAsync(ShopChangedFacts changed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(changed);
        var now = clock.GetUtcNow();
        var snapshot = await snapshots.FindAsync(changed.ShopId, cancellationToken).ConfigureAwait(false);
        if (snapshot is null)
        {
            snapshots.Add(ShopSnapshot.FromChange(
                changed.ShopId, changed.OwnerUserId, changed.Name, changed.SellerType, changed.PickupAddressSet, changed.PayoutSet, changed.Version, now));
            return;
        }

        snapshot.Apply(changed.Version, changed.Name, changed.SellerType, changed.PickupAddressSet, changed.PayoutSet, now);
    }
}
