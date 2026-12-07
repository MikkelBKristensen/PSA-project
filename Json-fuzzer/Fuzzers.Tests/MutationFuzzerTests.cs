using Fuzzers.Fuzz;
using Xunit.Abstractions;

namespace Fuzzers.Tests;

public class MutationFuzzerTests(ITestOutputHelper outputHelper)
{
    private static FuzzerConfig config => new()
    {
        Mutations = 5,
        GenerateFatMutations = false
    };

    private Fuzzer _fuzzer = new(config);

    [Fact]
    public void FuzzString_FuzzesAStringLol()
    {
        const string input = "Hello World";
        var fuzzedString = _fuzzer.Fuzz(input);

        outputHelper.WriteLine(fuzzedString);
        Assert.NotEmpty(fuzzedString);
        Assert.NotEqual(input, fuzzedString);
    }

    [Fact]
    public void Fuzzer_Finishes_WhenNoFuzzableChars()
    {
        FuzzerConfig config = FuzzerConfig.Default();
        ISet<char> ignoredChars = FuzzerConfig.DestructiveChars;
        Fuzzer fuzzer = new Fuzzer(config, ignoredChars);
        string toKeep = "{:\"}";
        string toFuzz = "{:\"}";

        //When
        toFuzz = fuzzer.Fuzz(toFuzz);

        //Then
        Assert.Equal(toKeep, toFuzz);
    }

    [Fact]
    public void Fuzzer_FuzzesSingleChar_WhenAllOtherCharsDestructive()
    {
        FuzzerConfig config = FuzzerConfig.Default() with
        {
            Mutations = 1
        };

        ISet<char> ignoredChars = FuzzerConfig.DestructiveChars;
        Fuzzer fuzzer = new Fuzzer(config, ignoredChars);
        string toKeep = "{:\"a}";
        string toFuzz = "{:\"a}";

        //When
        toFuzz = fuzzer.Fuzz(toFuzz);

        //Then
        Assert.NotEqual(toKeep, toFuzz);
    }

    [Fact]
    public void Fuzzer_FuzzesSingleCharAndFinishes_WhenAllOtherCharsDestructiveAndMutation100()
    {
        FuzzerConfig config = FuzzerConfig.Default() with
        {
            Mutations = 100
        };

        ISet<char> ignoredChars = FuzzerConfig.DestructiveChars;
        Fuzzer fuzzer = new Fuzzer(config, ignoredChars);
        string toKeep = "{:\"a}";
        string toFuzz = "{:\"a}";

        //When
        toFuzz = fuzzer.Fuzz(toFuzz);

        //Then
        Assert.NotEqual(toKeep, toFuzz);
    }

    // \u0001 is not in Alphabet.PlainCharacters, so a mutation can never write back the character it replaced.
    private const string Unmutatable = "\u0001\u0001\u0001\u0001\u0001";

    // Counts user-perceived characters, so an emoji like 😀 (two UTF-16 code units) counts as one.
    private static int TextLength(string s) => new System.Globalization.StringInfo(s).LengthInTextElements;

    private static Fuzzer SingleOperationFuzzer(Fuzzes operation, int seed) => new(
        FuzzerConfig.Default() with { Mutations = 1, Operations = [operation] },
        seed: seed);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Delete_RemovesOneCharacter(int seed)
    {
        var fuzzed = SingleOperationFuzzer(Fuzzes.Delete, seed).Fuzz(Unmutatable);

        Assert.Equal(Unmutatable.Length - 1, TextLength(fuzzed));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Insert_AddsOneCharacterAndKeepsTheRest(int seed)
    {
        var fuzzed = SingleOperationFuzzer(Fuzzes.Insert, seed).Fuzz(Unmutatable);

        Assert.Equal(Unmutatable.Length + 1, TextLength(fuzzed));
        Assert.Equal(Unmutatable.Length, fuzzed.Count(c => c == '\u0001'));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Replace_ChangesExactlyOneCharacter(int seed)
    {
        var fuzzed = SingleOperationFuzzer(Fuzzes.Replace, seed).Fuzz(Unmutatable);

        Assert.Equal(Unmutatable.Length, TextLength(fuzzed));
        Assert.Equal(Unmutatable.Length - 1, fuzzed.Count(c => c == '\u0001'));
    }

    // Enough seeds that some replacements are two code units long (the emoji in Alphabet.PlainCharacters),
    // including at the last position, where replacing two code units used to run past the end of the input.
    [Fact]
    public void Replace_ChangesExactlyOneCharacter_ForManySeeds()
    {
        for (var seed = 0; seed < 1000; seed++)
        {
            var fuzzed = SingleOperationFuzzer(Fuzzes.Replace, seed).Fuzz(Unmutatable);

            Assert.Equal(Unmutatable.Length, TextLength(fuzzed));
            Assert.Equal(Unmutatable.Length - 1, fuzzed.Count(c => c == '\u0001'));
        }
    }
}
