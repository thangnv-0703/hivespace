using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using Browser = HiveSpace.SystemTests.ShopRegistrationFlowTests.Browser;

namespace HiveSpace.SystemTests;

/// <summary>
/// FEAT-039 on the running stack: the <b>Seed catalog</b> command runs the four steps in order through the dashboard command path
/// (<c>ResourceCommandService</c>), with a test pattern and a generated dataset against the real category tree. One scenario, in this order,
/// because the database is shared: the refusals first (they must leave the seed's shops and products empty), then the clean run and what
/// a seller can do with the result (AC-039-1.1, 1.3, 1.5, 1.9, 2.4, 4.1..4.5; TAC-039-6).
/// </summary>
[Collection("Seed catalog")] // one Seed catalog run at a time: the dashboard command refuses a second, and the settings are shared
public sealed class CatalogSeedFlowTests(StackFixture stack)
{
    private const string StorefrontHost = "localhost:5080";
    private const string SellerHost = "seller.localhost:5080";

    /// <summary>A test-only pattern (BR-039-7). The real one lives in <c>.local/dev-secrets</c> and appears in no test.</summary>
    private const string TestPattern = "pw-{ascii}-9";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Repo([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", ".."));

    [Fact]
    public async Task Seed_catalog_refuses_cleanly_then_seeds_the_stack_and_a_seller_can_work_with_it()
    {
        var work = Path.Combine(Path.GetTempPath(), "hs-seedflow-" + Guid.NewGuid().ToString("N"));
        try
        {
            var dataset = Generate(work, shops: 3, products: 40);
            var shops = ReadShops(dataset);
            var configuration = stack.App.Services.GetRequiredService<IConfiguration>();
            configuration["Seed:Dataset"] = dataset;

            // 1. No pattern: step 1 stops, nothing else runs (AC-039-4.5, TAC-039-6).
            configuration["Seed:PasswordPattern"] = string.Empty;
            var noPattern = await SeedAsync();
            Assert.False(noPattern.Success);
            Assert.Contains("seed-1-check exited 1", noPattern.Message, StringComparison.Ordinal);
            Assert.Equal(0, await CountSeedShopsAsync(shops));
            Assert.Equal(0, await CountSeedProductsAsync(shops));

            // 2. A refused category file: step 2 exits 2, before any shop or product exists (AC-039-1.9).
            configuration["Seed:PasswordPattern"] = TestPattern;
            configuration["Seed:CategoryTree"] = Path.Combine(Repo(), "services", "catalog", "tests", "Catalog.IntegrationTests", "Fixtures", "category-tree", "invalid-names");
            var refused = await SeedAsync();
            Assert.False(refused.Success);
            Assert.Contains("seed-2-categories exited 2", refused.Message, StringComparison.Ordinal);
            Assert.Equal(0, await CountSeedShopsAsync(shops));
            Assert.Equal(0, await CountSeedProductsAsync(shops));
            configuration["Seed:CategoryTree"] = null;

            // 3. A second run is refused while one is running (TAC-039-6).
            var first = SeedAsync();
            await Task.Delay(TimeSpan.FromSeconds(2), Ct);
            var second = await SeedAsync();
            Assert.False(second.Success);
            Assert.Contains("already in progress", second.Message, StringComparison.Ordinal);
            var seeded = await first;
            Assert.True(seeded.Success, seeded.Message);
            Assert.Contains("Seed finished", seeded.Message, StringComparison.Ordinal);

            // 4. Rows: categories, shops, products and stock (AC-039-1.1, 1.3, 2.4).
            var expectedVariants = ReadVariantCount(dataset);
            Assert.Equal(CategoriesInTree(), await ScalarAsync<long>("catalogdb", "SELECT count(*) FROM categories"));
            Assert.Equal(shops.Count, await CountSeedShopsAsync(shops));
            Assert.Equal(40, await CountSeedProductsAsync(shops));
            var variantIds = await VariantIdsAsync(shops);
            Assert.Equal(expectedVariants, variantIds.Count);
            Assert.Equal(0, await ScalarAsync<long>("catalogdb", """SELECT count(*) FROM variants WHERE "PriceCurrency" <> 'VND'"""));
            var stock = await WaitForStockAsync(variantIds);
            Assert.All(stock, s => Assert.Equal(0, s.Value.Reserved));

            // AC-039-1.5: every variant has the dataset's price and its on-hand (and so available) stock equals the dataset's.
            var stored = (await VariantPricesAsync(shops)).Select(v => (v.Price, stock[v.Id].OnHand)).Order().ToArray();
            Assert.Equal(DatasetPriceAndStock(dataset).Order().ToArray(), stored);

            // 5. Sign-in as a seeded seller needs no verification step, and FEAT-013's list shows the products with stock (AC-039-4.1, 4.2).
            var shop = shops[0];
            var seller = await SignInSellerAsync($"{shop.Key}@seed.hivespace.test", Password(shop.Name));
            var page = await JsonAsync(seller, HttpMethod.Get, "/v1/seller/products", HttpStatusCode.OK);
            var items = page.GetProperty("items").EnumerateArray().ToList();
            var ownProducts = ProductsOfShop(dataset, shop.Id);
            Assert.InRange(ownProducts.Count, 1, 20); // one page: the list's page size is 20
            Assert.Equal(ownProducts.Count, page.GetProperty("page").GetProperty("total").GetInt32());
            Assert.Equal(ownProducts.Count, items.Count);
            Assert.Equal(ownProducts.Sum(p => p.Variants), items.Sum(i => i.GetProperty("variantCount").GetInt32()));
            Assert.Equal(ownProducts.Sum(p => p.Stock), items.Sum(i => i.GetProperty("availableStock").GetInt32()));

            // 6. The seller can create a product and reactivate it (the shop is ready: AC-039-4.3).
            var template = await TemplateAsync(shop.Id);
            var created = await JsonAsync(seller, HttpMethod.Post, "/v1/seller/products", HttpStatusCode.Created, template, Guid.NewGuid());
            var productId = created.GetProperty("productId").GetGuid();
            (await JsonAsync(seller, HttpMethod.Put, $"/v1/seller/products/{productId}/status", HttpStatusCode.OK, new { status = "inactive" })).ToString();
            var back = await JsonAsync(seller, HttpMethod.Put, $"/v1/seller/products/{productId}/status", HttpStatusCode.OK, new { status = "active" });
            Assert.Equal("active", back.GetProperty("status").GetString());

            // 7. A stock change survives a re-run (AC-039-2.2): the second run adds nothing and does not reset stock.
            var seededProduct = items[0].GetProperty("productId").GetGuid();
            var detail = await JsonAsync(seller, HttpMethod.Get, $"/v1/seller/products/{seededProduct}", HttpStatusCode.OK);
            var variantId = detail.GetProperty("variants")[0].GetProperty("variantId").GetGuid();
            (await JsonAsync(seller, HttpMethod.Put, $"/v1/seller/products/{seededProduct}/stock", HttpStatusCode.OK, new { variants = new[] { new { variantId, onHand = 777 } } })).ToString();
            Assert.Equal(777, (await WaitForStockValueAsync(variantId, 777)).OnHand);

            // The seeded variants only: the product the seller created in step 6 may still be receiving its own stock row.
            var movements = await ScalarAsync<long>("inventorydb", "SELECT count(*) FROM stock_movements WHERE variant_id = ANY(@p)", variantIds.ToArray());
            var again = await SeedAsync();
            Assert.True(again.Success, again.Message);
            Assert.Equal(777, (await StockOfAsync([variantId]))[variantId].OnHand);
            Assert.Equal(movements, await ScalarAsync<long>("inventorydb", "SELECT count(*) FROM stock_movements WHERE variant_id = ANY(@p)", variantIds.ToArray()));
            Assert.Equal(41, await CountSeedProductsAsync(shops)); // the 40 seeded and the one the seller created in step 6

            // 8. No mail goes to the reserved domain (AC-039-4.4).
            using var mailpit = stack.App.CreateHttpClient("mailpit", "http");
            using var search = JsonDocument.Parse(await mailpit.GetStringAsync("/api/v1/search?query=" + Uri.EscapeDataString("to:seed.hivespace.test"), Ct));
            Assert.Equal(0, search.RootElement.GetProperty("messages_count").GetInt32());
        }
        finally
        {
            if (Directory.Exists(work))
            {
                Directory.Delete(work, recursive: true);
            }
        }
    }

    private sealed record ShopRow(Guid Id, string Key, string Name);

    private async Task<(bool Success, string Message)> SeedAsync()
    {
        var commands = stack.App.Services.GetRequiredService<ResourceCommandService>();
        var result = await commands.ExecuteCommandAsync("catalog", "seed-catalog", Ct);
        return (result.Success, result.Message ?? string.Empty);
    }

    /// <summary>The generator of T1, against the real category tree, so every clean product is valid.</summary>
    private static string Generate(string work, int shops, int products)
    {
        var output = Path.Combine(work, "dataset");
        Directory.CreateDirectory(work);
        var repo = Repo();
        var script = Path.Combine(repo, "tools", "datagen", "catalog_seed.py");
        var arguments = new[] { "-I", script, output, "--shops", shops.ToString(CultureInfo.InvariantCulture), "--products", products.ToString(CultureInfo.InvariantCulture), "--tree", Path.Combine(repo, "data", "category-tree"), "--seed", Random.Shared.Next(1, int.MaxValue).ToString(CultureInfo.InvariantCulture) };
        foreach (var python in new[] { "python", "python3", "py" })
        {
            try
            {
                var info = new ProcessStartInfo(python) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                foreach (var argument in arguments)
                {
                    info.ArgumentList.Add(argument);
                }

                using var process = Process.Start(info)!;
                process.WaitForExit();
                if (process.ExitCode == 0)
                {
                    MakeUnique(output);
                    return output;
                }

                Assert.Fail($"{python} {Path.GetFileName(script)} exited {process.ExitCode}: {process.StandardError.ReadToEnd()}");
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // try the next interpreter name
            }
        }

        Assert.Fail("No Python interpreter found to run tools/datagen/catalog_seed.py");
        return output;
    }

    /// <summary>The stack's databases outlive a run, so each run's shops get their own keys (emails) and names; ids and product keys already differ by seed.</summary>
    private static void MakeUnique(string dataset)
    {
        var path = Path.Combine(dataset, "shops.json");
        var tag = Guid.NewGuid().ToString("N")[..6];
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        foreach (var shop in root["shops"]!.AsArray())
        {
            shop!["key"] = $"{tag}-{shop["key"]}";
            shop["name"] = $"{shop["name"]} {tag}";
        }

        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), new UTF8Encoding(false));
    }

    private static long CategoriesInTree() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(Repo(), "data", "category-tree", "categories.json"))).RootElement.GetProperty("categories").GetArrayLength();

    private sealed record ProductRow(int Variants, int Stock);

    private static List<ProductRow> ProductsOfShop(string dataset, Guid shopId) =>
        [.. File.ReadLines(Path.Combine(dataset, "products.jsonl")).Where(l => l.Length > 0).Select(l => JsonDocument.Parse(l).RootElement)
            .Where(p => p.GetProperty("shopId").GetGuid() == shopId)
            .Select(p => new ProductRow(p.GetProperty("variants").GetArrayLength(), p.GetProperty("variants").EnumerateArray().Sum(v => v.GetProperty("stock").GetInt32())))];

    private static List<(long Price, int Stock)> DatasetPriceAndStock(string dataset) =>
        [.. File.ReadLines(Path.Combine(dataset, "products.jsonl")).Where(l => l.Length > 0).Select(l => JsonDocument.Parse(l).RootElement)
            .SelectMany(p => p.GetProperty("variants").EnumerateArray())
            .Select(v => (v.GetProperty("price").GetProperty("amount").GetInt64(), v.GetProperty("stock").GetInt32()))];

    private async Task<List<(Guid Id, long Price)>> VariantPricesAsync(List<ShopRow> shops)
    {
        await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync("catalogdb", Ct));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""SELECT v."Id", v."PriceAmount" FROM variants v JOIN products p ON p."Id" = v."ProductId" WHERE p."ShopId" = ANY(@p)""", connection);
        command.Parameters.AddWithValue("p", shops.Select(s => s.Id).ToArray());
        var rows = new List<(Guid, long)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add((reader.GetGuid(0), reader.GetInt64(1)));
        }

        return rows;
    }

    private static List<ShopRow> ReadShops(string dataset)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataset, "shops.json")));
        return [.. json.RootElement.GetProperty("shops").EnumerateArray().Select(s => new ShopRow(s.GetProperty("id").GetGuid(), s.GetProperty("key").GetString()!, s.GetProperty("name").GetString()!))];
    }

    private static int ReadVariantCount(string dataset) =>
        File.ReadLines(Path.Combine(dataset, "products.jsonl")).Where(l => l.Length > 0).Sum(l => JsonDocument.Parse(l).RootElement.GetProperty("variants").GetArrayLength());

    /// <summary>The seller password for a shop name under <see cref="TestPattern"/>: the name without marks, letters and digits only.</summary>
    private static string Password(string shopName)
    {
        var builder = new StringBuilder();
        foreach (var c in shopName.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsAsciiLetterOrDigit(c))
            {
                builder.Append(c);
            }
        }

        return TestPattern.Replace("{ascii}", builder.ToString(), StringComparison.Ordinal);
    }

    private async Task<Browser> SignInSellerAsync(string email, string password)
    {
        var gateway = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { BaseAddress = stack.App.GetEndpoint("gateway") };
        var browser = new Browser(gateway);
        using (var signedIn = await browser.SendAsync(StorefrontHost, HttpMethod.Post, "/v1/users/sign-in", new { email, password }))
        {
            Assert.True(signedIn.IsSuccessStatusCode, $"sign-in {signedIn.StatusCode}: {await signedIn.Content.ReadAsStringAsync(Ct)}");
        }

        await browser.FollowAsync(SellerHost, "/bff/login?returnUrl=/");
        return browser;
    }

    /// <summary>One seeded product's shape, reused as a new product's body (a fresh title and no stock key reuse).</summary>
    private async Task<object> TemplateAsync(Guid shopId)
    {
        await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync("catalogdb", Ct));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""SELECT "Id","CategoryId" FROM products WHERE "ShopId" = @s LIMIT 1""", connection);
        command.Parameters.AddWithValue("s", shopId);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        var category = reader.GetInt32(1);
        await reader.CloseAsync();

        await using var attributes = new NpgsqlCommand("""SELECT "AttributeId","ValueId","Text" FROM product_attribute_values WHERE "ProductId" = @p""", connection);
        attributes.Parameters.AddWithValue("p", await ScalarAsync<Guid>("catalogdb", """SELECT "Id" FROM products WHERE "ShopId" = @p LIMIT 1""", shopId));
        var list = new List<object>();
        await using var rows = await attributes.ExecuteReaderAsync(Ct);
        while (await rows.ReadAsync(Ct))
        {
            list.Add(new
            {
                attributeId = rows.GetInt32(0),
                valueIds = rows.IsDBNull(1) ? Array.Empty<int>() : [rows.GetInt32(1)],
                texts = rows.IsDBNull(2) ? Array.Empty<string>() : [rows.GetString(2)],
            });
        }

        return new
        {
            categoryId = category,
            title = $"Sản phẩm bán thử sau khi gieo {Guid.NewGuid():N}",
            description = "Mô tả sản phẩm bán thử đủ dài cho luật kiểm tra.",
            attributes = list,
            options = Array.Empty<object>(),
            variants = new[] { new { optionValues = Array.Empty<string>(), price = new { amount = 120000, currency = "VND" }, stock = 5 } },
        };
    }

    private async Task<JsonElement> JsonAsync(Browser browser, HttpMethod method, string path, HttpStatusCode expected, object? body = null, Guid? key = null)
    {
        using var response = await browser.SendAsync(SellerHost, method, path, body, headers: key is { } k ? new() { ["Idempotency-Key"] = k.ToString() } : null);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == expected, $"{method} {path} {response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<long> CountSeedShopsAsync(List<ShopRow> shops) =>
        await ScalarAsync<long>("identitydb", "SELECT count(*) FROM shops WHERE id = ANY(@p)", shops.Select(s => s.Id).ToArray());

    private async Task<long> CountSeedProductsAsync(List<ShopRow> shops) =>
        await ScalarAsync<long>("catalogdb", """SELECT count(*) FROM products WHERE "ShopId" = ANY(@p)""", shops.Select(s => s.Id).ToArray());

    private async Task<List<Guid>> VariantIdsAsync(List<ShopRow> shops)
    {
        await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync("catalogdb", Ct));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""SELECT v."Id" FROM variants v JOIN products p ON p."Id" = v."ProductId" WHERE p."ShopId" = ANY(@p)""", connection);
        command.Parameters.AddWithValue("p", shops.Select(s => s.Id).ToArray());
        var ids = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    private async Task<Dictionary<Guid, (int OnHand, int Reserved)>> StockOfAsync(List<Guid> variants)
    {
        await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync("inventorydb", Ct));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("SELECT variant_id, on_hand, reserved FROM stock WHERE variant_id = ANY(@p)", connection);
        command.Parameters.AddWithValue("p", variants.ToArray());
        var found = new Dictionary<Guid, (int, int)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            found[reader.GetGuid(0)] = (reader.GetInt32(1), reader.GetInt32(2));
        }

        return found;
    }

    /// <summary>Polls until every variant has its stock row: Inventory trails Catalog by the broker (AC-039-2.4).</summary>
    private async Task<Dictionary<Guid, (int OnHand, int Reserved)>> WaitForStockAsync(List<Guid> variants)
    {
        var deadline = DateTime.UtcNow.AddSeconds(120);
        var found = await StockOfAsync(variants);
        while (found.Count < variants.Count && DateTime.UtcNow < deadline)
        {
            await Task.Delay(1000, Ct);
            found = await StockOfAsync(variants);
        }

        Assert.True(found.Count == variants.Count, $"stock rows for {found.Count} of {variants.Count} variants after 120 s");
        return found;
    }

    private async Task<(int OnHand, int Reserved)> WaitForStockValueAsync(Guid variant, int onHand)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        (int OnHand, int Reserved) current = default;
        while (DateTime.UtcNow < deadline)
        {
            var found = await StockOfAsync([variant]);
            if (found.TryGetValue(variant, out current) && current.OnHand == onHand)
            {
                return current;
            }

            await Task.Delay(500, Ct);
        }

        return current;
    }

    private async Task<T> ScalarAsync<T>(string database, string sql, object? parameter = null)
    {
        await using var connection = new NpgsqlConnection(await stack.App.GetConnectionStringAsync(database, Ct));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        if (parameter is not null)
        {
            command.Parameters.AddWithValue("p", parameter);
        }

        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }
}
