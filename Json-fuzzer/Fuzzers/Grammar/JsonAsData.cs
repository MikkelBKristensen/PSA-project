using System.Collections.Concurrent;
using Fuzzers.Collections;
using Fuzzers.Config;
using Fuzzers.Util;
using Microsoft.Extensions.Primitives;

namespace Fuzzers.Grammar;

public static class JsonAsData
{
    private static string Expand(
            string startSymbol,
            int maxDepth,
            int maxWidth,
            Random rand,
            GeneratorConfig config)
    {
        if (_containers.Contains(startSymbol))
        {
            maxDepth--;
            maxWidth = config.MaxWidth;
        }
        else if (_widthElements.Contains(startSymbol))
        {
            maxWidth--;
        }

        if (_generated.TryGetValue(startSymbol, out var generate))
        {
            return generate(rand);
        }

        var effective = config;

        if (maxDepth <= 0)
        {
            effective = effective with { ValueObjectWeight = 0, ValueArrayWeight = 0 };
        }
        if (maxWidth <= 0)
        {
            effective = effective with { ElementsMultipleWeight = 0, MembersMultipleWeight = 0 };
        }

        var grammar = _grammarCache.GetOrAdd(effective, Grammar);

        var options = grammar[startSymbol];
        var productions = options.RandomElementByWeight(option => option.Weight, rand).Production;

        if (_terminals.Contains(startSymbol))
        {
            return productions[0];
        }

        var production = string.Empty;

        foreach (var option in productions)
        {
            if (IsProduction(option))
            {
                // TODO: Implement mutatedTerminals
                production += Expand(option, maxDepth, maxWidth, rand, config);
            }
            else
            {
                production += option;
            }
        }
        return production;
    }

    private static bool IsProduction(string s)
    {
        return s.StartsWith('<');
    }

    public static string GenerateJson(
            GeneratorConfig config,
            int? seed = null)
    {
        return GenerateFrom("<json>", config, seed);
    }

    // Expands any symbol of the grammar, e.g. "<number>", so a single rule can be tested on its own.
    public static string GenerateFrom(
            string startSymbol,
            GeneratorConfig config,
            int? seed = null)
    {
        if (config.MaxDepth <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(config), "MaxDepth must larger than 0");
        }

        if (config.MaxWidth <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(config), "MaxWidth must larger than 0");
        }

        var rand = seed != null ? new Random(seed.Value) : new Random();

        return Expand(startSymbol, config.MaxDepth, config.MaxWidth, rand, config);
    }

    private static readonly List<string> _terminals =
    [
        "<zero>", "<wschar>", "<onenine>", "<char>", "<commentchar>"
    ];
    private static readonly HashSet<string> _widthElements = new HashSet<string>
    {
         "<members>",
         "<elements>"
    };

    private static readonly HashSet<string> _containers = new HashSet<string>
    {
        "<object>",
        "<array>"
    };

    private static readonly ConcurrentDictionary<GeneratorConfig,
        Dictionary<string, List<(string[] Production, float Weight)>>> _grammarCache = new();

    // Terminals with too many alternatives to list in the grammar, generated in code instead.
    private static readonly Dictionary<string, Func<Random, string>> _generated = new()
    {
        { "<unicodeChar>", RandomNonAsciiCodePoint },
        { "<bmpCodeUnit>", rand => Hex4(RandomBmpCodeUnit(rand), rand) },
        { "<highSurrogate>", rand => Hex4(rand.Next(0xD800, 0xDC00), rand) },
        { "<lowSurrogate>", rand => Hex4(rand.Next(0xDC00, 0xE000), rand) },
        { "<loneSurrogate>", rand => Hex4(rand.Next(0xD800, 0xE000), rand) },
        { "<commentunicodechar>", RandomCommentCodePoint },
    };

    // Picks the UTF-8 length (2, 3 or 4 bytes) first, so the long ones are not drowned out by the
    // supplementary planes. Surrogates are not code points on their own and are skipped.
    private static string RandomNonAsciiCodePoint(Random rand)
    {
        var codePoint = rand.Next(3) switch
        {
            0 => rand.Next(0x80, 0x800),
            1 => RandomNonSurrogate(0x800, 0x10000, rand),
            _ => rand.Next(0x10000, 0x110000),
        };
        return char.ConvertFromUtf32(codePoint);
    }

    // System.Text.Json rejects U+2028 and U+2029 (line and paragraph separator) inside a // comment, so comments
    // get every other non-ASCII code point.
    private static string RandomCommentCodePoint(Random rand)
    {
        while (true)
        {
            var c = RandomNonAsciiCodePoint(rand);
            if (c is not ("\u2028" or "\u2029")) return c;
        }
    }

    // Same idea for \uXXXX escapes: ASCII, 2-byte and 3-byte ranges equally often.
    private static int RandomBmpCodeUnit(Random rand) => rand.Next(3) switch
    {
        0 => rand.Next(0x0, 0x80),
        1 => rand.Next(0x80, 0x800),
        _ => RandomNonSurrogate(0x800, 0x10000, rand),
    };

    private static int RandomNonSurrogate(int min, int max, Random rand)
    {
        const int surrogates = 0xE000 - 0xD800;
        var value = rand.Next(min, max - surrogates);
        return value >= 0xD800 ? value + surrogates : value;
    }

    // Hex digits in random case, since both are valid.
    private static string Hex4(int value, Random rand)
    {
        var hex = value.ToString("X4").ToCharArray();
        for (var i = 0; i < hex.Length; i++)
        {
            if (rand.Next(2) == 0) hex[i] = char.ToLowerInvariant(hex[i]);
        }
        return new string(hex);
    }

    private static Dictionary<string, List<(string[] Production, float Weight)>> Grammar(GeneratorConfig config) => new()
    {
        // The spec's root is any <element>; the object branch lets configs keep the root an object.
        { "<json>", [
            (["<ws>", "<object>", "<ws>"], config.RootObjectWeight),
            (["<element>"], config.RootAnyValueWeight),
            // A // comment may also end the input instead of a line break.
            (["<element>", "//", "<singlelinecontent>"], config.RootEndsInLineCommentWeight),
        ]},
        { "<object>", [
            (["{", "<members>", "}"], config.ObjectMembersWeight),
            (["{", "<ws>", "}"], config.ObjectEmptyWeight),
        ]},
        { "<members>", [
            (["<member>"], config.MembersSingleWeight),
            (["<member>", ","], config.MembersSingleTrailingCommaWeight),
            (["<member>", ",", "<members>"], config.MembersMultipleWeight),
        ]},
        { "<member>", [
            // System.Text.Json rejects a comment between a property name and its colon (in both Skip and Allow
            // mode), so that spot only gets plain whitespace.
            (["<ws>", "<string>", "<wsnocomment>", ":", "<element>"], 1f),
        ]},
        { "<value>", [
            (["<string>"], config.ValueStringWeight),
            (["<number>"], config.ValueNumberWeight),
            (["<boolean>"], config.ValueBooleanWeight),
            (["<array>"], config.ValueArrayWeight),
            (["<object>"], config.ValueObjectWeight),
            (["null"], config.ValueNullWeight),
        ]},
        { "<array>", [
            (["[", "<ws>", "]"], config.ArrayEmptyWeight),
            (["[", "<elements>", "]"], config.ArrayElementsWeight),
        ]},
        { "<elements>", [
            (["<element>"], config.ElementsSingleWeight),
            (["<element>", ","], config.ElementsSingleTrailingCommaWeight),
            (["<element>", ",", "<elements>"], config.ElementsMultipleWeight),
        ]},
        { "<element>", [
            (["<ws>", "<value>", "<ws>"], 1f),
        ]},
        { "<string>", [
            (["\"", "<characters>", "\""], 1f),
        ]},
        { "<characters>", [
            ([], config.CharactersEmptyWeight),
            (["<character>"], config.CharactersSingleWeight),
            (["<character>", "<characters>"], config.CharactersMultipleWeight),
        ]},
        { "<character>", [
            (["<char>"], config.CharAsciiWeight),
            (["<unicodeChar>"], config.CharUnicodeWeight),
            (["\\", "<escape>"], config.CharEscapeWeight),
        ]},
        { "<escape>", [
            .. new[] { "\"", "\\", "/", "b", "f", "n", "r", "t" }.Select(e => (new[] { e }, config.EscapeSimpleWeight)),
            (["u", "<unicodeEscape>"], config.EscapeUnicodeWeight),
        ]},
        { "<unicodeEscape>", [
            (["<bmpCodeUnit>"], config.UnicodeEscapeBmpWeight),
            (["<highSurrogate>", "\\u", "<lowSurrogate>"], config.UnicodeEscapeSurrogatePairWeight),
            (["<loneSurrogate>"], config.LoneSurrogateWeight),
        ]},
        { "<char>", [
            .. Alphabet.PlainCharacters.Select(c => (new[] { c }, config.CharWeight)),
        ]},
        { "<number>", [
            (["<int>", "<fraction>", "<exponent>"], 1f),
        ]},
        { "<fraction>", [
            ([], config.FractionEmptyWeight),
            ([".", "<digits>"], config.FractionWeight),
        ]},
        { "<exponent>", [
            ([], config.ExponentEmptyWeight),
            (["E", "<sign>", "<digits>"], config.ExponentUpperWeight),
            (["e", "<sign>", "<digits>"], config.ExponentLowerWeight),
        ]},
        { "<sign>", [
            ([], config.SignEmptyWeight),
            (["+"], config.SignPlusWeight),
            (["-"], config.SignMinusWeight),
        ]},
        { "<int>", [
            (["<digit>"], config.IntDigitWeight),
            (["-", "<digit>"], config.IntNegativeDigitWeight),
            (["-", "<onenine>", "<digits>"], config.IntNegativeDigitsWeight),
            (["<onenine>", "<digits>"], config.IntDigitsWeight),
        ]},
        { "<digits>", [
            (["<digit>"], config.DigitsSingleWeight),
            (["<digit>", "<digits>"], config.DigitsMultipleWeight),
        ]},
        { "<digit>", [
            (["<zero>"], config.DigitZeroWeight),
            (["<onenine>"], config.DigitOneNineWeight),
        ]},
        { "<zero>", [
            (["0"], 1f),
        ]},
        { "<onenine>", [
            .. "123456789".Select(d => (new[] { d.ToString() }, config.OneNineWeight)),
        ]},
        { "<boolean>", [
            (["true"], config.BooleanTrueWeight),
            (["false"], config.BooleanFalseWeight),
        ]},
        { "<ws>", [
            ([], config.WsEmptyWeight),
            (["<wschar>"], config.WsSingleWeight),
            (["<wschar>", "<ws>"], config.WsMultipleWeight),
            // Comments are not JSON; parsers accept them as an extension (JsonCommentHandling.Skip/Allow).
            (["<comment>", "<ws>"], config.WsCommentWeight),
        ]},
        { "<wsnocomment>", [
            ([], config.WsEmptyWeight),
            (["<wschar>"], config.WsSingleWeight),
            (["<wschar>", "<wsnocomment>"], config.WsMultipleWeight),
        ]},
        { "<wschar>", [
            ([" "], config.WsCharSpaceWeight),
            (["\n"], config.WsCharNewlineWeight),
            (["\r"], config.WsCharCarriageReturnWeight),
            (["\t"], config.WsCharTabWeight),
        ]},
        { "<comment>", [
            (["<singlelinecomment>"], config.SingleLineCommentWeight),
            (["<multilinecomment>"], config.MultiLineCommentWeight),
        ]},

        // "//" up to the end of the line: \n, \r or \r\n.
        { "<singlelinecomment>", [
            (["//", "<singlelinecontent>", "<lineend>"], 1f),
        ]},
        { "<singlelinecontent>", [
            ([], config.EmptyCommentContentWeight),
            (["<singlelinechar>"], config.SingleCommentContentWeight),
            (["<singlelinechar>", "<singlelinecontent>"], config.MultiCommentContentWeight),
        ]},
        // Anything but a line break. '*' and '/' mean nothing special here.
        { "<singlelinechar>", [
            (["<commentchar>"], config.CommentAsciiWeight),
            (["<commentunicodechar>"], config.CommentUnicodeWeight),
            (["*"], config.CommentStarWeight),
            (["/"], config.CommentSlashWeight),
        ]},
        { "<lineend>", [
            (["\n"], config.LineEndNewlineWeight),
            (["\r"], config.LineEndCarriageReturnWeight),
            (["\r\n"], config.LineEndCrLfWeight),
        ]},

        // "/*" up to the first "*/". The content is pieces that can never form "*/": a character that is not '*',
        // or a run of '*' followed by a character that is neither '*' nor '/'. The comment then ends in a run of '*'
        // and a '/', so "/**/", "/***/" and "/*/*/" all come up.
        { "<multilinecomment>", [
            (["/*", "<multilinecontent>", "<stars>", "/"], 1f),
        ]},
        { "<multilinecontent>", [
            ([], config.EmptyCommentContentWeight),
            (["<multilinepiece>"], config.SingleCommentContentWeight),
            (["<multilinepiece>", "<multilinecontent>"], config.MultiCommentContentWeight),
        ]},
        { "<multilinepiece>", [
            (["<multilinecharnostar>"], 1f),
            (["<stars>", "<multilinecharnostarnoslash>"], config.CommentStarWeight),
        ]},
        { "<multilinecharnostar>", [
            (["<multilinecharnostarnoslash>"], 1f),
            (["/"], config.CommentSlashWeight),
        ]},
        { "<multilinecharnostarnoslash>", [
            (["<commentchar>"], config.CommentAsciiWeight),
            (["<commentunicodechar>"], config.CommentUnicodeWeight),
            (["<lineend>"], config.CommentLineBreakWeight),
        ]},
        { "<stars>", [
            (["*"], config.StarsSingleWeight),
            (["*", "<stars>"], config.StarsMultipleWeight),
        ]},

        // ASCII in comments: everything printable but '*' and '/' (which the rules above place), including the '"'
        // and '\\' that strings cannot hold unescaped, plus tab.
        { "<commentchar>", [
            .. Alphabet.PlainCharacters.Where(c => c.Length == 1 && c[0] < 0x80 && c is not ("*" or "/"))
                .Append("\"").Append("\\").Append("\t")
                .Select(c => (new[] { c }, 1f)),
        ]},
    };
}

