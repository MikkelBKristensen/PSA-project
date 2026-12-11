namespace Fuzzers.CLIRunner;

// The comment and trailing-comma rules (--Comments, --TrailingCommas) for bare parsing, and which ones each library
// has a setting for. A combination a library has no setting for is refused, and is an empty (N/A) cell in the
// matrices; see results/MATRIX.md.
internal static class ParserRules
{
    public static readonly string[] CommentRules = ["Allow", "Disallow", "Skip"];
    public static readonly string[] CommaRules = ["Allow", "Disallow"];

    // What a library does when the option is not given, as a rule name.
    public static string DefaultComments(string parser) => parser switch
    {
        "System" => "Disallow",   // JsonDocumentOptions.CommentHandling defaults to Disallow
        "NewtonSoft" => "Skip",   // JsonLoadSettings.CommentHandling defaults to Ignore
        _ => "Default",
    };

    public static string DefaultCommas(string parser) => parser switch
    {
        "System" => "Disallow",   // JsonDocumentOptions.AllowTrailingCommas defaults to false
        "NewtonSoft" => "Allow",  // JsonTextReader always accepts them
        _ => "Default",
    };

    // The rule a --Comments value stands for: the library default when empty.
    public static string Comments(string parser, string value) =>
        value == "" ? DefaultComments(parser) : Normalize(value, CommentRules, "Comments");

    public static string Commas(string parser, string value) =>
        value == "" ? DefaultCommas(parser) : Normalize(value, CommaRules, "TrailingCommas");

    // Whether the library has a setting for this combination (rule names as returned by Comments and Commas).
    public static bool Supported(string parser, string comments, string commas) => parser switch
    {
        // JsonDocument refuses JsonCommentHandling.Allow; only Utf8JsonReader returns comments as tokens.
        "System" => comments is "Disallow" or "Skip" && commas is "Allow" or "Disallow",
        // JsonLoadSettings.CommentHandling is Ignore or Load, and there is no setting against trailing commas.
        "NewtonSoft" => comments is "Skip" or "Allow" && commas == "Allow",
        _ => comments == "Default" && commas == "Default",
    };

    public static string WhyNotSupported(string parser, string comments, string commas) => parser switch
    {
        "System" => "System.Text.Json's JsonDocument has no Allow for comments (only Utf8JsonReader returns them as tokens)",
        "NewtonSoft" when comments == "Disallow" => "Newtonsoft has no setting to disallow comments (CommentHandling is Ignore or Load)",
        "NewtonSoft" => "Newtonsoft has no setting to disallow trailing commas (JsonTextReader always accepts them)",
        _ => $"{parser} takes no comment or trailing-comma settings",
    };

    // Refuses a combination the library has no setting for.
    public static void Check(string parser, string comments, string commas)
    {
        if (!Supported(parser, comments, commas))
            throw new ArgumentException($"Comments {comments} with trailing commas {commas}: {WhyNotSupported(parser, comments, commas)}.");
    }

    private static string Normalize(string value, string[] allowed, string option) =>
        allowed.FirstOrDefault(r => r.Equals(value, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"Invalid value: {value} for argument {option}. Use {string.Join(", ", allowed)}.");
}
