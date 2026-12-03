using System.Globalization;
using Identity.Application.Abstractions;
using Identity.Application.Features.Seed;

namespace Identity.Api;

/// <summary>
/// Prints the shop step's report (FEAT-039 §3.5). It never prints a password, the pattern, a phone number or a bank number
/// (AC-039-4.6, NFR-SEC-008): the reasons carry codes and field names only.
/// </summary>
public static class SeedReportPrinter
{
    public static void Print(SeedShopReport report, string dataset, Guid runId, TextWriter output)
    {
        output.WriteLine($"Catalog seed · shops · dataset {dataset} · run {runId}");
        output.WriteLine($"{string.Empty,-12}{"added",8}{"already there",15}{"skipped",9}{"total",7}");
        var c = report.Counts;
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture, $"{"shops",-12}{c.Added,8}{c.AlreadyThere,15}{c.Skipped,9}{c.Total,7}"));
        if (report.Skipped.Count == 0)
        {
            return;
        }

        output.WriteLine("Skipped:");
        foreach (var skipped in report.Skipped)
        {
            var reasons = string.Join("; ", skipped.Reasons.Select(r => $"[{r.Code}] {r.Field}"));
            output.WriteLine($"  shop {skipped.Key ?? "?"} \"{skipped.Name}\" (line {skipped.Line}): {reasons}");
        }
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
