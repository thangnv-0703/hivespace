using Catalog.Application.Abstractions;

namespace Catalog.Api;

/// <summary>
/// Prints the seed steps' reports (FEAT-039 §3.5). FEAT-014's <see cref="LoadReportPrinter"/> prints the category part. Nothing here prints a
/// password, a phone number or a bank number: Catalog never holds them.
/// </summary>
public static class SeedReportPrinter
{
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
