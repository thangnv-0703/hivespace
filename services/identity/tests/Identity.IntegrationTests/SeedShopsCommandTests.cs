using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HiveSpace.BuildingBlocks.Messaging;
using Identity.Api;
using Identity.Application.Abstractions;
using Identity.Application.Features.Registration;
using Identity.Application.Features.Seed;
using Identity.Application.Features.Shops;
using Identity.Domain;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.SeedSource;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Identity.IntegrationTests;

/// <summary>
/// <c>seed-shops</c> (steps 1 and 3) against a real Postgres: FEAT-039 T3; AC-039-1.7, 1.8, 2.1, 2.2, 2.5, 3.4, 3.5, 4.3, 4.5, 4.6; TAC-039-2.
/// The database is shared by the class, so every dataset uses names and keys unique to its test.
/// </summary>
public sealed partial class SeedShopsCommandTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IDisposable
{
    // A test-only pattern; the real one is a secret outside the repository (BR-039-7).
    private const string Pattern = "pw-{ascii}-9";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "hs-seed-" + Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed record Seeded(Guid Id, string Key, string Name);

    private sealed record Outcome(int Exit, string Out, string Err, string Logs)
    {
        public string All => $"{Out}\n{Err}\n{Logs}";

        public (int Added, int AlreadyThere, int Skipped, int Total) Shops()
        {
            var m = ShopsRow().Match(Out);
            Assert.True(m.Success, $"no shops row in: {Out}");
            return (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value));
        }
    }

    [GeneratedRegex(@"^shops\s+(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s*$", RegexOptions.Multiline)]
    private static partial Regex ShopsRow();

    private static string Unique() => Guid.NewGuid().ToString("N")[..10];

    private static Seeded NewShop(string tag, int n, string? name = null) =>
        new(Guid.CreateVersion7(), $"t{tag}-{n}", name ?? $"Tiệm Mẫu {tag} số {n}");

    private string Dataset(params Seeded[] shops) => Dataset(shops.Select(s => (s, (string?)null)).ToArray());

    private string Dataset((Seeded Shop, string? Description)[] shops)
    {
        var dir = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        WriteShops(dir, shops);
        return dir;
    }

    private static void WriteShops(string dir, (Seeded Shop, string? Description)[] shops) =>
        File.WriteAllText(
            Path.Combine(dir, "shops.json"),
            JsonSerializer.Serialize(new
            {
                formatVersion = 1,
                shops = shops.Select(s => new
                {
                    id = s.Shop.Id,
                    key = s.Shop.Key,
                    name = s.Shop.Name,
                    description = s.Description ?? "Cửa hàng mẫu",
                    sellerType = "business",
                }),
            }),
            new UTF8Encoding(false));

    private async Task<Outcome> RunAsync(string dataset, string? pattern = Pattern, bool check = false)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var logs = new CapturedLogs();
        string[] args = check ? [SeedShopsCommand.Name, "--check", "--source", dataset] : [SeedShopsCommand.Name, "--source", dataset];
        var exit = await SeedShopsCommand.RunAsync(
            args,
            output,
            error,
            builder =>
            {
                var settings = new Dictionary<string, string?>
                {
                    ["ConnectionStrings:identitydb"] = postgres.ConnectionString,
                    ["ConnectionStrings:messaging"] = "Endpoint=sb://localhost;SharedAccessKeyName=test;SharedAccessKey=test;UseDevelopmentEmulator=true;",
                    ["Identity:BankEncryption:ActiveKeyId"] = "v1",
                    ["Identity:BankEncryption:Keys:v1"] = IdentityApiFactory.TestBankKey,
                    ["Database:MigrateOnStartup"] = "false",
                    [SeedShopsCommand.PatternSetting] = pattern,
                };
                builder.Configuration.AddInMemoryCollection(settings);
                builder.Logging.AddProvider(logs);
            },
            Ct);
        return new Outcome(exit, output.ToString(), error.ToString(), logs.Text);
    }

    private static string PasswordOf(Seeded shop) => "pw-" + new string(
        shop.Name.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD)
            .Where(c => char.IsAsciiLetterOrDigit(c)).ToArray()) + "-9";

    private async Task<int> CountAsync()
    {
        await using var db = postgres.CreateContext();
        return await db.Users.CountAsync(Ct);
    }

    private async Task<Shop?> FindShopAsync(Guid id)
    {
        await using var db = postgres.CreateContext();
        return await db.Shops.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, Ct);
    }

    private async Task<User?> FindSellerAsync(Seeded shop)
    {
        await using var db = postgres.CreateContext();
        return await db.Users.Include(u => u.Roles).AsNoTracking()
            .FirstOrDefaultAsync(u => u.NormalizedEmail == SeedSellerDetails.EmailFor(shop.Key), Ct);
    }

    private async Task<List<(string Type, JsonElement Data)>> OutboxOfAsync(params Guid[] userIds)
    {
        await using var db = postgres.CreateContext();
        var rows = await db.Set<OutboxMessage>().AsNoTracking().ToListAsync(Ct);
        var wanted = userIds.ToHashSet();
        return [.. rows
            .Select(r => (r.EventType, EventEnvelope.FromJson(r.Envelope).Data.Clone()))
            .Where(r => r.Item2.TryGetProperty("userId", out var u) ? wanted.Contains(u.GetGuid())
                : r.Item2.TryGetProperty("ownerUserId", out var o) && wanted.Contains(o.GetGuid()))];
    }

    // ---- stopped before writing ----

    [Fact]
    public async Task An_unreadable_dataset_or_a_missing_pattern_stops_the_run_with_exit_1_and_no_rows()
    {
        var shop = NewShop(Unique(), 1);
        var before = await CountAsync();

        var missingDir = await RunAsync(Path.Combine(_root, "nope"));
        var missingPattern = await RunAsync(Dataset(shop), pattern: null);
        var noPlaceholder = await RunAsync(Dataset(shop), pattern: "fixed-password-9");
        var brokenFile = Dataset(shop);
        File.WriteAllText(Path.Combine(brokenFile, "shops.json"), "{ \"formatVersion\": 1,\n \"shops\": [ { \"id\": ");
        var broken = await RunAsync(brokenFile);

        Assert.All(new[] { missingDir, missingPattern, noPlaceholder, broken }, o => Assert.Equal(1, o.Exit));
        Assert.Contains("seed.dataset_unreadable", missingDir.Err);
        Assert.Contains("seed.password_pattern_missing", missingPattern.Err);
        Assert.Contains("seed.password_pattern_invalid", noPlaceholder.Err);
        Assert.Contains("seed.dataset_unreadable", broken.Err);
        Assert.Equal(before, await CountAsync());
        Assert.Null(await FindShopAsync(shop.Id));
    }

    [Fact]
    public async Task The_check_mode_validates_and_writes_nothing()
    {
        var shop = NewShop(Unique(), 1);
        var dataset = Dataset(shop);

        var ready = await RunAsync(dataset, check: true);
        var missing = await RunAsync(dataset, pattern: null, check: true);

        Assert.Equal(0, ready.Exit);
        Assert.Equal(1, missing.Exit);
        Assert.Null(await FindSellerAsync(shop));
    }

    [Fact]
    public async Task An_entry_of_the_wrong_type_is_skipped_with_its_line_and_the_rest_load()
    {
        var good = NewShop(Unique(), 2);
        var dir = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(
            Path.Combine(dir, "shops.json"),
            $$"""
            { "formatVersion": 1,
              "shops": [
                { "id": "{{Guid.CreateVersion7()}}", "key": "x", "name": 42, "sellerType": "business", "colour": "red" },
                { "id": "{{good.Id}}", "key": "{{good.Key}}", "name": "{{good.Name}}", "sellerType": "business" }
              ] }
            """);

        var run = await RunAsync(dir);

        Assert.Equal(0, run.Exit);
        Assert.Equal((1, 0, 1, 2), run.Shops());
        Assert.Contains("(line 3)", run.Out);
        Assert.Contains("[seed.entry_invalid] name", run.Out);
        Assert.Contains("[seed.entry_invalid] colour", run.Out);
        Assert.NotNull(await FindShopAsync(good.Id));
    }

    // ---- idempotence and recovery ----

    [Fact]
    public async Task Running_twice_adds_once_and_the_second_report_says_everything_is_already_there()
    {
        var tag = Unique();
        var shops = Enumerable.Range(1, 3).Select(n => NewShop(tag, n)).ToArray();
        var dataset = Dataset(shops);

        var first = await RunAsync(dataset);
        var usersAfterFirst = await CountAsync();
        var second = await RunAsync(dataset);

        Assert.Equal((0, 0, 0), (first.Exit, first.Shops().AlreadyThere, first.Shops().Skipped));
        Assert.Equal(3, first.Shops().Added);
        Assert.Equal((0, 3, 0, 3), second.Shops());
        Assert.Equal(usersAfterFirst, await CountAsync());
        var userIds = (await Task.WhenAll(shops.Select(FindSellerAsync))).Select(u => u!.Id).ToArray();
        Assert.Equal(6, (await OutboxOfAsync(userIds)).Count);
    }

    [Fact]
    public async Task A_fault_after_shop_N_then_a_rerun_equals_one_uninterrupted_run()
    {
        var tag = Unique();
        var shops = Enumerable.Range(1, 5).Select(n => NewShop(tag, n)).ToArray();
        var dataset = Dataset(shops);

        await using (var db = postgres.CreateContext())
        {
            var users = new EfUserRepository(db);
            var outbox = new EfEventOutbox<IdentityDbContext>(db, new MessagingOptions("hivespace-events", "identity"));
            var handler = new SeedShopsHandler(
                new JsonSeedShopReader(), users, users, new ThrowingHasher(failOnCall: 3), Rig.Protector, users, outbox, TimeProvider.System);

            await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(dataset, Pattern, Ct));
        }

        Assert.NotNull(await FindShopAsync(shops[0].Id));
        Assert.NotNull(await FindShopAsync(shops[1].Id));
        Assert.Null(await FindShopAsync(shops[2].Id));
        Assert.Null(await FindSellerAsync(shops[2]));

        var rerun = await RunAsync(dataset);

        Assert.Equal((3, 2, 0, 5), rerun.Shops());
        foreach (var shop in shops)
        {
            Assert.True((await FindShopAsync(shop.Id))!.SetupComplete);
        }

        var userIds = (await Task.WhenAll(shops.Select(FindSellerAsync))).Select(u => u!.Id).ToArray();
        var events = await OutboxOfAsync(userIds);
        Assert.Equal(5, events.Count(e => e.Type == "ShopRegistered"));
        Assert.Equal(5, events.Count(e => e.Type == "ShopChanged"));
    }

    [Fact]
    public async Task A_changed_shop_address_payout_and_password_are_kept_and_the_new_password_signs_in()
    {
        var shop = NewShop(Unique(), 1);
        var dataset = Dataset(shop);
        await RunAsync(dataset);
        var seller = (await FindSellerAsync(shop))!;
        const string newPassword = "changed-5678";

        await using (var db = postgres.CreateContext())
        {
            var stored = await db.Shops.SingleAsync(s => s.Id == shop.Id, Ct);
            stored.UpdateProfile(ShopName.Create("Tên Mới Đã Đổi").Name!, null, DateTimeOffset.UtcNow);
            stored.SetPickupAddress(PickupAddress.Create("An", "0912345678", "Hà Nội", "Ba Đình", "Phúc Xá", "12 Lê Lợi").Address!, DateTimeOffset.UtcNow);
            stored.SetPayout(
                new PayoutDetails(BankName.Create("Vietcombank").Name!, AccountHolder.Create("NGUYEN VAN AN").Holder!, new EncryptedValue("v1", [9, 9]), "4567"),
                DateTimeOffset.UtcNow);
            var credential = await db.Credentials.SingleAsync(c => c.UserId == seller.Id, Ct);
            credential.ChangePassword(new Infrastructure.Security.Argon2idPasswordHasher().Hash(newPassword), DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(Ct);
        }

        var again = await RunAsync(dataset);

        Assert.Equal((0, 1, 0, 1), again.Shops());
        var kept = (await FindShopAsync(shop.Id))!;
        Assert.Equal("Tên Mới Đã Đổi", kept.Name);
        Assert.Equal("12 Lê Lợi", kept.PickupAddress!.Street);
        Assert.Equal("4567", kept.Payout!.Last4);
        await using var rig = new Rig(postgres, Rig.NewClock());
        Assert.True((await rig.SignIn.HandleAsync(new SignInCommand(SeedSellerDetails.EmailFor(shop.Key), newPassword, null), Ct)).IsSuccess);
        Assert.False((await rig.SignIn.HandleAsync(new SignInCommand(SeedSellerDetails.EmailFor(shop.Key), PasswordOf(shop), null), Ct)).IsSuccess);
    }

    [Fact]
    public async Task A_real_shop_holding_a_seed_name_is_skipped_and_stays_unchanged()
    {
        await using var rig = new Rig(postgres, Rig.NewClock());
        var (userId, _, token) = await rig.RegisterAsync();
        Assert.True((await rig.Verify.HandleAsync(token, Ct)).IsSuccess);
        var name = $"Tiệm Thật {Unique()}";
        var real = (await rig.RegisterShop.HandleAsync(new RegisterShopCommand(userId, name, "individual", []), Ct)).Value!;
        var seed = NewShop(Unique(), 1, name.ToUpperInvariant());

        var run = await RunAsync(Dataset(seed));

        Assert.Equal(0, run.Exit);
        Assert.Equal((0, 0, 1, 1), run.Shops());
        Assert.Contains("[identity.shop_name_taken] name", run.Out);
        Assert.Null(await FindShopAsync(seed.Id));
        Assert.Null(await FindSellerAsync(seed));
        var untouched = (await FindShopAsync(real.ShopId))!;
        Assert.Equal((name, userId), (untouched.Name, untouched.OwnerUserId));
    }

    [Fact]
    public async Task A_corrected_entry_is_added_on_the_next_run()
    {
        var tag = Unique();
        var good = NewShop(tag, 1);
        var bad = NewShop(tag, 2, "Ab");
        var dir = Dataset(good, bad);

        var first = await RunAsync(dir);
        Assert.Equal((1, 0, 1, 2), first.Shops());
        Assert.Contains("[identity.shop_name_too_short] name", first.Out);
        Assert.Null(await FindShopAsync(bad.Id));

        var fixedBad = bad with { Name = $"Tiệm Đã Sửa {tag}" };
        WriteShops(dir, [(good, null), (fixedBad, null)]);
        var second = await RunAsync(dir);

        Assert.Equal((1, 1, 0, 2), second.Shops());
        Assert.NotNull(await FindShopAsync(bad.Id));
    }

    // ---- what a seeded shop looks like ----

    [Fact]
    public async Task A_seeded_shop_is_complete_with_the_made_up_values_and_a_verified_seller()
    {
        var tag = Unique();
        var shops = Enumerable.Range(1, 2).Select(n => NewShop(tag, n)).ToArray();
        await RunAsync(Dataset(shops));

        var shop = (await FindShopAsync(shops[1].Id))!;
        var seller = (await FindSellerAsync(shops[1]))!;

        Assert.True(shop.SetupComplete);
        Assert.Equal(seller.Id, shop.OwnerUserId);
        Assert.Equal(shops[1].Name, shop.Name);
        Assert.True(seller.IsEmailVerified);
        Assert.Contains(seller.Roles, r => r.Role == Role.Buyer);
        Assert.Contains(seller.Roles, r => r.Role == Role.Seller);
        Assert.Equal(shops[1].Id, shop.Id);
        // The second shop of its file.
        Assert.Equal("+84280000002", shop.PickupAddress!.Phone);
        Assert.Equal("Số 2, Đường Mẫu", shop.PickupAddress.Street);
        Assert.Equal("Ngân hàng Mẫu HiveSpace", shop.Payout!.BankName.Value);
        Assert.Equal("0002", shop.Payout.Last4);
    }

    [Fact]
    public async Task The_password_is_an_argon2id_hash_and_the_payout_number_is_encrypted_with_the_active_key()
    {
        var shop = NewShop(Unique(), 1);
        await RunAsync(Dataset(shop));
        var seller = (await FindSellerAsync(shop))!;

        await using var db = postgres.CreateContext();
        var credential = await db.Credentials.AsNoTracking().SingleAsync(c => c.UserId == seller.Id, Ct);
        var stored = (await FindShopAsync(shop.Id))!;

        Assert.StartsWith("$argon2id$", credential.PasswordHash, StringComparison.Ordinal);
        Assert.DoesNotContain("pw-", credential.PasswordHash, StringComparison.Ordinal);
        Assert.Equal("v1", stored.Payout!.AccountNumber.KeyId);
        Assert.DoesNotContain("000000000001", Encoding.UTF8.GetString(stored.Payout.AccountNumber.Bytes), StringComparison.Ordinal);
        Assert.Equal("000000000001", Rig.Protector.Unprotect(stored.Payout.AccountNumber, stored.Id).Digits);
    }

    [Fact]
    public async Task The_seed_writes_only_the_two_shop_events_and_never_an_email_event()
    {
        var shop = NewShop(Unique(), 1);
        await RunAsync(Dataset(shop));
        var seller = (await FindSellerAsync(shop))!;

        var events = await OutboxOfAsync(seller.Id);

        Assert.Equal(["ShopChanged", "ShopRegistered"], events.Select(e => e.Type).Order().ToArray());
        var changed = events.Single(e => e.Type == "ShopChanged").Data;
        Assert.True(changed.GetProperty("pickupAddressSet").GetBoolean());
        Assert.True(changed.GetProperty("payoutSet").GetBoolean());
        Assert.True(changed.GetProperty("setupComplete").GetBoolean());
        Assert.DoesNotContain(events, e => e.Type is "UserRegistered" or "VerificationEmailRequested");
    }

    [Fact]
    public async Task Stdout_stderr_and_the_logs_hold_neither_the_pattern_nor_any_password()
    {
        var tag = Unique();
        var shops = Enumerable.Range(1, 2).Select(n => NewShop(tag, n)).ToArray();
        var bad = NewShop(tag, 3, "Ab");
        var dataset = Dataset(shops.Append(bad).ToArray());

        var run = await RunAsync(dataset);
        var stopped = await RunAsync(dataset, pattern: "no-placeholder");

        Assert.Equal(0, run.Exit);
        foreach (var text in new[] { run.All, stopped.All })
        {
            Assert.DoesNotContain("pw-", text, StringComparison.Ordinal);
            Assert.DoesNotContain("no-placeholder", text, StringComparison.Ordinal);
            Assert.DoesNotContain("+8428000", text, StringComparison.Ordinal);
            foreach (var shop in shops)
            {
                Assert.DoesNotContain(PasswordOf(shop), text, StringComparison.Ordinal);
            }
        }
    }

    private sealed class ThrowingHasher(int failOnCall) : IPasswordHasher
    {
        private readonly Infrastructure.Security.Argon2idPasswordHasher _real = new();
        private int _calls;

        public string Hash(string password) =>
            ++_calls == failOnCall ? throw new InvalidOperationException("injected fault") : _real.Hash(password);

        public bool Verify(string? hash, string password) => _real.Verify(hash, password);
    }
}
