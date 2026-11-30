namespace Catalog.Domain.Products;

/// <summary>A seller-named option (such as "Màu") with its values in the seller's order (FR-CAT-002, BR-012-4).</summary>
public sealed class ProductOption
{
    private ProductOption()
    {
        Name = string.Empty;
        Values = [];
    }

    internal ProductOption(Guid productId, short position, string name, IEnumerable<string> values)
    {
        ProductId = productId;
        Position = position;
        Name = name;
        Values = [.. values];
    }

    public Guid ProductId { get; private set; }

    /// <summary>0 or 1: the option's index, and the index of its value in each variant's <see cref="Variant.OptionValues"/>.</summary>
    public short Position { get; private set; }

    public string Name { get; private set; }

    public List<string> Values { get; private set; }
}
