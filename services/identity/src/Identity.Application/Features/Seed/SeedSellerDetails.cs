using HiveSpace.BuildingBlocks.Abstractions;
using Identity.Domain;

namespace Identity.Application.Features.Seed;

/// <summary>
/// The seller details the seed makes up (FEAT-039 §3.4, D-11): none of them comes from the dataset. Built through the domain
/// factories, so a value a real seller could not enter fails here with the same code.
/// </summary>
public sealed class SeedSellerDetails
{
    public const string EmailDomain = "seed.hivespace.test";

    private static readonly string[] Provinces = ["Hà Nội", "TP Hồ Chí Minh", "Đà Nẵng", "Hải Phòng", "Cần Thơ"];

    private SeedSellerDetails(DisplayName displayName, PickupAddress address, BankName bankName, AccountHolder holder, BankAccountNumber accountNumber)
    {
        DisplayName = displayName;
        PickupAddress = address;
        BankName = bankName;
        AccountHolder = holder;
        AccountNumber = accountNumber;
    }

    public DisplayName DisplayName { get; }

    public PickupAddress PickupAddress { get; }

    public BankName BankName { get; }

    public AccountHolder AccountHolder { get; }

    public BankAccountNumber AccountNumber { get; }

    /// <summary>The seller's email, from the shop's dataset key. The <c>.test</c> domain is reserved, so no mail can be delivered (BR-039-6).</summary>
    public static string EmailFor(string key) => $"{key}@{EmailDomain}";

    /// <summary><paramref name="position"/> is the shop's 1-based place in <c>shops.json</c>; it needs at most 4 digits.</summary>
    public static (SeedSellerDetails? Details, IReadOnlyList<Violation> Violations) For(int position, ShopName name)
    {
        var violations = new List<Violation>();
        if (position is < 1 or > 9999)
        {
            violations.Add(new Violation("position", "seed.entry_invalid"));
            return (null, violations);
        }

        var shown = name.Value.Length > 80 ? name.Value[..80] : name.Value;
        var (displayName, displayViolation) = DisplayName.Create(shown);
        var n4 = position.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
        var (address, addressViolations) = PickupAddress.Create(
            shown,
            $"+8428000{n4}",
            Provinces[position % Provinces.Length],
            "Quận Mẫu",
            "Phường Mẫu",
            $"Số {position}, Đường Mẫu");
        var (bank, bankViolation) = BankName.Create("Ngân hàng Mẫu HiveSpace");
        var (holder, holderViolation) = AccountHolder.Create(shown);
        var (number, numberViolation) = BankAccountNumber.Create($"000000{position:D6}");

        foreach (var violation in new[] { displayViolation, bankViolation, holderViolation, numberViolation })
        {
            if (violation is not null)
            {
                violations.Add(violation);
            }
        }

        violations.AddRange(addressViolations);
        return violations.Count > 0
            ? (null, violations)
            : (new SeedSellerDetails(displayName!, address!, bank!, holder!, number!), violations);
    }
}
