using Catalog.Application.Abstractions;
using Catalog.Domain.Shops;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

internal sealed class EfShopSnapshotStore(CatalogDbContext db) : IShopSnapshotStore
{
    public Task<ShopSnapshot?> FindByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken) =>
        db.ShopSnapshots.SingleOrDefaultAsync(s => s.OwnerUserId == ownerUserId, cancellationToken);

    public async Task<ShopSnapshot?> FindAsync(Guid shopId, CancellationToken cancellationToken) =>
        db.ShopSnapshots.Local.FirstOrDefault(s => s.ShopId == shopId)
        ?? await db.ShopSnapshots.SingleOrDefaultAsync(s => s.ShopId == shopId, cancellationToken).ConfigureAwait(false);

    public void Add(ShopSnapshot snapshot) => db.ShopSnapshots.Add(snapshot);
}
