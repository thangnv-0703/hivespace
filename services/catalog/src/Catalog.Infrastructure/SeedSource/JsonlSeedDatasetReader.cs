using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Catalog.Application.Abstractions;
using Catalog.Domain.Products;

namespace Catalog.Infrastructure.SeedSource;

/// <summary>
/// Reads a catalog-seed dataset (FEAT-039 §3.2, D-2). <c>products.jsonl</c> is read line by line, one small document per product, so memory
/// stays flat (TAC-039-3). Every key outside the format and every field of the wrong type skips that product only; <c>imageUrls</c> and
/// <c>aiFilled</c> are accepted and dropped (AC-039-1.6, BR-039-11, BR-039-14).
/// </summary>
public sealed class JsonlSeedDatasetReader : ISeedDatasetReader
{
    public const string ShopsFile = "shops.json";
    public const string ProductsFile = "products.jsonl";
    public const string UnreadableCode = "seed.dataset_unreadable";

    private const int MaxProblems = 200;

    private static readonly string[] ProductKeys = ["key", "shopId", "categoryId", "title", "description", "attributes", "options", "variants", "imageUrls"];
    private static readonly string[] AttributeKeys = ["attributeId", "valueIds", "texts", "aiFilled"];
    private static readonly string[] OptionKeys = ["name", "values"];
    private static readonly string[] VariantKeys = ["optionValues", "price", "stock"];
    private static readonly string[] PriceKeys = ["amount", "currency"];

    private static UTF8Encoding Strict => new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public async Task<IReadOnlyList<SeedProblem>> CheckAsync(string datasetPath, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(datasetPath))
        {
            return [Unreadable(datasetPath, null, "the dataset directory does not exist")];
        }

        var problems = new List<SeedProblem>();
        await CheckShopsAsync(datasetPath, problems, cancellationToken).ConfigureAwait(false);
        await CheckProductsAsync(datasetPath, problems, cancellationToken).ConfigureAwait(false);
        return problems;
    }

    public async Task<IReadOnlyDictionary<Guid, string?>> ReadShopsAsync(string datasetPath, CancellationToken cancellationToken)
    {
        var shops = new Dictionary<Guid, string?>();
        var text = await File.ReadAllTextAsync(Path.Combine(datasetPath, ShopsFile), Strict, cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(text);
        if (doc.RootElement.TryGetProperty("shops", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var shop in list.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.Object))
            {
                if (shop.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && Guid.TryParse(id.GetString(), out var shopId))
                {
                    var key = shop.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
                    shops.TryAdd(shopId, key);
                }
            }
        }

        return shops;
    }

    public async IAsyncEnumerable<SeedProductEntry> ReadProductsAsync(
        string datasetPath, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(Path.Combine(datasetPath, ProductsFile), Strict);
        var line = 0;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } text)
        {
            line++;
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            using var doc = JsonDocument.Parse(text);
            yield return Map(line, doc.RootElement);
        }
    }

    // ---- check ----

    private static async Task CheckShopsAsync(string path, List<SeedProblem> problems, CancellationToken cancellationToken)
    {
        var file = Path.Combine(path, ShopsFile);
        if (!File.Exists(file))
        {
            problems.Add(Unreadable(ShopsFile, null, "the file is missing"));
            return;
        }

        try
        {
            var text = await File.ReadAllTextAsync(file, Strict, cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                problems.Add(Unreadable(ShopsFile, 1, "the file must be a JSON object"));
                return;
            }

            if (!root.TryGetProperty("formatVersion", out var version) || !version.TryGetInt32(out var v) || v != 1)
            {
                problems.Add(Unreadable(ShopsFile, null, "formatVersion must be 1"));
            }

            if (!root.TryGetProperty("shops", out var shops) || shops.ValueKind != JsonValueKind.Array)
            {
                problems.Add(Unreadable(ShopsFile, null, "the file must hold a \"shops\" array"));
            }
        }
        catch (JsonException ex)
        {
            problems.Add(Unreadable(ShopsFile, ex.LineNumber is { } n ? (int)n + 1 : null, $"invalid JSON: {ex.Message}"));
        }
        catch (DecoderFallbackException)
        {
            problems.Add(Unreadable(ShopsFile, null, "the file is not UTF-8"));
        }
        catch (IOException ex)
        {
            problems.Add(Unreadable(ShopsFile, null, ex.Message));
        }
    }

    private static async Task CheckProductsAsync(string path, List<SeedProblem> problems, CancellationToken cancellationToken)
    {
        var file = Path.Combine(path, ProductsFile);
        if (!File.Exists(file))
        {
            problems.Add(Unreadable(ProductsFile, null, "the file is missing"));
            return;
        }

        var line = 0;
        try
        {
            // Decoded leniently so a bad byte shows up as U+FFFD on its own line; a strict decoder would fail while filling its buffer, with no line.
            using var reader = new StreamReader(file, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false));
            while (problems.Count < MaxProblems && await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } text)
            {
                line++;
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                if (text.Contains('�', StringComparison.Ordinal))
                {
                    problems.Add(Unreadable(ProductsFile, line, "the line is not valid UTF-8"));
                    continue;
                }

                try
                {
                    using var doc = JsonDocument.Parse(text);
                    if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        problems.Add(Unreadable(ProductsFile, line, "the line is not a JSON object"));
                    }
                }
                catch (JsonException ex)
                {
                    problems.Add(Unreadable(ProductsFile, line, $"invalid JSON: {ex.Message}"));
                }
            }
        }
        catch (IOException ex)
        {
            problems.Add(Unreadable(ProductsFile, null, ex.Message));
        }
    }

    private static SeedProblem Unreadable(string file, int? line, string message) => new(UnreadableCode, file, line, message);

    // ---- mapping ----

    private static SeedProductEntry Map(int line, JsonElement product)
    {
        var bad = new List<string>();
        UnknownKeys(product, ProductKeys, string.Empty, bad);

        var key = GuidField(product, "key", bad);
        var shopId = GuidField(product, "shopId", bad);
        var categoryId = IntField(product, "categoryId", "categoryId", bad);
        var title = TextField(product, "title", "title", bad);
        var description = TextField(product, "description", "description", bad);
        var attributes = ObjectList(product, "attributes", string.Empty, bad, MapAttribute);
        var options = ObjectList(product, "options", string.Empty, bad, MapOption);
        var variants = ObjectList(product, "variants", string.Empty, bad, MapVariant);

        var draft = bad.Count == 0 ? new ProductDraft(categoryId, title, description, attributes, options, variants) : null;
        return new SeedProductEntry(line, key, shopId, title, draft, bad);
    }

    private static AttributeDraft? MapAttribute(JsonElement e, string path, List<string> bad)
    {
        if (!IsObject(e, path, bad))
        {
            return null;
        }

        UnknownKeys(e, AttributeKeys, path, bad);
        var id = IntField(e, "attributeId", $"{path}.attributeId", bad);
        if (id is null && !bad.Contains($"{path}.attributeId"))
        {
            bad.Add($"{path}.attributeId");
        }

        var valueIds = IntList(e, "valueIds", path, bad);
        var texts = StringList(e, "texts", path, bad);
        if (e.TryGetProperty("aiFilled", out var ai) && ai.ValueKind is not (JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null))
        {
            bad.Add($"{path}.aiFilled");
        }

        return new AttributeDraft(id ?? 0, valueIds, texts);
    }

    private static OptionDraft? MapOption(JsonElement e, string path, List<string> bad)
    {
        if (!IsObject(e, path, bad))
        {
            return null;
        }

        UnknownKeys(e, OptionKeys, path, bad);
        return new OptionDraft(TextField(e, "name", $"{path}.name", bad), StringList(e, "values", path, bad));
    }

    private static VariantDraft? MapVariant(JsonElement e, string path, List<string> bad)
    {
        if (!IsObject(e, path, bad))
        {
            return null;
        }

        UnknownKeys(e, VariantKeys, path, bad);
        var optionValues = StringList(e, "optionValues", path, bad);
        decimal amount = 0;
        string? currency = null;
        if (e.TryGetProperty("price", out var price) && price.ValueKind == JsonValueKind.Object)
        {
            UnknownKeys(price, PriceKeys, $"{path}.price", bad);
            amount = DecimalField(price, "amount", $"{path}.price.amount", bad) ?? 0;
            currency = TextField(price, "currency", $"{path}.price.currency", bad);
        }
        else
        {
            bad.Add($"{path}.price");
        }

        return new VariantDraft(optionValues, amount, currency, DecimalField(e, "stock", $"{path}.stock", bad));
    }

    private static bool IsObject(JsonElement e, string path, List<string> bad)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        bad.Add(path);
        return false;
    }

    private static void UnknownKeys(JsonElement o, string[] known, string path, List<string> bad)
    {
        foreach (var property in o.EnumerateObject().Where(p => !known.Contains(p.Name, StringComparer.Ordinal)))
        {
            bad.Add(path.Length == 0 ? property.Name : $"{path}.{property.Name}");
        }
    }

    private static Guid? GuidField(JsonElement o, string name, List<string> bad)
    {
        if (o.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out var guid))
        {
            return guid;
        }

        bad.Add(name);
        return null;
    }

    private static string? TextField(JsonElement o, string name, string path, List<string> bad) =>
        o.TryGetProperty(name, out var value) ? TextValue(value, path, bad) : null;

    private static string? TextValue(JsonElement value, string path, List<string> bad)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                return value.GetString();
            case JsonValueKind.Null:
                return null;
            default:
                bad.Add(path);
                return null;
        }
    }

    private static int? IntField(JsonElement o, string name, string path, List<string> bad) =>
        o.TryGetProperty(name, out var value) ? IntValue(value, path, bad) : null;

    private static int? IntValue(JsonElement value, string path, List<string> bad)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }

        if (value.ValueKind != JsonValueKind.Null)
        {
            bad.Add(path);
        }

        return null;
    }

    private static decimal? DecimalField(JsonElement o, string name, string path, List<string> bad)
    {
        if (!o.TryGetProperty(name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
        {
            return number;
        }

        if (value.ValueKind != JsonValueKind.Null)
        {
            bad.Add(path);
        }

        return null;
    }

    /// <summary>The array at <paramref name="name"/>, or an empty list when absent or null; a value that is not an array is a bad field.</summary>
    private static bool TryArray(JsonElement o, string name, string parent, List<string> bad, out JsonElement array, out string path)
    {
        path = parent.Length == 0 ? name : $"{parent}.{name}";
        if (!o.TryGetProperty(name, out array) || array.ValueKind == JsonValueKind.Null)
        {
            return false;
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            bad.Add(path);
            return false;
        }

        return true;
    }

    private static List<T> ObjectList<T>(JsonElement o, string name, string parent, List<string> bad, Func<JsonElement, string, List<string>, T?> map)
        where T : class
    {
        var items = new List<T>();
        if (TryArray(o, name, parent, bad, out var array, out var path))
        {
            var index = 0;
            foreach (var element in array.EnumerateArray())
            {
                if (map(element, $"{path}[{index++}]", bad) is { } item)
                {
                    items.Add(item);
                }
            }
        }

        return items;
    }

    /// <summary>Strings keep their nulls: the validator reports a blank value with its own code.</summary>
    private static List<string?> StringList(JsonElement o, string name, string parent, List<string> bad)
    {
        var items = new List<string?>();
        if (TryArray(o, name, parent, bad, out var array, out var path))
        {
            var index = 0;
            foreach (var element in array.EnumerateArray())
            {
                items.Add(TextValue(element, $"{path}[{index++}]", bad));
            }
        }

        return items;
    }

    private static List<int> IntList(JsonElement o, string name, string parent, List<string> bad)
    {
        var items = new List<int>();
        if (TryArray(o, name, parent, bad, out var array, out var path))
        {
            var index = 0;
            foreach (var element in array.EnumerateArray())
            {
                if (IntValue(element, $"{path}[{index++}]", bad) is { } number)
                {
                    items.Add(number);
                }
            }
        }

        return items;
    }
}
