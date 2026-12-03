using Catalog.Api;
using Catalog.Api.Endpoints;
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
builder.Services.AddHealthChecks().AddDbContextCheck<CatalogDbContext>("catalogdb", tags: ["ready"]);

var app = builder.Build();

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
app.MapSellerProductEndpoints();

await app.RunAsync();
return 0;

/// <summary>Entry point marker for WebApplicationFactory in contract tests.</summary>
public partial class Program;
