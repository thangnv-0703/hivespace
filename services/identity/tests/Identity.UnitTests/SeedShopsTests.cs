using Identity.Application.Abstractions;
using Identity.Application.Features.Seed;
using Identity.Application.Features.Shops;
using Identity.Domain;
using Xunit;

namespace Identity.UnitTests;

/// <summary>The password pattern and the made-up seller details (FEAT-039 §3.4; BR-039-6, BR-039-7, AC-039-4.5, AC-039-4.6).</summary>
public sealed class SeedPasswordPatternTests
{
    // A test-only pattern; the real one is a secret kept outside the repository (BR-039-7).
    private const string Pattern = "pw-{ascii}-1";

    [Fact]
    public void Both_placeholders_are_filled_from_the_cleaned_name()
    {
        var (pattern, code) = SeedPasswordPattern.Parse("{name}|{ascii}");
        var name = ShopName.Create("  Nhà   Sách Đông Á ").Name!;

        Assert.Null(code);
        Assert.Equal("Nhà Sách Đông Á|NhaSachDongA", pattern!.For(name));
    }

    [Theory]
    [InlineData("Tiệm Bánh Mộc", "TiemBanhMoc")]
    [InlineData("Cửa hàng Đ-Ư 99", "CuahangDU99")]
    [InlineData("Shop & Co.", "ShopCo")]
    public void Ascii_drops_vietnamese_marks_and_keeps_only_letters_and_digits(string raw, string expected)
    {
        var pattern = SeedPasswordPattern.Parse("{ascii}").Pattern!;

        Assert.Equal(expected, pattern.For(ShopName.Create(raw).Name!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \r\n")]
    public void A_missing_or_empty_pattern_is_refused(string? raw)
    {
        var (pattern, code) = SeedPasswordPattern.Parse(raw);

        Assert.Null(pattern);
        Assert.Equal("seed.password_pattern_missing", code);
    }

    [Fact]
    public void A_pattern_without_a_placeholder_is_invalid()
    {
        var (pattern, code) = SeedPasswordPattern.Parse("fixed-password-1");

        Assert.Null(pattern);
        Assert.Equal("seed.password_pattern_invalid", code);
    }

    [Fact]
    public void A_trailing_newline_from_the_secret_file_is_not_part_of_the_pattern()
    {
        var pattern = SeedPasswordPattern.Parse("{ascii}1\r\n").Pattern!;

        Assert.Equal("Moc1", pattern.For(ShopName.Create("Mộc").Name!));
    }

    [Fact]
    public void ToString_hides_the_pattern()
    {
        var pattern = SeedPasswordPattern.Parse(Pattern).Pattern!;

        Assert.DoesNotContain("pw-", pattern.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("pw-", $"{pattern}", StringComparison.Ordinal);
    }
}

public sealed class SeedSellerDetailsTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(37)]
    [InlineData(9999)]
    public void The_generated_details_pass_every_domain_factory(int position)
    {
        var (details, violations) = SeedSellerDetails.For(position, ShopName.Create("Nhà Sách Mộc").Name!);

        Assert.Empty(violations);
        Assert.Equal("Nhà Sách Mộc", details!.DisplayName.Value);
        Assert.Equal($"+8428000{position:D4}", details.PickupAddress.Phone);
        Assert.Equal($"Số {position}, Đường Mẫu", details.PickupAddress.Street);
        Assert.Equal("Nhà Sách Mộc", details.PickupAddress.ContactName);
        Assert.Equal("Nhà Sách Mộc", details.AccountHolder.Value);
        Assert.Equal($"000000{position:D6}", details.AccountNumber.Digits);
        Assert.Equal("Ngân hàng Mẫu HiveSpace", details.BankName.Value);
    }

    [Fact]
    public void The_province_code_follows_the_position_modulo_five()
    {
        var name = ShopName.Create("Tiệm Mẫu").Name!;

        var provinces = Enumerable.Range(1, 5).Select(n => SeedSellerDetails.For(n, name).Details!.PickupAddress.ProvinceCode).ToList();

        Assert.Equal(["79", "48", "31", "92", "01"], provinces);
        Assert.Equal(provinces[0], SeedSellerDetails.For(6, name).Details!.PickupAddress.ProvinceCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10000)]
    public void A_position_outside_four_digits_is_refused(int position)
    {
        var (details, violations) = SeedSellerDetails.For(position, ShopName.Create("Tiệm Mẫu").Name!);

        Assert.Null(details);
        Assert.Single(violations);
    }

    [Fact]
    public void The_email_comes_from_the_dataset_key_on_the_reserved_test_domain()
    {
        Assert.Equal("s017@seed.hivespace.test", SeedSellerDetails.EmailFor("s017"));
        Assert.Null(Email.Create(SeedSellerDetails.EmailFor("s017")).Violation);
    }
}

/// <summary>Steps 1 and 3 with fakes (FEAT-039 §3.3 shops; FR-CAT-024, BR-039-6, BR-039-7; AC-039-3.3, 3.4, 4.4, 4.5).</summary>
public sealed class SeedShopsHandlerTests
{
    private const string Pattern = "pw-{ascii}-1";

    private readonly FakeSeedStore _store = new();

    private static SeedShopEntry Entry(int position, string name, string? key = null, Guid? id = null, string? type = "business", string? description = "Cửa hàng mẫu") =>
        new(position, position + 1, (id ?? Guid.CreateVersion7()).ToString(), key ?? $"s{position:D3}", name, description, type, []);

    private static SeedShopFile File(params SeedShopEntry[] entries) => new(entries, []);

    private SeedShopsHandler Seed(SeedShopFile file) =>
        new(new FakeSeedShopReader(file), _store, _store, new FakeHasher(), new FakeProtector(), _store, _store, TimeProvider.System);

    private Task<SeedShopsResult> Run(SeedShopFile file, string? pattern = Pattern) =>
        Seed(file).HandleAsync("data/x", pattern, CancellationToken.None);

    private void ExistingShop(Guid id, string name, string? seedKey = null)
    {
        var now = DateTimeOffset.UtcNow;
        var email = Email.Create(seedKey is null ? $"real-{id}@example.com" : SeedSellerDetails.EmailFor(seedKey)).Email!;
        var user = User.Register(email, DisplayName.Create("Owner").Name!, "vi", now);
        _store.Users.Add(user);
        _store.Shops.Add(Shop.Register(id, user.Id, ShopName.Create(name).Name!, SellerType.Create("business").Type!, now));
    }

    [Fact]
    public async Task A_shop_is_added_with_a_verified_seller_a_ready_setup_and_only_the_two_shop_events()
    {
        var id = Guid.CreateVersion7();

        var result = await Run(File(Entry(1, "Nhà Sách Mộc", "s001", id)));

        Assert.False(result.IsStopped);
        Assert.Equal(new SeedShopCounts(1, 0, 0), result.Report!.Counts);
        var shop = Assert.Single(_store.Shops);
        Assert.Equal(id, shop.Id);
        Assert.True(shop.SetupComplete);
        Assert.Equal("Cửa hàng mẫu", shop.Description);
        var user = Assert.Single(_store.Users);
        Assert.Equal("s001@seed.hivespace.test", user.NormalizedEmail);
        Assert.True(user.IsEmailVerified);
        Assert.Contains(user.Roles, r => r.Role == Role.Seller);
        Assert.Contains(user.Roles, r => r.Role == Role.Buyer);
        Assert.Equal("hash-of:pw-NhaSachMoc-1", Assert.Single(_store.Credentials).PasswordHash);
        Assert.Single(_store.Audit);

        Assert.Equal(["ShopRegistered", "ShopChanged"], _store.Outbox.Select(o => o.Type));
        var changed = Assert.IsType<ShopChangedData>(_store.Outbox[1].Data);
        Assert.True(changed.PickupAddressSet);
        Assert.True(changed.PayoutSet);
        Assert.True(changed.SetupComplete);
        Assert.Equal(shop.ProfileVersion, changed.Version);
        Assert.Equal(id, Assert.IsType<ShopRegisteredData>(_store.Outbox[0].Data).ShopId);
    }

    [Fact]
    public async Task No_email_event_is_written()
    {
        await Run(File(Entry(1, "Nhà Sách Mộc"), Entry(2, "Tiệm Bánh An")));

        Assert.All(_store.Outbox, o => Assert.Contains(o.Type, new[] { "ShopRegistered", "ShopChanged" }));
        Assert.DoesNotContain(_store.Outbox, o => o.Type is "UserRegistered" or "VerificationEmailRequested");
    }

    [Fact]
    public async Task A_shop_already_there_by_id_is_kept_whatever_its_name_is_now()
    {
        var id = Guid.CreateVersion7();
        ExistingShop(id, "Tên Mới Sau Khi Đổi", "s001");

        var result = await Run(File(Entry(1, "Nhà Sách Mộc", "s001", id)));

        Assert.Equal(new SeedShopCounts(0, 1, 0), result.Report!.Counts);
        Assert.Equal("Tên Mới Sau Khi Đổi", Assert.Single(_store.Shops).Name);
        Assert.Empty(_store.Outbox);
        Assert.Equal(0, _store.Saves);
    }

    [Fact]
    public async Task A_second_run_finds_everything_already_there()
    {
        var file = File(Entry(1, "Nhà Sách Mộc"), Entry(2, "Tiệm Bánh An"));
        await Run(file);

        var again = await Run(file);

        Assert.Equal(new SeedShopCounts(0, 2, 0), again.Report!.Counts);
        Assert.Equal(2, _store.Shops.Count);
        Assert.Equal(4, _store.Outbox.Count);
    }

    [Fact]
    public async Task An_account_with_the_seed_email_that_does_not_own_the_shop_skips_it()
    {
        ExistingShop(Guid.CreateVersion7(), "Cửa Hàng Khác", "s001");

        var result = await Run(File(Entry(1, "Nhà Sách Mộc", "s001")));

        var skipped = Assert.Single(result.Report!.Skipped);
        Assert.Equal(new SeedShopCounts(0, 0, 1), result.Report.Counts);
        Assert.Contains(skipped.Reasons, r => r.Code == "identity.email_in_use");
        Assert.Single(_store.Users);
    }

    [Fact]
    public async Task A_real_shop_holding_the_name_skips_the_seed_shop_and_stays_unchanged()
    {
        var real = Guid.CreateVersion7();
        ExistingShop(real, "Nhà Sách Mộc");

        var result = await Run(File(Entry(1, "nhà sách mộc")));

        var skipped = Assert.Single(result.Report!.Skipped);
        Assert.Contains(skipped.Reasons, r => r is { Code: "identity.shop_name_taken", Field: "name" });
        Assert.Equal("Nhà Sách Mộc", Assert.Single(_store.Shops).Name);
        Assert.Equal(real, _store.Shops[0].Id);
    }

    [Fact]
    public async Task A_name_taken_at_commit_by_a_racing_shop_is_a_skip()
    {
        _store.ThrowOnSave = new ShopNameTakenException(new InvalidOperationException());

        var result = await Run(File(Entry(1, "Nhà Sách Mộc")));

        Assert.Contains(Assert.Single(result.Report!.Skipped).Reasons, r => r.Code == "identity.shop_name_taken");
        Assert.Empty(_store.Shops);
    }

    [Fact]
    public async Task A_pattern_that_breaks_the_password_rules_skips_the_shop_with_the_policy_codes_and_never_the_value()
    {
        // "{ascii}" alone gives "Moc": too short and no digit.
        var result = await Run(File(Entry(1, "Mộc")), "{ascii}");

        var skipped = Assert.Single(result.Report!.Skipped);
        var codes = skipped.Reasons.Select(r => r.Code).ToList();
        Assert.Contains("identity.password_too_short", codes);
        Assert.Contains("identity.password_needs_digit", codes);
        Assert.All(skipped.Reasons.Where(r => r.Code.StartsWith("identity.password", StringComparison.Ordinal)), r => Assert.Equal("password", r.Field));
        Assert.Empty(_store.Users);
    }

    [Fact]
    public async Task Every_reason_is_reported_at_once()
    {
        ExistingShop(Guid.CreateVersion7(), "Mộc", "s001");
        var bad = new SeedShopEntry(1, 5, "not-a-guid", "s001", "Mộc", null, "wholesale", []);

        var result = await Run(File(bad), "{ascii}");

        var codes = Assert.Single(result.Report!.Skipped).Reasons.Select(r => r.Code).ToList();
        Assert.Contains("seed.shop_id_invalid", codes);
        Assert.Contains("identity.seller_type_invalid", codes);
        Assert.Contains("identity.password_too_short", codes);
        Assert.Contains("identity.shop_name_taken", codes);
    }

    [Fact]
    public async Task A_name_that_breaks_the_shop_rules_is_reported_with_its_code()
    {
        var result = await Run(File(Entry(1, "Ab")));

        Assert.Contains(Assert.Single(result.Report!.Skipped).Reasons, r => r.Code == "identity.shop_name_too_short");
    }

    [Fact]
    public async Task An_id_that_is_not_version_seven_or_a_bad_key_is_refused()
    {
        var v4 = Guid.NewGuid();
        var result = await Run(File(Entry(1, "Nhà Sách Mộc", id: v4), Entry(2, "Tiệm Bánh An", key: "Bad Key")));

        Assert.Equal(["seed.shop_id_invalid"], result.Report!.Skipped[0].Reasons.Select(r => r.Code));
        Assert.Equal(["seed.shop_key_invalid"], result.Report.Skipped[1].Reasons.Select(r => r.Code));
        Assert.Empty(_store.Shops);
    }

    [Fact]
    public async Task A_repeated_id_key_or_name_is_a_duplicate_and_the_first_wins()
    {
        var id = Guid.CreateVersion7();
        var file = File(
            Entry(1, "Nhà Sách Mộc", "s001", id),
            Entry(2, "Tiệm Bánh An", "s002", id),
            Entry(3, "Tiệm Hoa Lan", "s001"),
            Entry(4, "NHÀ SÁCH MỘC", "s004"));

        var result = await Run(file);

        Assert.Equal(new SeedShopCounts(1, 0, 3), result.Report!.Counts);
        Assert.Equal(["id"], result.Report.Skipped[0].Reasons.Select(r => r.Field));
        Assert.Equal(["key"], result.Report.Skipped[1].Reasons.Select(r => r.Field));
        Assert.Equal(["name"], result.Report.Skipped[2].Reasons.Select(r => r.Field));
        Assert.All(result.Report.Skipped.SelectMany(s => s.Reasons), r => Assert.Equal("seed.duplicate_entry", r.Code));
        Assert.Single(_store.Shops);
    }

    [Fact]
    public async Task An_entry_with_a_field_of_the_wrong_type_is_skipped_and_the_rest_load()
    {
        var wrong = new SeedShopEntry(1, 3, null, "s001", null, null, null, ["name"]);

        var result = await Run(File(wrong, Entry(2, "Tiệm Bánh An")));

        Assert.Equal(new SeedShopCounts(1, 0, 1), result.Report!.Counts);
        var skipped = Assert.Single(result.Report.Skipped);
        Assert.Equal(3, skipped.Line);
        Assert.Equal([("name", "seed.entry_invalid")], skipped.Reasons.Select(r => (r.Field, r.Code)));
    }

    [Fact]
    public async Task Each_added_shop_is_its_own_commit()
    {
        await Run(File(Entry(1, "Nhà Sách Mộc"), Entry(2, "Tiệm Bánh An"), Entry(3, "Hoa Sen Xanh")));

        Assert.Equal(3, _store.Saves);
    }

    [Fact]
    public async Task A_missing_pattern_stops_the_run_before_anything_is_written()
    {
        var result = await Run(File(Entry(1, "Nhà Sách Mộc")), null);

        Assert.True(result.IsStopped);
        Assert.Null(result.Report);
        Assert.Equal("seed.password_pattern_missing", Assert.Single(result.Stopped).Code);
        Assert.Empty(_store.Users);
        Assert.Equal(0, _store.Saves);
    }

    [Fact]
    public async Task An_unreadable_dataset_stops_the_run_and_lists_the_problem_with_its_line()
    {
        var file = new SeedShopFile([], [new SeedProblem("seed.dataset_unreadable", "shops.json", 7, "not a JSON object")]);

        var result = await Run(file);

        var problem = Assert.Single(result.Stopped);
        Assert.Equal(("shops.json", 7), (problem.File, problem.Line));
        Assert.Equal(0, _store.Saves);
    }

    [Fact]
    public async Task A_cancelled_run_stops_between_shops_and_keeps_the_committed_ones()
    {
        using var cts = new CancellationTokenSource();
        var handler = Seed(File(Entry(1, "Nhà Sách Mộc"), Entry(2, "Tiệm Bánh An")));
        await handler.HandleAsync("x", Pattern, cts.Token);
        await cts.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => handler.HandleAsync("x", Pattern, cts.Token));
        Assert.Equal(2, _store.Shops.Count);
    }

    [Fact]
    public async Task The_check_handler_reads_and_validates_but_writes_nothing()
    {
        var check = new CheckSeedShopsHandler(new FakeSeedShopReader(File(Entry(1, "Nhà Sách Mộc"))));

        var ok = await check.HandleAsync("x", Pattern, CancellationToken.None);
        var missing = await check.HandleAsync("x", "", CancellationToken.None);
        var invalid = await check.HandleAsync("x", "no-placeholder-1", CancellationToken.None);

        Assert.False(ok.IsStopped);
        Assert.Equal("seed.password_pattern_missing", Assert.Single(missing.Stopped).Code);
        Assert.Equal("seed.password_pattern_invalid", Assert.Single(invalid.Stopped).Code);
        Assert.Equal(0, _store.Saves);
    }

    [Fact]
    public async Task The_stop_messages_never_hold_the_pattern()
    {
        var check = new CheckSeedShopsHandler(new FakeSeedShopReader(File()));

        var result = await check.HandleAsync("x", "secret-{name}", CancellationToken.None);
        var invalid = await check.HandleAsync("x", "secretvalue1", CancellationToken.None);

        Assert.DoesNotContain(invalid.Stopped, p => p.Message.Contains("secretvalue1", StringComparison.Ordinal));
        Assert.False(result.IsStopped);
    }
}
