namespace Fuzzers.Fuzz;

// Mutates text one UTF-16 code unit at a time. That deliberately includes breaking characters apart: a mutation can
// delete or replace one half of a surrogate pair, insert a lone surrogate, or flip bits of a code unit into the
// surrogate range. The result is then not valid Unicode, which is one of the things a parser has to cope with.
public class Fuzzer
{
    private FuzzerConfig Config { get; init; }
    private Random Random { get; init; }
    private ISet<char> IgnoredCharacters { get; init; }

    public Fuzzer(FuzzerConfig config, ISet<char>? ignoredCharacters = null, int? seed = null)
    {
        IgnoredCharacters = ignoredCharacters ?? new HashSet<char>();
        Config = config;
        Random = seed is null ? Random.Shared : new Random(seed.Value);
    }

    public string Fuzz(string input)
    {
        for (var i = 0; i < Config.Mutations; i++)
        {
            // Recomputed for every mutation: each one can shift the positions after it, and can add or remove
            // ignored characters. When nothing is left to mutate, stop early.
            var positions = MutablePositions(input);
            if (positions.Count == 0) return input;

            input = Mutate(input, positions[Random.Next(positions.Count)]);
        }

        return input;
    }

    private List<int> MutablePositions(string input)
    {
        var positions = new List<int>(input.Length);
        for (var i = 0; i < input.Length; i++)
        {
            if (!IgnoredCharacters.Contains(input[i])) positions.Add(i);
        }
        return positions;
    }

    private string Mutate(string input, int index)
    {
        var operations = Config.Operations ?? Enum.GetValues<Fuzzes>();
        var operation = operations[Random.Next(operations.Length)];

        return operation switch
        {
            // Delete, Replace and the flips act on the single code unit at index, whatever the length of a
            // replacement. Insert puts the new text in front of it.
            Fuzzes.Delete => Replace(input, index, ""),
            Fuzzes.Insert => input.Insert(index, GenerateReplacement()),
            Fuzzes.Replace => Replace(input, index, GenerateReplacement()),
            // All 16 bits of the code unit, e.g. 'a' (0x0061) becomes 0xFF9E.
            Fuzzes.Flip => Replace(input, index, ((char)~input[index]).ToString()),
            // One of its 16 bits. The low 7 keep ASCII ASCII ('"' becomes '#', '{' becomes 's'); the high ones
            // move it elsewhere in the BMP, sometimes into the surrogate range.
            Fuzzes.BitFlip => Replace(input, index, ((char)(input[index] ^ (1 << Random.Next(16)))).ToString()),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown mutation"),
        };
    }

    // A single character, or with GenerateFatMutations half of the time a whole JSON fragment.
    private string GenerateReplacement()
    {
        if (Config.GenerateFatMutations && Random.Next(2) == 0)
        {
            return MutationAlphabet.Fragments[Random.Next(MutationAlphabet.Fragments.Length)];
        }

        return MutationAlphabet.Characters[Random.Next(MutationAlphabet.Characters.Length)];
    }

    private static string Replace(string input, int index, string replaceWith) =>
        string.Concat(input.AsSpan(0, index), replaceWith, input.AsSpan(index + 1));
}
