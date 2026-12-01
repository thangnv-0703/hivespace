namespace Identity.Application.Abstractions;

/// <summary>What the dataset reader found: the shops in file order and the reasons the dataset cannot be read.</summary>
public sealed record SeedShopFile(IReadOnlyList<SeedShopEntry> Entries, IReadOnlyList<SeedProblem> Problems);

/// <summary>
/// One shop as written. <paramref name="Position"/> is 1-based in file order and drives the generated seller details;
/// <paramref name="InvalidFields"/> names the keys of the wrong type or outside the format (they skip the entry, never the file).
/// </summary>
public sealed record SeedShopEntry(
    int Position,
    int Line,
    string? Id,
    string? Key,
    string? Name,
    string? Description,
    string? SellerType,
    IReadOnlyList<string> InvalidFields);

/// <summary>A reason the run stops. <paramref name="Code"/> is a <c>seed.*</c> report code; the message never holds the password pattern.</summary>
public sealed record SeedProblem(string Code, string? File, int? Line, string Message);
