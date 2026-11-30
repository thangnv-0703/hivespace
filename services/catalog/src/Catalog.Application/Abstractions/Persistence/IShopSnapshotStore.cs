using Catalog.Domain.Shops;

namespace Catalog.Application.Abstractions;

/// <summary>Catalog's shop snapshots (FEAT-012 D-2). Changes are saved by the caller's unit of work (the inbox transaction).</summary>
public interface IShopSnapshotStore
{
    /// <summary>The snapshot of the shop <paramref name="ownerUserId"/> owns; <c>null</c> when none arrived yet.</summary>
    Task<ShopSnapshot?> FindByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken);

    Task<ShopSnapshot?> FindAsync(Guid shopId, CancellationToken cancellationToken);

    void Add(ShopSnapshot snapshot);
}
