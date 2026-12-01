using Catalog.Domain.Categories;
using HiveSpace.BuildingBlocks.Money;

namespace Catalog.Domain.Products;

/// <summary>A live variant the edit keeps, at its new place; <see cref="Stock"/> is <c>null</c> when it is unchanged (D-4).</summary>
public sealed record KeptVariant(Variant Variant, int Position, Money Price, int? Stock);

public sealed record AddedVariant(Guid Id, int Position, IReadOnlyList<string> OptionValues, Money Price, int Stock);

/// <summary>The on-hand total Inventory must set for a variant.</summary>
public sealed record VariantStockTarget(Guid VariantId, int OnHand);

/// <summary>What an edit does to a product's variants.</summary>
public sealed record EditPlan(IReadOnlyList<KeptVariant> Kept, IReadOnlyList<AddedVariant> Added, IReadOnlyList<Variant> Removed)
{
    /// <summary>The kept variants with a new stock value, and every added variant.</summary>
    public IReadOnlyList<VariantStockTarget> Targets =>
    [
        .. Kept.Where(k => k.Stock is not null).Select(k => new VariantStockTarget(k.Variant.Id, k.Stock!.Value)),
        .. Added.Select(a => new VariantStockTarget(a.Id, a.Stock)),
    ];

    /// <summary>The removed variants, whose stock Inventory must retire.</summary>
    public IReadOnlyList<Guid> Retire => [.. Removed.Select(v => v.Id)];
}

/// <summary>Either the errors (every one found) or the plan.</summary>
public sealed record EditPlanResult(IReadOnlyList<DomainError> Errors, EditPlan? Plan);

/// <summary>
/// The edit rules that need the stored product (FEAT-013 §3.4, BR-013-3, BR-013-4): a kept variant is its id plus its
/// unchanged combination (D-5). Adding or removing a whole option therefore removes every old variant.
/// </summary>
public static class ProductEdit
{
    private const string NotFound = "catalog.variant_not_found";
    private const string CombinationChanged = "catalog.variant_combination_changed";

    /// <summary>
    /// The edit rules on the request as sent, so they are reported together with the validator's failures when it refuses
    /// the product. A value is compared in the spelling of the submitted option it names, as the validator would store it.
    /// </summary>
    public static IReadOnlyList<DomainError> Check(Product current, ProductDraft draft)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(draft);
        var live = current.LiveVariants.ToDictionary(v => v.Id);
        var seen = new HashSet<Guid>();
        var errors = new List<DomainError>();
        for (var k = 0; k < draft.Variants.Count; k++)
        {
            if (draft.Variants[k].VariantId is { } id
                && Rule(live, seen, id, Spelled(draft.Variants[k].OptionValues, draft.Options), k) is { } error)
            {
                errors.Add(error);
            }
        }

        return errors;
    }

    /// <summary>Matches the valid product's variants to the live ones by id; new variants take ids from <paramref name="newId"/>.</summary>
    public static EditPlanResult Plan(Product current, ValidProduct next, Func<Guid> newId)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(newId);
        var live = current.LiveVariants.ToDictionary(v => v.Id);
        var seen = new HashSet<Guid>();
        var errors = new List<(int Index, DomainError Error)>();
        var kept = new List<KeptVariant>();
        var added = new List<AddedVariant>();
        for (var position = 0; position < next.Variants.Count; position++)
        {
            var variant = next.Variants[position];
            if (variant.VariantId is not { } id)
            {
                var stock = variant.Stock ?? throw new ArgumentException("A new variant needs its stock.", nameof(next));
                added.Add(new AddedVariant(newId(), position, variant.OptionValues, variant.Price, stock));
            }
            else if (Rule(live, seen, id, variant.OptionValues, variant.RequestIndex) is { } error)
            {
                errors.Add((variant.RequestIndex, error));
            }
            else
            {
                kept.Add(new KeptVariant(live[id], position, variant.Price, variant.Stock));
            }
        }

        if (errors.Count > 0)
        {
            return new EditPlanResult([.. errors.OrderBy(e => e.Index).Select(e => e.Error)], null);
        }

        var removed = live.Values.Where(v => !seen.Contains(v.Id)).OrderBy(v => v.Position);
        return new EditPlanResult([], new EditPlan(kept, added, [.. removed]));
    }

    private static DomainError? Rule(
        Dictionary<Guid, Variant> live, HashSet<Guid> seen, Guid id, IEnumerable<string?> combination, int requestIndex)
    {
        if (!live.TryGetValue(id, out var stored) || !seen.Add(id))
        {
            return new DomainError($"variants[{requestIndex}].variantId", NotFound);
        }

        return stored.OptionValues.SequenceEqual(combination, StringComparer.Ordinal)
            ? null
            : new DomainError($"variants[{requestIndex}].optionValues", CombinationChanged);
    }

    private static IEnumerable<string?> Spelled(IReadOnlyList<string?> values, IReadOnlyList<OptionDraft> options) =>
        values.Select((raw, i) =>
        {
            var cleaned = NameCleaner.Clean(raw);
            return i >= options.Count ? cleaned : options[i].Values
                .Select(NameCleaner.Clean)
                .FirstOrDefault(v => string.Equals(v, cleaned, StringComparison.OrdinalIgnoreCase)) ?? cleaned;
        });
}
