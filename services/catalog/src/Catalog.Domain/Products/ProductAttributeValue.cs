namespace Catalog.Domain.Products;

/// <summary>
/// One entry of a product's attribute: a list value id or a typed text, never both (FR-CAT-020, FR-CAT-022, D-8).
/// </summary>
public sealed class ProductAttributeValue
{
    private ProductAttributeValue()
    {
    }

    internal ProductAttributeValue(Guid productId, int attributeId, short position, int? valueId, string? text)
    {
        ProductId = productId;
        AttributeId = attributeId;
        Position = position;
        ValueId = valueId;
        Text = text;
    }

    public Guid ProductId { get; private set; }

    public int AttributeId { get; private set; }

    /// <summary>The entry's index within the attribute: picked values first, then typed texts.</summary>
    public short Position { get; private set; }

    public int? ValueId { get; private set; }

    public string? Text { get; private set; }
}
