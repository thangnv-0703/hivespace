using System.Globalization;
using Catalog.Application.Abstractions;
using Catalog.Application.Features.Seed;

namespace Catalog.Api;

/// <summary>
/// Prints the seed steps' reports (FEAT-039 §3.5). FEAT-014's <see cref="LoadReportPrinter"/> prints the category part. Nothing here prints a
/// password, a phone number or a bank number: Catalog never holds them.
/// </summary>
public static class SeedReportPrinter
{
    public static void Print(SeedProductReport report, string dataset, Guid runId, TextWriter output)
    {
        output.WriteLine($"Catalog seed · products · dataset {dataset} · run {runId}");
        output.WriteLine($"{string.Empty,-12}{"added",8}{"already there",15}{"skipped",9}{"total",7}");
        Row(output, "products", report.Products);
        Row(output, "variants", report.Variants);
        if (report.Skipped.Count == 0)
        {
            return;
        }

        output.WriteLine("Skipped:");
        foreach (var skipped in report.Skipped)
        {
            var reasons = string.Join("; ", skipped.Reasons.Select(Reason));
            output.WriteLine($"  product {skipped.Key?.ToString() ?? "?"} \"{skipped.Title}\" (line {skipped.Line}, shop {skipped.ShopKey ?? "?"}): {reasons}");
        }
    }

    private static void Row(TextWriter output, string name, SeedCount c) =>
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{name,-12}{c.Added,8}{c.AlreadyThere,15}{c.Skipped,9}{c.Total,7}"));

    private static string Reason(SeedReason r)
    {
        var args = r.Args is { Count: > 0 } a ? " " + string.Join(", ", a.Select(kv => $"{kv.Key}={kv.Value}")) : string.Empty;
        return $"[{r.Code}] {r.Field}{(r.Detail is null ? string.Empty : $" ({r.Detail})")}{args}";
    }

    public static void PrintStopped(IReadOnlyList<SeedProblem> problems, TextWriter error)
    {
        error.WriteLine($"Seed stopped, nothing was written: {problems.Count} problem{(problems.Count == 1 ? string.Empty : "s")}");
        foreach (var problem in problems)
        {
            var where = problem.File is null ? string.Empty : $" {problem.File}{(problem.Line is { } line ? $" line {line}" : string.Empty)}:";
            error.WriteLine($"  [{problem.Code}]{where} {problem.Message}");
        }
    }
}
