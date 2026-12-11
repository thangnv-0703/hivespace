using Catalog.Application.Abstractions;
using Grpc.Core;
using HiveSpace.Contracts.Catalog.V1;

namespace Catalog.Api.Grpc;

/// <summary>
/// The internal category feed (FEAT-018 §3.3). Anonymous: internal ingress only, and it carries nothing a buyer cannot
/// see through REST.
/// </summary>
internal sealed class CatalogGrpcService(ICategoryTreeReader tree) : CatalogService.CatalogServiceBase
{
    public override async Task ListCategoryTree(
        ListCategoryTreeRequest request, IServerStreamWriter<ListCategoryTreeResponse> responseStream, ServerCallContext context)
    {
        foreach (var c in await tree.ListAllAsync(context.CancellationToken))
        {
            var node = new ListCategoryTreeResponse { Id = c.Id, NameVi = c.NameVi, NameEn = c.NameEn, Position = c.Position };
            if (c.ParentId is { } parent)
            {
                node.ParentId = parent;
            }

            if (c.ImageUrl is { } image)
            {
                node.ImageUrl = image;
            }

            await responseStream.WriteAsync(node, context.CancellationToken);
        }
    }
}
