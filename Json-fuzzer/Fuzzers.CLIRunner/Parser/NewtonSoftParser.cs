using Newtonsoft.Json.Linq;

namespace Fuzzers.CLIRunner.Parser;

public class NewtonSoftParser : IParser
{
    public object Parse(string input)
    {
        return JToken.Parse(input);
    }

}
