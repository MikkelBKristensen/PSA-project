using Newtonsoft.Json.Linq;

namespace Fuzzers.CLIRunner.Parser;

public class NewtonSoftParser : IParser<JToken>
{
    public JToken Parse(string input)
    {
        return JToken.Parse(input);
    }

}
