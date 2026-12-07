using System.Diagnostics;
using System.Text.Json;
using Fuzzers.CLIRunner.Parser;
using Fuzzers.Config;
using Fuzzers.Grammar;

namespace Fuzzers.CLIRunner;

// Generates JSON for RunTime seconds and parses every document with System.Text.Json.
// The generator only produces valid JSON, so any document the parser throws on is a finding. It is saved to
// <OutDir>/failures together with the seed that regenerates it.
internal static class FuzzLoop
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(5);

    private static IParser GetParser(string argument) => argument.ToLowerInvariant() switch
    {
        "simd" => new SimdParser(),
        "newtonsoft" => new NewtonSoftParser(),
        _ => new SystemParser()
    };

    public static int Run(GeneratorConfig config, RunnerOptions runner, string[] args)
    {
        if (runner.RunTime <= 0) throw new ArgumentException("RunTime must be larger than 0 seconds.");

        var runTime = TimeSpan.FromSeconds(runner.RunTime);
        var runSeed = runner.Seed ?? Random.Shared.Next();
        // One seed per document instead of one Random for the whole run, so a single failing document can be
        // regenerated on its own: JsonAsData.GenerateJson(config, documentSeed).
        var documentSeeds = new Random(runSeed);
        var failureDir = Path.Combine(runner.OutDir, "failures");

        Console.WriteLine($"Generating JSON for {runTime.TotalSeconds:0.##} s (--Seed {runSeed}), parsing with System.Text.Json");

        long documents = 0, characters = 0, failures = 0;
        var clock = Stopwatch.StartNew();
        var nextProgress = ProgressInterval;

        while (clock.Elapsed < runTime)
        {
            var documentSeed = documentSeeds.Next();
            var json = JsonAsData.GenerateJson(config, documentSeed);
            documents++;
            characters += json.Length;

            try
            {
                var parser = GetParser(runner.Parser);
                Console.WriteLine($"Parsing with: {parser.GetType().Name}");
                var document = parser.Parse(json);
            }
            // Not just JsonException: any other exception type out of the parser is an even more interesting find.
            catch (Exception e)
            {
                failures++;
                SaveFailure(failureDir, documentSeed, json, e, args);
            }

            if (clock.Elapsed >= nextProgress)
            {
                Console.WriteLine($"  {clock.Elapsed.TotalSeconds,6:0} s  {documents,12:N0} documents  {failures:N0} failures");
                nextProgress += ProgressInterval;
            }
        }

        var seconds = clock.Elapsed.TotalSeconds;
        Console.WriteLine(
            $"Done: {documents:N0} documents ({characters / 1024.0 / 1024.0:N1} M characters) in {seconds:N1} s, " +
            $"{documents / seconds:N0} documents/s. {failures:N0} failed to parse.");

        if (failures == 0) return 0;

        Console.WriteLine($"Failing inputs: {Path.GetFullPath(failureDir)}");
        return 1;
    }

    private static void SaveFailure(string dir, int documentSeed, string json, Exception e, string[] args)
    {
        Directory.CreateDirectory(dir);
        // The timestamp keeps runs with different configs from overwriting each other's files for the same seed.
        var name = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd-HHmmss}-seed{documentSeed}");

        File.WriteAllText(name + ".json", json);
        File.WriteAllText(name + ".txt",
            $"{e.GetType().FullName}: {e.Message}\n\n" +
            $"Regenerate with JsonAsData.GenerateJson(config, {documentSeed}), config from these arguments:\n" +
            $"{string.Join(' ', args)}\n\n{e}\n");
    }
}
