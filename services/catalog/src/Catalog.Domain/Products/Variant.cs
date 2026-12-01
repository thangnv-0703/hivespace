using HiveSpace.BuildingBlocks.Money;

namespace Catalog.Domain.Products;

/// <summary>One combination of option values with its price (FR-CAT-002, FR-CUR-003). Stock lives in Inventory (D-9).</summary>
public sealed class Variant
{
    private Variant()
    {
        OptionValues = [];
    }

    internal Variant(Guid id, Guid productId, int position, IEnumerable<string> optionValues, Money price, int initialStock)
    {
        Id = id;
        ProductId = productId;
        Position = position;
        OptionValues = [.. optionValues];
        Price = price;
        InitialStock = initialStock;
    }

    /// <summary>UUID v7 (ADR-0009).</summary>
    public Guid Id { get; private set; }

    public Guid ProductId { get; private set; }

    /// <summary>The variant's index in the grid, in option order.</summary>
    public int Position { get; private set; }

    /// <summary><c>OptionValues[i]</c> is a value of option <c>i</c>; empty for a product without options.</summary>
    public List<string> OptionValues { get; private set; }

    public Money Price { get; private set; }

    /// <summary>When an edit removed the variant; <c>null</c> while it is on offer (FEAT-013 D-2).</summary>
    public DateTimeOffset? RemovedAt { get; private set; }

    public bool IsLive => RemovedAt is null;

    /// <summary>The seller's initial stock, carried to <c>VariantCreated</c> and the response; not stored in Catalog (D-9).</summary>
    public int InitialStock { get; private set; }

    /// <summary>Keeps the row with its price and combination, which earlier orders still show (AC-013-2.9).</summary>
    internal void Remove(DateTimeOffset now) => RemovedAt = now;

    internal void Reprice(Money price) => Price = price;

    internal void MoveTo(int position) => Position = position;
}
