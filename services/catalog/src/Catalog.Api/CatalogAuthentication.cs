using HiveSpace.BuildingBlocks.Errors;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace Catalog.Api;

/// <summary>
/// Catalog validates Identity's access token itself, by discovery and JWKS (FEAT-012 D-4, ADR-0019, architecture §8.1).
/// Identity issues no audience, so issuer, signature and lifetime are what is checked (§8).
/// </summary>
public static class CatalogAuthentication
{
    /// <summary>Authenticated with the Seller role (FR-ROLE-003).</summary>
    public const string SellerPolicy = "seller";

    public static WebApplicationBuilder AddCatalogAuthentication(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        // Set by the AppHost locally and by the deployment in the cloud; appsettings.json lists them empty.
        var issuer = Required(builder.Configuration["Auth:Issuer"], "Auth:Issuer (Identity's public issuer)");
        var metadata = Required(builder.Configuration["Auth:MetadataAddress"], "Auth:MetadataAddress (Identity's /.well-known/openid-configuration)");

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MetadataAddress = metadata;
            options.RequireHttpsMetadata = metadata.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            options.MapInboundClaims = false;
            options.TokenValidationParameters.ValidIssuers = [issuer.TrimEnd('/'), issuer.TrimEnd('/') + "/"];
            options.TokenValidationParameters.ValidateAudience = false;
            options.TokenValidationParameters.RoleClaimType = "role";
            options.TokenValidationParameters.NameClaimType = "sub";
        });

        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(SellerPolicy, policy => policy.RequireAuthenticatedUser().RequireRole("Seller"));
        builder.Services.AddApiErrors();
        return builder;
    }

    private static string Required(string? value, string name) =>
        string.IsNullOrWhiteSpace(value) ? throw new InvalidOperationException($"{name} is not set.") : value;
}
