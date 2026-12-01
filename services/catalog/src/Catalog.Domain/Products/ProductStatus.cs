namespace Catalog.Domain.Products;

/// <summary>A product's lifecycle state. Creating publishes it, so a new product is Active (BR-012-1); the seller may take it
/// off sale and put it back (FR-CAT-008, FR-CAT-009).</summary>
public enum ProductStatus
{
    Active,
    Inactive,
}
