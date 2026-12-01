using System.Text.Json;

namespace Catalog.Api.Endpoints;

/// <summary>Reads <c>SetProductStatusRequest</c> by hand; the value itself is checked by the handler.</summary>
internal static class StatusBodyReader
{
    private static readonly string[] Keys = ["status"];

    public static (string? Status, List<string> Invalid) Read(JsonElement body)
    {
        var invalid = new List<string>();
        if (body.ValueKind != JsonValueKind.Object)
        {
            invalid.Add("body");
            return (null, invalid);
        }

        ProductBodyReader.Unknown(body, Keys, string.Empty, invalid);
        return (ProductBodyReader.Text(body, "status", "status", invalid), invalid);
    }
}
