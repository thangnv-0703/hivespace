using Catalog.Domain.Products;

namespace Catalog.Application.Abstractions;

/// <summary>A reason the run stops. <paramref name="Code"/> is a <c>seed.*</c> report code.</summary>
public sealed record SeedProblem(string Code, string? File, int? Line, string Message);

/// <summary>
/// One line of <c>products.jsonl</c>. <paramref name="Draft"/> is null when <paramref name="InvalidFields"/> is not empty (a key outside the
/// format, a field of the wrong type, or a missing <c>key</c> or <c>shopId</c>), which skips the product with <c>seed.entry_invalid</c>.
/// <paramref name="Title"/> is kept for the report even then.
/// </summary>
public sealed record SeedProductEntry(
    int Line,
    Guid? Key,
    Guid? ShopId,
    string? Title,
    ProductDraft? Draft,
    IReadOnlyList<string> InvalidFields);
