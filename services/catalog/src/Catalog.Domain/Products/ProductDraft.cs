using Catalog.Domain.Categories;
using HiveSpace.BuildingBlocks.Money;

namespace Catalog.Domain.Products;

/// <summary>A create request as the seller sent it, before cleaning or checks (FEAT-012 §3.1).</summary>
public sealed record ProductDraft(
    int? CategoryId,
    string? Title,
    string? Description,
    IReadOnlyList<AttributeDraft> Attributes,
    IReadOnlyList<OptionDraft> Options,
    IReadOnlyList<VariantDraft> Variants);

public sealed record AttributeDraft(int AttributeId, IReadOnlyList<int> ValueIds, IReadOnlyList<string?> Texts);

public sealed record OptionDraft(string? Name, IReadOnlyList<string?> Values);

/// <summary>
/// Amounts and stock are decimals so a fraction is reported with every other error (D-14). An edit names a kept variant by
/// <see cref="VariantId"/> and may then leave <see cref="Stock"/> out, which means "unchanged" (FEAT-013 §3.4, D-4).
/// </summary>
public sealed record VariantDraft(
    IReadOnlyList<string?> OptionValues, decimal PriceAmount, string? PriceCurrency, decimal? Stock, Guid? VariantId = null);

/// <summary>A leaf's effective attribute as the validator needs it (FR-CAT-020, FR-CAT-022, FR-CAT-023).</summary>
public sealed record AttributeRule(
    int Id,
    bool Required,
    AttributeKind Kind,
    bool AllowsMultiple,
    int MaxValues,
    bool AllowsCustomValue,
    IReadOnlyDictionary<string, int> ValuesByName,
    IReadOnlySet<int> ValueIds)
{
    /// <summary>The most entries the attribute takes: 1 for single choice and text, its maximum for multiple choice.</summary>
    public int Limit => Kind == AttributeKind.List && AllowsMultiple ? MaxValues : 1;

    /// <summary>
    /// Builds the rule from FEAT-014's link, definition and values. Each value's vi and en names, cleaned and ignoring case,
    /// map to its id, so text typed in either language matches; the first value wins a name two values share.
    /// </summary>
    public static AttributeRule From(CategoryAttribute link, AttributeDefinition definition, IEnumerable<AttributeValue> values)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(definition);
        var list = values.ToList();
        var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in list)
        {
            foreach (var name in new[] { value.Name.Vi, value.Name.En })
            {
                if (NameCleaner.Clean(name) is { } cleaned)
                {
                    byName.TryAdd(cleaned, value.Id);
                }
            }
        }

        return new AttributeRule(
            definition.Id,
            link.IsRequired,
            definition.Kind,
            definition.AllowsMultiple,
            definition.MaxValues,
            definition.AllowsCustomValue,
            byName,
            list.Select(v => v.Id).ToHashSet());
    }
}

/// <summary>What the validator knows about the chosen category.</summary>
public sealed record CategoryFacts(bool Exists, bool IsLeaf, IReadOnlyList<AttributeRule> Attributes)
{
    public static readonly CategoryFacts Missing = new(false, false, []);
}

/// <summary>A broken rule at a request field, with the numbers its message names (D-7).</summary>
public sealed record DomainError(string Field, string Code, IReadOnlyDictionary<string, long>? Args = null);

/// <summary>A product that passed every rule: cleaned texts, merged attribute entries and the variants in grid order.</summary>
public sealed record ValidProduct(
    int CategoryId,
    string Title,
    string Description,
    IReadOnlyList<ValidAttribute> Attributes,
    IReadOnlyList<ValidOption> Options,
    IReadOnlyList<ValidVariant> Variants);

public sealed record ValidAttribute(int AttributeId, IReadOnlyList<int> ValueIds, IReadOnlyList<string> Texts);

public sealed record ValidOption(string Name, IReadOnlyList<string> Values);

/// <summary><see cref="RequestIndex"/> is the entry's place in the request, so an edit rule can name its field.</summary>
public sealed record ValidVariant(
    IReadOnlyList<string> OptionValues, Money Price, int? Stock, Guid? VariantId = null, int RequestIndex = 0);

/// <summary>Either the errors (every one found) or the valid product.</summary>
public sealed record ValidationResult(IReadOnlyList<DomainError> Errors, ValidProduct? Product)
{
    public bool IsValid => Product is not null;
}
