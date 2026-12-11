using Catalog.Api;
using Catalog.Api.Endpoints;
using Catalog.Api.Grpc;
using Catalog.Application.Features.Products;
using Catalog.Infrastructure;
using Catalog.Infrastructure.Persistence;
using HiveSpace.BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;

if (args.Length > 0 && args[0] == LoadCategoriesCommand.Name)
{
    return await LoadCategoriesCommand.RunAsync(args);
}

if (args.Length > 0 && args[0] == SeedCategoriesCommand.Name)
{
    return await SeedCategoriesCommand.RunAsync(args);
}

if (args.Length > 0 && args[0] == SeedProductsCommand.Name)
{
    return await SeedProductsCommand.RunAsync(args);
}

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddCatalogInfrastructure();
builder.AddCatalogAuthentication();
builder.Services.AddGrpc();
// Web host only: the operator commands above never show a product page.
builder.Services.AddScoped<GetPublicProductHandler>();
builder.Services.AddSingleton(sp => sp.GetRequiredService<IConfiguration>().GetValue<int?>("Platform:ReturnWindowDays") is { } days and > 0
    ? new ReturnWindow(days)
    : throw new InvalidOperationException("Platform:ReturnWindowDays must be set to a positive number of days (FR-CAT-015)."));
builder.Services.AddHealthChecks().AddDbContextCheck<CatalogDbContext>("catalogdb", tags: ["ready"]);

var app = builder.Build();

// Fail at start-up, not on the first product page.
app.Services.GetRequiredService<ReturnWindow>();

app.UseApiErrors();
app.MapDefaultEndpoints();

if (app.Configuration.GetValue("Database:MigrateOnStartup", defaultValue: true))
{
    // Local and test only: the AppHost runs migrations on start (architecture §8.2). Cloud uses a deploy step.
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.MigrateAsync();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapCategoryEndpoints();
app.MapProductEndpoints();
app.MapSellerProductEndpoints();
app.MapGrpcService<CatalogGrpcService>();

await app.RunAsync();
return 0;

/// <summary>Entry point marker for WebApplicationFactory in contract tests.</summary>
public partial class Program;
