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

    // \uE000 (private use) is not in MutationAlphabet, so a mutation can never write back the character it replaced.
    private const string Unmutatable = "\uE000\uE000\uE000\uE000\uE000";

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
        Assert.Equal(Unmutatable.Length, fuzzed.Count(c => c == '\uE000'));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Replace_ChangesExactlyOneCharacter(int seed)
    {
        var fuzzed = SingleOperationFuzzer(Fuzzes.Replace, seed).Fuzz(Unmutatable);

        Assert.Equal(Unmutatable.Length, TextLength(fuzzed));
        Assert.Equal(Unmutatable.Length - 1, fuzzed.Count(c => c == '\uE000'));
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
            Assert.Equal(Unmutatable.Length - 1, fuzzed.Count(c => c == '\uE000'));
        }
    }

    // The Fuzzer used to remember ignored positions across calls, so reusing one for several inputs could loop forever.
    [Fact]
    public void Fuzzer_Finishes_WhenReusedForManyInputs()
    {
        var fuzzer = new Fuzzer(FuzzerConfig.Default(), FuzzerConfig.DestructiveChars, seed: 1);
        string[] inputs = ["{\"a\":1}", "{:\"}", "{\"key\":\"value\",\"other\":[1,2,3]}", "", "a", "{}"];

        var run = Task.Run(() =>
        {
            for (var i = 0; i < 1000; i++) fuzzer.Fuzz(inputs[i % inputs.Length]);
        });

        Assert.True(run.Wait(TimeSpan.FromSeconds(10)), "Fuzz did not finish");
    }

    [Fact]
    public void Fuzzer_LeavesEmptyInputEmpty()
    {
        Assert.Equal("", SingleOperationFuzzer(Fuzzes.Insert, 1).Fuzz(""));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Flip_InvertsAllBitsOfOneCodeUnit(int seed)
    {
        const string input = "abcde";
        var fuzzed = SingleOperationFuzzer(Fuzzes.Flip, seed).Fuzz(input);

        Assert.Equal(input.Length, fuzzed.Length);
        var changed = Enumerable.Range(0, input.Length).Where(i => input[i] != fuzzed[i]).ToList();
        Assert.Single(changed);
        Assert.Equal((char)~input[changed[0]], fuzzed[changed[0]]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void BitFlip_ChangesExactlyOneBitOfOneCodeUnit(int seed)
    {
        const string input = "abcde";
        var fuzzed = SingleOperationFuzzer(Fuzzes.BitFlip, seed).Fuzz(input);

        Assert.Equal(input.Length, fuzzed.Length);
        var changed = Enumerable.Range(0, input.Length).Where(i => input[i] != fuzzed[i]).ToList();
        Assert.Single(changed);
        Assert.Equal(1, System.Numerics.BitOperations.PopCount((uint)(input[changed[0]] ^ fuzzed[changed[0]])));
    }

    // Breaking surrogate pairs is intended: deleting one half of an emoji leaves a lone surrogate.
    [Fact]
    public void Delete_CanLeaveALoneSurrogate()
    {
        var lone = false;
        for (var seed = 0; seed < 100 && !lone; seed++)
        {
            var fuzzed = SingleOperationFuzzer(Fuzzes.Delete, seed).Fuzz("\U0001F600");
            lone = fuzzed.Length == 1 && char.IsSurrogate(fuzzed[0]);
        }

        Assert.True(lone);
    }

    [Fact]
    public void Mutate_Throws_ForAnUnknownOperation()
    {
        var fuzzer = new Fuzzer(FuzzerConfig.Default() with { Mutations = 1, Operations = [(Fuzzes)99] }, seed: 1);

        Assert.Throws<ArgumentOutOfRangeException>(() => fuzzer.Fuzz("abc"));
    }

    [Fact]
    public void FatMutations_InsertJsonFragments()
    {
        var config = FuzzerConfig.Default() with { Mutations = 1, Operations = [Fuzzes.Insert], GenerateFatMutations = true };
        var fragments = 0;
        for (var seed = 0; seed < 200; seed++)
        {
            var fuzzed = new Fuzzer(config, seed: seed).Fuzz(Unmutatable);
            var inserted = fuzzed.Replace("\uE000", "");
            if (MutationAlphabet.Fragments.Contains(inserted) && !MutationAlphabet.Characters.Contains(inserted)) fragments++;
        }

        // Half of the inserts should be fragments; allow for chance.
        Assert.InRange(fragments, 50, 150);
    }
}
