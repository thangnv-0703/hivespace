using System.Text.Json;
using Catalog.Application.Features.Products;
using Catalog.Domain.Products;
using HiveSpace.BuildingBlocks.Errors;

namespace Catalog.Api.Endpoints;

/// <summary>Seller-only product endpoints of <c>contracts/openapi/catalog.yaml</c> (FEAT-012 §3.1).</summary>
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

        return app;
    }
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
    private static readonly string[] PriceKeys = ["amount", "currency"];

    public static (ProductDraft Draft, List<string> Invalid) Read(JsonElement body)
    {
        var invalid = new List<string>();
        if (body.ValueKind != JsonValueKind.Object)
        {
            invalid.Add("body");
            return (new ProductDraft(null, null, null, [], [], []), invalid);
        }

        Unknown(body, TopKeys, string.Empty, invalid);
        var draft = new ProductDraft(
            Int(body, "categoryId", "categoryId", invalid),
            Text(body, "title", "title", invalid),
            Text(body, "description", "description", invalid),
            Items(body, "attributes", invalid, (e, path) => Attribute(e, path, invalid)),
            Items(body, "options", invalid, (e, path) => Option(e, path, invalid)),
            Items(body, "variants", invalid, (e, path) => Variant(e, path, invalid)));
        return (draft, invalid);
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

    private static VariantDraft Variant(JsonElement e, string path, List<string> invalid)
    {
        Unknown(e, VariantKeys, path + ".", invalid);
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

        // A missing stock reads as -1, so it fails catalog.stock_invalid like any value out of range.
        var stock = e.TryGetProperty("stock", out _) ? Number(e, "stock", path + ".stock", invalid) ?? 0 : -1;
        return new VariantDraft([.. values], amount, currency, stock);
    }

    /// <summary>The non-null items of an array property, each read by <paramref name="read"/>; a missing property is empty.</summary>
    private static List<T> Items<T>(JsonElement e, string key, List<string> invalid, Func<JsonElement, string, T?> read, string? path = null)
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

    private static void Unknown(JsonElement e, string[] known, string prefix, List<string> invalid) =>
        invalid.AddRange(e.EnumerateObject().Select(p => p.Name).Where(name => !known.Contains(name)).Select(name => prefix + name));

    private static int? Int(JsonElement e, string key, string path, List<string> invalid)
    {
        if (!e.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) ? n : Bad<int?>(path, invalid);
    }

    private static decimal? Number(JsonElement e, string key, string path, List<string> invalid)
    {
        if (!e.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var d) ? d : Bad<decimal?>(path, invalid);
    }

    private static string? Text(JsonElement e, string key, string path, List<string> invalid)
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
