using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Fuzzers.CLIRunner;

// --Matrix <ReportDir>: one table per library from the bare reports under <ReportDir>/bare, written next to
// <ReportDir> as matrix-<library>.csv, .md and .tex. Every combination of comment rule, comma rule,
// weighting and fuzzing mode (the corpus baseline included) is a row (48 per library):
//   - a combination the library has no setting for is N/A;
//   - Mutation only and the corpus baseline ignore the weighting, so a weighting without its own run of them shares
//     the other one's;
//   - a combination that has not been run yet says so.
// When --Cumulative has merged the runs, the files also get the cumulative coverage: a second table in the .md and
// .tex, and matrix-<library>-cumulative.csv.
// See results/MATRIX.md.
internal static class Matrix
{
    private static readonly (FuzzMode Mode, string Name)[] Fuzzing =
        [(FuzzMode.Corpus, "Corpus only"), (FuzzMode.Grammar, "Grammar only"), (FuzzMode.Mutation, "Mutation only"),
         (FuzzMode.Both, "Both")];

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

    // One merged group of runs from --Cumulative: its name, how many runs it merges, and the same counts and coverage.
    private sealed record CumulativeRow(string Name, string Runs, string Documents, string Accepted, string Findings,
        Coverage Full, Coverage Focused);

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

            var cumulative = CumulativeRows(root, parser);
            var name = $"matrix-{parser.ToLowerInvariant()}";
            File.WriteAllText(Path.Combine(outDir, name + ".csv"), Csv(rows));
            File.WriteAllText(Path.Combine(outDir, name + ".md"), Markdown(parser, rows) + CumulativeMarkdown(cumulative));
            File.WriteAllText(Path.Combine(outDir, name + ".tex"), Latex(parser, rows) + CumulativeLatex(parser, cumulative));
            if (cumulative.Count > 0) File.WriteAllText(Path.Combine(outDir, name + "-cumulative.csv"), CumulativeCsv(cumulative));
            var done = rows.Count(r => r.Documents != "" || r.Full.Line != "");
            Console.WriteLine($"{Path.Combine(outDir, name)}.csv/.md/.tex: {done} of {rows.Count} cells filled, " +
                              $"{rows.Count(r => r.Note.StartsWith("N/A"))} N/A, {rows.Count(r => r.Note == "not run yet")} not run yet" +
                              (cumulative.Count > 0 ? $"; {cumulative.Count} cumulative groups" : "; no cumulative reports (see --Cumulative)"));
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
        if (!Directory.Exists(dir) && mode is FuzzMode.Mutation or FuzzMode.Corpus)
        {
            var other = WeightPresets.Names.Single(n => n != weights);
            dir = ReportPath(root, "bare", parser, comments, commas, other, mode);
            note = $"same run as {other} ({(mode == FuzzMode.Mutation ? "mutation" : "the corpus baseline")} does not use the grammar)";
        }
        if (!Directory.Exists(dir)) return new Row(dimensions, "", "", "", Coverage.None, Coverage.None, "not run yet");

        var (documents, accepted, findings, _) = ReadStats(dir);
        return new Row(dimensions, documents, accepted, findings, ReadSummary(Path.Combine(dir, "report", "Summary.txt")),
            ReadSummary(Path.Combine(dir, "report", "filtered", "Summary.txt")), note);
    }

    // Documents, Accepted, Findings and (for a cumulative group) Runs from a run-stats.json; empty when missing.
    private static (string Documents, string Accepted, string Findings, string Runs) ReadStats(string dir)
    {
        var stats = Path.Combine(dir, "run-stats.json");
        if (!File.Exists(stats)) return ("", "", "", "");
        using var json = JsonDocument.Parse(File.ReadAllBytes(stats));
        string Value(string name) => json.RootElement.TryGetProperty(name, out var v)
            ? v.GetInt64().ToString(CultureInfo.InvariantCulture)
            : "";
        return (Value("Documents"), Value("Accepted"), Value("Findings"), Value("Runs"));
    }

    // The groups --Cumulative merged for this library, in the order of Cumulative.Groups; empty when it has not run.
    private static List<CumulativeRow> CumulativeRows(string root, string parser)
    {
        var rows = new List<CumulativeRow>();
        foreach (var (folder, name, _) in Cumulative.Groups)
        {
            var dir = Path.Combine(root, "bare", parser.ToLowerInvariant(), "cumulative", folder);
            if (!Directory.Exists(dir)) continue;
            var (documents, accepted, findings, runs) = ReadStats(dir);
            rows.Add(new CumulativeRow(name, runs, documents, accepted, findings,
                ReadSummary(Path.Combine(dir, "report", "Summary.txt")),
                ReadSummary(Path.Combine(dir, "report", "filtered", "Summary.txt"))));
        }
        return rows;
    }

    private static readonly string[] CumulativeColumns =
    [
        "Runs merged", "Runs", "Documents", "Accepted", "Findings",
        "Line coverage", "Covered lines", "Coverable lines", "Branch coverage", "Covered branches", "Total branches",
        "Focused line coverage", "Focused covered lines", "Focused coverable lines",
        "Focused branch coverage", "Focused covered branches", "Focused total branches",
    ];

    private static string CumulativeCsv(List<CumulativeRow> rows)
    {
        static string Field(string s) => s.Contains(',') || s.Contains('"') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
        var csv = new StringBuilder();
        csv.AppendLine(string.Join(',', CumulativeColumns.Select(Field)));
        foreach (var row in rows)
            csv.AppendLine(string.Join(',', ((string[])[row.Name, row.Runs, row.Documents, row.Accepted, row.Findings,
                .. row.Full.Fields, .. row.Focused.Fields]).Select(Field)));
        return csv.ToString();
    }

    private static string CumulativeMarkdown(List<CumulativeRow> rows)
    {
        if (rows.Count == 0) return "";
        string[] columns = ["Runs merged", "Runs", "Documents", "Accepted", "Findings", "Line coverage", "Branch coverage",
            "Focused line coverage", "Focused branch coverage"];
        var md = new StringBuilder();
        md.AppendLine();
        md.AppendLine("## Cumulative coverage");
        md.AppendLine();
        md.AppendLine("The runs above merged with `--Cumulative`, across every comment rule, comma rule and weighting: a line " +
                      "counts as covered when any of the runs covered it. Documents, Accepted and Findings are added up.");
        md.AppendLine();
        md.AppendLine("| " + string.Join(" | ", columns) + " |");
        md.AppendLine("|" + string.Concat(columns.Select(_ => "---|")));
        foreach (var row in rows)
            md.AppendLine("| " + string.Join(" | ", [row.Name, row.Runs, Number(row.Documents), Number(row.Accepted),
                row.Findings, row.Full.LineText, row.Full.BranchText, row.Focused.LineText, row.Focused.BranchText]) + " |");
        return md.ToString();
    }

    // The cumulative groups as a second LaTeX table, in the same style as the matrix (see Latex).
    private static string CumulativeLatex(string parser, List<CumulativeRow> rows)
    {
        if (rows.Count == 0) return "";
        string? Total(Func<CumulativeRow, string> total)
        {
            var distinct = rows.Select(total).Distinct().ToList();
            return distinct.Count == 1 && distinct[0] != "" ? distinct[0] : null;
        }
        string?[] totals = [Total(r => r.Focused.CoverableLines), Total(r => r.Focused.TotalBranches),
            Total(r => r.Full.CoverableLines), Total(r => r.Full.TotalBranches)];
        var withFindings = rows.Any(r => r.Findings is not ("" or "0"));
        var columns = 4 + 4 + (withFindings ? 1 : 0);

        var library = parser == "System" ? "System.Text.Json" : "Newtonsoft.Json";
        var tex = new StringBuilder();
        tex.AppendLine();
        tex.AppendLine("\\begin{table}[htbp]");
        tex.AppendLine("\\centering");
        tex.AppendLine("\\small");
        tex.AppendLine($"\\caption{{{Tex(library)}, bare parsing: cumulative coverage of the runs in Table~\\ref{{tab:matrix-{parser.ToLowerInvariant()}}}, merged per fuzzing mode.}}");
        tex.AppendLine($"\\label{{tab:cumulative-{parser.ToLowerInvariant()}}}");
        tex.AppendLine("\\begin{adjustbox}{max width=\\linewidth}");
        tex.AppendLine($"\\begin{{tabular}}{{l{new string('r', columns - 1)}}}");
        tex.AppendLine("\\toprule");
        var lead = string.Concat(Enumerable.Repeat(" &", columns - 4));
        var from = columns - 3;
        tex.AppendLine($"{lead} \\multicolumn{{2}}{{c}}{{Tokenizer classes}} & \\multicolumn{{2}}{{c}}{{Whole library}} \\\\");
        tex.AppendLine($"\\cmidrule(lr){{{from}-{from + 1}}} \\cmidrule(lr){{{from + 2}-{from + 3}}}");
        tex.AppendLine("Runs merged & Runs & Documents & Accepted" + (withFindings ? " & Findings" : "") +
                       " & Lines & Branches & Lines & Branches \\\\");
        if (totals.Any(t => t != null))
            tex.AppendLine(lead + " " + string.Join(" & ", totals.Select(t => t == null ? "" : $"{{\\footnotesize of {Thousands(t)}}}")) + " \\\\");
        tex.AppendLine("\\midrule");
        foreach (var row in rows)
        {
            // The two groups that merge several modes come after a rule.
            if (row.Name == Cumulative.Groups.First(g => g.Modes.Length > 1).Name) tex.AppendLine("\\midrule");
            List<string> cells = [Tex(row.Name), row.Runs, Thousands(row.Documents), Share(row.Accepted, row.Documents)];
            if (withFindings) cells.Add(row.Findings);
            cells.Add(CoverageCell(row.Focused.Line, row.Focused.CoveredLines, row.Focused.CoverableLines, totals[0]));
            cells.Add(CoverageCell(row.Focused.Branch, row.Focused.CoveredBranches, row.Focused.TotalBranches, totals[1]));
            cells.Add(CoverageCell(row.Full.Line, row.Full.CoveredLines, row.Full.CoverableLines, totals[2]));
            cells.Add(CoverageCell(row.Full.Branch, row.Full.CoveredBranches, row.Full.TotalBranches, totals[3]));
            tex.AppendLine(string.Join(" & ", cells) + " \\\\");
        }
        tex.AppendLine("\\bottomrule");
        tex.AppendLine("\\end{tabular}");
        tex.AppendLine("\\end{adjustbox}");
        tex.AppendLine("\\par\\smallskip");
        tex.AppendLine("{\\footnotesize\\raggedright");
        tex.AppendLine("A line counts as covered when any of the merged runs covered it. Runs: the runs merged, across every " +
                       "comment rule, comma rule and weighting. Documents and Accepted are added up over those runs." +
                       (withFindings ? "" : " No run had findings."));
        tex.AppendLine("\\par}");
        tex.AppendLine("\\end{table}");
        return tex.ToString();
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

    // A table float to \input into a LaTeX document; needs the booktabs, multirow and adjustbox packages.
    // Compared with the Markdown:
    //   - a comment/comma rule pair the library has no setting for is one row with a lettered note,
    //     instead of six empty rows;
    //   - Accepted is the share of Documents;
    //   - coverage is "percentage (covered)", with the total in the header when it is the same in every row
    //     (otherwise "covered/total" in the cell); percentages are ReportGenerator's own, as in the other formats;
    //   - the Findings column is left out when every run has 0, and a note says so.
    // The table shrinks to the text width only when it is wider (adjustbox's max width).
    private static string Latex(string parser, List<Row> rows)
    {
        const int Columns = 4 + 2 + 4; // the dimensions, Documents and Accepted, four coverage columns (+ Findings)
        var measured = rows.Where(r => r.Note == "" || r.Note.StartsWith("same run")).ToList();
        var withFindings = measured.Any(r => r.Findings is not ("" or "0"));
        var columns = Columns + (withFindings ? 1 : 0);
        string? Total(Func<Row, string> total)
        {
            var distinct = measured.Select(total).Distinct().ToList();
            return distinct.Count == 1 && distinct[0] != "" ? distinct[0] : null;
        }
        string?[] totals = [Total(r => r.Focused.CoverableLines), Total(r => r.Focused.TotalBranches),
            Total(r => r.Full.CoverableLines), Total(r => r.Full.TotalBranches)];

        var naReasons = new List<string>();      // lettered a, b, ...
        var sharedNotes = new List<string>();    // marked with daggers
        string[] daggers = ["$^\\dagger$", "$^\\ddagger$"];

        var body = new StringBuilder();
        var byComment = rows.GroupBy(r => r.Dimensions[0]).ToList();
        for (var c = 0; c < byComment.Count; c++)
        {
            if (c > 0) body.AppendLine("\\midrule");
            var byComma = byComment[c].GroupBy(r => r.Dimensions[1]).ToList();
            static bool NotApplicable(IEnumerable<Row> group) => group.All(r => r.Note.StartsWith("N/A"));
            var commentHeight = byComma.Sum(g => NotApplicable(g) ? 1 : g.Count());
            for (var k = 0; k < byComma.Count; k++)
            {
                if (k > 0) body.AppendLine($"\\cmidrule(l){{2-{columns}}}");
                var commentCell = k == 0 ? MultiRow(commentHeight, byComment[c].Key) : "";
                if (NotApplicable(byComma[k]))
                {
                    var reason = byComma[k].First().Note["N/A: ".Length..];
                    if (!naReasons.Contains(reason)) naReasons.Add(reason);
                    var letter = (char)('a' + naReasons.IndexOf(reason));
                    body.AppendLine($"{commentCell} & {Tex(byComma[k].Key)} & " +
                                    $"\\multicolumn{{{columns - 2}}}{{l}}{{\\textit{{N/A}}\\textsuperscript{{{letter}}}}} \\\\");
                    continue;
                }
                var group = byComma[k].ToList();
                for (var i = 0; i < group.Count; i++)
                {
                    var row = group[i];
                    if (i > 0 && row.Dimensions[2] != group[i - 1].Dimensions[2]) body.AppendLine($"\\cmidrule(l){{3-{columns}}}");
                    var weightHeight = group.Count(r => r.Dimensions[2] == row.Dimensions[2]);
                    var first = i == 0 || row.Dimensions[2] != group[i - 1].Dimensions[2];
                    var fuzzing = Tex(row.Dimensions[3].Replace(" only", ""));
                    if (row.Note.StartsWith("same run"))
                    {
                        if (!sharedNotes.Contains(row.Note)) sharedNotes.Add(row.Note);
                        fuzzing += daggers[Math.Min(sharedNotes.IndexOf(row.Note), daggers.Length - 1)];
                    }
                    List<string> cells = [i == 0 ? commentCell : "", i == 0 ? MultiRow(group.Count, byComma[k].Key) : "",
                        first ? MultiRow(weightHeight, row.Dimensions[2]) : "", fuzzing];
                    if (row.Note == "not run yet")
                        cells.Add($"\\multicolumn{{{columns - 4}}}{{l}}{{\\textit{{not run yet}}}}");
                    else
                    {
                        cells.Add(Thousands(row.Documents));
                        cells.Add(Share(row.Accepted, row.Documents));
                        if (withFindings) cells.Add(row.Findings);
                        cells.Add(CoverageCell(row.Focused.Line, row.Focused.CoveredLines, row.Focused.CoverableLines, totals[0]));
                        cells.Add(CoverageCell(row.Focused.Branch, row.Focused.CoveredBranches, row.Focused.TotalBranches, totals[1]));
                        cells.Add(CoverageCell(row.Full.Line, row.Full.CoveredLines, row.Full.CoverableLines, totals[2]));
                        cells.Add(CoverageCell(row.Full.Branch, row.Full.CoveredBranches, row.Full.TotalBranches, totals[3]));
                    }
                    body.AppendLine(string.Join(" & ", cells) + " \\\\");
                }
            }
        }

        var library = parser == "System" ? "System.Text.Json" : "Newtonsoft.Json";
        var tex = new StringBuilder();
        tex.AppendLine("% Generated by --Matrix; see MATRIX.md for how the runs were made.");
        tex.AppendLine("% Needs \\usepackage{booktabs}, \\usepackage{multirow} and \\usepackage{adjustbox}.");
        tex.AppendLine("\\begin{table}[htbp]");
        tex.AppendLine("\\centering");
        tex.AppendLine("\\small");
        tex.AppendLine($"\\caption{{{Tex(library)}, bare parsing: coverage per comment rule, comma rule, weighting and fuzzing mode.}}");
        tex.AppendLine($"\\label{{tab:matrix-{parser.ToLowerInvariant()}}}");
        tex.AppendLine("\\begin{adjustbox}{max width=\\linewidth}");
        tex.AppendLine($"\\begin{{tabular}}{{llll{new string('r', columns - 4)}}}");
        tex.AppendLine("\\toprule");
        var lead = string.Concat(Enumerable.Repeat(" &", columns - 4));
        var from = columns - 3;
        tex.AppendLine($"{lead} \\multicolumn{{2}}{{c}}{{Tokenizer classes}} & \\multicolumn{{2}}{{c}}{{Whole library}} \\\\");
        tex.AppendLine($"\\cmidrule(lr){{{from}-{from + 1}}} \\cmidrule(lr){{{from + 2}-{from + 3}}}");
        tex.AppendLine("Comments & Commas & Weighting & Fuzzing & Documents & Accepted" + (withFindings ? " & Findings" : "") +
                       " & Lines & Branches & Lines & Branches \\\\");
        if (totals.Any(t => t != null))
            tex.AppendLine(lead + " " + string.Join(" & ", totals.Select(t => t == null ? "" : $"{{\\footnotesize of {Thousands(t)}}}")) + " \\\\");
        tex.AppendLine("\\midrule");
        tex.Append(body);
        tex.AppendLine("\\bottomrule");
        tex.AppendLine("\\end{tabular}");
        tex.AppendLine("\\end{adjustbox}");

        var notes = new List<string>
        {
            "Each cell is one run: 120\\,s with seed 1, or for Corpus one pass over the corpus documents, unmutated. Accepted is the share of documents the parser accepted. " +
            "Coverage is given as percentage (covered count), for the tokenizer classes and for the whole library."
        };
        if (!withFindings && measured.Count > 0) notes.Add("No run had findings.");
        notes.AddRange(naReasons.Select((r, i) => $"\\textit{{N/A}}\\textsuperscript{{{(char)('a' + i)}}}: {Tex(r)}."));
        notes.AddRange(sharedNotes.Select((n, i) => $"{daggers[Math.Min(i, daggers.Length - 1)]} {Tex(char.ToUpperInvariant(n[0]) + n[1..])}."));
        tex.AppendLine("\\par\\smallskip");
        tex.AppendLine("{\\footnotesize\\raggedright");
        tex.AppendLine(string.Join(" \\\\\n", notes).Replace("\n", Environment.NewLine));
        tex.AppendLine("\\par}");
        tex.AppendLine("\\end{table}");
        return tex.ToString();

        static string MultiRow(int height, string text) => height > 1 ? $"\\multirow{{{height}}}{{*}}{{{Tex(text)}}}" : Tex(text);
    }

    // "15.2%" and "4%" as ReportGenerator writes them, with one decimal always.
    private static string Percent(string reported) =>
        double.TryParse(reported.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v.ToString("0.0", CultureInfo.InvariantCulture) + "\\%" : Tex(reported);

    private static string CoverageCell(string percent, string covered, string total, string? totalInHeader) =>
        percent == "" ? "" : $"{Percent(percent)} ({Thousands(covered)}{(totalInHeader == null ? "/" + Thousands(total) : "")})";

    private static string Share(string part, string whole) =>
        long.TryParse(part, out var p) && long.TryParse(whole, out var w) && w > 0
            ? (100.0 * p / w).ToString("0.0", CultureInfo.InvariantCulture) + "\\%" : "";

    // 9147128 as 9\,147\,128.
    private static string Thousands(string n) =>
        long.TryParse(n, out var v) ? v.ToString("N0", CultureInfo.InvariantCulture).Replace(",", "\\,") : Tex(n);

    private static string Tex(string s)
    {
        var tex = new StringBuilder();
        foreach (var ch in s)
            tex.Append(ch switch
            {
                '\\' => "\\textbackslash{}",
                '&' or '%' or '$' or '#' or '_' or '{' or '}' => "\\" + ch,
                '~' => "\\textasciitilde{}",
                '^' => "\\textasciicircum{}",
                _ => ch.ToString(),
            });
        return tex.ToString();
    }

    private static string Number(string n) => long.TryParse(n, out var v) ? v.ToString("N0", CultureInfo.InvariantCulture) : n;
}
