namespace Fuzzers.Fuzz;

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
            Fuzzes.Delete => Replace(input, index, ""),
            Fuzzes.Insert => input.Insert(index, GenerateReplacement()),
            Fuzzes.Replace => Replace(input, index, GenerateReplacement()),
            Fuzzes.Flip => Replace(input, index, ((char)~input[index]).ToString()),
            Fuzzes.BitFlip => Replace(input, index, ((char)(input[index] ^ (1 << Random.Next(16)))).ToString()),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown mutation"),
        };
    }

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
