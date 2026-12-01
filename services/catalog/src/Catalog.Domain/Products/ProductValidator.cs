using Catalog.Domain.Categories;
using HiveSpace.BuildingBlocks.Money;

namespace Catalog.Domain.Products;

/// <summary>
/// The rules of FEAT-012 design §3.2 (FR-CAT-002, FR-CAT-004, FR-CAT-005, FR-CAT-020, FR-CAT-022, FR-CAT-023, BR-012-3..9,
/// BR-012-12). Pure: it collects every failure in one pass (AC-012-3.1) or returns the cleaned, normalized product.
/// </summary>
public static class ProductValidator
{
    public static ValidationResult Validate(ProductDraft draft, CategoryFacts facts)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(facts);
        var errors = new List<DomainError>();

        var categoryOk = CheckCategory(draft.CategoryId, facts, errors);
        var title = CheckText(draft.Title, NameCleaner.Clean, "title", "title", ProductLimits.TitleMin, ProductLimits.TitleMax, errors);
        var description = CheckText(
            draft.Description, TextCleaner.CleanMultiline, "description", "description", ProductLimits.DescriptionMin, ProductLimits.DescriptionMax, errors);
        var attributes = categoryOk ? CheckAttributes(draft.Attributes, facts.Attributes, errors) : [];
        var options = CheckOptions(draft.Options, errors);
        var variants = CheckVariants(draft.Variants, options, errors);

        return errors.Count > 0
            ? new ValidationResult(errors, null)
            : new ValidationResult([], new ValidProduct(draft.CategoryId!.Value, title!, description!, attributes, options!, variants!));
    }

    private static Dictionary<string, long> Max(long max) => new() { ["max"] = max };

    private static Dictionary<string, long> Min(long min) => new() { ["min"] = min };

    private static bool CheckCategory(int? categoryId, CategoryFacts facts, List<DomainError> errors)
    {
        var code = categoryId is null or 0 ? "catalog.category_required"
            : !facts.Exists ? "catalog.category_not_found"
            : !facts.IsLeaf ? "catalog.category_not_leaf"
            : null;
        if (code is not null)
        {
            errors.Add(new DomainError("categoryId", code));
        }

        return code is null;
    }

    /// <summary>Cleans a text and checks it is present and within its length in code points.</summary>
    private static string? CheckText(string? raw, Func<string?, string?> clean, string field, string name, int min, int max, List<DomainError> errors)
    {
        var cleaned = clean(raw);
        if (cleaned is null)
        {
            errors.Add(new DomainError(field, $"catalog.{name}_required"));
            return null;
        }

        var length = TextCleaner.CodePoints(cleaned);
        if (length < min)
        {
            errors.Add(new DomainError(field, $"catalog.{name}_too_short", Min(min)));
            return null;
        }

        if (length > max)
        {
            errors.Add(new DomainError(field, $"catalog.{name}_too_long", Max(max)));
            return null;
        }

        return cleaned;
    }

    private static List<ValidAttribute> CheckAttributes(IReadOnlyList<AttributeDraft> drafts, IReadOnlyList<AttributeRule> rules, List<DomainError> errors)
    {
        var byId = rules.ToDictionary(r => r.Id);
        var counts = drafts.GroupBy(d => d.AttributeId).ToDictionary(g => g.Key, g => g.Count());
        var valid = new Dictionary<int, ValidAttribute>();
        var failed = new HashSet<int>();

        foreach (var draft in drafts)
        {
            var field = $"attributes[{draft.AttributeId}]";
            if (failed.Contains(draft.AttributeId) || valid.ContainsKey(draft.AttributeId))
            {
                continue;
            }

            if (!byId.TryGetValue(draft.AttributeId, out var rule) || counts[draft.AttributeId] > 1)
            {
                errors.Add(new DomainError(field, "catalog.attribute_not_in_category"));
                failed.Add(draft.AttributeId);
                continue;
            }

            var (entry, error) = Merge(draft, rule, field);
            if (error is not null)
            {
                errors.Add(error);
                failed.Add(draft.AttributeId);
            }
            else if (entry is not null)
            {
                valid[draft.AttributeId] = entry;
            }
        }

        foreach (var rule in rules.Where(r => r.Required && !valid.ContainsKey(r.Id) && !failed.Contains(r.Id)))
        {
            errors.Add(new DomainError($"attributes[{rule.Id}]", "catalog.attribute_required"));
        }

        // In the category's order, so stored positions and events read the same way as the form.
        return [.. rules.Where(r => valid.ContainsKey(r.Id)).Select(r => valid[r.Id])];
    }

    /// <summary>
    /// The attribute entry rules (BR-012-7): typed text equal to a list value becomes that value; picked and matched ids
    /// merge as a set, the other texts merge ignoring case keeping the first spelling, and the merged count is what is
    /// checked against the maximum (AC-012-1.15). A blank entry returns neither an entry nor an error.
    /// </summary>
    private static (ValidAttribute? Entry, DomainError? Error) Merge(AttributeDraft draft, AttributeRule rule, string field)
    {
        var isText = rule.Kind == AttributeKind.Text;
        if (draft.ValueIds.Count > 0 && (isText || draft.ValueIds.Any(id => !rule.ValueIds.Contains(id))))
        {
            return (null, new DomainError(field, "catalog.attribute_value_invalid"));
        }

        if (draft.Texts.Count > 0 && !isText && !rule.AllowsCustomValue)
        {
            return (null, new DomainError(field, "catalog.attribute_value_invalid"));
        }

        var ids = new List<int>();
        foreach (var id in draft.ValueIds.Where(id => !ids.Contains(id)))
        {
            ids.Add(id);
        }

        var texts = new List<string>();
        foreach (var raw in draft.Texts)
        {
            var text = NameCleaner.Clean(raw);
            if (text is null)
            {
                return (null, new DomainError(field, "catalog.attribute_text_required"));
            }

            if (TextCleaner.CodePoints(text) > ProductLimits.AttributeTextMax)
            {
                return (null, new DomainError(field, "catalog.attribute_text_too_long", Max(ProductLimits.AttributeTextMax)));
            }

            if (!isText && rule.ValuesByName.TryGetValue(text, out var matched))
            {
                if (!ids.Contains(matched))
                {
                    ids.Add(matched);
                }
            }
            else if (!texts.Contains(text, StringComparer.OrdinalIgnoreCase))
            {
                texts.Add(text);
            }
        }

        if (ids.Count + texts.Count > rule.Limit)
        {
            return (null, new DomainError(field, "catalog.attribute_too_many_values", Max(rule.Limit)));
        }

        return ids.Count + texts.Count == 0 ? (null, null) : (new ValidAttribute(rule.Id, ids, texts), null);
    }

    /// <summary>The options, cleaned; <c>null</c> when any option rule failed (the grid then cannot be checked).</summary>
    private static List<ValidOption>? CheckOptions(IReadOnlyList<OptionDraft> drafts, List<DomainError> errors)
    {
        if (drafts.Count > ProductLimits.MaxOptions)
        {
            errors.Add(new DomainError("options", "catalog.too_many_options", Max(ProductLimits.MaxOptions)));
            return null;
        }

        var options = new List<ValidOption>();
        var ok = true;
        for (var i = 0; i < drafts.Count; i++)
        {
            var name = NameCleaner.Clean(drafts[i].Name);
            if (name is null)
            {
                errors.Add(new DomainError($"options[{i}].name", "catalog.option_name_required"));
                ok = false;
            }
            else if (TextCleaner.CodePoints(name) > ProductLimits.OptionNameMax)
            {
                errors.Add(new DomainError($"options[{i}].name", "catalog.option_name_too_long", Max(ProductLimits.OptionNameMax)));
                ok = false;
            }

            var rawValues = drafts[i].Values;
            if (rawValues.Count == 0)
            {
                errors.Add(new DomainError($"options[{i}].values", "catalog.option_values_required"));
                ok = false;
                continue;
            }

            if (rawValues.Count > ProductLimits.OptionValuesMax)
            {
                errors.Add(new DomainError($"options[{i}].values", "catalog.option_too_many_values", Max(ProductLimits.OptionValuesMax)));
                ok = false;
                continue;
            }

            var values = new List<string>();
            for (var j = 0; j < rawValues.Count; j++)
            {
                var field = $"options[{i}].values[{j}]";
                var value = NameCleaner.Clean(rawValues[j]);
                if (value is null)
                {
                    errors.Add(new DomainError(field, "catalog.option_value_required"));
                    ok = false;
                }
                else if (TextCleaner.CodePoints(value) > ProductLimits.OptionValueMax)
                {
                    errors.Add(new DomainError(field, "catalog.option_value_too_long", Max(ProductLimits.OptionValueMax)));
                    ok = false;
                }
                else if (values.Contains(value, StringComparer.OrdinalIgnoreCase))
                {
                    // BR-012-5: two equal values would make two equal combinations (AC-012-3.4).
                    errors.Add(new DomainError(field, "catalog.variant_duplicate"));
                    ok = false;
                }
                else
                {
                    values.Add(value);
                }
            }

            if (name is not null)
            {
                options.Add(new ValidOption(name, values));
            }
        }

        return ok ? options : null;
    }

    /// <summary>Each variant's price and stock, then the grid check (BR-012-4, D-11); the variants come back in grid order.</summary>
    private static List<ValidVariant>? CheckVariants(IReadOnlyList<VariantDraft> drafts, List<ValidOption>? options, List<DomainError> errors)
    {
        var before = errors.Count;
        var priced = new Dictionary<int, (Money Price, int? Stock)>();
        for (var k = 0; k < drafts.Count; k++)
        {
            var price = CheckPrice(drafts[k], $"variants[{k}].price", errors);
            // A kept variant may leave its stock out; a new one may not (FEAT-013 §3.4).
            var stockOmitted = drafts[k].Stock is null && drafts[k].VariantId is not null;
            var stock = stockOmitted ? null : CheckStock(drafts[k].Stock, $"variants[{k}].stock", errors);
            if (price is { } p && (stockOmitted || stock is not null))
            {
                priced[k] = (p, stock);
            }
        }

        if (options is null)
        {
            return null;
        }

        var size = options.Aggregate(1L, (n, o) => n * o.Values.Count);
        if (size > ProductLimits.MaxVariants)
        {
            errors.Add(new DomainError("variants", "catalog.too_many_variants", Max(ProductLimits.MaxVariants)));
            return null;
        }

        var grid = Grid(options);
        var byCombination = new Dictionary<string, int>(StringComparer.Ordinal);
        var mismatch = drafts.Count != grid.Count;
        for (var k = 0; k < drafts.Count && !mismatch; k++)
        {
            var key = Key(drafts[k].OptionValues, options);
            mismatch = key is null || !byCombination.TryAdd(key, k);
        }

        if (mismatch)
        {
            errors.Add(new DomainError("variants", "catalog.variant_grid_mismatch"));
            return null;
        }

        if (errors.Count > before)
        {
            return null;
        }

        return [.. grid.Select(combination =>
        {
            var k = byCombination[string.Join('\u001F', combination)];
            return new ValidVariant(combination, priced[k].Price, priced[k].Stock, drafts[k].VariantId, k);
        })];
    }

    private static Money? CheckPrice(VariantDraft draft, string field, List<DomainError> errors)
    {
        if (!Currencies.TryGetEnabled(draft.PriceCurrency, out var currency))
        {
            errors.Add(new DomainError(field, "catalog.price_currency_unsupported"));
            return null;
        }

        // Minor units must be whole: with VND's exponent 0 that is whole dong (AC-012-3.3).
        if (draft.PriceAmount != decimal.Truncate(draft.PriceAmount))
        {
            errors.Add(new DomainError(field, "catalog.price_not_whole"));
            return null;
        }

        if (draft.PriceAmount < ProductLimits.PriceMin || draft.PriceAmount > ProductLimits.PriceMax)
        {
            errors.Add(new DomainError(field, "catalog.price_out_of_range", new Dictionary<string, long>
            {
                ["min"] = ProductLimits.PriceMin,
                ["max"] = ProductLimits.PriceMax,
            }));
            return null;
        }

        return new Money((long)draft.PriceAmount, currency.Code);
    }

    private static int? CheckStock(decimal? value, string field, List<DomainError> errors)
    {
        if (value is not { } stock || stock != decimal.Truncate(stock) || stock < 0 || stock > ProductLimits.StockMax)
        {
            errors.Add(new DomainError(field, "catalog.stock_invalid", Max(ProductLimits.StockMax)));
            return null;
        }

        return (int)stock;
    }

    /// <summary>Every combination of the option values, the first option varying slowest; one empty combination without options.</summary>
    private static List<string[]> Grid(List<ValidOption> options)
    {
        var grid = new List<string[]> { Array.Empty<string>() };
        foreach (var option in options)
        {
            grid = [.. grid.SelectMany(prefix => option.Values.Select(v => (string[])[.. prefix, v]))];
        }

        return grid;
    }

    /// <summary>
    /// The combination key in the options' own spelling, or <c>null</c> when the variant has the wrong number of values or a
    /// value that is not in its option.
    /// </summary>
    private static string? Key(IReadOnlyList<string?> values, List<ValidOption> options)
    {
        if (values.Count != options.Count)
        {
            return null;
        }

        var parts = new string[values.Count];
        for (var i = 0; i < values.Count; i++)
        {
            var cleaned = NameCleaner.Clean(values[i]);
            var match = cleaned is null ? null : options[i].Values.FirstOrDefault(v => string.Equals(v, cleaned, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                return null;
            }

            parts[i] = match;
        }

        return string.Join('\u001F', parts);
    }
}
