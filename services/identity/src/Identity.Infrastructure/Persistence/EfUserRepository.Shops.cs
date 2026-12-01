using Identity.Application.Abstractions;
using Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence;

internal sealed partial class EfUserRepository
{
    // Explicit: IUserRepository.FindByIdAsync(Guid) has the same parameters and returns a User.
    Task<Shop?> IShopStore.FindByIdAsync(Guid shopId, CancellationToken cancellationToken) =>
        db.Shops.FirstOrDefaultAsync(s => s.Id == shopId, cancellationToken);

    public Task<Shop?> FindByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken) =>
        db.Shops.FirstOrDefaultAsync(s => s.OwnerUserId == ownerUserId, cancellationToken);

    public Task<bool> NameExistsAsync(string normalizedName, CancellationToken cancellationToken) =>
        db.Shops.AnyAsync(s => s.NormalizedName == normalizedName, cancellationToken);

    public void Add(Shop shop) => db.Shops.Add(shop);
}
