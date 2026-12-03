using System.Globalization;
using System.Text;
using Identity.Domain;

namespace Identity.Application.Features.Seed;

/// <summary>
/// The secret password pattern of the catalog seed (BR-039-7, D-6): text with the placeholders <c>{name}</c> (the shop name) and
/// <c>{ascii}</c> (the name without Vietnamese marks, ASCII letters and digits only). It is a class with a hidden
/// <see cref="ToString"/>, so a stray log line cannot print it (AC-039-4.6).
/// </summary>
public sealed class SeedPasswordPattern
{
    public const string MissingCode = "seed.password_pattern_missing";
    public const string InvalidCode = "seed.password_pattern_invalid";

    private const string NamePlaceholder = "{name}";
    private const string AsciiPlaceholder = "{ascii}";

    private readonly string _pattern;

    private SeedPasswordPattern(string pattern) => _pattern = pattern;

    /// <summary>The pattern, or the report code that says why not: missing or empty, or no placeholder in it.</summary>
    public static (SeedPasswordPattern? Pattern, string? Code) Parse(string? raw)
    {
        var text = (raw ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return (null, MissingCode);
        }

        return text.Contains(NamePlaceholder, StringComparison.Ordinal) || text.Contains(AsciiPlaceholder, StringComparison.Ordinal)
            ? (new SeedPasswordPattern(text), null)
            : (null, InvalidCode);
    }

    /// <summary>The shop's password, built from the dataset name as <see cref="ShopName"/> cleaned it, so a later rename changes nothing.</summary>
    public string For(ShopName name) =>
        _pattern
            .Replace(NamePlaceholder, name.Value, StringComparison.Ordinal)
            .Replace(AsciiPlaceholder, Ascii(name.Value), StringComparison.Ordinal);

    public override string ToString() => nameof(SeedPasswordPattern);

    private static string Ascii(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsAsciiLetterOrDigit(c))
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }
}
