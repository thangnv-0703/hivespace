namespace Catalog.Application.Features.Products;

internal static class StoredClock
{
    /// <summary>Now in microseconds, as <c>timestamptz</c> stores it, so a later read returns the same value.</summary>
    public static DateTimeOffset GetStoredNow(this TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        return now.AddTicks(-(now.Ticks % 10));
    }
}
