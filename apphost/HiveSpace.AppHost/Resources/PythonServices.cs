using Aspire.Hosting.Dotnet;
using Aspire.Hosting.Python;

namespace HiveSpace.AppHost.Resources;

internal sealed record PythonResources(IResourceBuilder<UvicornAppResource> SearchAi);

internal static class PythonServicesExtensions
{
    /// <summary>Python services (ADR-0016), FastAPI under uvicorn, environments managed by uv.</summary>
    public static PythonResources AddPythonServices(
        this IDistributedApplicationBuilder builder, InfrastructureResources infra, IResourceBuilder<DotnetProjectResource> catalog)
    {
        var notificationDb = infra.Postgres.AddDatabase("notificationdb");
        builder.AddUvicornApp("notification", "../../services/notification", "notification.main:app")
            .WithUv()
            .WithEnvironment("DATABASE_URL", notificationDb.Resource.UriExpression)
            .WithReference(infra.Messaging)
            .WithEnvironment("EVENTS_TOPIC", InfrastructureExtensions.EventsTopic)
            .WithEnvironment("EVENTS_SUBSCRIPTION", "notification")
            .WithEnvironment("PUBLIC_BASE_URL", DotnetServicesExtensions.PublicOrigin)
            .WithReference(infra.MailPit)
            .WithOtlpExporter()
            .WithHttpHealthCheck("/health")
            .WaitFor(notificationDb)
            .WaitFor(infra.Messaging);

        // The product read model and keyword search (FEAT-018); natural-language search arrives with FEAT-019.
        // It does not wait for Catalog: search keeps answering while Catalog is down, and the category tree load retries (TAC-018-5).
        var searchDb = infra.Postgres.AddDatabase("searchdb");
        var catalogGrpc = catalog.GetEndpoint("grpc");
#pragma warning disable ASPIRECERTIFICATES001 // the only switch for the dev certificate Aspire gives a uvicorn app
        var searchAi = builder.AddUvicornApp("search-ai", "../../services/search-ai", "search_ai.main:app")
            .WithUv()
            // Plain HTTP like every internal service: the gateway resolves http://search-ai.
            .WithoutHttpsCertificate()
            .WithEnvironment("DATABASE_URL", searchDb.Resource.UriExpression)
            .WithReference(infra.Messaging)
            .WithEnvironment("EVENTS_TOPIC", InfrastructureExtensions.EventsTopic)
            .WithEnvironment("EVENTS_SUBSCRIPTION", "search-ai")
            .WithEnvironment("CATALOG_GRPC", ReferenceExpression.Create(
                $"{catalogGrpc.Property(EndpointProperty.Host)}:{catalogGrpc.Property(EndpointProperty.Port)}"))
            .WithOtlpExporter()
            .WithHttpHealthCheck("/health")
            .WaitFor(searchDb)
            .WaitFor(infra.Messaging);
#pragma warning restore ASPIRECERTIFICATES001

        return new PythonResources(searchAi);
    }
}
