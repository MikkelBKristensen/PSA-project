using SimdJson;

namespace Fuzzers.CLIRunner.Parser;

public class SimdParser : IParser<JsonDocument>
{
    private SimdJsonParser _parser = new();

    public JsonDocument Parse(string input)
    {
        return _parser.Parse(input);
    }
}
