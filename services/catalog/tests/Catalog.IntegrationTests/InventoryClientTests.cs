using System.Diagnostics;
using System.Net;
using Catalog.Application.Abstractions;
using Catalog.Domain.Products;
using Catalog.Infrastructure;
using Google.Protobuf.WellKnownTypes;
using Google.Rpc;
using Grpc.Core;
using HiveSpace.Contracts.Inventory.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;
using Status = Google.Rpc.Status;

namespace Catalog.IntegrationTests;

/// <summary>FEAT-013 T6: the Inventory adapter against an in-process gRPC server over HTTP/2 (§3.7, §5.4, D-9, D-10).</summary>
public sealed class InventoryClientTests : IAsyncLifetime
{
    private static readonly Guid Variant = Guid.CreateVersion7();

    private readonly FakeInventory _server = new();
    private WebApplication _app = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0, l => l.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton(_server);
        _app = builder.Build();
        _app.MapGrpcService<FakeInventory>();
        await _app.StartAsync(Ct);
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    /// <summary>Runs <paramref name="work"/> with the registered client, inside a request carrying <paramref name="authorization"/>.</summary>
    private async Task<T> CallAsync<T>(Func<IInventoryClient, Task<T>> work, string? authorization = "Bearer seller-token", string? address = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["ConnectionStrings:catalogdb"] = "Host=unused";
        builder.Configuration["ConnectionStrings:messaging"] =
            "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=dW51c2Vk;UseDevelopmentEmulator=true";
        builder.Configuration["Inventory:GrpcAddress"] = address ?? _app.Urls.Single();
        builder.AddCatalogInfrastructure();
        using var host = builder.Build();
        await using var scope = host.Services.CreateAsyncScope();
        var context = new DefaultHttpContext();
        if (authorization is not null)
        {
            context.Request.Headers.Authorization = authorization;
        }

        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
        return await work(scope.ServiceProvider.GetRequiredService<IInventoryClient>());
    }

    private static StockChange Change() => new(Guid.NewGuid(), [new VariantStockTarget(Variant, 3)], [], "product:x");

    [Fact]
    public async Task Stock_is_read_in_chunks_of_1000_with_the_callers_token()
    {
        // D-9; GetStock takes at most 1000 ids.
        var ids = Enumerable.Range(0, 1001).Select(_ => Guid.CreateVersion7()).Append(Variant).ToList();

        var stock = await CallAsync(c => c.GetStockAsync([.. ids, Variant], Ct));

        Assert.Equal([1000, 2], _server.ReadSizes);
        Assert.Equal(new StockLevel(Variant, 10, 4, 6, false), Assert.Single(stock).Value);
        Assert.All(_server.Tokens, t => Assert.Equal("Bearer seller-token", t));
        Assert.Equal(2, _server.Tokens.Count);
    }

    [Fact]
    public async Task No_ids_make_no_call()
    {
        Assert.Empty(await CallAsync(c => c.GetStockAsync([], Ct)));
        Assert.Empty(_server.Tokens);
    }

    [Fact]
    public async Task A_change_is_sent_as_asked_and_its_stock_returned()
    {
        var retire = Guid.CreateVersion7();
        var change = Change() with { Retire = [retire] };

        var items = await CallAsync(c => c.ApplyStockChangesAsync(change, Ct));

        var sent = Assert.Single(_server.Changes);
        Assert.Equal((change.ChangeId.ToString(), "product:x"), (sent.ChangeId, sent.Reference));
        Assert.Equal((Variant.ToString(), 3L), (Assert.Single(sent.Targets).VariantId, sent.Targets[0].OnHand));
        Assert.Equal([retire.ToString()], sent.RetireVariantIds);
        Assert.Equal("Bearer seller-token", Assert.Single(_server.Tokens));
        Assert.Equal(Variant, Assert.Single(items).VariantId);
    }

    [Fact]
    public async Task A_refused_change_names_each_conflict_with_its_reserved_quantity()
    {
        var other = Guid.CreateVersion7();
        var third = Guid.CreateVersion7();
        var failure = new PreconditionFailure();
        failure.Violations.Add(Violation("BELOW_RESERVED", Variant, 4));
        failure.Violations.Add(Violation("HAS_RESERVATIONS", other, 2));
        failure.Violations.Add(Violation("RETIRED", third, 0));
        _server.Failure = new Status
        {
            Code = (int)Code.FailedPrecondition,
            Message = "stock conflict",
            Details = { Any.Pack(new ErrorInfo { Reason = "inventory.stock_conflict", Domain = "inventory" }), Any.Pack(failure) },
        }.ToRpcException();

        var ex = await Assert.ThrowsAsync<InventoryConflictException>(() => CallAsync(c => c.ApplyStockChangesAsync(Change(), Ct)));

        Assert.Equal(
            [
                new StockConflict(Variant, StockConflictKind.BelowReserved, 4),
                new StockConflict(other, StockConflictKind.HasReservations, 2),
                new StockConflict(third, StockConflictKind.Retired, 0),
            ],
            ex.Conflicts);
    }

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.Internal)]
    [InlineData(StatusCode.Unknown)]
    [InlineData(StatusCode.Unauthenticated)]
    [InlineData(StatusCode.PermissionDenied)]
    [InlineData(StatusCode.FailedPrecondition)] // without conflict details
    public async Task Any_other_failure_means_inventory_is_unavailable(StatusCode code)
    {
        _server.Failure = new RpcException(new Grpc.Core.Status(code, "no"));

        await Assert.ThrowsAsync<InventoryUnavailableException>(() => CallAsync(c => c.ApplyStockChangesAsync(Change(), Ct)));
        await Assert.ThrowsAsync<InventoryUnavailableException>(() => CallAsync(c => c.GetStockAsync([Variant], Ct)));
    }

    [Fact]
    public async Task A_call_past_the_deadline_means_inventory_is_unavailable()
    {
        // TAC-013-5: the 2 s deadline bounds the wait.
        _server.Delay = TimeSpan.FromSeconds(30);
        var started = DateTime.UtcNow;

        await Assert.ThrowsAsync<InventoryUnavailableException>(() => CallAsync(c => c.GetStockAsync([Variant], Ct)));

        Assert.InRange(DateTime.UtcNow - started, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Availability_is_read_without_a_token_and_missing_variants_are_left_out()
    {
        var available = await CallAsync(c => c.GetAvailabilityAsync([Variant, Guid.CreateVersion7()], Ct));

        Assert.Equal(KeyValuePair.Create(Variant, 6L), Assert.Single(available));
        Assert.Null(Assert.Single(_server.Tokens));
    }

    [Fact]
    public async Task Tac_015_3_availability_gives_up_after_500_ms()
    {
        _server.Delay = TimeSpan.FromSeconds(30);
        var elapsed = TimeSpan.Zero;

        // Times the call alone: building the client's host first is not part of the deadline, and is slow on a busy runner.
        await Assert.ThrowsAsync<InventoryUnavailableException>(() => CallAsync(async c =>
        {
            var clock = Stopwatch.StartNew();
            try
            {
                return await c.GetAvailabilityAsync([Variant], Ct);
            }
            finally
            {
                elapsed = clock.Elapsed;
            }
        }));

        // Below the 2 s of the seller calls, so the shorter deadline is what ended it.
        Assert.InRange(elapsed, TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(1900));
    }

    [Fact]
    public async Task A_server_that_is_not_there_means_inventory_is_unavailable()
    {
        await Assert.ThrowsAsync<InventoryUnavailableException>(
            () => CallAsync(c => c.GetStockAsync([Variant], Ct), address: "http://127.0.0.1:1"));
    }

    private static PreconditionFailure.Types.Violation Violation(string type, Guid subject, long reserved) =>
        new() { Type = type, Subject = subject.ToString(), Description = reserved.ToString(System.Globalization.CultureInfo.InvariantCulture) };

    private sealed class FakeInventory : InventoryService.InventoryServiceBase
    {
        public List<string?> Tokens { get; } = [];

        public List<int> ReadSizes { get; } = [];

        public List<ApplyStockChangesRequest> Changes { get; } = [];

        public RpcException? Failure { get; set; }

        public TimeSpan Delay { get; set; }

        public override async Task<GetStockResponse> GetStock(GetStockRequest request, ServerCallContext context)
        {
            await BeforeAsync(context);
            ReadSizes.Add(request.VariantIds.Count);
            var response = new GetStockResponse();
            if (request.VariantIds.Contains(Variant.ToString()))
            {
                response.Items.Add(Level());
            }

            return response;
        }

        public override async Task<GetAvailabilityResponse> GetAvailability(GetAvailabilityRequest request, ServerCallContext context)
        {
            await BeforeAsync(context);
            var response = new GetAvailabilityResponse();
            if (request.VariantIds.Contains(Variant.ToString()))
            {
                response.Items.Add(new VariantAvailability { VariantId = Variant.ToString(), Available = 6 });
            }

            return response;
        }

        public override async Task<ApplyStockChangesResponse> ApplyStockChanges(ApplyStockChangesRequest request, ServerCallContext context)
        {
            await BeforeAsync(context);
            Changes.Add(request);
            return new ApplyStockChangesResponse { Items = { Level() } };
        }

        private static VariantStock Level() => new() { VariantId = Variant.ToString(), OnHand = 10, Reserved = 4, Available = 6 };

        private async Task BeforeAsync(ServerCallContext context)
        {
            Tokens.Add(context.RequestHeaders.GetValue("authorization"));
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, context.CancellationToken);
            }

            if (Failure is not null)
            {
                throw Failure;
            }
        }
    }
}
