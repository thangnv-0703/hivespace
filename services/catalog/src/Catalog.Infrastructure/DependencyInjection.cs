using Catalog.Application.Abstractions;
using Catalog.Application.Features.Categories;
using Catalog.Application.Features.Ping;
using Catalog.Application.Features.Products;
using Catalog.Application.Features.Seed;
using Catalog.Infrastructure.SeedSource;
using Catalog.Application.Features.Shops;
using Catalog.Infrastructure.CategorySource;
using Catalog.Infrastructure.GrpcClients;
using Catalog.Infrastructure.Messaging;
using Catalog.Infrastructure.Persistence;
using HiveSpace.BuildingBlocks.Messaging;
using HiveSpace.Contracts.Inventory.V1;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Catalog.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Connection names match the AppHost resources (apphost/Resources).</summary>
    public const string DatabaseConnection = "catalogdb";
    public const string MessagingConnection = "messaging";
    public const string EventsTopic = "hivespace-events";

    public static IHostApplicationBuilder AddCatalogInfrastructure(this IHostApplicationBuilder builder)
    {
        builder.AddNpgsqlDbContext<CatalogDbContext>(DatabaseConnection);
        builder.AddEventBus<CatalogDbContext>(MessagingConnection, new MessagingOptions(EventsTopic, "catalog"));
        // Identity's shop events feed the shop snapshot (FEAT-012 D-2, D-5); the AppHost names the subscription "catalog".
        builder.AddInboxConsumer<CatalogDbContext>(MessagingConnection, subscription: "catalog", consumerName: "catalog");

        // "_grpc" selects the AppHost endpoint named grpc on the inventory resource (service discovery).
        builder.Services
            .AddGrpcClient<InventoryService.InventoryServiceClient>(o => o.Address = new Uri(
                builder.Configuration["Inventory:GrpcAddress"] ?? "http://_grpc.inventory"));

        builder.Services.AddScoped<ICategoryReadStore, CategoryReadStore>();
        builder.Services.AddScoped<ICategoryTreeReader, EfCategoryTreeReader>();
        builder.Services.AddScoped<IProductSnapshotReader, EfProductSnapshotReader>();
        builder.Services.AddScoped<IEventOutbox, EfEventOutbox>();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<IInventoryClient, InventoryClient>();
        builder.Services.AddScoped<ICategoryTreeSourceReader, JsonCategoryTreeSourceReader>();
        builder.Services.AddScoped<ICategoryTreeStore, EfCategoryTreeStore>();
        builder.Services.AddScoped<ICategoryUsage, EfCategoryUsage>();
        builder.Services.AddScoped<LoadCategoryTreeHandler>();
        builder.Services.AddSingleton<ISeedDatasetReader, JsonlSeedDatasetReader>();
        builder.Services.AddScoped<SeedCategoriesHandler>();
        builder.Services.AddScoped<ISeedShopSnapshots, EfSeedShopSnapshots>();
        builder.Services.AddScoped<ICategoryTreeHold, NpgsqlCategoryTreeHold>();
        builder.Services.AddScoped<SeedProductsHandler>();
        builder.Services.AddSingleton(sp => SeedWaitOptions(sp.GetRequiredService<IConfiguration>()));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<ListCategoriesHandler>();
        builder.Services.AddScoped<GetCategoryHandler>();
        builder.Services.AddScoped<PublishPingHandler>();
        builder.Services.AddScoped<IShopSnapshotStore, EfShopSnapshotStore>();
        builder.Services.AddScoped<ApplyShopEventHandler>();
        builder.Services.AddScoped<IInboxHandler, ShopEventsInboxHandler>();
        builder.Services.AddScoped<IProductStore, EfProductStore>();
        builder.Services.AddScoped<IProductReadStore, EfProductReadStore>();
        builder.Services.AddScoped<IPublicProductReadStore, EfPublicProductReadStore>();
        builder.Services.AddScoped<GetProductAvailabilityHandler>();
        builder.Services.AddScoped<ICatalogUnitOfWork, EfCatalogUnitOfWork>();
        builder.Services.AddScoped<ProductEventStager>();
        builder.Services.AddScoped<CreateProductHandler>();
        builder.Services.AddScoped<ListMyProductsHandler>();
        builder.Services.AddScoped<GetMyProductHandler>();
        builder.Services.AddScoped<UpdateMyProductHandler>();
        builder.Services.AddScoped<SetMyProductStockHandler>();
        builder.Services.AddScoped<SetMyProductStatusHandler>();
        return builder;
    }

    /// <summary>The wait for Identity's shop events (FEAT-039 D-9); the settings only shorten it for tests.</summary>
    private static SeedProductsOptions SeedWaitOptions(IConfiguration configuration)
    {
        var d = SeedProductsOptions.Default;
        return new SeedProductsOptions(
            configuration.GetValue<double?>("Seed:PollIntervalSeconds") is { } p ? TimeSpan.FromSeconds(p) : d.PollInterval,
            configuration.GetValue<double?>("Seed:ShopWaitIdleSeconds") is { } i ? TimeSpan.FromSeconds(i) : d.ShopWaitIdle,
            configuration.GetValue<double?>("Seed:ShopWaitMaxSeconds") is { } m ? TimeSpan.FromSeconds(m) : d.ShopWaitMax);
    }
}
