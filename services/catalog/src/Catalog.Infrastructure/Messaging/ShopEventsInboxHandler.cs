using System.Text.Json;
using Catalog.Application.Features.Shops;
using HiveSpace.BuildingBlocks.Messaging;

namespace Catalog.Infrastructure.Messaging;

/// <summary>
/// Reads <c>ShopRegistered/v1</c> and <c>ShopChanged/v1</c> from Identity and hands them to <see cref="ApplyShopEventHandler"/>
/// (FEAT-012 §5.4). Every other event type on the subscription gets the inbox row only.
/// </summary>
internal sealed class ShopEventsInboxHandler(ApplyShopEventHandler apply) : IInboxHandler
{
    public const string ShopRegistered = "ShopRegistered";
    public const string ShopChanged = "ShopChanged";

    public bool Handles(string eventType) => eventType is ShopRegistered or ShopChanged;

    public Task HandleAsync(EventEnvelope envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return envelope.EventType == ShopRegistered
            ? apply.ApplyAsync(Read<ShopRegisteredFacts>(envelope), cancellationToken)
            : apply.ApplyAsync(Read<ShopChangedFacts>(envelope), cancellationToken);
    }

    private static T Read<T>(EventEnvelope envelope) =>
        envelope.Data.Deserialize<T>(EventEnvelope.JsonOptions)
        ?? throw new JsonException($"{envelope.EventType} {envelope.EventId} has no data.");
}
