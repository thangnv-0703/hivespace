using Catalog.Infrastructure;
using Catalog.Infrastructure.Persistence;
using HiveSpace.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Catalog.IntegrationTests;

/// <summary>
/// FEAT-012 T7 (D-2, D-5): Identity's shop events reach the snapshot through Catalog's own inbox registrations
/// (<see cref="InboxDispatcher{TContext}"/> with the handlers <c>AddCatalogInfrastructure</c> registers), without a broker.
/// </summary>
public sealed class ShopSnapshotProjectionTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private IHost? _host;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["ConnectionStrings:catalogdb"] = postgres.ConnectionString;
        builder.Configuration["ConnectionStrings:messaging"] = "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=dW51c2Vk;UseDevelopmentEmulator=true";
        builder.AddCatalogInfrastructure();
        _host = builder.Build();
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        _host?.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task<InboxOutcome> DeliverAsync(EventEnvelope envelope)
    {
        await using var scope = _host!.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InboxDispatcher<CatalogDbContext>>().ProcessAsync(envelope, Ct);
    }

    private static EventEnvelope Registered(Guid shopId, Guid owner, string sellerType = "individual") =>
        EventEnvelope.Create("ShopRegistered", 1, "identity", shopId.ToString(), new
        {
            shopId,
            ownerUserId = owner,
            name = "Tiệm Bánh An",
            sellerType,
            registeredAt = DateTimeOffset.UtcNow,
        });

    private static EventEnvelope Changed(Guid shopId, Guid owner, int version, bool address, bool payout, string name = "Tiệm Bánh An", string sellerType = "individual") =>
        EventEnvelope.Create("ShopChanged", 1, "identity", shopId.ToString(), new
        {
            shopId,
            ownerUserId = owner,
            name,
            description = (string?)null,
            sellerType,
            pickupAddressSet = address,
            payoutSet = payout,
            setupComplete = address && payout,
            version,
            changedAt = DateTimeOffset.UtcNow,
        });

    private async Task<(bool Address, bool Payout, int Version, string Name)?> SnapshotAsync(Guid shopId)
    {
        await using var db = postgres.CreateContext();
        var s = await db.ShopSnapshots.SingleOrDefaultAsync(x => x.ShopId == shopId, Ct);
        return s is null ? null : (s.PickupAddressSet, s.PayoutSet, s.Version, s.Name);
    }

    private async Task<string> SellerTypeAsync(Guid shopId)
    {
        await using var db = postgres.CreateContext();
        return (await db.ShopSnapshots.SingleAsync(x => x.ShopId == shopId, Ct)).SellerType;
    }

    [Fact]
    public async Task Both_event_types_set_the_seller_type()
    {
        var (registeredShop, changedShop) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        await DeliverAsync(Registered(registeredShop, Guid.CreateVersion7(), "business"));
        await DeliverAsync(Changed(changedShop, Guid.CreateVersion7(), 2, address: true, payout: true, sellerType: "business"));

        Assert.Equal("business", await SellerTypeAsync(registeredShop));
        Assert.Equal("business", await SellerTypeAsync(changedShop));

        await DeliverAsync(Changed(registeredShop, Guid.CreateVersion7(), 2, address: true, payout: true, sellerType: "individual"));
        Assert.Equal("individual", await SellerTypeAsync(registeredShop));
    }

    [Fact]
    public async Task Tac_015_2_a_duplicate_or_stale_change_keeps_the_seller_type()
    {
        var (shopId, owner) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await DeliverAsync(Registered(shopId, owner));
        var change = Changed(shopId, owner, 3, address: true, payout: true, sellerType: "business");

        await DeliverAsync(change);
        Assert.Equal(InboxOutcome.Duplicate, await DeliverAsync(change));
        await DeliverAsync(Changed(shopId, owner, 2, address: true, payout: true, sellerType: "individual"));
        await DeliverAsync(Changed(shopId, owner, 3, address: true, payout: true, sellerType: "individual"));

        Assert.Equal("business", await SellerTypeAsync(shopId));
    }

    private async Task<int> InboxRowsAsync(Guid eventId)
    {
        await using var db = postgres.CreateContext();
        return await db.Set<InboxMessage>().CountAsync(m => m.EventId == eventId && m.Consumer == "catalog", Ct);
    }

    [Fact]
    public async Task Registration_then_each_part_projects_the_flags_of_the_payload()
    {
        var (shopId, owner) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        await DeliverAsync(Registered(shopId, owner));
        Assert.Equal((false, false, 1, "Tiệm Bánh An"), await SnapshotAsync(shopId));

        await DeliverAsync(Changed(shopId, owner, 2, address: true, payout: false));
        Assert.Equal((true, false, 2, "Tiệm Bánh An"), await SnapshotAsync(shopId));

        // AC-012-4.5: the last part saved makes the shop ready.
        await DeliverAsync(Changed(shopId, owner, 3, address: true, payout: true));
        Assert.Equal((true, true, 3, "Tiệm Bánh An"), await SnapshotAsync(shopId));

        await using var db = postgres.CreateContext();
        Assert.Equal(shopId, (await db.ShopSnapshots.SingleAsync(s => s.OwnerUserId == owner, Ct)).ShopId);
    }

    [Fact]
    public async Task Tac_012_5_a_duplicate_delivery_is_ignored()
    {
        var (shopId, owner) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await DeliverAsync(Registered(shopId, owner));
        var change = Changed(shopId, owner, 2, address: true, payout: true);

        Assert.Equal(InboxOutcome.Processed, await DeliverAsync(change));
        Assert.Equal(InboxOutcome.Duplicate, await DeliverAsync(change));

        Assert.Equal(1, await InboxRowsAsync(change.EventId));
        Assert.Equal((true, true, 2, "Tiệm Bánh An"), await SnapshotAsync(shopId));
    }

    [Fact]
    public async Task Tac_012_5_a_lower_version_after_a_higher_one_keeps_the_higher_values()
    {
        var (shopId, owner) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await DeliverAsync(Registered(shopId, owner));

        await DeliverAsync(Changed(shopId, owner, 3, address: true, payout: true, name: "Tên Mới"));
        await DeliverAsync(Changed(shopId, owner, 2, address: true, payout: false, name: "Tên Cũ"));
        await DeliverAsync(Changed(shopId, owner, 3, address: false, payout: false, name: "Cùng phiên bản"));

        Assert.Equal((true, true, 3, "Tên Mới"), await SnapshotAsync(shopId));
    }

    [Fact]
    public async Task A_change_before_its_registration_is_kept_and_the_late_registration_changes_nothing()
    {
        var (shopId, owner) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        await DeliverAsync(Changed(shopId, owner, 2, address: true, payout: false));
        await DeliverAsync(Registered(shopId, owner));

        Assert.Equal((true, false, 2, "Tiệm Bánh An"), await SnapshotAsync(shopId));
    }

    [Fact]
    public async Task Tac_012_5_an_unrelated_event_type_writes_only_the_inbox_row()
    {
        var other = EventEnvelope.Create("UserRegistered", 1, "identity", "x", new { userId = Guid.NewGuid() });
        await using var before = postgres.CreateContext();
        var snapshots = await before.ShopSnapshots.CountAsync(Ct);

        Assert.Equal(InboxOutcome.Processed, await DeliverAsync(other));

        await using var after = postgres.CreateContext();
        Assert.Equal(1, await InboxRowsAsync(other.EventId));
        Assert.Equal(snapshots, await after.ShopSnapshots.CountAsync(Ct));
    }
}
