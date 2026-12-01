using System.Text.RegularExpressions;
using HiveSpace.BuildingBlocks.Abstractions;
using Identity.Application.Abstractions;
using Identity.Application.Features.Shops;
using Identity.Domain;

namespace Identity.Application.Features.Seed;

/// <summary>
/// Step 3 (FEAT-039 §3.1, §3.3, D-3, D-6, D-7): adds the missing shops with their seller accounts. Every shop is its own unit of work, so an
/// interruption leaves no half shop and a re-run adds only what is missing. It writes only <c>ShopRegistered</c> and one
/// <c>ShopChanged</c> per shop (no email event, AC-039-4.4), and never prints or logs a password (AC-039-4.6).
/// </summary>
public sealed partial class SeedShopsHandler(
    ISeedShopReader reader,
    IUserRepository users,
    IShopStore shops,
    IPasswordHasher hasher,
    IBankAccountProtector protector,
    IAuditLog audit,
    IEventOutbox outbox,
    TimeProvider clock)
{
    private const string EmailField = "email";

    public async Task<SeedShopsResult> HandleAsync(string datasetPath, string? rawPattern, CancellationToken cancellationToken)
    {
        var (file, pattern, stopped) = await SeedShopPreflight.RunAsync(reader, datasetPath, rawPattern, cancellationToken).ConfigureAwait(false);
        if (stopped.Count > 0)
        {
            return new SeedShopsResult(stopped, null);
        }

        int added = 0, alreadyThere = 0;
        var skipped = new List<SeedSkippedShop>();
        var seenIds = new HashSet<Guid>();
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        var seenNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in file.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var outcome = await HandleEntryAsync(entry, pattern!, seenIds, seenKeys, seenNames, cancellationToken).ConfigureAwait(false);
            switch (outcome)
            {
                case Outcome.Added:
                    added++;
                    break;
                case Outcome.AlreadyThere:
                    alreadyThere++;
                    break;
                case Outcome.Skipped skippedEntry:
                    skipped.Add(new SeedSkippedShop(entry.Line, entry.Key, entry.Name, skippedEntry.Reasons));
                    break;
            }
        }

        return new SeedShopsResult([], new SeedShopReport(new SeedShopCounts(added, alreadyThere, skipped.Count), skipped));
    }

    private async Task<Outcome> HandleEntryAsync(
        SeedShopEntry entry,
        SeedPasswordPattern pattern,
        HashSet<Guid> seenIds,
        HashSet<string> seenKeys,
        HashSet<string> seenNames,
        CancellationToken cancellationToken)
    {
        if (entry.InvalidFields.Count > 0)
        {
            return new Outcome.Skipped([.. entry.InvalidFields.Select(f => new Violation(f, "seed.entry_invalid"))]);
        }

        var reasons = new List<Violation>();
        Guid? id = Guid.TryParseExact(entry.Id, "D", out var parsed) ? parsed : null;
        if (id is null || id.Value.Version != 7)
        {
            reasons.Add(new Violation("id", "seed.shop_id_invalid"));
        }

        if (string.IsNullOrEmpty(entry.Key) || !KeyShape().IsMatch(entry.Key))
        {
            reasons.Add(new Violation("key", "seed.shop_key_invalid"));
        }

        var (name, nameViolation) = ShopName.Create(entry.Name);
        if (nameViolation is not null)
        {
            reasons.Add(nameViolation);
        }

        // The first entry with an id, key or name wins; a later one is a duplicate, whatever became of the first.
        var duplicateId = id is { } shopId && !seenIds.Add(shopId);
        var duplicateKey = entry.Key is not null && !seenKeys.Add(entry.Key);
        var duplicateName = name is not null && !seenNames.Add(name.Normalized);
        var duplicate = duplicateId || duplicateKey || duplicateName;
        if (duplicateId)
        {
            reasons.Add(new Violation("id", "seed.duplicate_entry"));
        }

        if (duplicateKey)
        {
            reasons.Add(new Violation("key", "seed.duplicate_entry"));
        }

        if (duplicateName)
        {
            reasons.Add(new Violation("name", "seed.duplicate_entry"));
        }

        if (id is not null && await shops.FindByIdAsync(id.Value, cancellationToken).ConfigureAwait(false) is not null && !duplicate)
        {
            return Outcome.AlreadyThere.Instance;
        }

        var (sellerType, typeViolation) = SellerType.Create(entry.SellerType);
        var (description, descriptionViolation) = ShopDescription.Create(entry.Description);
        foreach (var violation in new[] { typeViolation, descriptionViolation })
        {
            if (violation is not null)
            {
                reasons.Add(violation);
            }
        }

        SeedSellerDetails? details = null;
        string? password = null;
        if (name is not null)
        {
            var (made, detailViolations) = SeedSellerDetails.For(entry.Position, name);
            details = made;
            reasons.AddRange(detailViolations);
            password = pattern.For(name);
            reasons.AddRange(PasswordPolicy.Evaluate(password));
        }

        Email? email = null;
        if (reasons.All(r => r.Field != "key"))
        {
            var (made, emailViolation) = Email.Create(SeedSellerDetails.EmailFor(entry.Key!));
            email = made;
            if (emailViolation is not null)
            {
                reasons.Add(emailViolation with { Field = EmailField });
            }
        }

        if (email is not null && await users.EmailExistsAsync(email.Normalized, cancellationToken).ConfigureAwait(false))
        {
            reasons.Add(new Violation(EmailField, "identity.email_in_use"));
        }

        if (name is not null && !duplicateName && await shops.NameExistsAsync(name.Normalized, cancellationToken).ConfigureAwait(false))
        {
            reasons.Add(new Violation("name", "identity.shop_name_taken"));
        }

        if (reasons.Count > 0)
        {
            return new Outcome.Skipped(Distinct(reasons));
        }

        return await AddAsync(id!.Value, email!, name!, sellerType!, description, details!, password!, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Outcome> AddAsync(
        Guid shopId,
        Email email,
        ShopName name,
        SellerType sellerType,
        ShopDescription? description,
        SeedSellerDetails details,
        string password,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var user = User.Register(email, details.DisplayName, "vi", now);
        user.VerifyEmail(now);
        user.GrantRole(Role.Seller, now);
        var credential = Credential.Create(user.Id, hasher.Hash(password), now);

        var shop = Shop.Register(shopId, user.Id, name, sellerType, now);
        if (description is not null)
        {
            shop.UpdateProfile(name, description, now);
        }

        shop.SetPickupAddress(details.PickupAddress, now);
        var payout = new PayoutDetails(
            details.BankName, details.AccountHolder, protector.Protect(details.AccountNumber, shop.Id), details.AccountNumber.Last4);
        shop.SetPayout(payout, now);

        users.Add(user);
        users.AddCredential(credential);
        shops.Add(shop);
        audit.Add(AuditEntry.SellerRoleGranted(user.Id, now));
        outbox.Enqueue(
            RegisterShopHandler.ShopRegisteredEvent,
            1,
            shop.Id.ToString(),
            new ShopRegisteredData(shop.Id, user.Id, shop.Name, shop.SellerType, now));
        ShopSettings.QueueShopChanged(outbox, shop, now);

        try
        {
            await users.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (EmailInUseException)
        {
            return new Outcome.Skipped([new Violation(EmailField, "identity.email_in_use")]);
        }
        catch (ShopNameTakenException)
        {
            return new Outcome.Skipped([new Violation("name", "identity.shop_name_taken")]);
        }

        return Outcome.Added.Instance;
    }

    private static IReadOnlyList<Violation> Distinct(List<Violation> reasons) =>
        [.. reasons.DistinctBy(r => (r.Field, r.Code))];

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,39}$")]
    private static partial Regex KeyShape();

    private abstract record Outcome
    {
        public sealed record Added : Outcome
        {
            public static readonly Added Instance = new();
        }

        public sealed record AlreadyThere : Outcome
        {
            public static readonly AlreadyThere Instance = new();
        }

        public sealed record Skipped(IReadOnlyList<Violation> Reasons) : Outcome;
    }
}
