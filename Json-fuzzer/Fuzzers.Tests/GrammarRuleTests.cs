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
}
