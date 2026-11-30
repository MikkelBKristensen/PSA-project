using Fuzzers.Collections;
using Fuzzers.Config;
using Fuzzers.Util;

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

        var effective = config;

        if (maxDepth <= 0)
        {
            effective = effective with { ValueObjectWeight = 0, ValueArrayWeight = 0 };
        }
        if (maxWidth <= 0)
        {
            effective = effective with { ElementsMultipleWeight = 0, MembersMultipleWeight = 0 };
        }

        var options = Grammar(effective)[startSymbol];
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
        return GenerateFrom("<object>", config, seed);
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
        "<zero>", "<wschar>", "<onenine>", "<char>"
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


    private static Dictionary<string, List<(string[] Production, float Weight)>> Grammar(GeneratorConfig config) => new()
    {
        { "<object>", [
            (["{", "<members>", "}"], config.ObjectMembersWeight),
            (["{", "<ws>", "}"], config.ObjectEmptyWeight),
        ]},
        { "<members>", [
            (["<keyValue>"], config.MembersSingleWeight),
            (["<keyValue>", ",", "<ws>", "<members>"], config.MembersMultipleWeight),
        ]},
        { "<keyValue>", [
            (["<string>", "<ws>", ":", "<ws>", "<value>"], 1f),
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
            (["<element>", ",", "<elements>"], config.ElementsMultipleWeight),
        ]},
        { "<element>", [
            (["<ws>", "<value>", "<ws>"], 1f),
        ]},
        { "<string>", [
            (["\"", "<characters>", "\""], 1f),
        ]},
        { "<characters>", [
            (["<char>"], config.CharactersSingleWeight),
            (["<char>", "<characters>"], config.CharactersMultipleWeight),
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
        ]},
        { "<wschar>", [
            ([""], config.WsCharEmptyWeight),
            ([" "], config.WsCharSpaceWeight),
            (["\n"], config.WsCharNewlineWeight),
            (["\t"], config.WsCharTabWeight),
        ]},
    };
}
