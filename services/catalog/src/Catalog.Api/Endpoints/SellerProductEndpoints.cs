using System.Text.Json;
using Catalog.Application.Features.Products;
using Catalog.Domain.Products;
using HiveSpace.BuildingBlocks.Abstractions;
using HiveSpace.BuildingBlocks.Errors;
using Microsoft.AspNetCore.Mvc;

namespace Catalog.Api.Endpoints;

/// <summary>Seller-only product endpoints of <c>contracts/openapi/catalog.yaml</c> (FEAT-012 §3.1, FEAT-013 §3.1).</summary>
public static class SellerProductEndpoints
{
    public static IEndpointRouteBuilder MapSellerProductEndpoints(this IEndpointRouteBuilder app)
    {
        // The shop comes from the token's sub only (FR-ROLE-004); the body has no shop field.
        app.MapPost("/v1/seller/products", async (HttpRequest request, JsonElement body, CreateProductHandler handler, CancellationToken ct) =>
            {
                var (draft, invalid) = ProductBodyReader.Read(body);
                var command = new CreateProductCommand(
                    request.HttpContext.User.GetUserId(), request.Headers["Idempotency-Key"].FirstOrDefault(), draft, invalid);
                var created = (await handler.HandleAsync(command, ct)).OrThrow();
                return Results.Created((string?)null, new
                {
                    productId = created.ProductId,
                    title = created.Title,
                    status = created.Status,
                    variantCount = created.VariantCount,
                    totalStock = created.TotalStock,
                    createdAt = created.CreatedAt,
                });
            })
            .WithName("createProduct")
            .RequireAuthorization(CatalogAuthentication.SellerPolicy);

        // The query is read as text, so a bad value is a field error rather than a failed bind.
        app.MapGet("/v1/seller/products", async (
                HttpContext context, [FromQuery] string? page, [FromQuery] string? q, [FromQuery] string? status,
                ListMyProductsHandler handler, CancellationToken ct) =>
            {
                var query = new ListMyProductsQuery(context.User.GetUserId(), page, q, status);
                return Results.Ok((await handler.HandleAsync(query, ct)).OrThrow());
            })
            .WithName("listMyProducts")
            .RequireAuthorization(CatalogAuthentication.SellerPolicy);

        app.MapGet("/v1/seller/products/{productId}", async (
                HttpContext context, string productId, GetMyProductHandler handler, CancellationToken ct) =>
                Results.Ok((await handler.HandleAsync(context.User.GetUserId(), ProductId(productId), ct)).OrThrow()))
            .WithName("getMyProduct")
            .RequireAuthorization(CatalogAuthentication.SellerPolicy);

        app.MapPut("/v1/seller/products/{productId}", async (
                HttpRequest request, string productId, JsonElement body, UpdateMyProductHandler handler, CancellationToken ct) =>
            {
                var (version, draft, invalid) = ProductBodyReader.ReadUpdate(body);
                var command = new UpdateMyProductCommand(
                    request.HttpContext.User.GetUserId(), ProductId(productId), request.Headers["Idempotency-Key"].FirstOrDefault(),
                    version, draft, invalid);
                return Results.Ok((await handler.HandleAsync(command, ct)).OrThrow());
            })
            .WithName("updateMyProduct")
            .RequireAuthorization(CatalogAuthentication.SellerPolicy);

        app.MapPut("/v1/seller/products/{productId}/stock", async (
                HttpContext context, string productId, JsonElement body, SetMyProductStockHandler handler, CancellationToken ct) =>
            {
                var (entries, invalid) = StockBodyReader.Read(body);
                var command = new SetMyProductStockCommand(context.User.GetUserId(), ProductId(productId), entries, invalid);
                return Results.Ok((await handler.HandleAsync(command, ct)).OrThrow());
            })
            .WithName("setMyProductStock")
            .RequireAuthorization(CatalogAuthentication.SellerPolicy);

        app.MapPut("/v1/seller/products/{productId}/status", async (
                HttpContext context, string productId, JsonElement body, SetMyProductStatusHandler handler, CancellationToken ct) =>
            {
                var (status, invalid) = StatusBodyReader.Read(body);
                var command = new SetMyProductStatusCommand(context.User.GetUserId(), ProductId(productId), status, invalid);
                return Results.Ok((await handler.HandleAsync(command, ct)).OrThrow());
            })
            .WithName("setMyProductStatus")
            .RequireAuthorization(CatalogAuthentication.SellerPolicy);

        return app;
    }

    /// <summary>A malformed id is simply not one of the seller's products (FEAT-013 D-14).</summary>
    private static Guid ProductId(string value) =>
        Guid.TryParse(value, out var id) ? id : throw new ApiException(ErrorCodes.NotFound);
}

/// <summary>
/// Reads <c>CreateProductRequest</c> by hand, so an unknown key or a wrong JSON type is a field error on that key and every
/// other rule still runs (FEAT-012 §3.1 step 5). Amounts and stock are read as decimals, so a fraction reaches the rules
/// (<c>catalog.price_not_whole</c>, <c>catalog.stock_invalid</c>) instead of failing the bind (D-14).
/// </summary>
internal static class ProductBodyReader
{
    private static readonly string[] TopKeys = ["categoryId", "title", "description", "attributes", "options", "variants"];
    private static readonly string[] AttributeKeys = ["attributeId", "valueIds", "texts"];
    private static readonly string[] OptionKeys = ["name", "values"];
    private static readonly string[] VariantKeys = ["optionValues", "price", "stock"];
    private static readonly string[] UpdateTopKeys = ["version", .. TopKeys];
    private static readonly string[] UpdateVariantKeys = ["variantId", .. VariantKeys];
    private static readonly string[] PriceKeys = ["amount", "currency"];

    public static (ProductDraft Draft, List<string> Invalid) Read(JsonElement body)
    {
        var invalid = new List<string>();
        return (Draft(body, TopKeys, update: false, invalid), invalid);
    }

    /// <summary>
    /// Reads <c>UpdateProductRequest</c>: the create body plus <c>version</c> and each kept variant's <c>variantId</c>;
    /// a stock left out or <c>null</c> means unchanged (FEAT-013 §3.2).
    /// </summary>
    public static (int? Version, ProductDraft Draft, List<string> Invalid) ReadUpdate(JsonElement body)
    {
        var invalid = new List<string>();
        var draft = Draft(body, UpdateTopKeys, update: true, invalid);
        var version = body.ValueKind == JsonValueKind.Object ? Int(body, "version", "version", invalid) : null;
        return (version, draft, invalid);
    }

    private static ProductDraft Draft(JsonElement body, string[] topKeys, bool update, List<string> invalid)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            invalid.Add("body");
            return new ProductDraft(null, null, null, [], [], []);
        }

        Unknown(body, topKeys, string.Empty, invalid);
        return new ProductDraft(
            Int(body, "categoryId", "categoryId", invalid),
            Text(body, "title", "title", invalid),
            Text(body, "description", "description", invalid),
            Items(body, "attributes", invalid, (e, path) => Attribute(e, path, invalid)),
            Items(body, "options", invalid, (e, path) => Option(e, path, invalid)),
            Items(body, "variants", invalid, (e, path) => Variant(e, path, update, invalid)));
    }

    private static AttributeDraft? Attribute(JsonElement e, string path, List<string> invalid)
    {
        Unknown(e, AttributeKeys, path + ".", invalid);
        var id = Int(e, "attributeId", path + ".attributeId", invalid);
        var valueIds = Items(e, "valueIds", invalid, (v, p) => v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : Bad<int?>(p, invalid), path + ".valueIds");
        var texts = Items(e, "texts", invalid, (v, p) => v.ValueKind == JsonValueKind.String ? v.GetString() : Bad<string>(p, invalid), path + ".texts");
        return id is { } attributeId ? new AttributeDraft(attributeId, [.. valueIds.Select(v => v!.Value)], [.. texts]) : null;
    }

    private static OptionDraft Option(JsonElement e, string path, List<string> invalid)
    {
        Unknown(e, OptionKeys, path + ".", invalid);
        var values = Items(e, "values", invalid, (v, p) => v.ValueKind == JsonValueKind.String ? v.GetString() : Bad<string>(p, invalid), path + ".values");
        return new OptionDraft(Text(e, "name", path + ".name", invalid), [.. values]);
    }

    private static VariantDraft Variant(JsonElement e, string path, bool update, List<string> invalid)
    {
        Unknown(e, update ? UpdateVariantKeys : VariantKeys, path + ".", invalid);
        var values = Items(e, "optionValues", invalid, (v, p) => v.ValueKind == JsonValueKind.String ? v.GetString() : Bad<string>(p, invalid), path + ".optionValues");
        decimal amount = 0;
        string? currency = null;
        if (e.TryGetProperty("price", out var price))
        {
            if (price.ValueKind == JsonValueKind.Object)
            {
                Unknown(price, PriceKeys, path + ".price.", invalid);
                amount = Number(price, "amount", path + ".price.amount", invalid) ?? 0;
                currency = Text(price, "currency", path + ".price.currency", invalid);
            }
            else
            {
                invalid.Add(path + ".price");
            }
        }

        if (!update)
        {
            // A missing stock reads as -1, so it fails catalog.stock_invalid like any value out of range.
            return new VariantDraft(
                [.. values], amount, currency, e.TryGetProperty("stock", out _) ? Number(e, "stock", path + ".stock", invalid) ?? 0 : -1);
        }

        // In an edit, left out means unchanged; a mistyped one reads as -1, never as a value to set.
        var given = e.TryGetProperty("stock", out var raw) && raw.ValueKind != JsonValueKind.Null;
        var stock = given ? Number(e, "stock", path + ".stock", invalid) ?? -1 : (decimal?)null;
        return new VariantDraft([.. values], amount, currency, stock, VariantId(e, path + ".variantId", invalid));
    }

    /// <summary>
    /// The <c>variantId</c> of an entry; text that is not an id reads as the empty id, which no variant has, so it is
    /// reported as not found.
    /// </summary>
    internal static Guid? VariantId(JsonElement e, string path, List<string> invalid) =>
        Text(e, "variantId", path, invalid) is { } text ? Guid.TryParse(text, out var id) ? id : Guid.Empty : null;

    /// <summary>The non-null items of an array property, each read by <paramref name="read"/>; a missing property is empty.</summary>
    internal static List<T> Items<T>(JsonElement e, string key, List<string> invalid, Func<JsonElement, string, T?> read, string? path = null)
    {
        path ??= key;
        if (!e.TryGetProperty(key, out var array) || array.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            invalid.Add(path);
            return [];
        }

        var items = new List<T>();
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var itemPath = $"{path}[{index++}]";
            if (typeof(T).IsAssignableTo(typeof(string)) || typeof(T) == typeof(int?) || item.ValueKind == JsonValueKind.Object)
            {
                if (read(item, itemPath) is { } value)
                {
                    items.Add(value);
                }
            }
            else
            {
                invalid.Add(itemPath);
            }
        }

        return items;
    }

    internal static void Unknown(JsonElement e, string[] known, string prefix, List<string> invalid) =>
        invalid.AddRange(e.EnumerateObject().Select(p => p.Name).Where(name => !known.Contains(name)).Select(name => prefix + name));

    private static int? Int(JsonElement e, string key, string path, List<string> invalid)
    {
        if (!e.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) ? n : Bad<int?>(path, invalid);
    }

    internal static decimal? Number(JsonElement e, string key, string path, List<string> invalid)
    {
        if (!e.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var d) ? d : Bad<decimal?>(path, invalid);
    }

    internal static string? Text(JsonElement e, string key, string path, List<string> invalid)
    {
        if (!e.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : Bad<string>(path, invalid);
    }

    private static T? Bad<T>(string path, List<string> invalid)
    {
        invalid.Add(path);
        return default;
    }
}
