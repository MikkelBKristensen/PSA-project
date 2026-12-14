# PSA-project



## AI Usage

Please refer to the updated AI disclosure at the end of the PDF report associated with this repo. (Handed in for PSA) 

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

The commands used to generate all coverage numbers and tables can be found in ```results/MATRIX.md``` It's important to note that ```coverage.sh``` is a script used early in the process to verify the methods for generating coverage reports. This is no longer in use and has been fully replaced by the CLIRunner 

## Configuration naming
Some remnants of early revisions of the fuzzer and runner still exist in the codebase. The main inconsistency is the naming of the configurations. When the code, comments, or other notes refer to the 'Equal' configuration, this is what's referred to as 'Uniform' in the final report. Additionally, 'Balanced' and 'Default' are old names for what we now refer to as 'Tuned' in the final report.

