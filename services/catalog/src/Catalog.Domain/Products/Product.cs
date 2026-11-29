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
}
