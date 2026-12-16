using HiveSpace.BuildingBlocks.Abstractions;
using Identity.Application.Abstractions;
using Identity.Domain;

namespace Identity.Application.Features.Shops;

/// <summary>The <c>PublicShop</c> schema of <c>identity.yaml</c> (FR-SHOP-009): the same answer for everyone, no private field.</summary>
public sealed record PublicShopView(Guid ShopId, string Name, string? Description, string SellerType, ProvinceView? Province, DateTimeOffset JoinedAt);

public sealed record ProvinceView(string Code, ProvinceNameView Name)
{
    public static ProvinceView From(Province province) => new(province.Code, new ProvinceNameView(province.Vi, province.En));
}

public sealed record ProvinceNameView(string Vi, string En);

/// <summary>UC-030: an unknown shop is <c>common.not_found</c>. A shop without a pickup address has no province (BR-011-11).</summary>
public sealed class GetPublicShopHandler(IPublicShopReadStore shops)
{
    public async Task<Result<PublicShopView>> HandleAsync(Guid shopId, CancellationToken cancellationToken)
    {
        var data = await shops.FindAsync(shopId, cancellationToken).ConfigureAwait(false);
        if (data is null)
        {
            return Result<PublicShopView>.Fail(ErrorCodes.NotFound);
        }

        var province = Province.Find(data.ProvinceCode);
        return Result<PublicShopView>.Ok(new PublicShopView(
            data.ShopId, data.Name, data.Description, data.SellerType, province is null ? null : ProvinceView.From(province), data.CreatedAt));
    }
}
