using System.Globalization;
using Catalog.Application.Abstractions;
using Google.Rpc;
using Grpc.Core;
using HiveSpace.Contracts.Inventory.V1;
using Microsoft.AspNetCore.Http;

namespace Catalog.Infrastructure.GrpcClients;

/// <summary>
/// The Inventory gRPC adapter. Every call has a deadline (dev-standards §6.1) and the stock calls carry the seller's own
/// bearer token, which Inventory checks (ADR-0019, FEAT-013 D-9).
/// </summary>
internal sealed class InventoryClient(InventoryService.InventoryServiceClient client, IHttpContextAccessor http) : IInventoryClient
{
    private const int MaxIdsPerCall = 1000;
    private const string Authorization = "authorization";
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(2);

    // A public page does not wait as long as a seller's own save (FEAT-015 D-4).
    private static readonly TimeSpan AvailabilityDeadline = TimeSpan.FromMilliseconds(500);

    public async Task<IReadOnlyDictionary<Guid, long>> GetAvailabilityAsync(IReadOnlyList<Guid> variantIds, CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, long>();
        foreach (var chunk in variantIds.Distinct().Chunk(MaxIdsPerCall))
        {
            var request = new GetAvailabilityRequest();
            request.VariantIds.AddRange(chunk.Select(id => id.ToString()));
            var response = await CallAsync(
                () => client.GetAvailabilityAsync(request, deadline: DateTime.UtcNow.Add(AvailabilityDeadline), cancellationToken: cancellationToken).ResponseAsync,
                cancellationToken).ConfigureAwait(false);
            foreach (var item in response.Items)
            {
                result[Guid.Parse(item.VariantId)] = item.Available;
            }
        }

        return result;
    }

    public async Task<IReadOnlyDictionary<Guid, StockLevel>> GetStockAsync(IReadOnlyList<Guid> variantIds, CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, StockLevel>();
        foreach (var chunk in variantIds.Distinct().Chunk(MaxIdsPerCall))
        {
            var request = new GetStockRequest();
            request.VariantIds.AddRange(chunk.Select(id => id.ToString()));
            var response = await CallAsync(
                () => client.GetStockAsync(request, Bearer(), DateTime.UtcNow.Add(Deadline), cancellationToken).ResponseAsync,
                cancellationToken).ConfigureAwait(false);
            foreach (var level in response.Items.Select(ToLevel))
            {
                result[level.VariantId] = level;
            }
        }

        return result;
    }

    public async Task<IReadOnlyList<StockLevel>> ApplyStockChangesAsync(StockChange change, CancellationToken cancellationToken)
    {
        var request = new ApplyStockChangesRequest { ChangeId = change.ChangeId.ToString(), Reference = change.Reference };
        request.Targets.AddRange(change.Targets.Select(t => new StockTarget { VariantId = t.VariantId.ToString(), OnHand = t.OnHand }));
        request.RetireVariantIds.AddRange(change.Retire.Select(id => id.ToString()));
        var response = await CallAsync(
            () => client.ApplyStockChangesAsync(request, Bearer(), DateTime.UtcNow.Add(Deadline), cancellationToken).ResponseAsync,
            cancellationToken).ConfigureAwait(false);
        return [.. response.Items.Select(ToLevel)];
    }

    private Metadata Bearer()
    {
        var headers = new Metadata();
        if (http.HttpContext?.Request.Headers.Authorization.ToString() is { Length: > 0 } token)
        {
            headers.Add(Authorization, token);
        }

        return headers;
    }

    /// <summary>A stock conflict keeps its details; every other failure means Inventory is unavailable (§3.3 step 8).</summary>
    private static async Task<T> CallAsync<T>(Func<Task<T>> call, CancellationToken cancellationToken)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (RpcException ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ex.StatusCode == StatusCode.FailedPrecondition && Conflicts(ex) is { Count: > 0 } conflicts)
            {
                throw new InventoryConflictException(conflicts);
            }

            throw new InventoryUnavailableException(ex);
        }
    }

    private static List<StockConflict> Conflicts(RpcException ex)
    {
        var violations = ex.GetRpcStatus()?.GetDetail<PreconditionFailure>()?.Violations;
        var conflicts = new List<StockConflict>();
        foreach (var violation in violations ?? [])
        {
            StockConflictKind? kind = violation.Type switch
            {
                "BELOW_RESERVED" => StockConflictKind.BelowReserved,
                "HAS_RESERVATIONS" => StockConflictKind.HasReservations,
                "RETIRED" => StockConflictKind.Retired,
                _ => null,
            };
            if (kind is { } known && Guid.TryParse(violation.Subject, out var id)
                && long.TryParse(violation.Description, NumberStyles.None, CultureInfo.InvariantCulture, out var reserved))
            {
                conflicts.Add(new StockConflict(id, known, reserved));
            }
        }

        return conflicts;
    }

    private static StockLevel ToLevel(VariantStock s) => new(Guid.Parse(s.VariantId), s.OnHand, s.Reserved, s.Available, s.Retired);
}
