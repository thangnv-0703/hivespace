using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Identity.IntegrationTests;

/// <summary>A real Postgres in a container (dev-standards §9.3: no hand-written database mocks).</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    // Same image as the AppHost (pgvector on Postgres 17).
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("pgvector/pgvector:pg17").Build();

    public string ConnectionString => _container.GetConnectionString();

    public IdentityDbContext CreateContext(Microsoft.Extensions.Logging.ILoggerProvider? logs = null) =>
        new(new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(ConnectionString)
            .UseOpenIddict()
            .UseLoggerFactory(logs is null ? null : new Microsoft.Extensions.Logging.LoggerFactory([logs]))
            .Options);

    /// <summary>A new empty database in the same container. The app under test migrates it when it starts.</summary>
    public async Task<string> NewDatabaseAsync()
    {
        var name = "t" + Guid.NewGuid().ToString("N");
        await using var admin = CreateContext();
#pragma warning disable EF1003 // the name is a generated hex id, not user input
        await admin.Database.ExecuteSqlRawAsync("CREATE DATABASE " + name);
#pragma warning restore EF1003
        return new NpgsqlConnectionStringBuilder(ConnectionString) { Database = name }.ConnectionString;
    }

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
