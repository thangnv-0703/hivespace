using Catalog.Application.Abstractions;
using Catalog.Domain.Products;
using Google.Protobuf.WellKnownTypes;
using Google.Rpc;
using Grpc.Core;
using HiveSpace.Contracts.Catalog.V1;
using HiveSpace.Contracts.Common.V1;

namespace Catalog.Api.Grpc;

/// <summary>
/// The internal read-model feed (FEAT-018 §3.3). Anonymous: internal ingress only, and it carries nothing a buyer cannot
/// see through REST apart from the inactive status.
/// </summary>
internal sealed class CatalogGrpcService(ICategoryTreeReader tree, IProductSnapshotReader snapshots) : CatalogService.CatalogServiceBase
{
    private const int MaxPageSize = 500;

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

    public override async Task<ListProductsResponse> ListProducts(ListProductsRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.PageSize is < 0 or > MaxPageSize)
        {
            throw InvalidArgument($"page_size must be 1 to {MaxPageSize}, or 0 for {MaxPageSize}.");
        }

        Guid? after = null;
        if (request.AfterProductId.Length > 0)
        {
            after = Guid.TryParse(request.AfterProductId, out var id) ? id : throw InvalidArgument("after_product_id is not a product id.");
        }

        var size = request.PageSize == 0 ? MaxPageSize : request.PageSize;
        var page = await snapshots.ListAsync(after, size, context.CancellationToken);
        var response = new ListProductsResponse { NextAfterProductId = page.Count == size ? page[^1].ProductId.ToString() : string.Empty };
        response.Products.AddRange(page.Select(Message));
        return response;
    }

    private static ProductSnapshot Message(ProductSnapshotData p)
    {
        var message = new ProductSnapshot
        {
            ProductId = p.ProductId.ToString(),
            ShopId = p.ShopId.ToString(),
            CategoryId = p.CategoryId,
            Title = p.Title,
            Description = p.Description,
            Status = p.Status == ProductStatus.Inactive ? "inactive" : "active",
            Version = p.Version,
            CreatedAt = Timestamp.FromDateTimeOffset(p.CreatedAt),
            Shop = p.Shop is { } shop ? new ShopRef { ShopId = p.ShopId.ToString(), Name = shop.Name, Version = shop.Version } : null,
        };
        message.Variants.AddRange(p.Variants.Select(v => new VariantPrice
        {
            VariantId = v.VariantId.ToString(),
            Price = new Money { Amount = v.Amount, Currency = v.Currency },
        }));
        return message;
    }

    private static RpcException InvalidArgument(string message) =>
        new Google.Rpc.Status
        {
            Code = (int)Code.InvalidArgument,
            Message = message,
            Details = { Any.Pack(new ErrorInfo { Reason = "catalog.invalid_argument", Domain = "catalog" }) },
        }.ToRpcException();
}
