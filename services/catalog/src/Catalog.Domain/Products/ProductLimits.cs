namespace Catalog.Domain.Products;

/// <summary>The product limits of BR-012-3 (FR-CAT-005), in one place for the validator, its messages and the tests.</summary>
public static class ProductLimits
{
    public const int TitleMin = 10;
    public const int TitleMax = 120;
    public const int DescriptionMin = 20;
    public const int DescriptionMax = 5_000;
    public const int MaxOptions = 2;
    public const int OptionNameMax = 20;
    public const int OptionValuesMax = 20;
    public const int OptionValueMax = 30;
    public const int MaxVariants = 50;
    public const long PriceMin = 1_000;
    public const long PriceMax = 100_000_000;
    public const int StockMax = 999_999;

    /// <summary>A typed attribute text, on an open list or a free-text attribute (BR-012-7).</summary>
    public const int AttributeTextMax = 100;
}
