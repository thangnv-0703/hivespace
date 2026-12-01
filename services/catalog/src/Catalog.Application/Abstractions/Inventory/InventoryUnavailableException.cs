namespace Catalog.Application.Abstractions;

/// <summary>Inventory did not answer, or its answer could not be used.</summary>
public sealed class InventoryUnavailableException(Exception inner) : Exception("Inventory is unavailable.", inner);
