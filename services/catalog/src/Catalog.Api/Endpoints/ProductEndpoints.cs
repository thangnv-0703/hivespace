using Catalog.Application.Features.Products;
using HiveSpace.BuildingBlocks.Abstractions;
using HiveSpace.BuildingBlocks.Errors;

namespace Catalog.Api.Endpoints;

/// <summary>The public product endpoints of <c>contracts/openapi/catalog.yaml</c> (FEAT-015 §3.1, §3.2).</summary>
public static class ProductEndpoints
{
    public static IEndpointRouteBuilder MapProductEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/products/{productId}", async (string productId, GetPublicProductHandler handler, CancellationToken ct) =>
                Results.Ok((await handler.HandleAsync(ProductId(productId), ct)).OrThrow()))
            .WithName("getProduct")
            .AllowAnonymous();

        app.MapGet("/v1/products/{productId}/availability", async (string productId, GetProductAvailabilityHandler handler, CancellationToken ct) =>
                Results.Ok((await handler.HandleAsync(ProductId(productId), ct)).OrThrow()))
            .WithName("getProductAvailability")
            .AllowAnonymous();

        return app;
    }

    /// <summary>A malformed id answers like an unknown one (BR-015-2).</summary>
    private static Guid ProductId(string value) =>
        Guid.TryParse(value, out var id) ? id : throw new ApiException(ErrorCodes.NotFound);
}
