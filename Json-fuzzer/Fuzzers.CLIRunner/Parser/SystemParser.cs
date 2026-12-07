using System.Text.Json;

namespace Fuzzers.CLIRunner.Parser;

public class SystemParser : IParser<JsonDocument>
{
    public JsonDocument Parse(string input)
    {
        return JsonDocument.Parse(input);
    }
}
