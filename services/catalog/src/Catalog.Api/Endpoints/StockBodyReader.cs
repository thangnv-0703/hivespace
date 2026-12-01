using System.Text.Json;
using Catalog.Application.Features.Products;

namespace Catalog.Api.Endpoints;

/// <summary>
/// Reads <c>SetStockRequest</c> by hand, like <see cref="ProductBodyReader"/>. Every entry keeps its place, so the
/// handler's field names are the request's, and a fraction reaches the rules as <c>catalog.stock_invalid</c>.
/// </summary>
internal static class StockBodyReader
{
    private static readonly string[] TopKeys = ["variants"];
    private static readonly string[] EntryKeys = ["variantId", "onHand"];

    public static (List<StockEntry> Entries, List<string> Invalid) Read(JsonElement body)
    {
        var invalid = new List<string>();
        var entries = new List<StockEntry>();
        if (body.ValueKind != JsonValueKind.Object)
        {
            invalid.Add("body");
            return (entries, invalid);
        }

        ProductBodyReader.Unknown(body, TopKeys, string.Empty, invalid);
        if (!body.TryGetProperty("variants", out var array) || array.ValueKind == JsonValueKind.Null)
        {
            return (entries, invalid);
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            invalid.Add("variants");
            return (entries, invalid);
        }

        foreach (var item in array.EnumerateArray())
        {
            var path = $"variants[{entries.Count}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                invalid.Add(path);
                entries.Add(new StockEntry(null, null));
                continue;
            }

            ProductBodyReader.Unknown(item, EntryKeys, path + ".", invalid);
            entries.Add(new StockEntry(
                ProductBodyReader.VariantId(item, path + ".variantId", invalid),
                ProductBodyReader.Number(item, "onHand", path + ".onHand", invalid)));
        }

        return (entries, invalid);
    }
}
