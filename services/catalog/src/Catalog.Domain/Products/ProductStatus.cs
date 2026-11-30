namespace Catalog.Domain.Products;

/// <summary>A product's lifecycle state. Creating publishes it, so a new product is Active (BR-012-1); FEAT-013 adds more.</summary>
public enum ProductStatus
{
    Active,
}
