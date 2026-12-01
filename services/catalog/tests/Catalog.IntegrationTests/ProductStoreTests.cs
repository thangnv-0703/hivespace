using Catalog.Application.Abstractions;
using Catalog.Domain.Categories;
using Catalog.Domain.Products;
using Catalog.Infrastructure;
using Catalog.Infrastructure.Persistence;
using HiveSpace.BuildingBlocks.Money;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Catalog.IntegrationTests;

/// <summary>FEAT-013 T6: the product list and the locked read through Catalog's real registrations on a migrated database.</summary>
public sealed class ProductStoreTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const int CategoryId = 9501;
    private static readonly DateTimeOffset Start = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid Shop = Guid.CreateVersion7();

    private IHost _host = null!;
    private string _connection = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _connection = await postgres.NewDatabaseAsync();
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["ConnectionStrings:catalogdb"] = _connection;
        builder.Configuration["ConnectionStrings:messaging"] =
            "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=dW51c2Vk;UseDevelopmentEmulator=true";
        builder.AddCatalogInfrastructure();
        _host = builder.Build();

        await using var db = Db();
        db.Categories.Add(new Category(CategoryId, null, 0, new LocalizedName("Thời trang", "Fashion"), true, null));
        await db.SaveChangesAsync(Ct);
    }

    public ValueTask DisposeAsync()
    {
        _host.Dispose();
        return ValueTask.CompletedTask;
    }

    private CatalogDbContext Db() => new(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(_connection).Options);

    private static ValidProduct Valid(string title, params (string Value, long Price)[] variants) => new(
        CategoryId,
        title,
        "Mô tả sản phẩm đủ dài.",
        [],
        variants.Length > 1 || variants[0].Value.Length > 0 ? [new ValidOption("Màu", [.. variants.Select(v => v.Value)])] : [],
        [.. variants.Select(v => new ValidVariant(v.Value.Length > 0 ? [v.Value] : [], new Money(v.Price, "VND"), 1))]);

    private async Task<Product> AddAsync(string title, int minute, Guid? shop = null, params (string Value, long Price)[] variants)
    {
        var product = Product.Create(
            Valid(title, variants.Length > 0 ? variants : [(string.Empty, 150_000)]),
            shop ?? Shop, Guid.NewGuid(), Guid.CreateVersion7, Start.AddMinutes(minute));
        await using var db = Db();
        db.Products.Add(product);
        await db.SaveChangesAsync(Ct);
        return product;
    }

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }

    private Task<ProductListPage> ListAsync(int page = 1, string? search = null, ProductStatus? status = null, IReadOnlyList<Guid>? onlyIds = null) =>
        InScopeAsync(s => s.GetRequiredService<IProductReadStore>().ListAsync(Shop, new ProductListQuery(page, search, status, onlyIds), Ct));

    [Fact]
    public async Task The_list_is_the_shops_own_20_a_page_newest_change_first()
    {
        // AC-013-1.1, BR-013-12
        var added = new List<Product>();
        for (var i = 0; i < 25; i++)
        {
            added.Add(await AddAsync($"Sản phẩm số {i:00}", i));
        }

        await AddAsync("Sản phẩm của shop khác", 99, Guid.CreateVersion7());

        var first = await ListAsync();
        var second = await ListAsync(2);
        var past = await ListAsync(3);

        Assert.Equal((25, 25, 25), (first.Total, second.Total, past.Total));
        var newestFirst = added.AsEnumerable().Reverse().Select(p => p.Id).ToList();
        Assert.Equal(newestFirst.Take(20), first.Items.Select(r => r.ProductId));
        Assert.Equal(newestFirst.Skip(20), second.Items.Select(r => r.ProductId));
        Assert.Empty(past.Items);
        Assert.Equal((CategoryId, "Thời trang", "Fashion"), (first.Items[0].CategoryId, first.Items[0].CategoryName.Vi, first.Items[0].CategoryName.En));
        Assert.Empty((await ListAsync(int.MaxValue)).Items);
    }

    [Fact]
    public async Task Search_ignores_case_and_accents_and_takes_the_term_literally()
    {
        // AC-013-1.4, D-8
        var shirt = await AddAsync("Áo thun cotton", 1);
        var sale = await AddAsync("Giảm 50% hôm nay", 2);
        await AddAsync("Giảm 500 nghìn đồng", 3);
        var underscore = await AddAsync("Mã SP_01 chính hãng", 4);
        await AddAsync("Mã SPX01 chính hãng", 5);

        foreach (var term in new[] { "áo thun", "ÁO THUN", "ao thun" })
        {
            Assert.Equal([shirt.Id], (await ListAsync(search: term)).Items.Select(r => r.ProductId));
        }

        Assert.Equal([sale.Id], (await ListAsync(search: "50%")).Items.Select(r => r.ProductId));
        Assert.Equal([underscore.Id], (await ListAsync(search: "sp_0")).Items.Select(r => r.ProductId));
        // unaccent turns the full-width percent sign into "%", which must stay literal too.
        Assert.Equal([sale.Id], (await ListAsync(search: "50％")).Items.Select(r => r.ProductId));
        Assert.Equal(0, (await ListAsync(search: "\\")).Total);
        Assert.Equal(0, (await ListAsync(search: "' OR 1=1 --")).Total);
    }

    [Fact]
    public async Task Filters_narrow_the_page_and_its_total()
    {
        var active = await AddAsync("Áo đang bán", 1);
        var inactive = await AddAsync("Áo ngừng bán", 2);
        await using (var db = Db())
        {
            var stored = await db.Products.SingleAsync(p => p.Id == inactive.Id, Ct);
            stored.Deactivate(Start.AddMinutes(3));
            await db.SaveChangesAsync(Ct);
        }

        Assert.Equal([active.Id], (await ListAsync(status: ProductStatus.Active)).Items.Select(r => r.ProductId));
        var off = Assert.Single((await ListAsync(status: ProductStatus.Inactive)).Items);
        Assert.Equal((inactive.Id, ProductStatus.Inactive, 2), (off.ProductId, off.Status, off.Version));
        var only = await ListAsync(onlyIds: [active.Id]);
        Assert.Equal((1, active.Id), (only.Total, Assert.Single(only.Items).ProductId));
        Assert.Equal(0, (await ListAsync(onlyIds: [])).Total);
    }

    [Fact]
    public async Task Prices_counts_and_ids_cover_the_live_variants_after_an_edit_is_saved()
    {
        // AC-013-1.3, AC-013-2.5, AC-013-2.9: the edit is saved through the locked read, as the handler does it.
        var product = await AddAsync("Áo ba màu", 1, null, ("Đỏ", 90_000), ("Xanh", 120_000), ("Vàng", 150_000));
        await AddAsync("Áo một giá", 0, null, ("Đỏ", 80_000), ("Xanh", 80_000));

        var before = await ListAsync();
        Assert.Equal([(90_000L, 150_000L, 3), (80_000L, 80_000L, 2)], before.Items.Select(r => (r.MinPrice, r.MaxPrice, r.LiveVariantIds.Count)));
        Assert.Equal("VND", before.Items[0].Currency);

        await InScopeAsync(s => s.GetRequiredService<ICatalogUnitOfWork>().ExecuteInTransactionAsync(
            async ct =>
            {
                var stored = await s.GetRequiredService<IProductStore>().FindForUpdateAsync(Shop, product.Id, ct);
                var next = Valid("Áo hai màu", ("Đỏ", 95_000), ("Xanh", 120_000)) with
                {
                    Variants =
                    [
                        new ValidVariant(["Đỏ"], new Money(95_000, "VND"), null, stored!.LiveVariants[0].Id),
                        new ValidVariant(["Xanh"], new Money(120_000, "VND"), null, stored.LiveVariants[1].Id, 1),
                    ],
                };
                stored.ApplyEdit(next, ProductEdit.Plan(stored, next, Guid.CreateVersion7).Plan!, Guid.NewGuid(), Start.AddHours(1));
                await s.GetRequiredService<ICatalogUnitOfWork>().SaveChangesAsync(ct);
                return true;
            },
            Ct));

        var row = (await ListAsync()).Items[0];
        Assert.Equal((product.Id, "Áo hai màu", 2, 95_000L, 120_000L), (row.ProductId, row.Title, row.Version, row.MinPrice, row.MaxPrice));
        Assert.Equal(product.Variants.Take(2).Select(v => v.Id).Order(), row.LiveVariantIds.Order());

        var ids = await InScopeAsync(s => s.GetRequiredService<IProductReadStore>().LiveVariantIdsAsync(Shop, "hai mau", Ct));
        Assert.Equal(2, Assert.Single(ids).VariantIds.Count);

        var read = await InScopeAsync(s => s.GetRequiredService<IProductStore>().FindAsync(Shop, product.Id, Ct));
        Assert.Equal((3, 2), (read!.Variants.Count, read.LiveVariants.Count));
        Assert.Equal(["Đỏ", "Xanh"], Assert.Single(read.Options).Values);
        var removed = Assert.Single(read.Variants, v => !v.IsLive);
        Assert.Equal((150_000L, "Vàng"), (removed.Price.Amount, Assert.Single(removed.OptionValues)));
    }

    [Fact]
    public async Task A_product_of_another_shop_is_not_found_by_either_read()
    {
        // AC-013-2.13
        var product = await AddAsync("Áo của tôi", 1);
        var other = Guid.CreateVersion7();

        Assert.Null(await InScopeAsync(s => s.GetRequiredService<IProductStore>().FindAsync(other, product.Id, Ct)));
        Assert.Null(await InScopeAsync(s => s.GetRequiredService<ICatalogUnitOfWork>().ExecuteInTransactionAsync(
            ct => s.GetRequiredService<IProductStore>().FindForUpdateAsync(other, product.Id, ct), Ct)));
    }

    [Fact]
    public async Task A_second_locked_read_waits_for_the_first_transaction_and_sees_its_change()
    {
        // TAC-013-3
        var product = await AddAsync("Áo khoá hàng", 1);
        var locked = new TaskCompletionSource();
        var release = new TaskCompletionSource();

        Task<int> Run(Func<Product, Task> then) => InScopeAsync(s => s.GetRequiredService<ICatalogUnitOfWork>().ExecuteInTransactionAsync(
            async ct =>
            {
                var stored = await s.GetRequiredService<IProductStore>().FindForUpdateAsync(Shop, product.Id, ct);
                var seen = stored!.Version;
                await then(stored);
                await s.GetRequiredService<ICatalogUnitOfWork>().SaveChangesAsync(ct);
                return seen;
            },
            Ct));

        var first = Run(async stored =>
        {
            locked.SetResult();
            await release.Task;
            stored.Deactivate(Start.AddHours(1));
        });
        await locked.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        var second = Run(_ => Task.CompletedTask);

        Assert.NotSame(second, await Task.WhenAny(second, Task.Delay(TimeSpan.FromSeconds(1), Ct)));
        release.SetResult();

        Assert.Equal(1, await first);
        Assert.Equal(2, await second.WaitAsync(TimeSpan.FromSeconds(10), Ct));
    }
}
