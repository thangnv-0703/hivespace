using Identity.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence;

/// <summary>One projection of exactly the public columns, so a private column is never read (BR-011-2, TAC-011-1).</summary>
internal sealed class EfPublicShopReadStore(IdentityDbContext db) : IPublicShopReadStore
{
    public Task<PublicShopData?> FindAsync(Guid shopId, CancellationToken cancellationToken) =>
        db.Shops
            .AsNoTracking()
            .Where(s => s.Id == shopId)
            .Select(s => new PublicShopData(
                s.Id, s.Name, s.Description, s.SellerType, s.PickupAddress == null ? null : s.PickupAddress.ProvinceCode, s.CreatedAt))
            .FirstOrDefaultAsync(cancellationToken);
}
