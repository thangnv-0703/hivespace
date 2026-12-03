using Catalog.Application.Abstractions;
using Catalog.Application.Features.Categories;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Catalog.Infrastructure.Persistence;

/// <summary>
/// Takes <c>pg_advisory_lock_shared</c> on <see cref="CategoryTreeLock.Key"/> for the session of a dedicated connection, so it outlives the
/// per-product transactions (which take the same key shared for their own span). A category load takes it exclusively and waits.
/// </summary>
internal sealed class NpgsqlCategoryTreeHold(CatalogDbContext db) : ICategoryTreeHold
{
    public async Task<IAsyncDisposable> HoldSharedAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(db.Database.GetConnectionString());
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new NpgsqlCommand($"SELECT pg_advisory_lock_shared({CategoryTreeLock.Key})", connection);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        return new Hold(connection);
    }

    private sealed class Hold(NpgsqlConnection connection) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                // A pooled connection keeps its session locks, so release explicitly before it returns to the pool.
                await using var command = new NpgsqlCommand($"SELECT pg_advisory_unlock_shared({CategoryTreeLock.Key})", connection);
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
            finally
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
