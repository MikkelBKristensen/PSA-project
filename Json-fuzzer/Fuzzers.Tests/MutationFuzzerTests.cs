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
}
