using Newtonsoft.Json.Linq;

namespace Fuzzers.CLIRunner.Parser;

// Comments: Ignore (default) or Load. Trailing commas are always accepted; Newtonsoft has no setting for them.
public class NewtonSoftParser(JsonLoadSettings? settings = null) : IParser
{
    public object Parse(string input)
    {
        return JToken.Parse(input, settings);
    }
}
