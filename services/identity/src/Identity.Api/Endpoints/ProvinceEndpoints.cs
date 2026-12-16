using Identity.Application.Features.Shops;
using Identity.Domain;
using Microsoft.AspNetCore.Authorization;

namespace Identity.Api.Endpoints;

/// <summary>Public reference data: the 34 provinces and cities, ordered by code (FR-SHOP-014, FEAT-011 §3.2).</summary>
public static class ProvinceEndpoints
{
    public static IEndpointRouteBuilder MapProvinceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/provinces", () => Results.Ok(new { items = Province.All.Select(ProvinceView.From).ToArray() }))
            .AllowAnonymous()
            .WithName("listProvinces");
        return app;
    }
}
