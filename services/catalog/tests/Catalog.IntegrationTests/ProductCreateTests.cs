using System.Text.Json;
using System.Text.Json.Nodes;
using Catalog.Application.Abstractions;
using Catalog.Application.Features.Categories;
using Catalog.Application.Features.Products;
using Catalog.Domain.Products;
using Catalog.Domain.Shops;
using Catalog.Infrastructure;
using Catalog.Infrastructure.Persistence;
using HiveSpace.BuildingBlocks.Abstractions;
using HiveSpace.BuildingBlocks.Messaging;
using Json.Schema;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Xunit;

namespace Catalog.IntegrationTests;

/// <summary>
/// FEAT-012 T9: <see cref="CreateProductHandler"/> through Catalog's real registrations on a fresh migrated database with the
/// valid-v1 tree loaded. Covers the integration rows of design §6 (AC-012-1.11, 1.12, 1.14, 1.17, 2.4, 2.5, 4.5 and
/// TAC-012-1, 2, 3, 6, 7).
/// </summary>
public sealed class ProductCreateTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "category-tree", name);

    private static ProductDraft Draft(int categoryId = 1795, string title = "Điện thoại Samsung Galaxy A55") => new(
        categoryId,
        title,
        "Màn hình 6,6 inch, pin 5000 mAh, bảo hành 12 tháng.",
        [new AttributeDraft(1001, [5002], [])],
        [],
        [new VariantDraft([], 150_000m, "VND", 25m)]);

    /// <summary>A host on its own database, with a ready shop for <see cref="SellerId"/>.</summary>
    private sealed class Rig : IAsyncDisposable
    {
        private readonly IHost _host;

        private Rig(string connection)
        {
            Connection = connection;
            var builder = Host.CreateApplicationBuilder();
            builder.Configuration["ConnectionStrings:catalogdb"] = connection;
            builder.Configuration["ConnectionStrings:messaging"] = "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=dW51c2Vk;UseDevelopmentEmulator=true";
            builder.AddCatalogInfrastructure();
            _host = builder.Build();
        }

        public string Connection { get; }

        public Guid SellerId { get; } = Guid.CreateVersion7();

        public Guid ShopId { get; } = Guid.CreateVersion7();

        public static async Task<Rig> StartAsync(PostgresFixture postgres, string tree = "valid-v1", bool ready = true)
        {
            var rig = new Rig(await postgres.NewDatabaseAsync());
            Assert.Equal(LoadOutcome.Applied, (await rig.LoadAsync(tree)).Outcome);
            await rig.AddShopAsync(rig.SellerId, rig.ShopId, ready, ready);
            return rig;
        }

        public CatalogDbContext Db() => new(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(Connection).Options);

        public async Task AddShopAsync(Guid owner, Guid shop, bool address, bool payout)
        {
            await using var db = Db();
            db.ShopSnapshots.Add(ShopSnapshot.FromChange(shop, owner, "Tiệm Bánh An", "individual", address, payout, 3, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync(Ct);
        }

        public async Task<LoadReport> LoadAsync(string tree)
        {
            await using var scope = _host.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<LoadCategoryTreeHandler>().HandleAsync(tree.Contains(Path.DirectorySeparatorChar) ? tree : Fixture(tree), Ct);
        }

        public async Task<Result<ProductCreatedSummary>> CreateAsync(ProductDraft draft, Guid? key = null, Guid? userId = null, IReadOnlyList<string>? invalid = null)
        {
            await using var scope = _host.Services.CreateAsyncScope();
            var command = new CreateProductCommand(userId ?? SellerId, (key ?? Guid.NewGuid()).ToString(), draft, invalid ?? []);
            return await scope.ServiceProvider.GetRequiredService<CreateProductHandler>().HandleAsync(command, Ct);
        }

        public async Task<InboxOutcome> DeliverAsync(EventEnvelope envelope)
        {
            await using var scope = _host.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<InboxDispatcher<CatalogDbContext>>().ProcessAsync(envelope, Ct);
        }

        public async Task<List<EventEnvelope>> OutboxAsync(string type)
        {
            await using var db = Db();
            var rows = await db.Set<OutboxMessage>().Where(m => m.EventType == type).OrderBy(m => m.OccurredAt).ToListAsync(Ct);
            return [.. rows.Select(r => EventEnvelope.FromJson(r.Envelope))];
        }

        public async Task<IReadOnlySet<int>> UsageAsync()
        {
            await using var scope = _host.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ICategoryUsage>().CategoriesWithProductsAsync(Ct);
        }

        public async ValueTask DisposeAsync()
        {
            _host.Dispose();
            await Task.CompletedTask;
        }
    }

    private static ProductCreatedSummary Created(Result<ProductCreatedSummary> result)
    {
        Assert.True(result.IsSuccess, $"{result.Failure?.Code}: {string.Join(", ", result.Failure?.Violations?.Select(v => $"{v.Field}:{v.Code}") ?? [])}");
        return result.Value!;
    }

    private static void Refused(Result<ProductCreatedSummary> result, string field, string code)
    {
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Failure!.Violations!, v => v.Field == field && v.Code == code);
    }

    [Fact]
    public async Task Ac_012_1_1_and_2_4_the_product_variants_and_values_are_stored_with_money()
    {
        await using var rig = await Rig.StartAsync(postgres);

        var created = Created(await rig.CreateAsync(Draft()));

        await using var db = rig.Db();
        var product = await db.Products.Include(p => p.Variants).Include(p => p.Attributes).SingleAsync(p => p.Id == created.ProductId, Ct);
        Assert.Equal((ProductStatus.Active, rig.ShopId, 1795, 1), (product.Status, product.ShopId, product.CategoryId, product.Version));
        var variant = Assert.Single(product.Variants);
        Assert.Equal((150_000L, "VND"), (variant.Price.Amount, variant.Price.Currency));
        Assert.Equal((1001, 5002), (Assert.Single(product.Attributes).AttributeId, product.Attributes[0].ValueId!.Value));
        Assert.Equal((1, 25, "active"), (created.VariantCount, created.TotalStock, created.Status));
    }

    [Fact]
    public async Task Ac_012_1_11_and_1_12_open_list_text_is_stored_as_typed_or_as_the_matching_value()
    {
        await using var rig = await Rig.StartAsync(postgres);
        await using (var db = rig.Db())
        {
            await db.Database.ExecuteSqlRawAsync("""UPDATE attributes SET "AllowsCustomValue" = true WHERE "Id" = 1003""", Ct);
        }

        var draft = Draft() with { Attributes = [new AttributeDraft(1001, [5002], []), new AttributeDraft(1003, [5201], ["  Hãng   Nhỏ ABC ", "trắng "])] };
        var created = Created(await rig.CreateAsync(draft));

        await using var read = rig.Db();
        var rows = await read.Set<ProductAttributeValue>().Where(a => a.ProductId == created.ProductId && a.AttributeId == 1003).OrderBy(a => a.Position).ToListAsync(Ct);
        Assert.Equal([(5201, null), (5202, null), (null, "Hãng Nhỏ ABC")], rows.Select(r => (r.ValueId, r.Text)));

        var changed = Assert.Single(await rig.OutboxAsync("ProductChanged")).Data;
        var color = changed.GetProperty("attributes").EnumerateArray().Single(a => a.GetProperty("attributeId").GetInt32() == 1003);
        Assert.Equal(["Hãng Nhỏ ABC"], color.GetProperty("texts").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal([5201, 5202], color.GetProperty("valueIds").EnumerateArray().Select(t => t.GetInt32()));
    }

    [Fact]
    public async Task Ac_012_1_14_an_inheriting_leaf_needs_its_ancestors_required_attribute()
    {
        await using var rig = await Rig.StartAsync(postgres, "inherit");

        Refused(await rig.CreateAsync(Draft(7076) with { Attributes = [] }), "attributes[1001]", "catalog.attribute_required");
        Created(await rig.CreateAsync(Draft(7076) with { Attributes = [new AttributeDraft(1001, [5001], []), new AttributeDraft(1010, [5101, 5102], [])] }));
    }

    [Fact]
    public async Task Ac_012_1_17_the_description_keeps_line_breaks_and_markup_as_text()
    {
        await using var rig = await Rig.StartAsync(postgres);

        var created = Created(await rig.CreateAsync(Draft() with { Description = "Đoạn một.\r\n\r\nĐoạn hai <b>giảm giá</b>\r\nĐoạn ba." }));

        await using var db = rig.Db();
        Assert.Equal("Đoạn một.\n\nĐoạn hai <b>giảm giá</b>\nĐoạn ba.", (await db.Products.SingleAsync(p => p.Id == created.ProductId, Ct)).Description);
    }

    [Fact]
    public async Task Ac_012_2_5_and_tac_012_3_one_product_changed_and_one_variant_created_per_variant_match_their_schemas()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var draft = Draft() with
        {
            Options = [new OptionDraft("Màu", ["Đỏ", "Xanh"])],
            Variants = [new VariantDraft(["Đỏ"], 150_000m, "VND", 25m), new VariantDraft(["Xanh"], 160_000m, "VND", 0m)],
        };

        var created = Created(await rig.CreateAsync(draft));

        var changed = Assert.Single(await rig.OutboxAsync("ProductChanged"));
        var variants = await rig.OutboxAsync("VariantCreated");
        Assert.Equal(2, variants.Count);
        Assert.All(variants.Append(changed), e => Assert.Equal(created.ProductId.ToString(), e.CorrelationId));
        Assert.Equal(1, changed.Data.GetProperty("version").GetInt32());
        Assert.Equal([25, 0], variants.Select(v => v.Data.GetProperty("onHand").GetInt32()));
        var prices = changed.Data.GetProperty("variants").EnumerateArray().Select(v => (v.GetProperty("price").GetProperty("amount").GetInt64(), v.GetProperty("price").GetProperty("currency").GetString()));
        Assert.Equal([(150_000L, "VND"), (160_000L, "VND")], prices);
        Assert.Equal(
            changed.Data.GetProperty("variants").EnumerateArray().Select(v => v.GetProperty("variantId").GetGuid()).Order(),
            variants.Select(v => v.Data.GetProperty("variantId").GetGuid()).Order());

        Assert.True(Schema("ProductChanged").Evaluate(changed.Data).IsValid, "ProductChanged does not match its schema");
        // TAC-018-2: createdAt is the product's creation time.
        await using (var db = rig.Db())
        {
            Assert.Equal((await db.Products.SingleAsync(Ct)).CreatedAt, changed.Data.GetProperty("createdAt").GetDateTimeOffset(), TimeSpan.FromMicroseconds(1));
        }
        Assert.All(variants, v =>
        {
            var evaluation = Schema("VariantCreated").Evaluate(v.Data, new EvaluationOptions { OutputFormat = OutputFormat.List });
            Assert.True(evaluation.IsValid, "VariantCreated does not match its schema: " + v.Data.GetRawText() + " " + JsonSerializer.Serialize(evaluation));
        });
        Assert.True(Schema("envelope").Evaluate(JsonDocument.Parse(changed.ToJson()).RootElement).IsValid, "the envelope does not match its schema");
    }

    [Fact]
    public async Task Tac_012_3_a_refused_create_writes_no_outbox_row_and_no_product()
    {
        await using var rig = await Rig.StartAsync(postgres);

        Refused(await rig.CreateAsync(Draft() with { Title = "Short" }), "title", "catalog.title_too_short");
        Assert.Equal("catalog.shop_not_ready", (await rig.CreateAsync(Draft(), userId: Guid.NewGuid())).Failure!.Code);

        Assert.Empty(await rig.OutboxAsync("ProductChanged"));
        Assert.Empty(await rig.OutboxAsync("VariantCreated"));
        await using var db = rig.Db();
        Assert.Equal(0, await db.Products.CountAsync(Ct));
    }

    [Fact]
    public async Task Tac_012_1_a_repeat_with_the_same_key_returns_the_first_result_even_with_another_body()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var key = Guid.NewGuid();

        var first = Created(await rig.CreateAsync(Draft(), key));
        var again = Created(await rig.CreateAsync(Draft(title: "Một tên hoàn toàn khác") with { Variants = [new VariantDraft([], 1m, "VND", 9m)] }, key));

        Assert.Equal(first, again);
        await using var db = rig.Db();
        Assert.Equal(1, await db.Products.CountAsync(Ct));
        Assert.Equal(1, await db.Set<Variant>().CountAsync(Ct));
        Assert.Single(await rig.OutboxAsync("ProductChanged"));
        Assert.Single(await rig.OutboxAsync("VariantCreated"));
    }

    [Fact]
    public async Task Tac_012_1_two_concurrent_requests_with_one_key_create_one_product()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var key = Guid.NewGuid();

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => rig.CreateAsync(Draft(), key)));

        var ids = results.Select(r => Created(r).ProductId).Distinct().ToList();
        Assert.Single(ids);
        await using var db = rig.Db();
        Assert.Equal(1, await db.Products.CountAsync(Ct));
        Assert.Single(await rig.OutboxAsync("ProductChanged"));
    }

    [Fact]
    public async Task Tac_012_2_a_title_with_sql_is_stored_verbatim()
    {
        await using var rig = await Rig.StartAsync(postgres);
        const string title = "Áo thun '; DROP TABLE products;--";

        var created = Created(await rig.CreateAsync(Draft(title: title)));

        await using var db = rig.Db();
        Assert.Equal(title, (await db.Products.SingleAsync(p => p.Id == created.ProductId, Ct)).Title);
    }

    [Fact]
    public async Task Ac_012_1_7_each_seller_creates_only_in_their_own_shop()
    {
        await using var rig = await Rig.StartAsync(postgres);
        var (otherSeller, otherShop) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await rig.AddShopAsync(otherSeller, otherShop, true, true);

        var mine = Created(await rig.CreateAsync(Draft()));
        var theirs = Created(await rig.CreateAsync(Draft(), userId: otherSeller));

        await using var db = rig.Db();
        Assert.Equal(rig.ShopId, (await db.Products.SingleAsync(p => p.Id == mine.ProductId, Ct)).ShopId);
        Assert.Equal(otherShop, (await db.Products.SingleAsync(p => p.Id == theirs.ProductId, Ct)).ShopId);
    }

    [Fact]
    public async Task Ac_012_4_5_a_seller_who_just_completed_setup_can_create()
    {
        await using var rig = await Rig.StartAsync(postgres, ready: false);
        Assert.Equal("catalog.shop_not_ready", (await rig.CreateAsync(Draft())).Failure!.Code);

        await rig.DeliverAsync(EventEnvelope.Create("ShopChanged", 1, "identity", rig.ShopId.ToString(), new
        {
            shopId = rig.ShopId,
            ownerUserId = rig.SellerId,
            name = "Tiệm Bánh An",
            description = (string?)null,
            sellerType = "individual",
            pickupAddressSet = true,
            payoutSet = true,
            setupComplete = true,
            version = 5,
            changedAt = DateTimeOffset.UtcNow,
        }));

        Created(await rig.CreateAsync(Draft()));
    }

    [Fact]
    public async Task Tac_012_6_a_create_waits_for_a_load_holding_the_tree_lock_and_validates_against_the_tree_after_it()
    {
        await using var rig = await Rig.StartAsync(postgres);
        await using var load = new NpgsqlConnection(rig.Connection);
        await load.OpenAsync(Ct);
        await using var transaction = await load.BeginTransactionAsync(Ct);
        await using (var lockCommand = new NpgsqlCommand($"SELECT pg_advisory_xact_lock({CategoryTreeLock.Key})", load, transaction))
        {
            await lockCommand.ExecuteNonQueryAsync(Ct);
        }

        var create = rig.CreateAsync(Draft());
        await Task.Delay(1500, Ct);
        Assert.False(create.IsCompleted, "the create did not wait for the exclusive tree lock");

        // While it waits, the "load" makes Storage required on the leaf; the create must see that.
        await using (var change = new NpgsqlCommand("""UPDATE category_attributes SET "IsRequired" = true WHERE "CategoryId" = 1795 AND "AttributeId" = 1002""", load, transaction))
        {
            await change.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
        Refused(await create, "attributes[1002]", "catalog.attribute_required");
    }

    [Fact]
    public async Task Tac_012_7_usage_names_the_leaf_and_a_load_cannot_give_it_a_child()
    {
        // AC-014-2.5 end to end: v2-leaf-gains-child gives leaf 1883 (Furniture, no attributes) the child 1884.
        await using var rig = await Rig.StartAsync(postgres);
        Assert.Empty(await rig.UsageAsync());
        Created(await rig.CreateAsync(Draft(1883) with { Attributes = [] }));
        Assert.Equal([1883], await rig.UsageAsync());

        var report = await rig.LoadAsync("v2-leaf-gains-child");

        Assert.Equal(LoadOutcome.Refused, report.Outcome);
        Assert.Contains(report.Problems, p => p.Code == "category.child_under_used_leaf");
    }

    [Fact]
    public async Task Tac_012_7_a_load_cannot_add_a_required_attribute_to_a_used_leaf()
    {
        // AC-014-2.7 end to end: a copy of valid-v1 that links Origin (1006) to the leaf as required.
        await using var rig = await Rig.StartAsync(postgres);
        Created(await rig.CreateAsync(Draft()));
        var copy = CopyFixture("valid-v1");
        var file = Path.Combine(copy, "category-attributes", "01-phones-accessories.json");
        var links = JsonNode.Parse(await File.ReadAllTextAsync(file, Ct))!;
        var leaf = links["categories"]!.AsArray().Single(c => (string?)c!["externalCategoryId"] == "1795")!;
        leaf["attributes"]!.AsArray().Add(new JsonObject { ["sourceAttributeId"] = "1006", ["isRequired"] = true });
        await File.WriteAllTextAsync(file, links.ToJsonString(), Ct);

        var report = await rig.LoadAsync(copy);

        Assert.Equal(LoadOutcome.Refused, report.Outcome);
        Assert.Contains(report.Problems, p => p.Code == "attribute.required_on_used_category");
    }

    [Fact]
    public async Task Tac_012_7_a_load_cannot_drop_an_attribute_a_used_leaf_inherits()
    {
        // AC-014-2.8 end to end: 7076 inherits 1001 and 1010 from 7075; own links with only 1001 would drop 1010.
        await using var rig = await Rig.StartAsync(postgres, "inherit");
        Created(await rig.CreateAsync(Draft(7076)));

        var report = await rig.LoadAsync("inherit-own-subset");

        Assert.Equal(LoadOutcome.Refused, report.Outcome);
        Assert.Contains(report.Problems, p => p.Code == "attribute.inherited_dropped");
    }

    private static string CopyFixture(string name)
    {
        var target = Path.Combine(Path.GetTempPath(), "hivespace-fixture-" + Guid.NewGuid().ToString("N"));
        foreach (var source in Directory.EnumerateFiles(Fixture(name), "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(Fixture(name), source));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(source, destination);
        }

        return target;
    }

    private static readonly Dictionary<string, JsonSchema> Schemas = [];

    /// <summary>Each schema is parsed once: the library's registry refuses a second schema with the same <c>$id</c>.</summary>
    internal static JsonSchema Schema(string name)
    {
        lock (Schemas)
        {
            if (!Schemas.TryGetValue(name, out var schema))
            {
                var file = name == "envelope"
                    ? Path.Combine(AppContext.BaseDirectory, "Schemas", "envelope.schema.json")
                    : Path.Combine(AppContext.BaseDirectory, "Schemas", $"{name}.v1.schema.json");
                Schemas[name] = schema = JsonSchema.FromText(File.ReadAllText(file));
            }

            return schema;
        }
    }
}
