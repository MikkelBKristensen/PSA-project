namespace Fuzzers.Fuzz;

public record FuzzerConfig()
{
    public required int Mutations = 10;
    // Half of the inserts and replacements are JSON fragments (MutationAlphabet.Fragments) instead of single characters.
    public required bool GenerateFatMutations = false;
    // The mutations to choose from. Null means all of them.
    public Fuzzes[]? Operations = null;

    public static FuzzerConfig Default() => new FuzzerConfig
    {
        Mutations = 10,
        GenerateFatMutations = false
    };

    public static readonly ISet<char> DestructiveChars = new HashSet<char>()
    {
        '{',
        '}',
        ':',
        '"'
    };
}
