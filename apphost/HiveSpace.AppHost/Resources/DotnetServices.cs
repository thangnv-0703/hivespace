using Aspire.Hosting.Dotnet;

namespace HiveSpace.AppHost.Resources;

internal sealed record DotnetResources(
    IResourceBuilder<DotnetProjectResource> Catalog,
    IResourceBuilder<DotnetProjectResource> Identity,
    IdentitySecrets IdentitySecrets,
    IResourceBuilder<PostgresDatabaseResource> CatalogDb,
    IResourceBuilder<PostgresDatabaseResource> IdentityDb,
    IReadOnlyList<IResourceBuilder<DotnetProjectResource>> Others);

internal static class DotnetServicesExtensions
{
    /// <summary>The browser-facing storefront origin on the gateway. Identity's issuer and the storefront client's URIs are built from it (FEAT-001 D-7).</summary>
    public const string PublicOrigin = "http://localhost:5080";

    /// <summary>The seller centre's own host on the same gateway port; browsers resolve *.localhost to loopback (ADR-0027).</summary>
    public const string SellerOrigin = "http://seller.localhost:5080";

    /// <summary>The platform's return window in days (FR-CAT-015, FEAT-015 D-6). FEAT-028 passes the same value to Order.</summary>
    private const int ReturnWindowDays = 7;

    /// <summary>The per-client settings both Identity and the gateway read (Identity:Clients:*, ADR-0027).</summary>
    public static IResourceBuilder<T> WithOidcClients<T>(this IResourceBuilder<T> resource, IdentitySecrets secrets)
        where T : IResourceWithEnvironment =>
        resource
            .WithEnvironment("Identity__Clients__Storefront__BaseUrl", PublicOrigin)
            .WithEnvironment("Identity__Clients__Storefront__ClientSecret", secrets.StorefrontClientSecret)
            .WithEnvironment("Identity__Clients__Seller__BaseUrl", SellerOrigin)
            .WithEnvironment("Identity__Clients__Seller__ClientSecret", secrets.SellerClientSecret);

    /// <summary>The fake IdP's fixed local port; E2E steps reach its <c>/__fake/next</c> control endpoint there (FEAT-004 T9).</summary>
    public const int FakeIdpPort = 5090;

    /// <summary>
    /// Google sign-in (FEAT-004 §5.6, D-7): a real test client when <c>.local/dev-secrets/google.json</c> exists, otherwise the fake
    /// IdP from <c>tools/fake-idp</c> on <see cref="FakeIdpPort"/>. Identity does not wait for it: Google being down must never
    /// block password sign-in (FR-AUTH-023).
    /// </summary>
    private static void WithGoogle(this IResourceBuilder<DotnetProjectResource> identity, IDistributedApplicationBuilder builder, GoogleClient google)
    {
        var authority = google.Authority;
        if (!google.Real)
        {
            authority = $"http://localhost:{FakeIdpPort}";
            builder.AddDotnetProject("fake-idp", "../../tools/fake-idp/src/FakeIdp/FakeIdp.csproj", o => o.ExcludeLaunchProfile = true)
                .WithHttpEndpoint(port: FakeIdpPort)
                .WithHttpHealthCheck("/health")
                .WithEnvironment("FakeIdp__ClientId", google.ClientId)
                .WithEnvironment("FakeIdp__ClientSecret", google.ClientSecret)
                .WithEnvironment("FakeIdp__RedirectUris__0", PublicOrigin + "/connect/external/google/callback");
        }

        identity
            .WithEnvironment("Identity__Google__ClientId", google.ClientId)
            .WithEnvironment("Identity__Google__ClientSecret", google.ClientSecret)
            .WithEnvironment("Identity__Google__Authority", authority);
    }

    /// <summary>
    /// A second endpoint named grpc, HTTP/2 only without TLS (h2c), for internal callers (FEAT-018 D-10, ADR-0019). Naming any
    /// Kestrel endpoint replaces ASPNETCORE_URLS, so the HTTP one is named too.
    /// </summary>
    private static void WithGrpcEndpoint(this IResourceBuilder<DotnetProjectResource> service)
    {
        service.WithHttpEndpoint(name: "grpc");
        var http = service.GetEndpoint("http");
        var grpc = service.GetEndpoint("grpc");
        service
            .WithEnvironment("Kestrel__Endpoints__Http__Url", ReferenceExpression.Create($"http://localhost:{http.Property(EndpointProperty.TargetPort)}"))
            .WithEnvironment("Kestrel__Endpoints__Grpc__Url", ReferenceExpression.Create($"http://localhost:{grpc.Property(EndpointProperty.TargetPort)}"))
            .WithEnvironment("Kestrel__Endpoints__Grpc__Protocols", "Http2");
    }

    /// <summary>.NET services (ADR-0001, ADR-0020). Each gets its own database; none reads another's (ADR-0018).</summary>
    public static DotnetResources AddDotnetServices(this IDistributedApplicationBuilder builder, InfrastructureResources infra, GoResources go)
    {
        var catalogDb = infra.Postgres.AddDatabase("catalogdb");
        var catalog = builder.AddDotnetProject("catalog", "../../services/catalog/src/Catalog.Api/Catalog.Api.csproj")
            .WithReference(catalogDb)
            .WithReference(infra.Messaging)
            .WithReference(go.Inventory.GetEndpoint("grpc"))
            // Healthy only once it listens, which is after its start-up migration: whatever waits for catalog never migrates beside it.
            .WithHttpHealthCheck("/health")
            .WithEnvironment("Platform__ReturnWindowDays", ReturnWindowDays.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .WaitFor(catalogDb)
            .WaitFor(infra.Messaging);
        catalog.WithGrpcEndpoint();

        // The operator's category load (FEAT-014, D-3): started by hand from the dashboard, report in its console log.
        // It waits for a healthy catalog so migrations ran, takes no messaging reference (the running catalog relays the event)
        // and stays out of the deployed profile. CategoryTree:LoadOnStart starts it with the stack (tests/e2e sets it).
        var categoryLoad = builder.AddDotnetProject("catalog-load-categories", "../../services/catalog/src/Catalog.Api/Catalog.Api.csproj", o => o.ExcludeLaunchProfile = true)
            .WithArgs("load-categories", "--source", Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "data", "category-tree")))
            .WithReference(catalogDb)
            .WaitFor(catalog);
        if (!string.Equals(builder.Configuration["CategoryTree:LoadOnStart"], "true", StringComparison.OrdinalIgnoreCase))
        {
            categoryLoad.WithExplicitStart();
        }

        var identityDb = infra.Postgres.AddDatabase("identitydb");
        var identitySecrets = DevSecrets.LoadIdentitySecrets(builder.AppHostDirectory);
        var identity = builder.AddDotnetProject("identity", "../../services/identity/src/Identity.Api/Identity.Api.csproj")
            .WithHttpEndpoint()
            .WithEnvironment("Identity__Issuer", PublicOrigin)
            .WithEnvironment("Identity__SigningKeyPem", identitySecrets.SigningKeyPem)
            .WithEnvironment("Identity__EncryptionKeyPem", identitySecrets.EncryptionKeyPem)
            .WithEnvironment("Identity__BankEncryption__ActiveKeyId", "v1")
            .WithEnvironment("Identity__BankEncryption__Keys__v1", identitySecrets.BankEncryptionKeyV1)
            .WithOidcClients(identitySecrets)
            .WithReference(identityDb)
            .WithReference(infra.Messaging)
            .WaitFor(identityDb)
            .WaitFor(infra.Messaging);
        identity.WithGoogle(builder, DevSecrets.LoadGoogleClient(builder.AppHostDirectory));

        // Catalog validates Identity's tokens by discovery and JWKS (FEAT-012 D-4): the public issuer, the internal metadata URL.
        catalog
            .WithEnvironment("Auth__Issuer", PublicOrigin)
            .WithEnvironment("Auth__MetadataAddress", ReferenceExpression.Create($"{identity.GetEndpoint("http")}/.well-known/openid-configuration"))
            .WaitFor(identity);

        // Inventory validates the same tokens on its seller gRPC methods (FEAT-013 D-9). Its keys are fetched on first use.
        go.Inventory
            .WithEnvironment("AUTH_ISSUER", PublicOrigin)
            .WithEnvironment("AUTH_METADATA_ADDRESS", ReferenceExpression.Create($"{identity.GetEndpoint("http")}/.well-known/openid-configuration"))
            .WaitFor(identity);

        // Stubs generated from templates/dotnet-service; each grows its database and references in its slice.
        // They have no launchSettings.json, so they need an explicit endpoint: without one Aspire assigns none
        // and every stub falls back to Kestrel's default port 5000 and collides with the others.
        var others = new List<IResourceBuilder<DotnetProjectResource>>
        {
            builder.AddDotnetProject("order", "../../services/order/src/Order.Api/Order.Api.csproj").WithHttpEndpoint(),
            builder.AddDotnetProject("payment", "../../services/payment/src/Payment.Api/Payment.Api.csproj").WithHttpEndpoint(),
            builder.AddDotnetProject("media", "../../services/media/src/Media.Api/Media.Api.csproj").WithHttpEndpoint().WithReference(infra.Blobs),
        };

        return new DotnetResources(catalog, identity, identitySecrets, catalogDb, identityDb, others);
    }
}
