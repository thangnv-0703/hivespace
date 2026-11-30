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

    public List<ProductOption> Options { get; private set; } = [];

    public List<Variant> Variants { get; private set; } = [];

    public List<ProductAttributeValue> Attributes { get; private set; } = [];

    /// <summary>The sum of the variants' initial stock (AC-012-1.2).</summary>
    public int TotalStock => Variants.Sum(v => v.InitialStock);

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

        for (var i = 0; i < valid.Options.Count; i++)
        {
            product.Options.Add(new ProductOption(id, (short)i, valid.Options[i].Name, valid.Options[i].Values));
        }

        for (var k = 0; k < valid.Variants.Count; k++)
        {
            var v = valid.Variants[k];
            product.Variants.Add(new Variant(newId(), id, k, v.OptionValues, v.Price, v.Stock));
        }

        foreach (var attribute in valid.Attributes)
        {
            short position = 0;
            foreach (var valueId in attribute.ValueIds)
            {
                product.Attributes.Add(new ProductAttributeValue(id, attribute.AttributeId, position++, valueId, null));
            }

            foreach (var text in attribute.Texts)
            {
                product.Attributes.Add(new ProductAttributeValue(id, attribute.AttributeId, position++, null, text));
            }
        }

        return product;
    }
}
