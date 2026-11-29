using System.Globalization;
using System.Text;

namespace Catalog.Domain.Categories;

/// <summary>Cleans multi-line seller text such as a product description (BR-012-12, FEAT-012 D-6).</summary>
public static class TextCleaner
{
    /// <summary>
    /// NFC-normalizes, turns <c>\r\n</c> and <c>\r</c> into <c>\n</c>, drops control and format characters except <c>\n</c>,
    /// turns a tab into a space, trims each line's trailing whitespace and the whole text's leading and trailing blank
    /// lines. Markup is plain text and stays as typed. Returns <c>null</c> when nothing is left.
    /// </summary>
    public static string? CleanMultiline(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        var text = raw.Normalize(NormalizationForm.FormC).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c == '\n')
            {
                builder.Append(c);
                continue;
            }

            if (c == '\t')
            {
                builder.Append(' ');
                continue;
            }

            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category is UnicodeCategory.Control or UnicodeCategory.Format)
            {
                continue;
            }

            builder.Append(c);
        }

        var lines = builder.ToString().Split('\n').Select(l => l.TrimEnd()).ToList();
        while (lines.Count > 0 && lines[0].Trim().Length == 0)
        {
            lines.RemoveAt(0);
        }

        while (lines.Count > 0 && lines[^1].Trim().Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines.Count == 0 ? null : string.Join('\n', lines);
    }

    /// <summary>The length as the seller sees it: Unicode code points of the (already NFC) text (D-6).</summary>
    public static int CodePoints(string text) => text.EnumerateRunes().Count();
}
