using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace Fuzzers.CLIRunner;

// --Coverage: how much of System.Text.Json does a fuzz run reach? The same pipeline as coverage.sh, but around
// this program instead of the tests:
//   1. build a second copy of this project in coverage mode (-p:StjCoverage=true, see the .csproj), in which the
//      framework's precompiled System.Text.Json.dll is replaced by the IL-only package DLL and its PDB,
//   2. run that copy under Coverlet's console tool, with the same fuzz arguments minus the coverage ones,
//   3. turn Coverlet's Cobertura file into HTML and text reports with ReportGenerator.
// Coverlet instruments by rewriting System.Text.Json.dll on disk before it is loaded, so this process, which
// has it loaded already, cannot measure itself. Hence the second copy.
//
// Needs network access to api.nuget.org (packages, tools), msdl.microsoft.com (the System.Text.Json PDB),
// symbols.nuget.org (the other parsers' PDBs) and, for source lines in the report, raw.githubusercontent.com.
internal static class CoverageRunner
{
#if DEBUG
    private const string Configuration = "Debug";
#else
    private const string Configuration = "Release";
#endif

    private static readonly string[] ExcludedAttributes =
        ["GeneratedCodeAttribute", "CompilerGeneratedAttribute", "ExcludeFromCodeCoverageAttribute"];

    public static int Run(RunnerOptions runner)
    {
#if STJ_COVERAGE
        throw new InvalidOperationException(
            "--Coverage builds and starts its own coverage copy of the runner. Run it from a normal build " +
            "(without -p:StjCoverage=true).");
#else
        if (runner.RunTime <= 0) throw new ArgumentException("RunTime must be larger than 0 seconds.");

        var project = ProjectPath();
        // dotnet tool restore finds dotnet-tools.json by searching up from here.
        var dir = Path.GetDirectoryName(project)!;
        var outDir = Path.GetFullPath(runner.OutDir);
        var corpus = Path.GetFullPath(runner.Corpus);
        var modes = FuzzLoop.Modes(runner.Mode);
        var parser = FuzzLoop.ParserName(runner.Parser);
        // Refuse rules the library has no setting for before building anything.
        FuzzLoop.CreateParser(runner);
        // By default each report is about the library under test only.
        var include = string.IsNullOrWhiteSpace(runner.CoverageInclude) ? DefaultInclude(parser) : runner.CoverageInclude;
        // The default class filters pick System.Text.Json's parser classes, so for another library they only apply
        // when given explicitly.
        var classFilters = parser == "System" || runner.ClassFilters != RunnerOptions.DefaultClassFilters ? runner.ClassFilters : "";

        Step("Restoring tools and packages (coverage mode)");
        Dotnet(dir, "tool", "restore");
        Dotnet(dir, "restore", project, "-p:StjCoverage=true", "-v", "q");

        // Where the restore put the System.Text.Json package, as MSBuild sees it.
        var stj = Properties(dir, project, "StjPackageVersion", "StjPackageDir", "StjSymbolsDir");
        var stjDll = Path.Combine(stj["StjPackageDir"], "System.Text.Json.dll");
        var stjPdb = Path.Combine(stj["StjSymbolsDir"], "System.Text.Json.pdb");
        Console.WriteLine($"    System.Text.Json {stj["StjPackageVersion"]}");
        if (!File.Exists(stjDll)) throw new InvalidOperationException($"System.Text.Json package DLL not found at {stjDll}");

        if (!File.Exists(stjPdb))
        {
            Step("Downloading System.Text.Json.pdb from the Microsoft symbol server");
            Dotnet(dir, "dotnet-symbol", "--symbols", "--output", stj["StjSymbolsDir"], stjDll);
        }

        Step($"Building the coverage copy of the runner ({Configuration})");
        Dotnet(dir, "build", project, "--no-restore", "-nologo", "-v", "q",
            $"-p:Configuration={Configuration}", "-p:StjCoverage=true");
        var build = Properties(dir, project, "TargetPath", "TargetDir", "AssemblyName");
        // The apphost, not `dotnet <dll>`: the copy is self-contained, so the swapped System.Text.Json next to
        // it is the one that gets loaded.
        var exe = Path.Combine(build["TargetDir"], build["AssemblyName"] + (OperatingSystem.IsWindows() ? ".exe" : ""));

        // The other parsers' package DLLs ship without PDBs, and Coverlet skips a DLL without one. The cache is keyed
        // by PDB id, so a package update fetches the matching PDB instead of reusing a stale one.
        string[] parserDlls = ["Newtonsoft.Json.dll", "SimdJson.Net.dll"];
        Step("Downloading PDBs of the other parsers from the symbol servers");
        // dotnet-symbol never overwrites a file, so a PDB left from an earlier package version would stay next to the
        // new DLL, and Coverlet skips a DLL whose PDB does not match. Fetch them afresh (from the cache) every time.
        foreach (var dll in parserDlls) File.Delete(Path.Combine(build["TargetDir"], Path.ChangeExtension(dll, ".pdb")));
        Dotnet(dir, [
            "dotnet-symbol", "--symbols", "--microsoft-symbol-server",
            "--server-path", "https://symbols.nuget.org/download/symbols",
            "--cache-directory", Path.Combine(dir, "obj", "symbol-cache"),
            "--output", build["TargetDir"], ..parserDlls.Select(d => Path.Combine(build["TargetDir"], d)),
        ], allowFailure: true);
        foreach (var dll in parserDlls.Where(d => !File.Exists(Path.Combine(build["TargetDir"], Path.ChangeExtension(d, ".pdb")))))
            Console.Error.WriteLine($"WARNING: no PDB found for {dll}, so it is not instrumented.");

        var fuzzExit = 0;
        var results = new List<(FuzzMode Mode, string Full, string Focused)>();
        foreach (var mode in modes)
        {
            var (exit, full, focused) = RunMode(mode, runner, dir, build, exe, outDir, corpus, parser, include, classFilters, stjDll, stjPdb);
            fuzzExit = Math.Max(fuzzExit, exit);
            results.Add((mode, full, focused));
        }

        if (results.Count > 1)
        {
            Console.WriteLine();
            Console.WriteLine($"---- {parser}: {runner.RunTime:0.##} s per mode ----");
            Console.WriteLine($"{"Mode",-10} {"Everything instrumented",-42} {(classFilters == "" ? "" : "Focused classes")}");
            foreach (var (mode, full, focused) in results)
                Console.WriteLine($"{mode,-10} {full,-42} {focused}");
        }

        if (fuzzExit != 0)
            Console.Error.WriteLine(
                $"WARNING: the fuzz run exited with {fuzzExit} (1: findings, see {Path.Combine(outDir, "failures")}).");
        return fuzzExit;
#endif
    }

    // One fuzz run under Coverlet and its reports, in <OutDir>/coverage/<parser>-<mode>. Returns the run's exit code
    // and the line and branch coverage of the full and the focused report.
    private static (int Exit, string Full, string Focused) RunMode(
        FuzzMode mode, RunnerOptions runner, string dir, Dictionary<string, string> build, string exe, string outDir,
        string corpus, string parser, string include, string classFilters, string stjDll, string stjPdb)
    {
        // With --ReportDir, a folder per variant: bare or not, library, comment and comma rules, weighting, mode.
        var bare = parser != "System" || runner.Bare;
        var comments = ParserRules.Comments(parser, runner.Comments);
        var commas = ParserRules.Commas(parser, runner.TrailingCommas);
        var weights = runner.Weights == "" ? "Default" : runner.Weights;
        var coverageDir = runner.ReportDir == ""
            ? Path.Combine(outDir, "coverage", $"{parser}-{mode}".ToLowerInvariant())
            : Matrix.ReportPath(Path.GetFullPath(runner.ReportDir), bare ? "bare" : "exercises", parser, comments, commas, weights, mode);
        var rawDir = Path.Combine(coverageDir, "raw");
        var reportDir = Path.Combine(coverageDir, "report");
        var filteredDir = Path.Combine(reportDir, "filtered");
        if (Directory.Exists(coverageDir)) Directory.Delete(coverageDir, recursive: true);

        var fuzzArgs = runner.ForwardedArgs.Concat(["--Mode", mode.ToString(), "--OutDir", outDir, "--Corpus", corpus,
            "--StatsFile", Path.Combine(coverageDir, "run-stats.json")]).ToList();
        Step($"{mode} mode, fuzzing under Coverlet: {string.Join(' ', fuzzArgs)}");
        List<string> coverlet =
        [
            "coverlet", build["TargetPath"],
            "--target", exe,
            // The "=" form, so Coverlet does not take the leading "--" of our own arguments for one of its options.
            $"--targetargs={CommandLine(fuzzArgs)}",
            "--output", rawDir + Path.DirectorySeparatorChar,
            "--format", "cobertura",
            "--skipautoprops",
            // The PDB comes from the symbol server, so source paths are SourceLink URLs into dotnet/runtime.
            "--use-source-link",
            // None of those sources exist locally; without this Coverlet skips the module.
            "--exclude-assemblies-without-sources", "None",
        ];
        foreach (var filter in Split(include)) coverlet.AddRange(["--include", filter]);
        foreach (var filter in Split(runner.CoverageExclude)) coverlet.AddRange(["--exclude", filter]);
        foreach (var attribute in ExcludedAttributes) coverlet.AddRange(["--exclude-by-attribute", attribute]);

        // A run with findings (exit 1) still has coverage worth reporting; say so at the end instead.
        var fuzzExit = Dotnet(dir, coverlet, allowFailure: true);

        var reports = Directory.Exists(rawDir)
            ? Directory.GetFiles(rawDir, "*.cobertura.xml", SearchOption.AllDirectories)
            : [];
        if (reports.Length == 0)
            throw new InvalidOperationException($"No coverage file produced (Coverlet exit code {fuzzExit}).");
        CheckSomethingWasInstrumented(reports, include, stjDll, stjPdb);

        Step("Building report");
        var reportsArg = $"-reports:{string.Join(';', reports)}";
        var variant = bare ? $"bare, comments {comments}, trailing commas {commas}, weights {weights}" : $"full exercises, weights {weights}";
        var source = mode == FuzzMode.Corpus ? "one pass over the corpus" : $"{runner.RunTime:0.##} s of fuzzing";
        var title = $"{parser}, {mode} mode ({variant}): coverage of {include} from {source}";
        Dotnet(dir, "reportgenerator", reportsArg, $"-targetdir:{reportDir}", "-reporttypes:Html;TextSummary",
            $"-title:{title}", "-verbosity:Warning");

        // Most of System.Text.Json is the serializer, which the fuzzer never touches, so the assembly-wide number is
        // mostly noise. The focused report covers only the classes picked by ClassFilters (default: the parser).
        var focused = "";
        if (classFilters != "")
        {
            Dotnet(dir, "reportgenerator", reportsArg, $"-targetdir:{filteredDir}", "-reporttypes:Html;TextSummary",
                $"-classfilters:{classFilters}", $"-title:{title}, classes {classFilters}",
                "-verbosity:Warning");

            Console.WriteLine();
            Console.WriteLine($"---- {mode} mode, classes matching {classFilters} ----");
            focused = PrintSummary(Path.Combine(filteredDir, "Summary.txt"), classLines: 25);
        }

        Console.WriteLine();
        Console.WriteLine($"---- {mode} mode, everything instrumented ({include}) ----");
        var full = PrintSummary(Path.Combine(reportDir, "Summary.txt"), classLines: 0);

        Console.WriteLine();
        Console.WriteLine($"Full report:    {Path.Combine(reportDir, "index.html")}");
        if (focused != "") Console.WriteLine($"Focused report: {Path.Combine(filteredDir, "index.html")}");
        Console.WriteLine($"Run stats:      {Path.Combine(coverageDir, "run-stats.json")}");
        return (fuzzExit, full, focused);
    }

    private static string DefaultInclude(string parser) => parser switch
    {
        "NewtonSoft" => "[Newtonsoft.Json]*",
        "SIMD" => "[SimdJson.Net]*",
        _ => "[System.Text.Json]*",
    };

    // The .csproj bakes its own path into the assembly, so the runner can rebuild itself from wherever it runs.
    internal static string ProjectPath()
    {
        var path = typeof(CoverageRunner).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "ProjectPath")?.Value;
        if (path is null || !File.Exists(path))
            throw new InvalidOperationException(
                $"--Coverage rebuilds the runner from source, but its project ({path ?? "path unknown"}) was not found.");
        return path;
    }

    // Coverlet skips a module it cannot instrument without failing the run, which gives an empty report.
    private static void CheckSomethingWasInstrumented(string[] reports, string include, string stjDll, string stjPdb)
    {
        var xml = string.Concat(reports.Select(File.ReadAllText));
        if (include.Contains("System.Text.Json") && !xml.Contains("package name=\"System.Text.Json\""))
            throw new InvalidOperationException(
                "System.Text.Json was not instrumented, so the coverage report is empty.\n" +
                $"  Usual cause: {stjPdb} does not match {stjDll}.\n" +
                $"  Delete {Path.GetDirectoryName(stjPdb)} and rerun.");
        if (!xml.Contains("<package "))
            throw new InvalidOperationException(
                $"Nothing was instrumented, so the coverage report is empty. Check --CoverageInclude ({include}).");
    }

    // The coverage percentages from a ReportGenerator Summary.txt, plus the first classLines per-class lines.
    // Returns the line and branch coverage, e.g. "lines 73.6%, branches 73.1%".
    internal static string PrintSummary(string summaryFile, int classLines)
    {
        var lines = File.ReadAllLines(summaryFile);
        // "Summary", or "Summary - <title>" when the report has a title.
        var start = Array.FindIndex(lines, l => l.TrimStart().StartsWith("Summary"));
        if (start < 0) return "";
        var end = Array.FindIndex(lines, start, l => l.Trim().Length == 0);
        if (end < 0) end = lines.Length;

        foreach (var line in lines[start..end].Where(l => l.Contains("coverage:")))
            Console.WriteLine(line);
        foreach (var line in lines.Skip(end + 1).Where(l => l.Trim().Length > 0).Take(classLines))
            Console.WriteLine(line);

        string Value(string label) => lines[start..end].FirstOrDefault(l => l.TrimStart().StartsWith(label))?
            .Split(':', 2)[1].Trim().Split(' ')[0] ?? "?";
        return $"lines {Value("Line coverage:")}, branches {Value("Branch coverage:")}";
    }

    internal static void Step(string message) => Console.WriteLine($"==> {message}");

    private static IEnumerable<string> Split(string filters) =>
        filters.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // `dotnet msbuild -getProperty` for two or more properties, which makes it print them as JSON.
    private static Dictionary<string, string> Properties(string dir, string project, params string[] names)
    {
        List<string> args = ["msbuild", project, "-nologo", $"-p:Configuration={Configuration}", "-p:StjCoverage=true"];
        args.AddRange(names.Select(n => $"-getProperty:{n}"));

        var output = new StringBuilder();
        Dotnet(dir, args, output: output);
        using var json = JsonDocument.Parse(output.ToString());
        return json.RootElement.GetProperty("Properties").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetString() ?? "");
    }

    internal static int Dotnet(string dir, params string[] args) => Dotnet(dir, args, allowFailure: false);

    internal static int Dotnet(string dir, IEnumerable<string> args, bool allowFailure = false, StringBuilder? output = null)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = dir,
            UseShellExecute = false,
            RedirectStandardOutput = output != null,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

        using var process = Process.Start(info)
            ?? throw new InvalidOperationException("Could not start dotnet.");
        if (output != null) output.Append(process.StandardOutput.ReadToEnd());
        process.WaitForExit();

        if (process.ExitCode != 0 && !allowFailure)
            throw new InvalidOperationException(
                $"`dotnet {string.Join(' ', info.ArgumentList)}` failed with exit code {process.ExitCode}.");
        return process.ExitCode;
    }

    // Joins arguments into one command line that splits back into the same arguments (Windows/.NET rules).
    private static string CommandLine(IEnumerable<string> args) => string.Join(' ', args.Select(Quote));

    private static string Quote(string arg)
    {
        if (arg.Length > 0 && !arg.Any(c => char.IsWhiteSpace(c) || c == '"')) return arg;

        var quoted = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }
            // Backslashes count double only right before a quote.
            quoted.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes).Append(c);
            backslashes = 0;
        }
        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }
}
