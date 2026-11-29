namespace Catalog.Api.Endpoints;

/// <summary>Seller-only product endpoints of <c>contracts/openapi/catalog.yaml</c> (FEAT-012 §3.1).</summary>
public static class SellerProductEndpoints
{
    public static IEndpointRouteBuilder MapSellerProductEndpoints(this IEndpointRouteBuilder app)
    {
        // STUB: FEAT-012 T9 replaces the body with CreateProductHandler. T8 needs the route and its policy for the 401/403 checks.
        app.MapPost("/v1/seller/products", () => Results.StatusCode(StatusCodes.Status501NotImplemented))
            .WithName("createProduct")
            .RequireAuthorization(CatalogAuthentication.SellerPolicy);

        return app;
    }
}
