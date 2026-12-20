using HiveSpace.BuildingBlocks.Abstractions;
using HiveSpace.BuildingBlocks.Errors;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using System.Threading.RateLimiting;
using Yarp.ReverseProxy.Configuration;

namespace Gateway.Auth;

/// <summary>Wires the BFF (design §3.3, §3.4, §5.3): cookie + OIDC client, token validation, route policies, CSRF and the rate-limit hook.</summary>
public static class GatewayAuth
{
    public const string AuthenticatedPolicy = "authenticated";
    public const string AuthRateLimitPolicy = "auth";
    public const string AuthUserRateLimitPolicy = "auth-user";
    public const string CsrfHeader = "X-HS-CSRF";

    /// <summary>True only where a proxy we run appends the client address (the Azure deployment), see <c>UseGatewayAuth</c>.</summary>
    public const string TrustForwardedForKey = "Gateway:TrustForwardedFor";

    public static WebApplicationBuilder AddGatewayAuth(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.Configure<GatewayAuthOptions>(builder.Configuration.GetSection(GatewayAuthOptions.Section));
        var settings = builder.Configuration.GetSection(GatewayAuthOptions.Section).Get<GatewayAuthOptions>() ?? new GatewayAuthOptions();
        var development = builder.Environment.IsDevelopment();

        services.AddSingleton(TimeProvider.System);
        services.AddHttpClient(IdentityBackchannel.ClientName)
            .AddHttpMessageHandler(sp => new IdentityBackchannelHandler(sp.GetRequiredService<IOptions<GatewayAuthOptions>>()));
        services.AddSingleton<SessionTokens>();
        services.AddSingleton<AccessTokenValidator>();

        AddDataProtection(builder);

        // One host-only BFF cookie and one OIDC client per app host (ADR-0027). "hs.bff" is a policy scheme that forwards to
        // the request host's cookie, so SessionTokens and the handlers stay host-agnostic.
        var authentication = services.AddAuthentication(SessionTokens.CookieScheme)
            .AddPolicyScheme(SessionTokens.CookieScheme, "BFF session (by host)", o =>
                o.ForwardDefaultSelector = ctx => settings.SurfaceFor(ctx.Request).CookieScheme)
            .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(SessionAuthenticationHandler.SchemeName, _ => { });

        foreach (var surface in settings.Surfaces)
        {
            authentication
                .AddCookie(surface.CookieScheme, o =>
                {
                    o.Cookie.Name = surface.CookieScheme;
                    o.Cookie.HttpOnly = true;
                    o.Cookie.SameSite = SameSiteMode.Lax;
                    o.Cookie.SecurePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
                    // Absolute 7 days, the refresh token's lifetime: no sliding.
                    o.ExpireTimeSpan = TimeSpan.FromDays(7);
                    o.SlidingExpiration = false;
                    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
                    o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
                })
                .AddOpenIdConnect(surface.OidcScheme, o =>
                {
                    o.SignInScheme = surface.CookieScheme;
                    o.Authority = settings.PublicOrigin;
                    o.MetadataAddress = settings.InternalOrigin + "/.well-known/openid-configuration";
                    o.RequireHttpsMetadata = false;
                    o.ClientId = surface.ClientId;
                    o.ClientSecret = surface.ClientSecret;
                    o.ResponseType = "code";
                    // Query, not form_post: the callback is then a top-level GET, so SameSite=Lax correlation cookies work over plain http in dev.
                    o.ResponseMode = "query";
                    o.UsePkce = true;
                    // A distinct path per client: every OIDC handler claims the requests on its callback path, whatever the host.
                    o.CallbackPath = surface.CallbackPath;
                    o.SaveTokens = true;
                    o.GetClaimsFromUserInfoEndpoint = false;
                    o.MapInboundClaims = false;
                    o.Scope.Clear();
                    foreach (var scope in new[] { "openid", "email", "profile", "roles", "offline_access" })
                    {
                        o.Scope.Add(scope);
                    }

                    // Discovery is fetched on Identity's internal address, so its endpoint URLs name the internal host. The browser
                    // must go through the gateway's storefront host, where Identity and its hs.idp cookie live, so the authorize
                    // redirect is always built on the public origin (D-7). That shared Identity session is the SSO between hosts.
                    o.Events.OnRedirectToIdentityProvider = ctx =>
                    {
                        ctx.ProtocolMessage.IssuerAddress = settings.PublicOrigin + "/connect/authorize";
                        if (ctx.Properties.Items.ContainsKey(BffEndpoints.ReauthItem))
                        {
                            ctx.ProtocolMessage.MaxAge = BffEndpoints.ReauthMaxAgeSeconds;
                        }

                        return Task.CompletedTask;
                    };

                    o.TokenValidationParameters.NameClaimType = "name";
                    o.TokenValidationParameters.RoleClaimType = "role";
                });

            // Server-to-server calls of the OIDC handler go straight to Identity (D-7).
            services.AddOptions<OpenIdConnectOptions>(surface.OidcScheme).Configure<IHttpClientFactory>((o, clients) =>
                o.Backchannel = clients.CreateClient(IdentityBackchannel.ClientName));
        }

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthenticatedPolicy, p => p.AddAuthenticationSchemes(SessionAuthenticationHandler.SchemeName).RequireAuthenticatedUser());

        AddAuthRateLimits(builder);

        // Every route is authenticated unless its configuration says "anonymous" (FR-AUTH-016).
        services.AddSingleton<IProxyConfigFilter, AuthenticatedByDefaultFilter>();
        return builder;
    }

    public static WebApplication UseGatewayAuth(this WebApplication app)
    {
        // Behind the Container Apps ingress the connection address is the ingress, so the client comes from X-Forwarded-For; locally
        // nothing trusts the header, or a client could pick its own rate-limit partition (FEAT-005 D-6).
        if (app.Configuration.GetValue<bool>(TrustForwardedForKey))
        {
            var forwarded = new ForwardedHeadersOptions
            {
                ForwardedHeaders = ForwardedHeaders.XForwardedFor,
                ForwardLimit = 1,
            };
            // The defaults trust a loopback peer only, and the ingress is not one. An initializer (= { }) would keep them.
            forwarded.KnownIPNetworks.Clear();
            forwarded.KnownProxies.Clear();
            app.UseForwardedHeaders(forwarded);
        }

        app.UseMiddleware<CsrfHeaderMiddleware>();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
        return app;
    }

    /// <summary>
    /// The NFR-SEC-005 limits (FEAT-005 §3.7): <c>auth</c> counts per client IP, <c>auth-user</c> per signed-in user (the IP when there is
    /// none). In memory, so correct for one gateway replica only (risk R-5). A rejection is a 429 envelope with <c>Retry-After</c>, or,
    /// for the browser navigation of Google's callback, a redirect to the sign-in page.
    /// </summary>
    private static void AddAuthRateLimits(WebApplicationBuilder builder)
    {
        var limits = builder.Configuration.GetSection(RateLimitOptions.Section).Get<RateLimitOptions>() ?? new RateLimitOptions();

        FixedWindowRateLimiterOptions Window() => new() { PermitLimit = limits.PermitLimit, Window = limits.Window, QueueLimit = 0 };

        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(AuthRateLimitPolicy, http =>
                RateLimitPartition.GetFixedWindowLimiter(ClientIp(http), _ => Window()));
            o.AddPolicy(AuthUserRateLimitPolicy, http =>
                RateLimitPartition.GetFixedWindowLimiter(http.User.FindFirst("sub")?.Value is { } sub ? "user:" + sub : ClientIp(http), _ => Window()));
            o.OnRejected = async (context, cancellationToken) =>
            {
                var http = context.HttpContext;
                if (http.Request.Path.StartsWithSegments("/connect/external", StringComparison.Ordinal))
                {
                    // A browser navigation: the user lands on the sign-in page with the reason, not on a JSON body.
                    http.Response.Redirect("/signin?error=" + ErrorCodes.RateLimited);
                    return;
                }

                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                await ApiErrorResponder.WriteAsync(http, new ApiException(ErrorCodes.RateLimited));
            };
        });
    }

    private static string ClientIp(HttpContext http) => "ip:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown");

    // Keys live in Azurite (blob "dataprotection") so every gateway instance reads the same cookies (design §3.4).
    // Tests and a bare `dotnet run` have no storage and use the default key ring; a deployed gateway always has "blobs".
    private static void AddDataProtection(WebApplicationBuilder builder)
    {
        var protection = builder.Services.AddDataProtection().SetApplicationName("hivespace-gateway");
        if (builder.Configuration.GetConnectionString("blobs") is not { } connectionString)
        {
            return;
        }

        var container = new BlobContainerClient(connectionString, "dataprotection");
        container.CreateIfNotExists();
        protection.PersistKeysToAzureBlobStorage(container.GetBlobClient("keys.xml"));
    }
}

/// <summary>Gives every YARP route without an explicit policy the "authenticated" one.</summary>
internal sealed class AuthenticatedByDefaultFilter : IProxyConfigFilter
{
    public ValueTask<ClusterConfig> ConfigureClusterAsync(ClusterConfig cluster, CancellationToken cancel) => new(cluster);

    public ValueTask<RouteConfig> ConfigureRouteAsync(RouteConfig route, ClusterConfig? cluster, CancellationToken cancel) =>
        new(route.AuthorizationPolicy is null ? route with { AuthorizationPolicy = GatewayAuth.AuthenticatedPolicy } : route);
}

/// <summary>Non-GET requests under <c>/v1/*</c> must carry <c>X-HS-CSRF: 1</c> (D-5, AC-17); the SPA client adds it in one place.</summary>
internal sealed class CsrfHeaderMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var safe = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method);
        if (!safe
            && request.Path.StartsWithSegments("/v1", StringComparison.Ordinal)
            && request.Headers[GatewayAuth.CsrfHeader] != "1")
        {
            await ApiErrorResponder.WriteAsync(context, new ApiException(ErrorCodes.Forbidden));
            return;
        }

        await next(context);
    }
}
