namespace Fuzzers.CLIRunner;

// Settings for the runner itself, as opposed to GeneratorConfig, which shapes the generated JSON.
// Set from the command line by field name, case-insensitively: --RunTime 60 --Seed 42 --Coverage
public class RunnerOptions
{
    // How long to keep generating and parsing JSON, in seconds.
    public double RunTime = 10;

    // Seeds the sequence of per-document seeds, so a run can be repeated. Random when not given.
    public int? Seed;

    // Failing inputs go to <OutDir>/failures, the coverage report to <OutDir>/coverage.
    public string OutDir = "fuzz-out";

    // Can be System, SIMD, or NewtonSoft
    public string Parser = "System";

    // Measure coverage of System.Text.Json: rebuilds this project in coverage mode and reruns it under Coverlet.
    // A flag, it takes no value.
    public bool Coverage;

    // Coverlet filters: what gets instrumented at all. ';'-separated "[Assembly]Type" expressions.
    public string CoverageInclude = "[System.Text.Json]*;[Newtonsoft.Json]*;[SimdJson.Net]*";
    public string CoverageExclude = "";

    // ReportGenerator class filters for the second, focused report. ';'-separated, '+' includes, '-' excludes.
    // Default: the reading/parsing side of System.Text.Json, as in coverage.sh. Empty skips the focused report.
    public string ClassFilters =
        "+System.Text.Json.Utf8JsonReader*;+System.Text.Json.JsonReaderHelper*;+System.Text.Json.JsonDocument*;" +
        "+System.Text.Json.JsonElement*;+System.Text.Json.JsonProperty;+System.Text.Json.ThrowHelper";

    // Options only the coverage run itself uses, so they are not passed on to the instrumented copy.
    // (OutDir is passed on, but as an absolute path.)
    internal static readonly HashSet<string> CoverageOnly = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(Coverage), nameof(CoverageInclude), nameof(CoverageExclude), nameof(ClassFilters), nameof(OutDir),
    };

    // The command-line arguments (with their values) to pass on to the instrumented copy.
    internal readonly List<string> ForwardedArgs = new();
}
