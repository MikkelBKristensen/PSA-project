using System.Reflection;

namespace Fuzzers.Config;

public record GeneratorConfig
{
    // Define weights for productions and terminals.
    // Weights are relative within a single rule; all default to 1 (uniform choice).

    // General
    public int MaxDepth = 10;
    public int MaxWidth = 10;

    // <json>
    public float RootObjectWeight = 1f;
    public float RootAnyValueWeight = 1f;

    // <object>
    public float ObjectMembersWeight = 1f;
    public float ObjectEmptyWeight = 1f;

    // <members>
    public float MembersSingleWeight = 1f;
    public float MembersSingleTrailingCommaWeight = 0f;
    public float MembersMultipleWeight = 1f;

    // <value>
    public float ValueStringWeight = 1f;
    public float ValueNumberWeight = 1f;
    public float ValueBooleanWeight = 1f;
    public float ValueArrayWeight = 1f;
    public float ValueObjectWeight = 1f;
    public float ValueNullWeight = 1f;

    // <array>
    public float ArrayEmptyWeight = 1f;
    public float ArrayElementsWeight = 1f;

    // <elements>
    public float ElementsSingleWeight = 1f;
    public float ElementsSingleTrailingCommaWeight = 0f;
    public float ElementsMultipleWeight = 1f;

    // <characters>
    public float CharactersEmptyWeight = 1f;
    public float CharactersSingleWeight = 1f;
    public float CharactersMultipleWeight = 1f;

    // <character>
    public float CharAsciiWeight = 1f;
    public float CharUnicodeWeight = 1f;
    public float CharEscapeWeight = 1f;

    // <escape>: each of \" \\ \/ \b \f \n \r \t gets EscapeSimpleWeight
    public float EscapeSimpleWeight = 1f;
    public float EscapeUnicodeWeight = 1f;

    // <unicodeEscape>
    public float UnicodeEscapeBmpWeight = 1f;
    public float UnicodeEscapeSurrogatePairWeight = 1f;
    // A \uXXXX surrogate without its partner. The JSON grammar allows it, but RFC 8259 says the behavior is
    // unpredictable, so it is off unless asked for.
    public float LoneSurrogateWeight = 0f;

    // <char>: each ASCII character gets CharWeight
    public float CharWeight = 1f;

    // <fraction>
    public float FractionEmptyWeight = 1f;
    public float FractionWeight = 1f;

    // <exponent>
    public float ExponentEmptyWeight = 1f;
    public float ExponentUpperWeight = 1f;
    public float ExponentLowerWeight = 1f;

    // <sign>
    public float SignEmptyWeight = 1f;
    public float SignPlusWeight = 1f;
    public float SignMinusWeight = 1f;

    // <int>
    public float IntDigitWeight = 1f;
    public float IntNegativeDigitWeight = 1f;
    public float IntNegativeDigitsWeight = 1f;
    public float IntDigitsWeight = 1f;

    // <digits>
    public float DigitsSingleWeight = 1f;
    public float DigitsMultipleWeight = 1f;

    // <digit>
    public float DigitZeroWeight = 1f;
    public float DigitOneNineWeight = 1f;

    // <onenine>
    public float OneNineWeight = 1f;

    // <boolean>
    public float BooleanTrueWeight = 1f;
    public float BooleanFalseWeight = 1f;

    // <ws>
    public float WsEmptyWeight = 1f;
    public float WsSingleWeight = 1f;
    public float WsMultipleWeight = 1f;

    // <wschar>
    public float WsCharSpaceWeight = 1f;
    public float WsCharNewlineWeight = 1f;
    public float WsCharCarriageReturnWeight = 1f;
    public float WsCharTabWeight = 1f;

    // Comments. Not part of JSON, but System.Text.Json reads them with JsonCommentHandling.Skip or Allow.
    // The two weights that place comments are 0, so by default the output stays strict JSON.
    // <ws>: a comment in a whitespace spot (any but the one between a property name and its colon).
    public float WsCommentWeight = 0f;
    // <json>: the document ends in a // comment with no line break after it.
    public float RootEndsInLineCommentWeight = 0f;

    // <comment>
    public float SingleLineCommentWeight = 1f;
    public float MultiLineCommentWeight = 1f;

    // <singlelinecontent>, <multilinecontent>: how long a comment is
    public float EmptyCommentContentWeight = 1f;
    public float SingleCommentContentWeight = 1f;
    public float MultiCommentContentWeight = 1f;

    // <singlelinechar>, <multilinepiece>: what a comment holds. ASCII includes '"' and '\', which strings
    // cannot hold unescaped. In /* */, a '*' is never followed by '/', so the comment does not end early.
    public float CommentAsciiWeight = 1f;
    public float CommentUnicodeWeight = 1f;
    public float CommentStarWeight = 1f;
    public float CommentSlashWeight = 1f;
    // A line break inside a /* */ comment.
    public float CommentLineBreakWeight = 1f;

    // <stars>: a run of '*' inside a /* */ comment, and the one before its closing '/'
    public float StarsSingleWeight = 1f;
    public float StarsMultipleWeight = 1f;

    // <lineend>: what ends a // comment (also used for line breaks inside /* */)
    public float LineEndNewlineWeight = 1f;
    public float LineEndCarriageReturnWeight = 1f;
    public float LineEndCrLfWeight = 1f;

    public static GeneratorConfig Default()
    {
        return new GeneratorConfig
        {
            MaxDepth = 63,
            RootObjectWeight = 10f,
            ObjectMembersWeight = 10f,
            MembersSingleWeight = 5f,
            ValueBooleanWeight = 0.7f,
            ValueArrayWeight = 0.5f,
            ValueObjectWeight = 0.2f,
            ValueNullWeight = 0.1f,
            ArrayEmptyWeight = 0.05f,
            ElementsSingleWeight = 0.2f,
            CharactersEmptyWeight = 0.5f,
            CharactersMultipleWeight = 35f,
            CharAsciiWeight = 10f,
            EscapeUnicodeWeight = 4f,
            FractionWeight = 0.3f,
            ExponentUpperWeight = 0.1f,
            ExponentLowerWeight = 0.1f,
            IntDigitWeight = 0.2f,
            IntNegativeDigitWeight = 0.2f,
            DigitsSingleWeight = 0.1f,
            // Half of the (now four) whitespace spots around each member stay empty.
            WsEmptyWeight = 5f,
            WsSingleWeight = 5f,
            WsCharNewlineWeight = 0.05f,
            WsCharCarriageReturnWeight = 0.05f,
            WsCharTabWeight = 0.05f,
        };
    }

    public static GeneratorConfig RandomConfig(int seed)
    {
        var rand = new Random(seed);
        var config = new GeneratorConfig();

        foreach (var field in typeof(GeneratorConfig).GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (field.FieldType == typeof(float))
                field.SetValue(config, rand.Next(1, 30) * 1f);

        }

        // Random configs should still only produce valid JSON.
        config.LoneSurrogateWeight = 0f;
        config.WsCommentWeight = 0f;
        config.RootEndsInLineCommentWeight = 0f;
        config.MembersSingleTrailingCommaWeight = 0f;
        config.ElementsSingleTrailingCommaWeight = 0f;

        return config;
    }
}
