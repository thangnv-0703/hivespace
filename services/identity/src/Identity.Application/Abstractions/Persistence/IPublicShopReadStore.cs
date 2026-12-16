namespace Identity.Application.Abstractions;

/// <summary>What the public shop page may read: these fields and no others (BR-011-2, FEAT-011 §5.1).</summary>
public sealed record PublicShopData(Guid ShopId, string Name, string? Description, string SellerType, string? ProvinceCode, DateTimeOffset CreatedAt);

/// <summary>A read-only view of one shop's public profile. It never loads the contact, the rest of the address or the payout.</summary>
public interface IPublicShopReadStore
{
    Task<PublicShopData?> FindAsync(Guid shopId, CancellationToken cancellationToken);
}
