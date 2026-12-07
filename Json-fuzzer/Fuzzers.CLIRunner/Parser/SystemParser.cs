using System.Text.Json;

namespace Fuzzers.CLIRunner.Parser;

public class SystemParser : IParser
{
    public object Parse(string input)
    {
        return JsonDocument.Parse(input);
    }
}
