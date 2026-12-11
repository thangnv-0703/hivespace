using Catalog.Application.Abstractions;
using Catalog.Domain.Products;
using IEventOutbox = Catalog.Application.Abstractions.IEventOutbox;

namespace Catalog.Application.Features.Products;

/// <summary>Payload of <c>ProductChanged/v1</c>, a full snapshot (FEAT-012 §3.4).</summary>
public sealed record ProductChangedData(
    Guid ProductId,
    Guid ShopId,
    int CategoryId,
    string Title,
    string Description,
    string Status,
    IReadOnlyList<ProductChangedAttribute> Attributes,
    IReadOnlyList<ProductChangedOption> Options,
    IReadOnlyList<ProductChangedVariant> Variants,
    int Version,
    DateTimeOffset ChangedAt,
    DateTimeOffset CreatedAt);

public sealed record ProductChangedAttribute(int AttributeId, IReadOnlyList<int> ValueIds, IReadOnlyList<string> Texts);

public sealed record ProductChangedOption(string Name, IReadOnlyList<string> Values);

public sealed record ProductChangedVariant(Guid VariantId, IReadOnlyList<string> OptionValues, MoneyData Price);

public sealed record MoneyData(long Amount, string Currency);

/// <summary>Payload of <c>VariantCreated/v1</c>, one per new variant; Inventory creates the stock row from it (D-9).</summary>
public sealed record VariantCreatedData(Guid VariantId, Guid ProductId, Guid ShopId, int OnHand, DateTimeOffset CreatedAt);

/// <summary>
/// Adds a product's events to the caller's unit of work, correlated by the product id, so create, edit and status change
/// build one payload (FEAT-013 §3.8).
/// </summary>
public sealed class ProductEventStager(IEventOutbox outbox)
{
    public const string ProductChangedEvent = "ProductChanged";
    public const string VariantCreatedEvent = "VariantCreated";

    /// <summary>The product as it is now, with its live variants only.</summary>
    public void ProductChanged(Product product, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(product);
        outbox.Stage(ProductChangedEvent, 1, product.Id.ToString(), new ProductChangedData(
            product.Id,
            product.ShopId,
            product.CategoryId,
            product.Title,
            product.Description,
            ProductMapping.Status(product.Status),
            ProductMapping.Attributes(product),
            ProductMapping.Options(product),
            [.. product.LiveVariants.Select(v => new ProductChangedVariant(v.Id, v.OptionValues, ProductMapping.Money(v.Price)))],
            product.Version,
            now,
            product.CreatedAt));
    }

    /// <summary><paramref name="added"/> are the variants this save added, with their initial stock.</summary>
    public void VariantsCreated(Product product, IEnumerable<Variant> added, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(added);
        foreach (var variant in added)
        {
            outbox.Stage(
                VariantCreatedEvent, 1, product.Id.ToString(),
                new VariantCreatedData(variant.Id, product.Id, product.ShopId, variant.InitialStock, now));
        }
    }
}
