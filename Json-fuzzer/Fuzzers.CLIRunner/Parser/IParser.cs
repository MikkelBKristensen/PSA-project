namespace Fuzzers.CLIRunner.Parser;

public interface IParser
{
    object Parse(string input);
    //string Serialize(object json);
    //object Deserialize(TJsonDocument json);
}
