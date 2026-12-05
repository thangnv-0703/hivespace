using Catalog.Application.Abstractions;
using Catalog.Domain.Products;
using HiveSpace.BuildingBlocks.Abstractions;

namespace Catalog.Application.Features.Products;

public sealed record VariantAvailabilityDto(Guid VariantId, string State, long? Remaining);

/// <summary><c>ProductAvailability</c> in catalog.yaml.</summary>
public sealed record ProductAvailabilityDto(IReadOnlyList<VariantAvailabilityDto> Items);

/// <summary>FR-CAT-014: live availability per variant, separate from the details so those show without it (D-1).</summary>
public sealed class GetProductAvailabilityHandler(IPublicProductReadStore products, IInventoryClient inventory)
{
    public async Task<Result<ProductAvailabilityDto>> HandleAsync(Guid productId, CancellationToken cancellationToken)
    {
        if (await products.FindActiveVariantIdsAsync(productId, cancellationToken).ConfigureAwait(false) is not { } variantIds)
        {
            return Result<ProductAvailabilityDto>.Fail(ErrorCodes.NotFound);
        }

        IReadOnlyDictionary<Guid, long> available;
        try
        {
            available = await inventory.GetAvailabilityAsync(variantIds, cancellationToken).ConfigureAwait(false);
        }
        catch (InventoryUnavailableException)
        {
            return Result<ProductAvailabilityDto>.Fail(ErrorCodes.DependencyUnavailable);
        }

        return Result<ProductAvailabilityDto>.Ok(new ProductAvailabilityDto([.. variantIds.Select(id =>
        {
            var availability = Availability.From(available.TryGetValue(id, out var quantity) ? quantity : null);
            return new VariantAvailabilityDto(id, Name(availability.State), availability.Remaining);
        })]));
    }

    private static string Name(AvailabilityState state) => state switch
    {
        AvailabilityState.InStock => "in_stock",
        AvailabilityState.LowStock => "low_stock",
        AvailabilityState.SoldOut => "sold_out",
        _ => "unknown",
    };
}
