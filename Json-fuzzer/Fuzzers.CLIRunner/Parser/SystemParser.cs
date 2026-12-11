using System.Text.Json;

namespace Fuzzers.CLIRunner.Parser;

// Comments: Disallow or Skip (JsonDocument does not support Allow). Trailing commas: allowed or not.
public class SystemParser(JsonDocumentOptions options = default) : IParser
{
    public object Parse(string input)
    {
        return JsonDocument.Parse(input, options);
    }
}
