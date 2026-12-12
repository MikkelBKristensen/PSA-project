using System.Text.Json;

namespace Fuzzers.CLIRunner;

// --Cumulative <ReportDir>: how much do the bare runs reach together? For each library under <ReportDir>/bare, the
// raw Coverlet files of its runs are merged with ReportGenerator, which counts a line as covered when any of the runs
// covered it. One merged report per group of runs (see Groups), each across every comment rule, comma rule and
// weighting that was run, in <ReportDir>/bare/<library>/cumulative/<group>:
//   report/Summary.txt, report/filtered/Summary.txt   as for a single run
//   run-stats.json                                   runs, and their documents, accepted and findings added up
//   runs.txt                                         the run folders merged, and those left out for want of raw data
// The focused report uses the class filters of the runs themselves (from their filtered Summary.txt titles), so its
// numbers compare with theirs. Branch coverage is ReportGenerator's merge too; line coverage is the exact union.
// The raw files stay on the machine that made the runs (results/reports/.gitignore), so this works only there.
internal static class Cumulative
{
    // Folder name, display name, and the fuzzing modes the group merges.
    internal static readonly (string Folder, string Name, FuzzMode[] Modes)[] Groups =
    [
        ("corpus", "Corpus only (baseline)", [FuzzMode.Corpus]),
        ("grammar", "Grammar only", [FuzzMode.Grammar]),
        ("mutation", "Mutation only", [FuzzMode.Mutation]),
        ("both", "Both", [FuzzMode.Both]),
        ("fuzzing", "All three fuzzing modes", [FuzzMode.Grammar, FuzzMode.Mutation, FuzzMode.Both]),
        ("all", "Everything, baseline included", [FuzzMode.Corpus, FuzzMode.Grammar, FuzzMode.Mutation, FuzzMode.Both]),
    ];

    private sealed record Run(string Dir, FuzzMode Mode, string[] Reports);

    public static int Write(RunnerOptions runner)
    {
        var root = Path.GetFullPath(runner.Cumulative);
        var bare = Path.Combine(root, "bare");
        if (!Directory.Exists(bare)) throw new ArgumentException($"No bare reports in {bare}.");
        var dir = Path.GetDirectoryName(CoverageRunner.ProjectPath())!;
        CoverageRunner.Step("Restoring tools");
        CoverageRunner.Dotnet(dir, "tool", "restore");

        foreach (var libraryDir in Directory.GetDirectories(bare).Order(StringComparer.Ordinal))
        {
            var library = Path.GetFileName(libraryDir);
            var (runs, missing) = Runs(libraryDir);
            if (missing.Count > 0)
                Console.Error.WriteLine($"WARNING: {library}: {missing.Count} run(s) have no raw coverage and are left out:\n  " +
                                        string.Join("\n  ", missing.Select(m => Path.GetRelativePath(root, m))));
            if (runs.Count == 0)
            {
                Console.WriteLine($"{library}: no runs with raw coverage, skipped.");
                continue;
            }

            var classFilters = runner.ClassFilters != RunnerOptions.DefaultClassFilters
                ? runner.ClassFilters
                : RunClassFilters(library, runs);
            var results = new List<(string Name, int Runs, string Full, string Focused)>();
            foreach (var (folder, name, modes) in Groups)
            {
                var members = runs.Where(r => modes.Contains(r.Mode)).ToList();
                if (members.Count == 0) continue;
                var groupMissing = missing.Where(m => modes.Any(mode => Path.GetFileName(m).Equals(
                    mode.ToString(), StringComparison.OrdinalIgnoreCase))).ToList();
                var (full, focused) = Merge(dir, root, Path.Combine(libraryDir, "cumulative", folder),
                    $"{library}, cumulative: {name}", members, groupMissing, classFilters);
                results.Add((name, members.Count, full, focused));
            }

            Console.WriteLine();
            Console.WriteLine($"---- {library}: cumulative coverage ----");
            Console.WriteLine($"{"Group",-32} {"Runs",4}  {"Everything instrumented",-32} {(classFilters == "" ? "" : "Focused classes")}");
            foreach (var (name, count, full, focused) in results)
                Console.WriteLine($"{name,-32} {count,4}  {full,-32} {focused}");
        }
        return 0;
    }

    // The bare runs of one library (comments-*/trailing-commas-*/weights-*/<mode>), with their raw Coverlet files, and
    // the run folders that have none.
    private static (List<Run> Runs, List<string> Missing) Runs(string libraryDir)
    {
        var runs = new List<Run>();
        var missing = new List<string>();
        foreach (var comments in Directory.GetDirectories(libraryDir, "comments-*").Order(StringComparer.Ordinal))
        foreach (var commas in Directory.GetDirectories(comments, "trailing-commas-*").Order(StringComparer.Ordinal))
        foreach (var weights in Directory.GetDirectories(commas, "weights-*").Order(StringComparer.Ordinal))
        foreach (var run in Directory.GetDirectories(weights).Order(StringComparer.Ordinal))
        {
            if (!Enum.TryParse<FuzzMode>(Path.GetFileName(run), ignoreCase: true, out var mode)) continue;
            var raw = Path.Combine(run, "raw");
            var reports = Directory.Exists(raw)
                ? Directory.GetFiles(raw, "*.cobertura.xml", SearchOption.AllDirectories)
                : [];
            if (reports.Length == 0) missing.Add(run);
            else runs.Add(new Run(run, mode, reports));
        }
        return (runs, missing);
    }

    // The class filters the runs' focused reports used, from the title in their filtered Summary.txt
    // ("Summary - <title>, classes <filters>"). All runs of a library must agree, or the merge would mix filters.
    private static string RunClassFilters(string library, List<Run> runs)
    {
        const string marker = ", classes ";
        var filters = runs
            .Select(r => Path.Combine(r.Dir, "report", "filtered", "Summary.txt"))
            .Where(File.Exists)
            .Select(f => File.ReadLines(f).FirstOrDefault() ?? "")
            .Select(header => header.LastIndexOf(marker, StringComparison.Ordinal) is var i and >= 0
                ? header[(i + marker.Length)..].Trim()
                : "")
            .Where(f => f != "")
            .Distinct()
            .ToList();
        return filters.Count switch
        {
            0 => "",
            1 => filters[0],
            _ => throw new InvalidOperationException(
                $"The {library} runs used different class filters, so their focused reports do not add up:\n  " +
                string.Join("\n  ", filters) + "\nPick one with --ClassFilters."),
        };
    }

    // One merged report, with the runs' stats added up. Returns the line and branch coverage of the full and the
    // focused report.
    private static (string Full, string Focused) Merge(string dir, string root, string groupDir, string title,
        List<Run> members, List<string> missing, string classFilters)
    {
        CoverageRunner.Step($"{title}: merging {members.Count} runs");
        if (Directory.Exists(groupDir)) Directory.Delete(groupDir, recursive: true);
        var reportDir = Path.Combine(groupDir, "report");
        var reportsArg = $"-reports:{string.Join(';', members.SelectMany(m => m.Reports))}";
        CoverageRunner.Dotnet(dir, "reportgenerator", reportsArg, $"-targetdir:{reportDir}",
            "-reporttypes:Html;TextSummary", $"-title:{title}", "-verbosity:Warning");
        var focused = "";
        if (classFilters != "")
        {
            CoverageRunner.Dotnet(dir, "reportgenerator", reportsArg, $"-targetdir:{Path.Combine(reportDir, "filtered")}",
                "-reporttypes:Html;TextSummary", $"-classfilters:{classFilters}", $"-title:{title}, classes {classFilters}",
                "-verbosity:Warning");
            focused = CoverageRunner.PrintSummary(Path.Combine(reportDir, "filtered", "Summary.txt"), classLines: 0);
        }
        var full = CoverageRunner.PrintSummary(Path.Combine(reportDir, "Summary.txt"), classLines: 0);

        long documents = 0, accepted = 0, findings = 0, characters = 0;
        foreach (var stats in members.Select(m => Path.Combine(m.Dir, "run-stats.json")).Where(File.Exists))
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(stats));
            long Value(string name) => json.RootElement.TryGetProperty(name, out var v) ? v.GetInt64() : 0;
            documents += Value("Documents");
            accepted += Value("Accepted");
            findings += Value("Findings");
            characters += Value("Characters");
        }
        FuzzLoop.WriteStats(Path.Combine(groupDir, "run-stats.json"), [
            ("Group", title), ("Runs", members.Count), ("RunsWithoutRawCoverage", missing.Count),
            ("Documents", documents), ("Accepted", accepted), ("Findings", findings), ("Characters", characters),
            ("ClassFilters", classFilters),
        ]);
        File.WriteAllLines(Path.Combine(groupDir, "runs.txt"), [
            .. members.Select(m => Path.GetRelativePath(root, m.Dir).Replace('\\', '/')),
            .. missing.Select(m => $"left out, no raw coverage: {Path.GetRelativePath(root, m).Replace('\\', '/')}"),
        ]);
        Console.WriteLine($"    {Path.Combine(reportDir, "index.html")}");
        return (full, focused);
    }
}
