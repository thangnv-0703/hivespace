using Catalog.Domain.Shops;

namespace Catalog.Application.Abstractions;

/// <summary>
/// Fresh, untracked reads of shop snapshots, for the seed's wait for Identity's events (FEAT-039 D-9). The tracked read of
/// <see cref="IShopSnapshotStore"/> would keep returning the snapshot it saw first.
/// </summary>
public interface ISeedShopSnapshots
{
    /// <summary>The snapshots that exist among <paramref name="shopIds"/>; a shop whose events have not arrived is missing from the result.</summary>
    Task<IReadOnlyDictionary<Guid, ShopSnapshot>> FindManyAsync(IReadOnlyCollection<Guid> shopIds, CancellationToken cancellationToken);
}
