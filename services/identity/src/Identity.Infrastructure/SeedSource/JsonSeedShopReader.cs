using System.Text;
using System.Text.Json;
using Identity.Application.Abstractions;

namespace Identity.Infrastructure.SeedSource;

/// <summary>
/// Reads <c>shops.json</c> of a catalog-seed dataset (FEAT-039 §3.2). Each entry keeps its line (counted from the byte offset where its
/// object starts). A file-level fault is a problem that stops the run (AC-039-1.8); a field of the wrong type, or a key outside the
/// format, only marks that entry invalid.
/// </summary>
internal sealed class JsonSeedShopReader : ISeedShopReader
{
    public const string FileName = "shops.json";
    public const string UnreadableCode = "seed.dataset_unreadable";

    private static readonly string[] KnownKeys = ["id", "key", "name", "description", "sellerType"];

    public async Task<SeedShopFile> ReadAsync(string datasetPath, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(datasetPath))
        {
            return Failed(datasetPath, null, "the dataset directory does not exist");
        }

        var path = Path.Combine(datasetPath, FileName);
        if (!File.Exists(path))
        {
            return Failed(FileName, null, "the file is missing");
        }

        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            _ = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failed(FileName, null, ex.Message);
        }
        catch (DecoderFallbackException)
        {
            return Failed(FileName, null, "the file is not UTF-8");
        }

        return Parse(bytes);
    }

    private static SeedShopFile Parse(byte[] bytes)
    {
        var lineStarts = LineStarts(bytes);
        var entries = new List<SeedShopEntry>();
        var problems = new List<SeedProblem>();
        var json = bytes.AsSpan().StartsWith("﻿"u8) ? bytes.AsSpan(3) : bytes.AsSpan();
        var offset = bytes.Length - json.Length;
        try
        {
            var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return Problem(FileName, 1, "the file must be a JSON object");
            }

            var versionOk = false;
            var sawShops = false;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var property = reader.GetString();
                reader.Read();
                if (property == "formatVersion")
                {
                    versionOk = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var v) && v == 1;
                }
                else if (property == "shops" && reader.TokenType == JsonTokenType.StartArray)
                {
                    sawShops = true;
                    ReadShops(ref reader, offset, lineStarts, entries, problems);
                }
                else
                {
                    reader.Skip();
                }
            }

            if (!versionOk)
            {
                problems.Add(Unreadable(FileName, null, "formatVersion must be 1"));
            }

            if (!sawShops)
            {
                problems.Add(Unreadable(FileName, null, "the file must hold a \"shops\" array"));
            }
        }
        catch (JsonException ex)
        {
            problems.Add(Unreadable(FileName, ex.LineNumber is { } n ? (int)n + 1 : null, $"invalid JSON: {ex.Message}"));
        }

        return new SeedShopFile(entries, problems);
    }

    private static void ReadShops(ref Utf8JsonReader reader, int offset, List<long> lineStarts, List<SeedShopEntry> entries, List<SeedProblem> problems)
    {
        var position = 0;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            position++;
            var line = LineOf(lineStarts, offset + reader.TokenStartIndex);
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                problems.Add(Unreadable(FileName, line, $"shop {position} is not a JSON object"));
                reader.Skip();
                continue;
            }

            using var doc = JsonDocument.ParseValue(ref reader);
            entries.Add(Entry(position, line, doc.RootElement));
        }
    }

    private static SeedShopEntry Entry(int position, int line, JsonElement shop)
    {
        var invalid = new List<string>();
        string? Text(string name, bool nullable)
        {
            if (!shop.TryGetProperty(name, out var value))
            {
                return null;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }

            if (!(nullable && value.ValueKind == JsonValueKind.Null))
            {
                invalid.Add(name);
            }

            return null;
        }

        var id = Text("id", false);
        var key = Text("key", false);
        var name = Text("name", false);
        var description = Text("description", true);
        var sellerType = Text("sellerType", false);
        invalid.AddRange(shop.EnumerateObject().Select(p => p.Name).Where(n => !KnownKeys.Contains(n, StringComparer.Ordinal)));
        return new SeedShopEntry(position, line, id, key, name, description, sellerType, invalid);
    }

    private static List<long> LineStarts(byte[] bytes)
    {
        var starts = new List<long> { 0 };
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\n')
            {
                starts.Add(i + 1);
            }
        }

        return starts;
    }

    private static int LineOf(List<long> starts, long byteOffset)
    {
        var index = starts.BinarySearch(byteOffset);
        return (index >= 0 ? index : ~index - 1) + 1;
    }

    private static SeedShopFile Failed(string file, int? line, string message) => Problem(file, line, message);

    private static SeedShopFile Problem(string file, int? line, string message) =>
        new([], [Unreadable(file, line, message)]);

    private static SeedProblem Unreadable(string file, int? line, string message) => new(UnreadableCode, file, line, message);
}
