using System.Text.Json;
using System.Text.RegularExpressions;
using Fuzzers.Config;
using Fuzzers.Grammar;

namespace Fuzzers.Tests;

// Tests single rules of the grammar by expanding them directly.
public class GrammarRuleTests
{
    private const int _seed = 87686338;
    private const int _samples = 5000;

    private static IEnumerable<string> Generate(string symbol, GeneratorConfig config) =>
        Enumerable.Range(0, _samples).Select(i => JsonAsData.GenerateFrom(symbol, config, _seed + i));

    [Fact]
    public void Int_MatchesSpec_AndCanContainInnerZeros()
    {
        var ints = Generate("<int>", new GeneratorConfig()).ToList();

        Assert.All(ints, i => Assert.Matches(@"^-?(0|[1-9][0-9]*)$", i));
        Assert.Contains(ints, i => Regex.IsMatch(i, @"[1-9][0-9]*0[0-9]"));
    }

    [Fact]
    public void Number_MatchesSpec_AndUsesFractionAndExponent()
    {
        var numbers = Generate("<number>", new GeneratorConfig()).ToList();

        Assert.All(numbers, n =>
        {
            Assert.Matches(@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?$", n);
            Assert.Equal(JsonValueKind.Number, JsonDocument.Parse(n).RootElement.ValueKind);
        });
        Assert.Contains(numbers, n => n.Contains('.'));
        Assert.Contains(numbers, n => n.Contains('E'));
        Assert.Contains(numbers, n => n.Contains('e'));
        Assert.Contains(numbers, n => Regex.IsMatch(n, "[eE][0-9]"));
        Assert.Contains(numbers, n => Regex.IsMatch(n, "[eE][+]"));
        Assert.Contains(numbers, n => Regex.IsMatch(n, "[eE][-]"));
        Assert.Contains(numbers, n => !Regex.IsMatch(n, "[.eE]"));
    }

    [Fact]
    public void String_IsValid_AndCoversEscapesAndUnicode()
    {
        var strings = Generate("<string>", new GeneratorConfig()).ToList();
        var values = strings.Select(s => JsonDocument.Parse(s).RootElement.GetString()!).ToList();

        Assert.Contains("\"\"", strings);
        foreach (var escape in new[] { "\\\"", "\\\\", "\\/", "\\b", "\\f", "\\n", "\\r", "\\t", "\\u" })
        {
            Assert.Contains(strings, s => s.Contains(escape));
        }
        Assert.Contains(strings, s => Regex.IsMatch(s, @"\\u[dD][89abAB][0-9a-fA-F]{2}\\u[dD][c-fC-F][0-9a-fA-F]{2}"));
        Assert.Contains(values, v => v.Any(c => c is >= '\u0080' and < 'ࠀ'));
        Assert.Contains(values, v => v.Any(c => c >= 'ࠀ' && !char.IsSurrogate(c)));
        Assert.Contains(values, v => v.Any(char.IsHighSurrogate));
    }

    [Fact]
    public void String_HasNoLoneSurrogates_ByDefault()
    {
        var values = Generate("<string>", new GeneratorConfig())
            .Select(s => JsonDocument.Parse(s).RootElement.GetString()!);

        Assert.All(values, v =>
        {
            for (var i = 0; i < v.Length; i++)
            {
                if (char.IsHighSurrogate(v[i]) && i + 1 < v.Length && char.IsLowSurrogate(v[i + 1])) i++;
                else Assert.False(char.IsSurrogate(v[i]), $"Lone surrogate at {i}");
            }
        });
    }

    [Fact]
    public void Object_HasWhitespaceInEverySpotTheSpecAllows()
    {
        var config = new GeneratorConfig { MaxDepth = 1 };
        var objects = Generate("<object>", config).ToList();

        Assert.All(objects, o => JsonDocument.Parse(o));
        Assert.Contains(objects, o => Regex.IsMatch(o, @"^\{\s+""")); // before the first key
        Assert.Contains(objects, o => Regex.IsMatch(o, @",\s+""")); // before a later key
        Assert.Contains(objects, o => Regex.IsMatch(o, @"""\s+:")); // after a key
        Assert.Contains(objects, o => Regex.IsMatch(o, @":\s")); // before a value
        Assert.Contains(objects, o => Regex.IsMatch(o, @"[^\s,{]\s+,")); // after a value, before a comma
        Assert.Contains(objects, o => Regex.IsMatch(o, @"[^\s{]\s+\}$")); // after the last value
        foreach (var ws in new[] { " ", "\n", "\r", "\t" })
        {
            Assert.Contains(objects, o => o.Contains(ws));
        }
    }

    [Fact]
    public void Root_CanBeAnyValue_WithSurroundingWhitespace()
    {
        var documents = Generate("<json>", new GeneratorConfig { MaxDepth = 2 }).ToList();
        var kinds = documents.Select(d => JsonDocument.Parse(d).RootElement.ValueKind).ToHashSet();

        Assert.Equal(Enum.GetValues<JsonValueKind>().Except([JsonValueKind.Undefined]).ToHashSet(), kinds);
        Assert.Contains(documents, d => char.IsWhiteSpace(d[0]));
        Assert.Contains(documents, d => char.IsWhiteSpace(d[^1]));
    }

    [Fact]
    public void Root_IsAlwaysObject_WithoutAnyValueWeight()
    {
        var config = new GeneratorConfig { MaxDepth = 2, RootAnyValueWeight = 0 };

        Assert.All(Generate("<json>", config),
            d => Assert.Equal(JsonValueKind.Object, JsonDocument.Parse(d).RootElement.ValueKind));
    }

    [Fact]
    public void LoneSurrogateWeight_ProducesLoneSurrogateEscapes()
    {
        var config = new GeneratorConfig
        {
            CharAsciiWeight = 0, CharUnicodeWeight = 0, EscapeSimpleWeight = 0,
            UnicodeEscapeBmpWeight = 0, UnicodeEscapeSurrogatePairWeight = 0, LoneSurrogateWeight = 1,
            CharactersEmptyWeight = 0, CharactersMultipleWeight = 0,
        };

        Assert.All(Generate("<string>", config), s => Assert.Matches(@"^""\\u[dD][89a-fA-F][0-9a-fA-F]{2}""$", s));
    }
}
