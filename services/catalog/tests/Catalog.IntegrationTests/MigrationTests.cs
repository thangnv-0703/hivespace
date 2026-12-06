using Catalog.Domain.Categories;
using Catalog.Infrastructure.Persistence;
using HiveSpace.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace Catalog.IntegrationTests;

public sealed class MigrationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Migration_creates_the_tree_tables_and_drops_the_skeleton_slug()
    {
        await using var db = postgres.CreateContext();
        var ct = TestContext.Current.CancellationToken;

        var tables = await db.Database.SqlQueryRaw<string>(
            "SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public' ORDER BY 1").ToListAsync(ct);
        Assert.Contains("categories", tables);
        Assert.Contains("attributes", tables);
        Assert.Contains("attribute_values", tables);
        Assert.Contains("category_attributes", tables);

        var slugColumns = await db.Database.SqlQueryRaw<string>(
            "SELECT column_name AS \"Value\" FROM information_schema.columns WHERE table_name = 'categories' AND column_name = 'Slug'").ToListAsync(ct);
        Assert.Empty(slugColumns);
    }

    [Fact]
    public async Task Vietnamese_names_list_settings_and_ordered_values_survive_the_round_trip()
    {
        // NFR-L10N-003, and the list settings and value positions on the attribute (D-11).
        await using (var db = postgres.CreateContext())
        {
            db.Categories.Add(new Category(9001, null, 0, new LocalizedName("Thời trang", "Fashion"), true, "https://example.com/a.jpg"));
            db.Attributes.Add(new AttributeDefinition(9101, new LocalizedName("Màu sắc", "Color"), AttributeKind.List, true, 3, true));
            db.AttributeValues.AddRange(
                new AttributeValue(30, 9101, 0, new LocalizedName("Đỏ", "Red")),
                new AttributeValue(10, 9101, 1, new LocalizedName("Xanh", "Blue")),
                new AttributeValue(20, 9101, 2, new LocalizedName("Đen", "Black")));
            db.CategoryAttributes.Add(new CategoryAttribute(9001, 9101, 0, true));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = postgres.CreateContext();
        var category = await read.Categories.SingleAsync(c => c.Id == 9001, TestContext.Current.CancellationToken);
        var attribute = await read.Attributes.SingleAsync(a => a.Id == 9101, TestContext.Current.CancellationToken);
        var link = await read.CategoryAttributes.SingleAsync(l => l.CategoryId == 9001, TestContext.Current.CancellationToken);
        var values = await read.AttributeValues.Where(v => v.AttributeId == 9101).OrderBy(v => v.Position).Select(v => v.Id).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Thời trang", category.Name.Vi);
        Assert.Equal("Fashion", category.Name.En);
        Assert.Equal((AttributeKind.List, true, 3, true), (attribute.Kind, attribute.AllowsMultiple, attribute.MaxValues, attribute.AllowsCustomValue));
        Assert.Equal((0, true), (link.Position, link.IsRequired));
        Assert.Equal([30, 10, 20], values);
    }

    [Fact]
    public async Task Multiple_choice_list_with_a_maximum_of_one_is_rejected()
    {
        await using var db = postgres.CreateContext();
        db.Attributes.Add(new AttributeDefinition(9102, new LocalizedName("B", "B"), AttributeKind.List, true, 1, false));

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal("CK_attributes_MaxValues", Assert.IsType<PostgresException>(ex.InnerException).ConstraintName);
    }

    [Fact]
    public async Task Tac_9_a_text_attribute_cannot_accept_other_values()
    {
        await using var db = postgres.CreateContext();
        db.Attributes.Add(new AttributeDefinition(9103, new LocalizedName("Chất liệu", "Material"), AttributeKind.Text, false, 1, true));

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal("CK_attributes_AllowsCustomValue", Assert.IsType<PostgresException>(ex.InnerException).ConstraintName);
    }

    [Fact]
    public async Task Tac_9_two_values_cannot_share_a_position_in_one_list()
    {
        await using var db = postgres.CreateContext();
        db.Attributes.Add(new AttributeDefinition(9104, new LocalizedName("Thương hiệu", "Brand"), AttributeKind.List, false, 1, false));
        db.AttributeValues.AddRange(new AttributeValue(9401, 9104, 0, new LocalizedName("A", "A")), new AttributeValue(9402, 9104, 0, new LocalizedName("B", "B")));

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal("IX_attribute_values_AttributeId_Position", Assert.IsType<PostgresException>(ex.InnerException).ConstraintName);
    }

    [Fact]
    public async Task A_child_category_cannot_have_an_image()
    {
        await using var db = postgres.CreateContext();
        db.Categories.Add(new Category(9003, null, 0, new LocalizedName("Gốc", "Root"), false, null));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        // The entity drops the image for a child, so insert it with SQL to reach the database check.
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(
            """INSERT INTO categories ("Id","ParentId","Position","IsLeaf","NameVi","NameEn","ImageUrl") VALUES (9004, 9003, 0, true, 'Con', 'Child', 'https://example.com/x.jpg')""",
            TestContext.Current.CancellationToken));
        Assert.Equal("CK_categories_ImageUrl_TopLevel", ex.ConstraintName);
    }

    [Fact]
    public async Task CategoryTree_migration_applies_down_to_Initial_and_up_again()
    {
        // A separate database so the shared one keeps its data for the other tests.
        var ct = TestContext.Current.CancellationToken;
        await using (var admin = postgres.CreateContext())
        {
            await admin.Database.ExecuteSqlRawAsync("CREATE DATABASE migration_roundtrip", ct);
        }

        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = "migration_roundtrip" }.ConnectionString;
        await using var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(connection).Options);
        var migrator = db.GetService<IMigrator>();

        await migrator.MigrateAsync(cancellationToken: ct);
        await migrator.MigrateAsync("20261117142656_Initial", ct);
        Assert.Equal(1L, await db.Database.SqlQueryRaw<long>("""SELECT count(*) AS "Value" FROM categories WHERE "Slug" = 'thoi-trang'""").SingleAsync(ct));

        await migrator.MigrateAsync(cancellationToken: ct);
        Assert.Equal(0L, await db.Database.SqlQueryRaw<long>("""SELECT count(*) AS "Value" FROM categories""").SingleAsync(ct));
    }

    [Fact]
    public async Task Tac_9_SharedAttributeLists_applies_down_to_CategoryTree_and_up_again()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var admin = postgres.CreateContext())
        {
            await admin.Database.ExecuteSqlRawAsync("CREATE DATABASE migration_shared_lists", ct);
        }

        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = "migration_shared_lists" }.ConnectionString;
        await using var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(connection).Options);
        var migrator = db.GetService<IMigrator>();
        async Task<List<string>> ColumnsAsync(string table) => await db.Database.SqlQueryRaw<string>(
            "SELECT column_name AS \"Value\" FROM information_schema.columns WHERE table_name = {0} ORDER BY 1", table).ToListAsync(ct);

        await migrator.MigrateAsync(cancellationToken: ct);
        Assert.Equal(["AttributeId", "CategoryId", "IsRequired", "Position"], await ColumnsAsync("category_attributes"));

        await migrator.MigrateAsync("20261126035151_CategoryTree", ct);
        Assert.Equal(["AllowsMultiple", "AttributeId", "CategoryId", "IsRequired", "Kind", "MaxValues", "Position", "ValueIds"], await ColumnsAsync("category_attributes"));
        Assert.DoesNotContain("Kind", await ColumnsAsync("attributes"));
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO categories ("Id","ParentId","Position","IsLeaf","NameVi","NameEn") VALUES (1, NULL, 0, true, 'A', 'A');
            INSERT INTO attributes ("Id","NameVi","NameEn") VALUES (2, 'B', 'B');
            INSERT INTO category_attributes ("CategoryId","AttributeId","Position","IsRequired","Kind","AllowsMultiple","MaxValues","ValueIds") VALUES (1, 2, 0, true, 'text', false, 1, ARRAY[]::integer[]);
            """,
            ct);

        // Up again empties the tree tables: rows in the old shape are dropped, and the operator reloads the file (design §4.1).
        await migrator.MigrateAsync(cancellationToken: ct);
        Assert.Contains("AllowsCustomValue", await ColumnsAsync("attributes"));
        Assert.Contains("Position", await ColumnsAsync("attribute_values"));
        Assert.Equal(0L, await db.Database.SqlQueryRaw<long>("""SELECT count(*) AS "Value" FROM categories""").SingleAsync(ct));
        Assert.Equal(0L, await db.Database.SqlQueryRaw<long>("""SELECT count(*) AS "Value" FROM category_attributes""").SingleAsync(ct));
    }

    [Fact]
    public async Task Tac_012_9_Products_applies_down_to_SharedAttributeLists_and_up_again()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var admin = postgres.CreateContext())
        {
            await admin.Database.ExecuteSqlRawAsync("CREATE DATABASE migration_products", ct);
        }

        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = "migration_products" }.ConnectionString;
        await using var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(connection).Options);
        var migrator = db.GetService<IMigrator>();
        string[] productTables = ["product_attribute_values", "product_options", "products", "shop_snapshots", "variants"];
        async Task<List<string>> TablesAsync() => await db.Database.SqlQueryRaw<string>(
            "SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public' ORDER BY 1").ToListAsync(ct);

        await migrator.MigrateAsync(cancellationToken: ct);
        var up = await TablesAsync();
        Assert.All(productTables, t => Assert.Contains(t, up));

        await migrator.MigrateAsync("20261127004318_SharedAttributeLists", ct);
        var down = await TablesAsync();
        Assert.All(productTables, t => Assert.DoesNotContain(t, down));
        Assert.Contains("categories", down);

        await migrator.MigrateAsync(cancellationToken: ct);
        var upAgain = await TablesAsync();
        Assert.All(productTables, t => Assert.Contains(t, upAgain));
    }

    [Fact]
    public async Task Tac_013_8_ManageProducts_applies_down_to_Products_and_up_again()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var admin = postgres.CreateContext())
        {
            await admin.Database.ExecuteSqlRawAsync("CREATE DATABASE migration_manage_products", ct);
        }

        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = "migration_manage_products" }.ConnectionString;
        await using var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(connection).Options);
        var migrator = db.GetService<IMigrator>();
        async Task AssertShapeAsync(bool managed)
        {
            var columns = await db.Database.SqlQueryRaw<string>(
                """
                SELECT table_name || '.' || column_name AS "Value" FROM information_schema.columns
                WHERE (table_name, column_name) IN (('products', 'LastEditKey'), ('variants', 'RemovedAt')) ORDER BY 1
                """).ToListAsync(ct);
            Assert.Equal(managed ? ["products.LastEditKey", "variants.RemovedAt"] : [], columns);

            var indexes = await db.Database.SqlQueryRaw<string>(
                """SELECT indexdef AS "Value" FROM pg_indexes WHERE indexname IN ('IX_variants_ProductId_Position', 'IX_products_ShopId_UpdatedAt') ORDER BY indexname""")
                .ToListAsync(ct);
            Assert.Equal(managed ? 2 : 1, indexes.Count);
            Assert.Equal(!managed, indexes[^1].Contains("UNIQUE", StringComparison.Ordinal));
            if (managed)
            {
                Assert.Contains("(\"ShopId\", \"UpdatedAt\" DESC, \"Id\" DESC)", indexes[0], StringComparison.Ordinal);
            }

            var extensions = await db.Database.SqlQueryRaw<string>(
                """SELECT extname::text AS "Value" FROM pg_extension WHERE extname = 'unaccent'""").ToListAsync(ct);
            Assert.Equal(managed ? 1 : 0, extensions.Count);

            var check = await db.Database.SqlQueryRaw<string>(
                """SELECT pg_get_constraintdef(oid) AS "Value" FROM pg_constraint WHERE conname = 'CK_products_Status'""").SingleAsync(ct);
            Assert.Equal(managed, check.Contains("inactive", StringComparison.Ordinal));
        }

        await migrator.MigrateAsync(cancellationToken: ct);
        await AssertShapeAsync(managed: true);

        await migrator.MigrateAsync("20261129151924_Products", ct);
        await AssertShapeAsync(managed: false);

        await migrator.MigrateAsync(cancellationToken: ct);
        await AssertShapeAsync(managed: true);
    }

    [Fact]
    public async Task Tac_015_ShopSellerType_applies_down_to_ManageProducts_and_up_again()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var admin = postgres.CreateContext())
        {
            await admin.Database.ExecuteSqlRawAsync("CREATE DATABASE migration_seller_type", ct);
        }

        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = "migration_seller_type" }.ConnectionString;
        await using var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(connection).Options);
        var migrator = db.GetService<IMigrator>();
        async Task<int> ShapeAsync() => await db.Database.SqlQueryRaw<int>(
            """
            SELECT ((SELECT count(*) FROM information_schema.columns WHERE table_name = 'shop_snapshots' AND column_name = 'SellerType' AND is_nullable = 'NO' AND column_default IS NULL)
              + (SELECT count(*) FROM pg_constraint WHERE conname = 'CK_shop_snapshots_SellerType'))::int AS "Value"
            """).SingleAsync(ct);

        await migrator.MigrateAsync(cancellationToken: ct);
        Assert.Equal(2, await ShapeAsync());

        await migrator.MigrateAsync("20261201114644_ManageProducts", ct);
        Assert.Equal(0, await ShapeAsync());

        await migrator.MigrateAsync(cancellationToken: ct);
        Assert.Equal(2, await ShapeAsync());
    }

    [Fact]
    public async Task Tac_012_9_product_checks_and_tree_foreign_keys_hold()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = postgres.CreateContext();
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO categories ("Id","ParentId","Position","IsLeaf","NameVi","NameEn") VALUES (9201, NULL, 0, true, 'Lá', 'Leaf');
            INSERT INTO attributes ("Id","NameVi","NameEn","Kind","AllowsMultiple","MaxValues","AllowsCustomValue") VALUES (9202, 'Hãng', 'Brand', 'list', false, 1, true);
            INSERT INTO attribute_values ("Id","AttributeId","Position","NameVi","NameEn") VALUES (9203, 9202, 0, 'Samsung', 'Samsung');
            INSERT INTO products ("Id","ShopId","CategoryId","Title","Description","Status","Version","IdempotencyKey","CreatedAt","UpdatedAt")
              VALUES ('0190a000-0000-7000-8000-000000009204', '0190a000-0000-7000-8000-000000009299', 9201, 'Tên sản phẩm', 'Mô tả sản phẩm đủ dài', 'active', 1, gen_random_uuid(), now(), now());
            INSERT INTO product_attribute_values ("ProductId","AttributeId","Position","ValueId","Text") VALUES ('0190a000-0000-7000-8000-000000009204', 9202, 0, 9203, NULL);
            """,
            ct);

        async Task<string?> ViolatedAsync(string sql)
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql, ct));
            return ex.ConstraintName;
        }

        Assert.Equal("CK_product_attribute_values_OneOf", await ViolatedAsync(
            """INSERT INTO product_attribute_values ("ProductId","AttributeId","Position","ValueId","Text") VALUES ('0190a000-0000-7000-8000-000000009204', 9202, 1, 9203, 'both')"""));
        Assert.Equal("CK_product_attribute_values_OneOf", await ViolatedAsync(
            """INSERT INTO product_attribute_values ("ProductId","AttributeId","Position","ValueId","Text") VALUES ('0190a000-0000-7000-8000-000000009204', 9202, 2, NULL, NULL)"""));
        Assert.Equal("CK_variants_PriceAmount", await ViolatedAsync(
            """INSERT INTO variants ("Id","ProductId","Position","PriceAmount","PriceCurrency") VALUES (gen_random_uuid(), '0190a000-0000-7000-8000-000000009204', 0, 0, 'VND')"""));
        Assert.Equal("CK_products_Status", await ViolatedAsync(
            """UPDATE products SET "Status" = 'draft' WHERE "Id" = '0190a000-0000-7000-8000-000000009204'"""));
        // Restrict: the tree cannot lose a value, attribute or category a product uses (BR-014-7).
        Assert.Equal("FK_product_attribute_values_attribute_values_ValueId", await ViolatedAsync(
            """DELETE FROM attribute_values WHERE "Id" = 9203"""));
        Assert.Equal("FK_products_categories_CategoryId", await ViolatedAsync(
            """DELETE FROM categories WHERE "Id" = 9201"""));

        // A variant without options stores an empty array by default.
        await db.Database.ExecuteSqlRawAsync(
            """INSERT INTO variants ("Id","ProductId","Position","PriceAmount","PriceCurrency") VALUES (gen_random_uuid(), '0190a000-0000-7000-8000-000000009204', 0, 150000, 'VND')""",
            ct);
        Assert.Equal(0L, await db.Database.SqlQueryRaw<long>(
            """SELECT coalesce(cardinality("OptionValues"), 0)::bigint AS "Value" FROM variants WHERE "ProductId" = '0190a000-0000-7000-8000-000000009204'""").SingleAsync(ct));
    }

    [Fact]
    public async Task Outbox_row_is_stored_with_its_envelope()
    {
        var envelope = EventEnvelope.Create("Ping", 1, "catalog", "test-correlation", new { message = "hi" });
        await using (var db = postgres.CreateContext())
        {
            db.Set<OutboxMessage>().Add(OutboxMessage.From(envelope));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = postgres.CreateContext();
        var stored = await read.Set<OutboxMessage>().SingleAsync(m => m.Id == envelope.EventId, TestContext.Current.CancellationToken);
        Assert.Null(stored.SentAt);
        Assert.Equal("Ping", EventEnvelope.FromJson(stored.Envelope).EventType);
    }
}
