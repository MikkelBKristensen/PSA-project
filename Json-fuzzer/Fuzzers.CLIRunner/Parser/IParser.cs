namespace Fuzzers.CLIRunner.Parser;

public interface IParser<TJsonDocument>
{
    TJsonDocument Parse(string input);
    //string Serialize(object json);
    //object Deserialize(TJsonDocument json);
}
