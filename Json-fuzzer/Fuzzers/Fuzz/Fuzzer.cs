using System.Text;
using Fuzzers.Util;

namespace Fuzzers.Fuzz;

public class Fuzzer
{
    private FuzzerConfig Config { get; init; }
    private Random Random { get; init; }
    private ISet<char> IgnoredCharacters { get; init; }
    private ISet<int> Visisted { get; init; }

    public Fuzzer(FuzzerConfig config, ISet<char>? ignoredCharacters = null, int? seed = null)
    {
        IgnoredCharacters = ignoredCharacters ?? new HashSet<char>();
        Visisted = new HashSet<int>();
        Config = config;
        Random = seed is null ? Random.Shared : new Random(seed.Value);
    }

    public string Fuzz(string input)
    {
        for (int i = 0; i < Config.Mutations; i++)
        {
            if (Visisted.Count == input.Length)
            {
                return input;
            }

            var index = Random.Next(0, input.Length);

            if (IgnoredCharacters.Contains(input[index]))
            {
                Visisted.Add(index);

                i--;
                continue;
            }

            input = Mutate(input, index);
        }

        return input;
    }

    private string Mutate(string input, int start)
    {
        var mutators = Config.Operations ?? Enum.GetValues<Fuzzes>();
        var mutationIndex = Random.Next(0, mutators.Length);
        var mutation = mutators[mutationIndex];
        var generatedMutation = GenerateReplacement();

        return mutation switch
        {
            // Delete and Replace act on the single character at start, whatever the length of the replacement.
            Fuzzes.Delete => Delete(input, start, start + 1),
            Fuzzes.Insert => Insert(input, start, generatedMutation),
            Fuzzes.Replace => Replace(input, start, start + 1, generatedMutation),
            // TODO: Implement FullFlip and BitFlip
            // Fuzzes.Flip => Flip(input, start, true),
            // Fuzzes.BitFlip => Flip(input, start),
            _ => ""
        };
    }

    private string Flip(string input, int index, bool fullFlip = false)
    {
        var bytes = Encoding.UTF8.GetBytes(input[index].ToString());

        // TODO: Implement bitFlip
        if (!fullFlip)
        {
            var randByte = bytes[Random.Next(0, bytes.Length)];
            var bitIndex = (byte)(1 << Random.Next(0, 8));
            // return Encoding.UTF8.GetString(i);
        }

        for (int i = 0; i < bytes.Length; i++)
        {
            var value = bytes[i];
            bytes[i] = (byte)(value ^ value);
        }

        return Encoding.UTF8.GetString(bytes);
    }

    private string Delete(string input, int start, int end)
    {
        return Replace(input, start, end, "");
    }

    private string GenerateReplacement()
    {
        if (!Config.GenerateFatMutations)
        {
            var index = Random.Next(0, Alphabet.PlainCharacters.Length);

            return Alphabet.PlainCharacters[index];
        }

        return "jfaæsldjfnq";  // TODO do something real
    }

    private string Insert(string input, int index, string insert)
    {
        var beforeSpan = input.AsSpan()[..index];
        var afterSpan = input.AsSpan()[index..];

        return string.Concat(beforeSpan, insert, afterSpan);
    }

    private string Replace(string input, int start, int end, string replaceWith)
    {
        var beforeSpan = input.AsSpan()[..start];
        var afterSpan = input.AsSpan()[end..];

        return string.Concat(beforeSpan, replaceWith, afterSpan);
    }
}
