using SimdJson;

namespace Fuzzers.CLIRunner.Parser;

public class SimdParser : IParser
{
    private SimdJsonParser _parser = new();

    public object Parse(string input)
    {
        return _parser.Parse(input);
    }
}
