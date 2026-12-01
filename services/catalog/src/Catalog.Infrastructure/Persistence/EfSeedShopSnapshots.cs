using Catalog.Application.Abstractions;
using Catalog.Domain.Shops;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

/// <summary>Reads the shop snapshots untracked, so every poll of the seed's wait sees what the inbox consumer has committed since.</summary>
internal sealed class EfSeedShopSnapshots(CatalogDbContext db) : ISeedShopSnapshots
{
    public async Task<IReadOnlyDictionary<Guid, ShopSnapshot>> FindManyAsync(IReadOnlyCollection<Guid> shopIds, CancellationToken cancellationToken) =>
        (await db.ShopSnapshots.AsNoTracking().Where(s => shopIds.Contains(s.ShopId)).ToListAsync(cancellationToken).ConfigureAwait(false))
        .ToDictionary(s => s.ShopId);
}
