# PSA-project

## Findings

- When generating JSON, we sometime had key collisions on shorter JSON, where a key had already been defined. Should we try to mitigate this?

- Before properly implementing depth, we would have instances of tests never terminating, since it spent so much time generating what would probably end up being nearly infinite objects.
  **Fixed by stopping generation of the depth producing production <object>**

## Ideas

Set null as key during mutation

## AI Usage

AI was used to generate the scripts used for running tests with code coverage metrics.
It was also used to generate parts of the Runner, to a large extent the ParserExercises.cs, CoverageRunner and smaller parts of Program.cs

## Commonly used commands

Running the fuzzer

```sh
dotnet run --project Fuzzers.CLIRunner -c Release -- --RunTime 120 --Coverage --CoverageExclude "[System.Text.Json]System.Text.Json.Nodes.*;[System.Text.Json]System.Text.Json.Serialization*;[System.Text.Json]System.Text.Json.JsonSerializer*;[System.Text.Json]System.Text.Json.UTF8JsonWriter"
```

Running with generation of trailing comma and comments

```
dotnet run --project Fuzzers.CLIRunner -c Release -- --MaxDepth 70 --RunTime 120 --Coverage --WsCommentWeight 1 --RootEndsInLineCommentWeight 0.3 --MembersSingleTrailingCommaWeight 0.001 --ElementsSingleTrailingCommaWeight 0.001 --CoverageExclude "[System.Text.Json]System.Text.Json.Nodes.*;[System.Text.Json]System.Text.Json.Serialization*;[System.Text.Json]System.Text.Json.JsonSerializer*;[System.Text.Json]System.Text.Json.UTF8JsonWriter"
```

Comparing the bare parsing (tokenizer) coverage of System.Text.Json and Newtonsoft

```sh
dotnet run --project Fuzzers.CLIRunner -c Release -- --Parser System --Bare --Mode Grammar --RunTime 120 --Coverage --ClassFilters "+System.Text.Json.Utf8JsonReader*;+System.Text.Json.JsonReaderHelper*;+System.Text.Json.BitStack;+System.Text.Json.JsonReaderState"

dotnet run --project Fuzzers.CLIRunner -c Release -- --Parser NewtonSoft --Bare --Mode Grammar --RunTime 120 --Coverage --ClassFilters "+Newtonsoft.Json.JsonTextReader;+Newtonsoft.Json.JsonReader;+Newtonsoft.Json.Utilities.StringBuffer;+Newtonsoft.Json.Utilities.StringReference*;+Newtonsoft.Json.Utilities.BufferUtils"
```
