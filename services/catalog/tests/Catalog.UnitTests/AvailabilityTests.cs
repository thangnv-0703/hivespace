using Catalog.Domain.Products;
using Xunit;

namespace Catalog.UnitTests;

public sealed class AvailabilityTests
{
    [Theory]
    [InlineData(11L, AvailabilityState.InStock, null)] // AC-015-2.5
    [InlineData(10L, AvailabilityState.LowStock, 10L)] // AC-015-2.6
    [InlineData(1L, AvailabilityState.LowStock, 1L)]
    [InlineData(0L, AvailabilityState.SoldOut, null)] // AC-015-2.7
    [InlineData(-1L, AvailabilityState.SoldOut, null)]
    [InlineData(null, AvailabilityState.Unknown, null)] // BR-015-7
    public void The_state_follows_the_available_quantity(long? available, AvailabilityState state, long? remaining) =>
        Assert.Equal(new Availability(state, remaining), Availability.From(available));
}
