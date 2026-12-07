using System.Collections.Concurrent;
using System.Text.Json;
using Catalog.Application.Abstractions;
using Catalog.Application.Features.Categories;
using Catalog.Application.Features.Products;
using Catalog.Domain.Products;
using Catalog.Domain.Shops;
using Catalog.Infrastructure;
using Catalog.Infrastructure.Persistence;
using HiveSpace.BuildingBlocks.Abstractions;
using HiveSpace.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Xunit;

namespace Catalog.IntegrationTests;

/// <summary>
/// FEAT-013 T7: the list, read, edit, stock and status handlers through Catalog's real registrations on a migrated
/// database with the valid-v1 tree, and an in-memory Inventory that keeps the domain's stock rules.
/// </summary>
public sealed class ProductManageTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- edit ----

    [Fact]
    public async Task Ac_013_2_2_a_saved_edit_raises_the_version_and_sends_the_new_snapshot()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        var (red, blue) = (product.Variants[0], product.Variants[1]);

        var detail = Ok(await rig.UpdateAsync(product.ProductId, Edit(
            1, "Áo thun cotton phiên bản mới", ["Đỏ", "Xanh", "Vàng"],
            Keep(red, 155_000), Keep(blue, 160_000), Add("Vàng", 170_000, 5))));

        Assert.Equal((2, "active", "Áo thun cotton phiên bản mới"), (detail.Version, detail.Status, detail.Title));
        Assert.Equal([155_000L, 160_000L, 170_000L], detail.Variants.Select(v => v.Price.Amount));
        Assert.Equal([red.VariantId, blue.VariantId], detail.Variants.Take(2).Select(v => v.VariantId));
        Assert.Equal([10L, 20L, 5L], detail.Variants.Select(v => v.Stock!.OnHand));

        // Attributes are replaced under the same keys, which the database must accept.
        Assert.Equal([5002], Assert.Single(detail.Attributes).ValueIds);

        var changed = (await rig.OutboxAsync("ProductChanged"))[^1];
        Assert.True(ProductCreateTests.Schema("ProductChanged").Evaluate(changed.Data).IsValid, "ProductChanged does not match its schema");
        Assert.Equal((2, "active", "Áo thun cotton phiên bản mới"), (
            changed.Data.GetProperty("version").GetInt32(),
            changed.Data.GetProperty("status").GetString(),
            changed.Data.GetProperty("title").GetString()));
        Assert.Equal(detail.Variants.Select(v => v.VariantId), VariantIds(changed));

        // AC-013-2.4: one VariantCreated, for the added value only.
        var created = (await rig.OutboxAsync("VariantCreated"))[2..];
        var added = Assert.Single(created);
        Assert.True(ProductCreateTests.Schema("VariantCreated").Evaluate(added.Data).IsValid, "VariantCreated does not match its schema");
        Assert.Equal((detail.Variants[2].VariantId, 5), (added.Data.GetProperty("variantId").GetGuid(), added.Data.GetProperty("onHand").GetInt32()));
        Assert.Equal(product.ProductId.ToString(), added.CorrelationId);

        var sent = Assert.Single(rig.Inventory.Changes);
        Assert.Equal($"product:{product.ProductId}", sent.Reference);
        Assert.Equal([new VariantStockTarget(detail.Variants[2].VariantId, 5)], sent.Targets);
        Assert.Empty(sent.Retire);
    }

    [Fact]
    public async Task Ac_013_2_3_every_failure_is_reported_and_nothing_is_saved_or_sent()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        var events = await rig.EventCountAsync();

        var result = await rig.UpdateAsync(product.ProductId, Edit(
            1, "Ngắn", ["Đỏ", "Xanh"],
            Keep(product.Variants[0], 0),
            Keep(product.Variants[1], 160_000) with { VariantId = Guid.NewGuid() }));

        Assert.Equal(ErrorCodes.ValidationFailed, result.Failure!.Code);
        Assert.Equal(
            [("title", "catalog.title_too_short"), ("variants[0].price", "catalog.price_out_of_range"), ("variants[1].variantId", "catalog.variant_not_found")],
            result.Failure.Violations!.Select(v => (v.Field, v.Code)).Order());
        await rig.AssertUnchangedAsync(product, events);
        Assert.Empty(rig.Inventory.Changes);
    }

    [Theory]
    [InlineData(null, "version", "catalog.version_required")]
    [InlineData("not-a-uuid", "Idempotency-Key", "catalog.idempotency_key_invalid")]
    public async Task A_save_needs_its_version_and_key(string? badKey, string field, string code)
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        var edit = Unchanged(product);

        var result = badKey is null
            ? await rig.UpdateAsync(product.ProductId, edit with { Version = null })
            : await rig.UpdateAsync(product.ProductId, edit, key: badKey);

        var violation = Assert.Single(result.Failure!.Violations!);
        Assert.Equal((field, code), (violation.Field, violation.Code));
    }

    [Fact]
    public async Task Ac_013_2_6_removing_a_variant_with_reserved_stock_is_refused_and_nothing_changes()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        var blue = product.Variants[1].VariantId;
        rig.Inventory.Reserve(blue, 3);
        var events = await rig.EventCountAsync();

        var result = await rig.UpdateAsync(product.ProductId, Edit(1, "Áo thun cotton cổ tròn", ["Đỏ"], Keep(product.Variants[0], 150_000)));

        Assert.Equal(ProductErrors.StockReserved, result.Failure!.Code);
        var violation = Assert.Single(result.Failure.Violations!);
        Assert.Equal(($"variants[{blue}]", ProductErrors.VariantHasReservations, 3L), (violation.Field, violation.Code, violation.Args!["reserved"]));
        await rig.AssertUnchangedAsync(product, events);
    }

    [Fact]
    public async Task Ac_013_2_8_replacing_the_grid_is_refused_while_a_variant_is_reserved()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        rig.Inventory.Reserve(product.Variants[0].VariantId, 1);
        var events = await rig.EventCountAsync();
        var edit = Unchanged(product) with
        {
            Draft = Unchanged(product).Draft with
            {
                Options = [new OptionDraft("Màu", ["Đỏ"]), new OptionDraft("Size", ["M"])],
                Variants = [new VariantDraft(["Đỏ", "M"], 150_000m, "VND", 4m)],
            },
        };

        var result = await rig.UpdateAsync(product.ProductId, edit);

        Assert.Equal($"variants[{product.Variants[0].VariantId}]", Assert.Single(result.Failure!.Violations!).Field);
        await rig.AssertUnchangedAsync(product, events);
    }

    [Fact]
    public async Task A_new_stock_below_the_reserved_quantity_names_the_request_entry()
    {
        // AC-013-3.3 through the editor
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        rig.Inventory.Reserve(product.Variants[0].VariantId, 4);
        var events = await rig.EventCountAsync();

        // The entries are sent in reverse, so the detail must name the request index, not the grid position.
        var result = await rig.UpdateAsync(product.ProductId, Edit(
            1, "Áo thun cotton cổ tròn", ["Đỏ", "Xanh"], Keep(product.Variants[1], 160_000), Keep(product.Variants[0], 150_000, 3)));

        var violation = Assert.Single(result.Failure!.Violations!);
        Assert.Equal(("variants[1].stock", ProductErrors.StockBelowReserved, 4L), (violation.Field, violation.Code, violation.Args!["reserved"]));
        await rig.AssertUnchangedAsync(product, events);
    }

    [Fact]
    public async Task A_variant_already_retired_in_inventory_means_the_product_changed()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        rig.Inventory.Retire(product.Variants[0].VariantId);

        var result = await rig.UpdateAsync(product.ProductId, Edit(
            1, "Áo thun cotton cổ tròn", ["Đỏ", "Xanh"], Keep(product.Variants[0], 150_000, 7), Keep(product.Variants[1], 160_000)));

        Assert.Equal(ProductErrors.ProductChanged, result.Failure!.Code);
    }

    [Fact]
    public async Task Ac_013_2_12_a_stale_version_is_refused()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        Ok(await rig.UpdateAsync(product.ProductId, Unchanged(product, title: "Áo thun bản thứ hai")));
        var events = await rig.EventCountAsync();

        var result = await rig.UpdateAsync(product.ProductId, Unchanged(product, title: "Áo thun bản đến muộn"));

        Assert.Equal(ProductErrors.ProductChanged, result.Failure!.Code);
        Assert.Equal("Áo thun bản thứ hai", Ok(await rig.GetAsync(product.ProductId)).Title);
        Assert.Equal(events, await rig.EventCountAsync());
    }

    [Fact]
    public async Task Tac_013_3_of_two_saves_at_once_exactly_one_wins()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        var events = await rig.EventCountAsync();

        var results = await Task.WhenAll(
            Enumerable.Range(1, 2).Select(i => Task.Run(() => rig.UpdateAsync(product.ProductId, Unchanged(product, title: $"Áo thun người sửa {i}")), Ct)));

        Assert.Single(results, r => r.IsSuccess);
        Assert.Equal(ProductErrors.ProductChanged, Assert.Single(results, r => !r.IsSuccess).Failure!.Code);
        Assert.Equal(2, Ok(await rig.GetAsync(product.ProductId)).Version);
        Assert.Equal(events + 1, await rig.EventCountAsync());
    }

    [Fact]
    public async Task Tac_013_1_a_repeat_of_the_last_key_answers_with_the_product_and_changes_nothing()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        var key = Guid.NewGuid().ToString();
        var edit = Edit(1, "Áo thun cotton cổ tròn", ["Đỏ", "Xanh"], Keep(product.Variants[0], 150_000, 12), Keep(product.Variants[1], 160_000));
        Ok(await rig.UpdateAsync(product.ProductId, edit, key));
        var events = await rig.EventCountAsync();

        var again = Ok(await rig.UpdateAsync(product.ProductId, edit, key));

        Assert.Equal(2, again.Version);
        Assert.Equal(12, again.Variants[0].Stock!.OnHand);
        Assert.Equal(events, await rig.EventCountAsync());
        Assert.Single(rig.Inventory.Changes);
    }

    [Fact]
    public async Task Tac_013_1_the_same_save_sent_twice_at_once_succeeds_both_times_and_saves_once()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        var key = Guid.NewGuid().ToString();
        var edit = Unchanged(product, title: "Áo thun bấm lưu hai lần");
        var events = await rig.EventCountAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => rig.UpdateAsync(product.ProductId, edit, key), Ct)));

        Assert.All(results, r => Assert.Equal(2, Ok(r).Version));
        Assert.Equal(events + 1, await rig.EventCountAsync());
    }

    [Fact]
    public async Task Tac_013_1_a_commit_that_fails_after_inventory_applied_is_healed_by_the_retry()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        var key = Guid.NewGuid().ToString();
        // Removes "Xanh", adds "Vàng" and sets "Đỏ".
        var edit = Edit(1, "Áo thun cotton cổ tròn", ["Đỏ", "Vàng"], Keep(product.Variants[0], 150_000, 12), Add("Vàng", 170_000, 5));
        await rig.SqlAsync(
            """
            CREATE FUNCTION fail_commit() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RAISE EXCEPTION ''commit refused''; END';
            CREATE CONSTRAINT TRIGGER fail_commit AFTER UPDATE ON products DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION fail_commit();
            """);
        var events = await rig.EventCountAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => rig.UpdateAsync(product.ProductId, edit, key));

        await rig.AssertUnchangedAsync(product, events);
        Assert.Single(rig.Inventory.Changes);
        Assert.True(rig.Inventory.IsRetired(product.Variants[1].VariantId));

        await rig.SqlAsync("DROP TRIGGER fail_commit ON products");
        var saved = Ok(await rig.UpdateAsync(product.ProductId, edit, key));

        Assert.Equal((2, 2), (saved.Version, saved.Variants.Count));
        Assert.Equal(12, saved.Variants[0].Stock!.OnHand);
        Assert.Equal(2, rig.Inventory.Changes.Select(c => c.ChangeId).Distinct().Count());
        Assert.Equal(events + 2, await rig.EventCountAsync());
    }

    [Fact]
    public async Task Tac_013_13_a_changed_retry_after_a_failed_commit_is_checked_by_inventory_again()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        var (red, blue) = (product.Variants[0], product.Variants[1]);
        rig.Inventory.Reserve(blue.VariantId, 3);
        var key = Guid.NewGuid().ToString();
        var events = await rig.EventCountAsync();
        await rig.SqlAsync(
            """
            CREATE FUNCTION fail_commit() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RAISE EXCEPTION ''commit refused''; END';
            CREATE CONSTRAINT TRIGGER fail_commit AFTER UPDATE ON products DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION fail_commit();
            """);
        var first = Edit(1, "Áo thun cotton cổ tròn", ["Đỏ", "Xanh"], Keep(red, 150_000, 12), Keep(blue, 160_000));
        await Assert.ThrowsAnyAsync<Exception>(() => rig.UpdateAsync(product.ProductId, first, key));
        await rig.SqlAsync("DROP TRIGGER fail_commit ON products");

        // Same key, now removing "Xanh", which has reserved stock.
        var removal = await rig.UpdateAsync(
            product.ProductId, Edit(1, "Áo thun cotton cổ tròn", ["Đỏ"], Keep(red, 150_000, 40)), key);

        Assert.Equal("catalog.stock_reserved", removal.Failure?.Code);
        var violation = Assert.Single(removal.Failure!.Violations!);
        Assert.Equal(($"variants[{blue.VariantId}]", "catalog.variant_has_reservations"), (violation.Field, violation.Code));
        await rig.AssertUnchangedAsync(product, events);
        Assert.False(rig.Inventory.IsRetired(blue.VariantId));

        // Same key, now setting "Xanh" below its reserved quantity.
        var below = await rig.UpdateAsync(
            product.ProductId,
            Edit(1, "Áo thun cotton cổ tròn", ["Đỏ", "Xanh"], Keep(red, 150_000, 40), Keep(blue, 160_000, 2)),
            key);

        Assert.Equal("catalog.stock_reserved", below.Failure?.Code);
        var refused = Assert.Single(below.Failure!.Violations!);
        Assert.Equal(("variants[1].stock", "catalog.stock_below_reserved"), (refused.Field, refused.Code));
        await rig.AssertUnchangedAsync(product, events);

        // Same key again, with another total for "Đỏ": it is applied, not skipped.
        var saved = Ok(await rig.UpdateAsync(
            product.ProductId,
            Edit(1, "Áo thun cotton cổ tròn", ["Đỏ", "Xanh"], Keep(red, 150_000, 40), Keep(blue, 160_000)),
            key));

        Assert.Equal((2, 40L), (saved.Version, saved.Variants[0].Stock!.OnHand));
    }

    [Fact]
    public async Task Tac_013_5_with_inventory_down_a_details_edit_saves_and_a_stock_edit_does_not()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        rig.Inventory.Down = true;

        var detailsOnly = Ok(await rig.UpdateAsync(product.ProductId, Unchanged(product, title: "Áo thun đổi tên thôi")));

        Assert.Equal(2, detailsOnly.Version);
        Assert.All(detailsOnly.Variants, v => Assert.Null(v.Stock));
        Assert.Empty(rig.Inventory.Changes);

        var events = await rig.EventCountAsync();
        var withStock = await rig.UpdateAsync(product.ProductId, Edit(
            2, "Áo thun đổi tên thôi", ["Đỏ", "Xanh"], Keep(product.Variants[0], 150_000, 1), Keep(product.Variants[1], 160_000)));

        Assert.Equal(ErrorCodes.DependencyUnavailable, withStock.Failure!.Code);
        Assert.Equal(events, await rig.EventCountAsync());
        Assert.Equal(ErrorCodes.DependencyUnavailable, (await rig.StockAsync(product.ProductId, (product.Variants[0].VariantId, 1))).Failure!.Code);
    }

    // ---- stock ----

    [Fact]
    public async Task Ac_013_3_8_and_d_12_stock_changes_on_an_inactive_product_leave_the_product_as_it_was()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        Ok(await rig.StatusAsync(product.ProductId, "inactive"));
        var before = Ok(await rig.GetAsync(product.ProductId));
        var events = await rig.EventCountAsync();

        var stock = Ok(await rig.StockAsync(product.ProductId, (product.Variants[1].VariantId, 40)));

        var line = Assert.Single(stock.Variants);
        Assert.Equal((product.Variants[1].VariantId, new StockDto(40, 0, 40)), (line.VariantId, line.Stock));
        var after = Ok(await rig.GetAsync(product.ProductId));
        Assert.Equal((before.Version, before.UpdatedAt, "inactive"), (after.Version, after.UpdatedAt, after.Status));
        Assert.Equal([10L, 40L], after.Variants.Select(v => v.Stock!.OnHand));
        Assert.Equal(events, await rig.EventCountAsync());
    }

    [Fact]
    public async Task Every_bad_stock_entry_is_reported_and_inventory_is_not_asked()
    {
        // AC-013-3.6
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        var red = product.Variants[0].VariantId;

        var result = await rig.StockAsync(product.ProductId, (red, -1), (Guid.NewGuid(), 1_000_000), (red, 1.5m));
        var empty = await rig.StockAsync(product.ProductId);

        Assert.Equal(
            [
                ("variants[0].onHand", "catalog.stock_invalid"),
                ("variants[1].onHand", "catalog.stock_invalid"),
                ("variants[1].variantId", "catalog.variant_not_found"),
                ("variants[2].onHand", "catalog.stock_invalid"),
                ("variants[2].variantId", "catalog.variant_not_found"),
            ],
            result.Failure!.Violations!.Select(v => (v.Field, v.Code)).Order());
        Assert.Equal("catalog.stock_variants_required", Assert.Single(empty.Failure!.Violations!).Code);
        Assert.Empty(rig.Inventory.Changes);
    }

    [Fact]
    public async Task Stock_below_the_reserved_quantity_is_refused_for_every_entry_at_once()
    {
        // AC-013-3.3
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        var (red, blue) = (product.Variants[0].VariantId, product.Variants[1].VariantId);
        rig.Inventory.Reserve(blue, 7);

        var result = await rig.StockAsync(product.ProductId, (red, 50), (blue, 6));

        Assert.Equal(ProductErrors.StockReserved, result.Failure!.Code);
        var violation = Assert.Single(result.Failure.Violations!);
        Assert.Equal(("variants[1].onHand", ProductErrors.StockBelowReserved, 7L), (violation.Field, violation.Code, violation.Args!["reserved"]));
        Assert.Equal(10, Ok(await rig.GetAsync(product.ProductId)).Variants[0].Stock!.OnHand);

        rig.Inventory.Retire(red);
        Assert.Equal(ProductErrors.ProductChanged, (await rig.StockAsync(product.ProductId, (red, 1))).Failure!.Code);
    }

    // ---- status ----

    [Fact]
    public async Task Ac_013_4_1_and_4_4_and_tac_013_4_each_status_change_sends_one_snapshot_and_a_repeat_sends_none()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        var events = await rig.EventCountAsync();

        var off = Ok(await rig.StatusAsync(product.ProductId, "inactive"));
        var offAgain = Ok(await rig.StatusAsync(product.ProductId, "inactive"));
        var on = Ok(await rig.StatusAsync(product.ProductId, "active"));

        Assert.Equal(("inactive", 2), (off.Status, off.Version));
        Assert.Equal(off, offAgain);
        Assert.Equal(("active", 3), (on.Status, on.Version));
        var sent = (await rig.OutboxAsync("ProductChanged"))[1..];
        Assert.Equal([("inactive", 2), ("active", 3)], sent.Select(e => (e.Data.GetProperty("status").GetString(), e.Data.GetProperty("version").GetInt32())));
        Assert.All(sent, e => Assert.True(ProductCreateTests.Schema("ProductChanged").Evaluate(e.Data).IsValid));
        // TAC-018-2: a status change keeps the first listing time.
        var listed = (await rig.OutboxAsync("ProductChanged"))[0].Data.GetProperty("createdAt").GetDateTimeOffset();
        Assert.All(sent, e => Assert.Equal(listed, e.Data.GetProperty("createdAt").GetDateTimeOffset(), TimeSpan.FromMicroseconds(1)));
        Assert.Equal(events + 2, await rig.EventCountAsync());
        Assert.Empty(rig.Inventory.Changes);
    }

    [Fact]
    public async Task Ac_013_4_5_a_shop_that_is_not_ready_keeps_the_product_inactive()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        Ok(await rig.StatusAsync(product.ProductId, "inactive"));
        await rig.SqlAsync("""UPDATE shop_snapshots SET "PayoutSet" = false""");
        var events = await rig.EventCountAsync();

        var result = await rig.StatusAsync(product.ProductId, "active");

        Assert.Equal(ShopReadiness.NotReady, result.Failure!.Code);
        var violation = Assert.Single(result.Failure.Violations!);
        Assert.Equal(("shop.payout", "catalog.shop_payout_missing"), (violation.Field, violation.Code));
        var detail = Ok(await rig.GetAsync(product.ProductId));
        Assert.Equal(("inactive", 2), (detail.Status, detail.Version));
        Assert.Equal(events, await rig.EventCountAsync());
    }

    [Fact]
    public async Task An_unknown_status_is_refused()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();

        var result = await rig.StatusAsync(product.ProductId, "deleted");

        Assert.Equal("catalog.status_invalid", Assert.Single(result.Failure!.Violations!).Code);
    }

    // ---- ownership ----

    [Fact]
    public async Task Ac_013_2_13_another_sellers_product_is_not_found_by_any_handler()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        var other = Guid.CreateVersion7();
        await rig.AddShopAsync(other, Guid.CreateVersion7());
        var events = await rig.EventCountAsync();

        foreach (var caller in new[] { other, Guid.CreateVersion7() })
        {
            Assert.Equal(ErrorCodes.NotFound, (await rig.GetAsync(product.ProductId, caller)).Failure!.Code);
            Assert.Equal(ErrorCodes.NotFound, (await rig.UpdateAsync(product.ProductId, Unchanged(product, title: "Áo của người khác"), userId: caller)).Failure!.Code);
            Assert.Equal(ErrorCodes.NotFound, (await rig.StockAsync(product.ProductId, caller, (product.Variants[0].VariantId, 0))).Failure!.Code);
            Assert.Equal(ErrorCodes.NotFound, (await rig.StatusAsync(product.ProductId, "inactive", caller)).Failure!.Code);
        }

        Assert.Equal(ErrorCodes.NotFound, (await rig.ListAsync(userId: Guid.CreateVersion7())).Failure!.Code);
        Assert.Empty(Ok(await rig.ListAsync(userId: other)).Items);
        await rig.AssertUnchangedAsync(product, events);
        Assert.Empty(rig.Inventory.Changes);
    }

    // ---- list ----

    [Fact]
    public async Task The_list_shows_price_range_and_available_stock_and_stays_open_without_inventory()
    {
        // AC-013-1.2, AC-013-1.3, D-7
        await using var rig = await Rig.StartAsync(postgres);
        var product = await rig.CreateShirtAsync();
        rig.Inventory.Reserve(product.Variants[0].VariantId, 4);

        var page = Ok(await rig.ListAsync());

        Assert.Equal(new PageMetaDto(1, 20, 1), page.Page);
        var row = Assert.Single(page.Items);
        Assert.Equal((product.ProductId, 150_000L, 160_000L, 2, 26L), (row.ProductId, row.PriceRange.Min.Amount, row.PriceRange.Max.Amount, row.VariantCount, row.AvailableStock));
        Assert.Equal(1795, row.Category.Id);

        rig.Inventory.Forget(product.Variants[1].VariantId);
        Assert.Null(Assert.Single(Ok(await rig.ListAsync()).Items).AvailableStock);

        rig.Inventory.Down = true;
        Assert.Null(Assert.Single(Ok(await rig.ListAsync()).Items).AvailableStock);
    }

    [Fact]
    public async Task Out_of_stock_keeps_products_whose_every_variant_is_sold_out_and_needs_inventory()
    {
        // AC-013-1.5, BR-013-12, D-7
        await using var rig = await Rig.StartAsync(postgres);
        var soldOut = await rig.CreateShirtAsync("Áo đã hết hàng");
        var partly = await rig.CreateShirtAsync("Áo còn một màu");
        var unknown = await rig.CreateShirtAsync("Áo chưa rõ tồn kho");
        rig.Inventory.Set(soldOut.Variants[0].VariantId, 0);
        rig.Inventory.Set(soldOut.Variants[1].VariantId, 2);
        rig.Inventory.Reserve(soldOut.Variants[1].VariantId, 2);
        rig.Inventory.Set(partly.Variants[0].VariantId, 0);
        rig.Inventory.Set(unknown.Variants[0].VariantId, 0);
        rig.Inventory.Forget(unknown.Variants[1].VariantId);
        // A status filter of its own does not apply: an inactive product that is sold out is listed too.
        Ok(await rig.StatusAsync(soldOut.ProductId, "inactive"));

        var page = Ok(await rig.ListAsync(status: "out_of_stock"));

        Assert.Equal((1, soldOut.ProductId, 0L), (page.Page.Total, Assert.Single(page.Items).ProductId, page.Items[0].AvailableStock));
        Assert.Empty(Ok(await rig.ListAsync(status: "out_of_stock", search: "còn một")).Items);

        rig.Inventory.Down = true;
        Assert.Equal(ErrorCodes.DependencyUnavailable, (await rig.ListAsync(status: "out_of_stock")).Failure!.Code);
    }

    [Theory]
    [InlineData("0", null, null, "page", "catalog.page_invalid")]
    [InlineData("abc", null, null, "page", "catalog.page_invalid")]
    [InlineData("-1", null, null, "page", "catalog.page_invalid")]
    [InlineData("99999999999", null, null, "page", "catalog.page_invalid")]
    [InlineData(null, "sold", null, "status", "catalog.product_filter_invalid")]
    [InlineData(null, null, 121, "q", "catalog.search_too_long")]
    public async Task A_bad_list_query_is_a_field_error(string? page, string? status, int? searchLength, string field, string code)
    {
        await using var rig = await Rig.StartAsync(postgres);

        var result = await rig.ListAsync(page, searchLength is { } n ? new string('a', n) : null, status);

        var violation = Assert.Single(result.Failure!.Violations!);
        Assert.Equal((field, code), (violation.Field, violation.Code));
    }

    // ---- support ----

    private static T Ok<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, $"{result.Failure?.Code}: {string.Join(", ", result.Failure?.Violations?.Select(v => $"{v.Field}:{v.Code}") ?? [])}");
        return result.Value!;
    }

    private static IEnumerable<Guid> VariantIds(EventEnvelope changed) =>
        changed.Data.GetProperty("variants").EnumerateArray().Select(v => v.GetProperty("variantId").GetGuid());

    private sealed record EditRequest(int? Version, ProductDraft Draft);

    private static VariantDraft Keep(VariantDetailDto variant, long price, int? stock = null) =>
        new([.. variant.OptionValues], price, "VND", stock, variant.VariantId);

    private static VariantDraft Add(string value, long price, int stock) => new([value], price, "VND", stock);

    private static EditRequest Edit(int version, string title, string[] colors, params VariantDraft[] variants) => new(
        version,
        new ProductDraft(
            1795, title, "Chất vải cotton mềm, thấm hút tốt.", [new AttributeDraft(1001, [5002], [])],
            [new OptionDraft("Màu", colors)], variants));

    /// <summary>The product as it is, perhaps retitled: no stock and no removal, so Inventory is not needed.</summary>
    private static EditRequest Unchanged(ProductDetailDto product, string title = "Áo thun cotton cổ tròn") =>
        Edit(product.Version, title, ["Đỏ", "Xanh"], Keep(product.Variants[0], 150_000), Keep(product.Variants[1], 160_000));

    /// <summary>Inventory's rules in memory: totals, reservations, retired variants and one application per change id.</summary>
    private sealed class MemoryInventory : IInventoryClient
    {
        private readonly ConcurrentDictionary<Guid, StockLevel> _stock = new();
        private readonly HashSet<Guid> _applied = [];

        public ConcurrentQueue<StockChange> Sent { get; } = new();

        public IReadOnlyList<StockChange> Changes => [.. Sent];

        public bool Down { get; set; }

        public void Set(Guid id, long onHand) => _stock[id] = Level(id, onHand, _stock.TryGetValue(id, out var s) ? s.Reserved : 0, false);

        public void Reserve(Guid id, long reserved) => _stock[id] = Level(id, _stock[id].OnHand, reserved, _stock[id].Retired);

        public void Retire(Guid id) => _stock[id] = Level(id, _stock[id].OnHand, 0, true);

        public void Forget(Guid id) => _stock.TryRemove(id, out _);

        public bool IsRetired(Guid id) => _stock[id].Retired;

        public Task<IReadOnlyDictionary<Guid, long>> GetAvailabilityAsync(IReadOnlyList<Guid> variantIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, StockLevel>> GetStockAsync(IReadOnlyList<Guid> variantIds, CancellationToken cancellationToken)
        {
            ThrowIfDown();
            return Task.FromResult<IReadOnlyDictionary<Guid, StockLevel>>(
                variantIds.Distinct().Where(_stock.ContainsKey).ToDictionary(id => id, id => _stock[id]));
        }

        public Task<IReadOnlyList<StockLevel>> ApplyStockChangesAsync(StockChange change, CancellationToken cancellationToken)
        {
            ThrowIfDown();
            lock (_applied)
            {
                Sent.Enqueue(change);
                var ids = change.Targets.Select(t => t.VariantId).Concat(change.Retire).ToList();
                if (!_applied.Contains(change.ChangeId))
                {
                    List<StockConflict> conflicts =
                    [
                        .. change.Targets.Where(t => _stock.TryGetValue(t.VariantId, out var s) && (s.Retired || t.OnHand < s.Reserved))
                            .Select(t => new StockConflict(
                                t.VariantId,
                                _stock[t.VariantId].Retired ? StockConflictKind.Retired : StockConflictKind.BelowReserved,
                                _stock[t.VariantId].Reserved)),
                        .. change.Retire.Where(id => _stock.TryGetValue(id, out var s) && s.Reserved > 0)
                            .Select(id => new StockConflict(id, StockConflictKind.HasReservations, _stock[id].Reserved)),
                    ];
                    if (conflicts.Count > 0)
                    {
                        throw new InventoryConflictException(conflicts);
                    }

                    _applied.Add(change.ChangeId);
                    foreach (var target in change.Targets)
                    {
                        Set(target.VariantId, target.OnHand);
                    }

                    foreach (var id in change.Retire)
                    {
                        _stock[id] = Level(id, _stock.TryGetValue(id, out var s) ? s.OnHand : 0, 0, true);
                    }
                }

                return Task.FromResult<IReadOnlyList<StockLevel>>([.. ids.Where(_stock.ContainsKey).Select(id => _stock[id])]);
            }
        }

        private static StockLevel Level(Guid id, long onHand, long reserved, bool retired) =>
            new(id, onHand, reserved, retired ? 0 : onHand - reserved, retired);

        private void ThrowIfDown()
        {
            if (Down)
            {
                throw new InventoryUnavailableException(new TimeoutException("down"));
            }
        }
    }

    /// <summary>A host on its own database with a ready shop for <see cref="SellerId"/>.</summary>
    private sealed class Rig : IAsyncDisposable
    {
        private readonly IHost _host;
        private readonly string _connection;

        private Rig(string connection)
        {
            _connection = connection;
            var builder = Host.CreateApplicationBuilder();
            builder.Configuration["ConnectionStrings:catalogdb"] = connection;
            builder.Configuration["ConnectionStrings:messaging"] =
                "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=dW51c2Vk;UseDevelopmentEmulator=true";
            builder.AddCatalogInfrastructure();
            builder.Services.AddSingleton<IInventoryClient>(Inventory);
            _host = builder.Build();
        }

        public MemoryInventory Inventory { get; } = new();

        public Guid SellerId { get; } = Guid.CreateVersion7();

        public static async Task<Rig> StartAsync(PostgresFixture postgres)
        {
            var rig = new Rig(await postgres.NewDatabaseAsync());
            var report = await rig.RunAsync<LoadCategoryTreeHandler, LoadReport>(
                h => h.HandleAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "category-tree", "valid-v1"), Ct));
            Assert.Equal(LoadOutcome.Applied, report.Outcome);
            await rig.AddShopAsync(rig.SellerId, Guid.CreateVersion7());
            return rig;
        }

        private CatalogDbContext Db() => new(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(_connection).Options);

        private async Task<TResult> RunAsync<THandler, TResult>(Func<THandler, Task<TResult>> work)
            where THandler : notnull
        {
            await using var scope = _host.Services.CreateAsyncScope();
            return await work(scope.ServiceProvider.GetRequiredService<THandler>());
        }

        public async Task AddShopAsync(Guid owner, Guid shop)
        {
            await using var db = Db();
            db.ShopSnapshots.Add(ShopSnapshot.FromChange(shop, owner, "Tiệm Bánh An", "individual", true, true, 3, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync(Ct);
        }

        /// <summary>"Màu" (Đỏ 150,000 × 10, Xanh 160,000 × 20), with its stock records as <c>VariantCreated</c> makes them.</summary>
        public async Task<ProductDetailDto> CreateShirtAsync(string title = "Áo thun cotton cổ tròn")
        {
            var draft = Edit(0, title, ["Đỏ", "Xanh"], Add("Đỏ", 150_000, 10), Add("Xanh", 160_000, 20)).Draft;
            var created = Ok(await RunAsync<CreateProductHandler, Result<ProductCreatedSummary>>(
                h => h.HandleAsync(new CreateProductCommand(SellerId, Guid.NewGuid().ToString(), draft, []), Ct)));
            foreach (var envelope in (await OutboxAsync("VariantCreated")).Where(e => e.CorrelationId == created.ProductId.ToString()))
            {
                Inventory.Set(envelope.Data.GetProperty("variantId").GetGuid(), envelope.Data.GetProperty("onHand").GetInt32());
            }

            return Ok(await GetAsync(created.ProductId));
        }

        public Task<Result<ProductDetailDto>> GetAsync(Guid productId, Guid? userId = null) =>
            RunAsync<GetMyProductHandler, Result<ProductDetailDto>>(h => h.HandleAsync(userId ?? SellerId, productId, Ct));

        public Task<Result<ProductDetailDto>> UpdateAsync(Guid productId, EditRequest edit, string? key = null, Guid? userId = null) =>
            RunAsync<UpdateMyProductHandler, Result<ProductDetailDto>>(h => h.HandleAsync(
                new UpdateMyProductCommand(userId ?? SellerId, productId, key ?? Guid.NewGuid().ToString(), edit.Version, edit.Draft, []), Ct));

        public Task<Result<StockListDto>> StockAsync(Guid productId, params (Guid Id, decimal OnHand)[] entries) =>
            StockAsync(productId, SellerId, entries);

        public Task<Result<StockListDto>> StockAsync(Guid productId, Guid userId, params (Guid Id, decimal OnHand)[] entries) =>
            RunAsync<SetMyProductStockHandler, Result<StockListDto>>(h => h.HandleAsync(
                new SetMyProductStockCommand(userId, productId, [.. entries.Select(e => new StockEntry(e.Id, e.OnHand))], []), Ct));

        public Task<Result<ProductStatusDto>> StatusAsync(Guid productId, string status, Guid? userId = null) =>
            RunAsync<SetMyProductStatusHandler, Result<ProductStatusDto>>(
                h => h.HandleAsync(new SetMyProductStatusCommand(userId ?? SellerId, productId, status, []), Ct));

        public Task<Result<ProductSummaryPageDto>> ListAsync(string? page = null, string? search = null, string? status = null, Guid? userId = null) =>
            RunAsync<ListMyProductsHandler, Result<ProductSummaryPageDto>>(
                h => h.HandleAsync(new ListMyProductsQuery(userId ?? SellerId, page, search, status), Ct));

        public async Task<List<EventEnvelope>> OutboxAsync(string type)
        {
            await using var db = Db();
            var rows = await db.Set<OutboxMessage>().Where(m => m.EventType == type).OrderBy(m => m.OccurredAt).ToListAsync(Ct);
            return [.. rows.Select(r => EventEnvelope.FromJson(r.Envelope))];
        }

        public async Task<int> EventCountAsync()
        {
            await using var db = Db();
            return await db.Set<OutboxMessage>().CountAsync(Ct);
        }

        public async Task SqlAsync(string sql)
        {
            await using var connection = new NpgsqlConnection(_connection);
            await connection.OpenAsync(Ct);
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync(Ct);
        }

        /// <summary>The stored product still reads as <paramref name="before"/> and no event was added.</summary>
        public async Task AssertUnchangedAsync(ProductDetailDto before, int events)
        {
            await using var db = Db();
            var stored = await db.Products.Include(p => p.Variants).Include(p => p.Options).AsSplitQuery().SingleAsync(p => p.Id == before.ProductId, Ct);
            Assert.Equal((before.Version, before.Title, before.UpdatedAt), (stored.Version, stored.Title, stored.UpdatedAt));
            Assert.Equal(before.Variants.Select(v => (v.VariantId, v.Price.Amount)), stored.LiveVariants.Select(v => (v.Id, v.Price.Amount)));
            Assert.Equal(before.Variants.Count, stored.Variants.Count);
            Assert.Equal(before.Options.SelectMany(o => o.Values), stored.Options.OrderBy(o => o.Position).SelectMany(o => o.Values));
            Assert.Equal(events, await EventCountAsync());
        }

        public ValueTask DisposeAsync()
        {
            _host.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
