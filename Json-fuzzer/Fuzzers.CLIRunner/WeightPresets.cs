using Fuzzers.Config;

namespace Fuzzers.CLIRunner;

// The generator weightings for --Weights. See results/MATRIX.md.
//
// Comments and trailing commas only exercise the parser's comment and comma rules if the input contains them, so both
// presets add them at the same rate, chosen per spot rather than as a raw weight: weights are relative within a rule,
// so the same weight would mean a different rate in the two presets.
//   CommentRate         a whitespace spot starts with a comment
//   TrailingCommaRate   a non-empty object or array ends with a trailing comma
//   EndCommentRate      the document ends in a // comment with no line break after it
// Lone surrogate escapes stay off in both.
internal static class WeightPresets
{
    public const double CommentRate = 0.05;
    public const double TrailingCommaRate = 0.10;
    public const double EndCommentRate = 0.02;

    public static readonly string[] Names = ["Equal", "Balanced"];

    // Empty: plain new GeneratorConfig(), as without --Weights.
    public static GeneratorConfig Create(string name)
    {
        if (name == "") return new GeneratorConfig();
        
        var config = name.ToLowerInvariant() switch
        {
            // Every weight 1 (the field defaults), MaxDepth and MaxWidth 10.
            "equal" => new GeneratorConfig(),
            // Weights tuned for more realistic documents, MaxDepth 63.
            "balanced" => GeneratorConfig.Default(),
            _ => throw new ArgumentException($"Invalid value: {name} for argument Weights. Use Equal or Balanced."),
        };

        return config with
        {
            LoneSurrogateWeight = 0,
            // <ws>: empty, one char, more chars, or a comment.
            WsCommentWeight = WeightFor(CommentRate, config.WsEmptyWeight + config.WsSingleWeight + config.WsMultipleWeight),
            // <json>: whitespace around an object, any value, or any value and a // comment.
            RootEndsInLineCommentWeight = WeightFor(EndCommentRate, config.RootObjectWeight + config.RootAnyValueWeight),
            // <members>/<elements> end with "single" or "single plus comma" (or go on with "multiple").
            MembersSingleTrailingCommaWeight = WeightFor(TrailingCommaRate, config.MembersSingleWeight),
            ElementsSingleTrailingCommaWeight = WeightFor(TrailingCommaRate, config.ElementsSingleWeight),
        };
    }

    // The weight that makes an alternative come up at `rate`, next to alternatives that weigh `others` together.
    private static float WeightFor(double rate, float others) => (float)(rate * others / (1 - rate));
}
