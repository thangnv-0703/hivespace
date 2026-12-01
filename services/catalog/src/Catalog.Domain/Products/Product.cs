namespace Catalog.Domain.Products;

/// <summary>
/// A seller's product in one leaf category, with its options, variants and attribute values (FR-CAT-001, FR-CAT-002).
/// It belongs to one shop; the idempotency key makes a retried create return the first product (D-3).
/// </summary>
public sealed class Product
{
    private Product()
    {
        Title = string.Empty;
        Description = string.Empty;
    }

    /// <summary>UUID v7 (ADR-0009).</summary>
    public Guid Id { get; private set; }

    public Guid ShopId { get; private set; }

    public int CategoryId { get; private set; }

    public string Title { get; private set; }

    /// <summary>Plain text with <c>\n</c> line breaks (BR-012-12).</summary>
    public string Description { get; private set; }

    public ProductStatus Status { get; private set; }

    /// <summary>1 at creation; carried by <c>ProductChanged</c> (§3.4).</summary>
    public int Version { get; private set; }

    public Guid IdempotencyKey { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>The <c>Idempotency-Key</c> of the last applied edit, so a retried save replays instead of conflicting (FEAT-013 D-6).</summary>
    public Guid? LastEditKey { get; private set; }

    public List<ProductOption> Options { get; private set; } = [];

    public List<Variant> Variants { get; private set; } = [];

    public List<ProductAttributeValue> Attributes { get; private set; } = [];

    /// <summary>The variants on offer, in grid order; removed ones stay stored for earlier orders (FEAT-013 D-2).</summary>
    public IReadOnlyList<Variant> LiveVariants => [.. Variants.Where(v => v.IsLive).OrderBy(v => v.Position)];

    /// <summary>The sum of the live variants' initial stock (AC-012-1.2).</summary>
    public int TotalStock => LiveVariants.Sum(v => v.InitialStock);

    /// <summary>
    /// Creates a product from a validated one: Active at once (BR-012-1), version 1, variants in grid order with UUID v7 ids
    /// from <paramref name="newId"/>, and one attribute row per merged entry, picked values before typed texts (D-8).
    /// </summary>
    public static Product Create(ValidProduct valid, Guid shopId, Guid idempotencyKey, Func<Guid> newId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(valid);
        ArgumentNullException.ThrowIfNull(newId);
        var id = newId();
        var product = new Product
        {
            Id = id,
            ShopId = shopId,
            CategoryId = valid.CategoryId,
            Title = valid.Title,
            Description = valid.Description,
            Status = ProductStatus.Active,
            Version = 1,
            IdempotencyKey = idempotencyKey,
            CreatedAt = now,
            UpdatedAt = now,
        };

        for (var k = 0; k < valid.Variants.Count; k++)
        {
            var v = valid.Variants[k];
            var stock = v.Stock ?? throw new ArgumentException("A new variant needs its stock.", nameof(valid));
            product.Variants.Add(new Variant(newId(), id, k, v.OptionValues, v.Price, stock));
        }

        product.ReplaceOptionsAndAttributes(valid);
        return product;
    }

    /// <summary>
    /// Saves a validated edit with its plan (FEAT-013 §3.3): replaces the category, texts, options and attributes, reprices
    /// kept variants, adds new ones and marks the rest removed. The status stays as it is (BR-013-10).
    /// </summary>
    public void ApplyEdit(ValidProduct next, EditPlan plan, Guid editKey, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(plan);
        CategoryId = next.CategoryId;
        Title = next.Title;
        Description = next.Description;
        ReplaceOptionsAndAttributes(next);

        foreach (var removed in plan.Removed)
        {
            removed.Remove(now);
        }

        foreach (var kept in plan.Kept)
        {
            kept.Variant.Reprice(kept.Price);
            kept.Variant.MoveTo(kept.Position);
        }

        foreach (var added in plan.Added)
        {
            Variants.Add(new Variant(added.Id, Id, added.Position, added.OptionValues, added.Price, added.Stock));
        }

        LastEditKey = editKey;
        Touch(now);
    }

    /// <summary>Takes the product off sale (FR-CAT-008); <c>false</c> when it already was, and nothing changes.</summary>
    public bool Deactivate(DateTimeOffset now) => ChangeStatus(ProductStatus.Inactive, now);

    /// <summary>Puts the product back on sale (FR-CAT-009); <c>false</c> when it already was, and nothing changes.</summary>
    public bool Reactivate(DateTimeOffset now) => ChangeStatus(ProductStatus.Active, now);

    private bool ChangeStatus(ProductStatus status, DateTimeOffset now)
    {
        if (Status == status)
        {
            return false;
        }

        Status = status;
        Touch(now);
        return true;
    }

    private void Touch(DateTimeOffset now)
    {
        Version++;
        UpdatedAt = now;
    }

    private void ReplaceOptionsAndAttributes(ValidProduct valid)
    {
        Options.Clear();
        for (var i = 0; i < valid.Options.Count; i++)
        {
            Options.Add(new ProductOption(Id, (short)i, valid.Options[i].Name, valid.Options[i].Values));
        }

        Attributes.Clear();
        foreach (var attribute in valid.Attributes)
        {
            short position = 0;
            foreach (var valueId in attribute.ValueIds)
            {
                Attributes.Add(new ProductAttributeValue(Id, attribute.AttributeId, position++, valueId, null));
            }

            foreach (var text in attribute.Texts)
            {
                Attributes.Add(new ProductAttributeValue(Id, attribute.AttributeId, position++, null, text));
            }
        }
    }
}
