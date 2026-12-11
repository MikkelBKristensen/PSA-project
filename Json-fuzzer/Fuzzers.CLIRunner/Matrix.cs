using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Fuzzers.CLIRunner;

// --Matrix <ReportDir>: one table per library from the bare reports under <ReportDir>/bare, written next to
// <ReportDir> as matrix-<library>.csv and matrix-<library>.md. Every combination of comment rule, comma rule,
// weighting and fuzzing mode is a row (36 per library):
//   - a combination the library has no setting for is N/A;
//   - Mutation only ignores the weighting, so a weighting without its own mutation run shares the other one's;
//   - a combination that has not been run yet says so.
// See results/MATRIX.md.
internal static class Matrix
{
    private static readonly (FuzzMode Mode, string Name)[] Fuzzing =
        [(FuzzMode.Grammar, "Grammar only"), (FuzzMode.Mutation, "Mutation only"), (FuzzMode.Both, "Both")];

    // The CSV has every count in a column of its own; the Markdown puts each count next to its percentage.
    private static readonly string[] CsvColumns =
    [
        "Comment rule", "Comma rule", "Weighting", "Fuzzing", "Documents", "Accepted", "Findings",
        "Line coverage", "Covered lines", "Coverable lines", "Branch coverage", "Covered branches", "Total branches",
        "Focused line coverage", "Focused covered lines", "Focused coverable lines",
        "Focused branch coverage", "Focused covered branches", "Focused total branches", "Note",
    ];

    private static readonly string[] MarkdownColumns =
    [
        "Comment rule", "Comma rule", "Weighting", "Fuzzing", "Documents", "Accepted", "Findings",
        "Line coverage", "Branch coverage", "Focused line coverage", "Focused branch coverage", "Note",
    ];

    // Coverage from one ReportGenerator Summary.txt. Empty strings when there is no report.
    private readonly record struct Coverage(
        string Line, string CoveredLines, string CoverableLines, string Branch, string CoveredBranches, string TotalBranches)
    {
        public static readonly Coverage None = new("", "", "", "", "", "");
        public string[] Fields => [Line, CoveredLines, CoverableLines, Branch, CoveredBranches, TotalBranches];
        public string LineText => Line == "" ? "" : $"{Line} ({Count(CoveredLines)} of {Count(CoverableLines)})";
        public string BranchText => Branch == "" ? "" : $"{Branch} ({Count(CoveredBranches)} of {Count(TotalBranches)})";
        private static string Count(string n) => long.TryParse(n, out var v) ? v.ToString("N0", CultureInfo.InvariantCulture) : n;
    }

    // One row: the four dimensions, the run's counts, its coverage and a note.
    private sealed record Row(string[] Dimensions, string Documents, string Accepted, string Findings,
        Coverage Full, Coverage Focused, string Note);

    public static int Write(string reportDir)
    {
        var root = Path.GetFullPath(reportDir);
        if (!Directory.Exists(root)) throw new ArgumentException($"Report folder {root} not found.");
        var outDir = Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))!;

        foreach (var parser in new[] { "System", "NewtonSoft" })
        {
            var rows = new List<Row>();
            foreach (var comments in ParserRules.CommentRules)
            foreach (var commas in ParserRules.CommaRules)
            foreach (var weights in WeightPresets.Names)
            foreach (var (mode, fuzzing) in Fuzzing)
                rows.Add(Cell(root, parser, [comments, commas, weights, fuzzing], mode));

            var name = $"matrix-{parser.ToLowerInvariant()}";
            File.WriteAllText(Path.Combine(outDir, name + ".csv"), Csv(rows));
            File.WriteAllText(Path.Combine(outDir, name + ".md"), Markdown(parser, rows));
            var done = rows.Count(r => r.Documents != "" || r.Full.Line != "");
            Console.WriteLine($"{Path.Combine(outDir, name)}.csv/.md: {done} of {rows.Count} cells filled, " +
                              $"{rows.Count(r => r.Note.StartsWith("N/A"))} N/A, {rows.Count(r => r.Note == "not run yet")} not run yet");
        }
        return 0;
    }

    private static Row Cell(string root, string parser, string[] dimensions, FuzzMode mode)
    {
        var (comments, commas, weights) = (dimensions[0], dimensions[1], dimensions[2]);
        if (!ParserRules.Supported(parser, comments, commas))
            return new Row(dimensions, "", "", "", Coverage.None, Coverage.None,
                $"N/A: {ParserRules.WhyNotSupported(parser, comments, commas)}");

        var note = "";
        var dir = ReportPath(root, "bare", parser, comments, commas, weights, mode);
        if (!Directory.Exists(dir) && mode == FuzzMode.Mutation)
        {
            var other = WeightPresets.Names.Single(n => n != weights);
            dir = ReportPath(root, "bare", parser, comments, commas, other, mode);
            note = $"same run as {other} (mutation does not use the grammar)";
        }
        if (!Directory.Exists(dir)) return new Row(dimensions, "", "", "", Coverage.None, Coverage.None, "not run yet");

        var stats = Path.Combine(dir, "run-stats.json");
        string documents = "", accepted = "", findings = "";
        if (File.Exists(stats))
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(stats));
            documents = json.RootElement.GetProperty("Documents").GetInt64().ToString(CultureInfo.InvariantCulture);
            accepted = json.RootElement.GetProperty("Accepted").GetInt64().ToString(CultureInfo.InvariantCulture);
            findings = json.RootElement.GetProperty("Findings").GetInt64().ToString(CultureInfo.InvariantCulture);
        }
        return new Row(dimensions, documents, accepted, findings, ReadSummary(Path.Combine(dir, "report", "Summary.txt")),
            ReadSummary(Path.Combine(dir, "report", "filtered", "Summary.txt")), note);
    }

    // The folder CoverageRunner writes a report to with --ReportDir.
    public static string ReportPath(string root, string kind, string parser, string comments, string commas, string weights, FuzzMode mode) =>
        Path.Combine(root, kind, parser.ToLowerInvariant(), $"comments-{comments.ToLowerInvariant()}",
            $"trailing-commas-{commas.ToLowerInvariant()}", $"weights-{weights.ToLowerInvariant()}", mode.ToString().ToLowerInvariant());

    // From the summary's own lines, e.g. "Line coverage: 15.2%", "Covered lines: 430", "Coverable lines: 2824",
    // "Branch coverage: 11.3% (215 of 1898)".
    private static Coverage ReadSummary(string summaryFile)
    {
        if (!File.Exists(summaryFile)) return Coverage.None;
        var lines = File.ReadAllLines(summaryFile);
        string Value(string label) => lines.FirstOrDefault(l => l.TrimStart().StartsWith(label))?
            .Split(':', 2)[1].Trim() ?? "";
        var branch = Value("Branch coverage:");   // "11.3% (215 of 1898)"
        var counts = branch.Split(['(', ')', ' '], StringSplitOptions.RemoveEmptyEntries);
        return new Coverage(
            Value("Line coverage:").Split(' ')[0], Value("Covered lines:"), Value("Coverable lines:"),
            counts.Length > 0 ? counts[0] : "", counts.Length > 1 ? counts[1] : "", counts.Length > 3 ? counts[3] : "");
    }

    private static string Csv(List<Row> rows)
    {
        static string Field(string s) => s.Contains(',') || s.Contains('"') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
        var csv = new StringBuilder();
        csv.AppendLine(string.Join(',', CsvColumns.Select(Field)));
        foreach (var row in rows)
            csv.AppendLine(string.Join(',', ((string[])[.. row.Dimensions, row.Documents, row.Accepted, row.Findings,
                .. row.Full.Fields, .. row.Focused.Fields, row.Note]).Select(Field)));
        return csv.ToString();
    }

    private static string Markdown(string parser, List<Row> rows)
    {
        var md = new StringBuilder();
        md.AppendLine($"# {(parser == "System" ? "System.Text.Json" : "Newtonsoft.Json")}: bare parsing");
        md.AppendLine();
        md.AppendLine("Generated by `--Matrix`; see [MATRIX.md](MATRIX.md) for how the runs were made and what N/A means.");
        md.AppendLine();
        md.AppendLine("| " + string.Join(" | ", MarkdownColumns) + " |");
        md.AppendLine("|" + string.Concat(MarkdownColumns.Select(_ => "---|")));
        foreach (var row in rows)
        {
            string[] cells = [.. row.Dimensions, Number(row.Documents), Number(row.Accepted), row.Findings,
                row.Full.LineText, row.Full.BranchText, row.Focused.LineText, row.Focused.BranchText, row.Note];
            md.AppendLine("| " + string.Join(" | ", cells.Select(c => c.Replace("|", "\\|"))) + " |");
        }
        return md.ToString();
    }

    private static string Number(string n) => long.TryParse(n, out var v) ? v.ToString("N0", CultureInfo.InvariantCulture) : n;
}
