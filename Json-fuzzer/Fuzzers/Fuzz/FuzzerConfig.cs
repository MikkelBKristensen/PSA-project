namespace Fuzzers.Fuzz;

public record FuzzerConfig()
{
    public required int Mutations = 10;
    public required bool GenerateFatMutations = false;

    // Null = all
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
