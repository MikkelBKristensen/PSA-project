# Coverage matrices: System.Text.Json and Newtonsoft.Json

`matrix-system.md` and `matrix-newtonsoft.md` (and their `.csv` and `.tex`) compare how much of each library's parser the fuzzer
reaches, under every combination of:

| Dimension | Values |
|---|---|
| Comment rule | Allow, Disallow, Skip |
| Comma rule (trailing commas) | Allow, Disallow |
| Weighting | Equal, Balanced |
| Fuzzing | Corpus only (the baseline), Grammar only, Mutation only, Both |

That is 48 rows per library. They are generated from the reports in `reports/` with
`dotnet run --project Fuzzers.CLIRunner -- --Matrix ../results/reports` (run from `Json-fuzzer/`).

Each coverage cell gives the percentage and the counts behind it, e.g. `15.2% (432 of 2,824)` covered lines; the CSV
has the counts in columns of their own. The counts matter: a rule can change a handful of lines, which does not show
in a rounded percentage (trailing commas Allow versus Disallow is 432 versus 430 covered tokenizer lines).

The `.tex` files are LaTeX tables for `\input{matrix-system.tex}`. They need `\usepackage{booktabs}`,
`\usepackage{multirow}` and `\usepackage{adjustbox}`, and are labelled `tab:matrix-system` and
`tab:matrix-newtonsoft`. They hold the same runs in a more compact form:

- A comment/comma rule pair the library has no setting for is one *N/A* row, with the reason as a lettered note.
  The Markdown and CSV have six empty rows for it.
- Accepted is the share of documents.
- Coverage is `percentage (covered)`, with the total in the column header ("of 2 824").
- The Findings column is left out when every run had 0 (a note says so).
- The shared Mutation only rows are marked with a dagger.

Percentages are ReportGenerator's own in all three formats. ReportGenerator truncates rather than rounds, which is why
432 of 2,824 (15.30%) shows as 15.2%.

## How every run is made

All runs use the same settings apart from the four dimensions:

- `--Bare`: each document is parsed once with the library's DOM parser (`JsonDocument.Parse` for System.Text.Json,
  `JToken.Parse` for Newtonsoft), with no extra exercises or checks, so both libraries are fuzzed the same way.
- `--RunTime 120` seconds per run and `--Seed 1`, so every rule column of a weighting gets exactly the same input
  documents and differs only in the parser's setting.
- `--Mutations 3` (the default) mutations per document in Mutation only and Both; Mutation only mutates the seed
  documents in `Json-fuzzer/corpus/`.
- Coverage is measured for the library under test only. The focused columns cover its tokenizer:
  - System.Text.Json: `Utf8JsonReader*`, `JsonReaderHelper*`, `BitStack`, `JsonReaderState`
  - Newtonsoft: `JsonTextReader`, `JsonReader`, `Utilities.StringBuffer`, `Utilities.StringReference*`,
    `Utilities.BufferUtils`

## Comment and comma rules, and the empty (N/A) cells

The rules are the libraries' own parser settings. Where a library has no setting for a rule, the cell is left
empty and marked N/A; the runner refuses such a combination (`--Comments`/`--TrailingCommas`), so it cannot be run
by accident.

| Rule | System.Text.Json (`JsonDocumentOptions`) | Newtonsoft (`JsonLoadSettings`) |
|---|---|---|
| Comments Disallow | `CommentHandling = Disallow` (default) | **N/A**: no setting; `CommentHandling` is only Ignore or Load |
| Comments Skip | `CommentHandling = Skip` | `CommentHandling = Ignore` (default) |
| Comments Allow | **N/A**: `JsonDocument` refuses `Allow`; only `Utf8JsonReader` returns comments as tokens | `CommentHandling = Load` (comments become JValue comments) |
| Trailing commas Allow | `AllowTrailingCommas = true` | always (no setting) |
| Trailing commas Disallow | `AllowTrailingCommas = false` (default) | **N/A**: no setting; `JsonTextReader` always accepts them |

So System.Text.Json has 24 filled cells (every Allow-comments row is N/A) and Newtonsoft 12 (every Disallow-comments
and every Disallow-commas row is N/A).

## Weighting

The two weightings are generator presets (`--Weights`, see `Fuzzers.CLIRunner/WeightPresets.cs`):

| | Equal | Balanced |
|---|---|---|
| Base | `new GeneratorConfig()`: every weight 1 | `GeneratorConfig.Default()`: weights tuned for more realistic documents |
| MaxDepth, MaxWidth | 10, 10 | 63, 10 |
| Average document size | 18 characters | 110 characters |

The comment and comma rules only make a difference if the input contains comments and trailing commas, and neither
base generates them (`Default()` has none, and with every weight 1 a trailing comma would end 1 in 3 objects and
arrays). So **both presets add them at the same rate**, set per spot rather than as a raw weight, because weights are
relative within a grammar rule and the same weight would mean a different rate in the two presets:

| Rate (per spot) | Value | Equal weight | Balanced weight |
|---|---|---|---|
| A whitespace spot starts with a comment (`WsCommentWeight`) | 5% | 0.158 | 0.579 |
| A non-empty object ends with a trailing comma (`MembersSingleTrailingCommaWeight`) | 10% | 0.111 | 0.556 |
| A non-empty array ends with a trailing comma (`ElementsSingleTrailingCommaWeight`) | 10% | 0.111 | 0.022 |
| The document ends in a `//` comment with no line break (`RootEndsInLineCommentWeight`) | 2% | 0.041 | 0.224 |

Lone surrogate escapes stay off in both. Measured over 20,000 generated documents per preset:

| | Equal | Balanced |
|---|---|---|
| Documents with a comment | 28.6% | 32.5% |
| Documents with a trailing comma | 4.7% | 12.3% |
| Accepted by System.Text.Json: comments Disallow, commas Disallow | 69.2% | 61.5% |
| Accepted: comments Disallow, commas Allow | 71.4% | 67.5% |
| Accepted: comments Skip, commas Disallow | 95.3% | 87.7% |
| Accepted: comments Skip, commas Allow | 100% | 100% |

Per document the rates differ, because the presets' documents differ in size and shape (Equal documents are small,
often a single value).

## Mutation only is shared between the weightings

Mutation only takes its seed documents from the corpus folder (`Json-fuzzer/corpus`) and never calls the grammar
generator. The weighting only changes the grammar's `GeneratorConfig`, so a Mutation-only run under Equal would
get exactly the same inputs as under Balanced (same corpus, same `--Seed 1`, same rules). Running it again would only
repeat the measurement with timing noise.

So the Equal runs (6–10) use `--Mode Grammar,Both` instead of `--Mode All`, and:

- Each rule combination's Mutation-only run exists once, under `weights-balanced/mutation/`. There is no
  `weights-equal/mutation/` folder.
- In the matrix the Equal / Mutation only row shows the Balanced run's numbers, noted as
  "same run as Balanced (mutation does not use the grammar)".
- **Both is not shared.** It mixes grammar documents with mutated ones, so the weighting does change it, and it is
  run under each weighting.

This saves 6 runs of 120 s (5 for System.Text.Json and 1 for Newtonsoft).

## The corpus baseline (Corpus only)

The baseline shows what the seed documents reach on their own, before any fuzzing. `--Mode Corpus` parses each of the
13 documents in `Json-fuzzer/corpus` once, unmutated, under the run's comment and comma rules, and stops: `--RunTime`
does not apply. The corpus is strict JSON (no comments, no trailing commas), so every document must be accepted, and a
rejection counts as a finding. `--Mode All` still means the three fuzzing modes; the baseline is only run when asked for.

Mutation only and Both are what the fuzzer adds to this baseline, Mutation only from the same seed documents.

Like Mutation only, the baseline does not use the grammar, so the weighting cannot change it. It is run once per rule
pair, under `weights-balanced/corpus/`, and the matrix shows it in the Equal rows too, noted as "same run as
Balanced (the corpus baseline does not use the grammar)".

## Cumulative coverage

`--Cumulative ../results/reports` merges the raw Coverlet files of the bare runs, per library, with ReportGenerator.
A line counts as covered when any of the merged runs covered it, so the result is how much the runs reach
together. Each group merges every comment rule, comma rule and weighting that was run:

| Group | Folder | Merges |
|---|---|---|
| Corpus only (baseline) | `corpus` | the baseline runs |
| Grammar only | `grammar` | the Grammar only runs |
| Mutation only | `mutation` | the Mutation only runs |
| Both | `both` | the Both runs |
| All three fuzzing modes | `fuzzing` | Grammar only, Mutation only and Both |
| Everything, baseline included | `all` | all of the above |

Details:

- **Output.** Each group is written to `reports/bare/<library>/cumulative/<group>/`. It holds the same two
  `Summary.txt` files as a single run, plus:
  - `run-stats.json`, with the number of runs and their documents, accepted and findings added up;
  - `runs.txt`, listing the run folders that were merged.
- **Class filters.** The focused report uses the class filters the runs themselves used, read from the title of their
  filtered `Summary.txt`. So its numbers compare directly with the rows above. If the runs of a library used
  different filters, the command stops and asks for `--ClassFilters`.
- **Line and branch coverage.** Both come from ReportGenerator's merge. Line coverage should be the union of the runs,
  but for System.Text.Json's whole-library numbers it is not, because of a ReportGenerator bug (see "Known problem"
  below).
- **Needs the raw files.** The raw files are not in Git (see "Folder layout"), so this only works on the machine
  that made the runs. A run folder without them is left out with a warning, and `runs.txt` lists it.
- **Merging instead of one long run.** Merging measures the same thing as a single run that goes through every
  variant: the union of what was parsed. It also reuses the runs as they are and keeps each one in the matrix.

### Known problem: System.Text.Json's whole-library cumulative numbers are wrong

ReportGenerator's merge treats two different files with the same file name as one file. That makes the whole-library
cumulative numbers for System.Text.Json wrong. The focused (tokenizer) numbers and all of Newtonsoft's numbers are
correct.

**Cause.** When ReportGenerator merges a class from several reports, it pairs each incoming file with the first file
of that class that `CodeFile.Equals` it. `Equals` compares only the name after the last `/`, ignoring the directory.
(`GetHashCode` uses the full path, so the two do not even agree.) Three System.Text.Json classes each have two different
files with the same name: a shared helper in `Common/` and their own file.

| Class | Shared helper | Own file, same name |
|---|---|---|
| `ThrowHelper` | `Common/ThrowHelper.cs` (1 coverable line) | `src/System/Text/Json/ThrowHelper.cs` (207) |
| `JsonHelpers` | `Common/JsonHelpers.cs` (45) | `src/System/Text/Json/JsonHelpers.cs` (147) |
| `ReflectionExtensions` | `Common/ReflectionExtensions.cs` (91) | `src/System/ReflectionExtensions.cs` (146) |

**Effect.** The first report is read correctly. From the second report on, the own file's line data is merged into
the `Common/` file, by line number:

- The `Common/` file ends up with the union of both files' line numbers, so the coverable lines go up.
- The own file keeps only the first report's hits, and the other runs' hits are counted on the `Common/` file.

So in the merged HTML reports, those six files also show wrong coverage line by line.

**How it was confirmed.** Every System run has the same 20,839 coverable lines. Simulating that merge rule on the
eight Both runs gives exactly ReportGenerator's result, 1,105 of 21,317 lines.

**Where it does not apply:**

- A single run is not affected. Within one report, files are only added, never matched by name, so each run's own
  report is correct.
- The focused numbers are not affected, because none of the three classes is in the tokenizer filter.
- Newtonsoft is not affected, because it has no class with two same-named files.

The System whole-library cumulative numbers, as ReportGenerator reports them and as the exact union of the runs'
raw coverage (counted separately from the raw files):

| Group | Runs | Reported by ReportGenerator | Actual union |
|---|---|---|---|
| Corpus only (baseline) | 4 | 669 of 21,317 (3.1%) | 668 of 20,839 (3.2%) |
| Grammar only | 8 | 898 of 21,317 (4.2%) | 878 of 20,839 (4.2%) |
| Mutation only | 4 | 1,086 of 21,317 (5.0%) | 1,027 of 20,839 (4.9%) |
| Both | 8 | 1,105 of 21,317 (5.1%) | 1,044 of 20,839 (5.0%) |
| All three fuzzing modes | 20 | 1,105 of 21,317 (5.1%) | 1,044 of 20,839 (5.0%) |
| Everything, baseline included | 24 | 1,105 of 21,317 (5.1%) | 1,044 of 20,839 (5.0%) |

The matrices still show the reported numbers. A fix would be to merge the raw files by full path before ReportGenerator
and hand it a single file. That would make line coverage exact, but branch coverage would become an approximation.

`--Matrix` adds the merged groups to the matrices when they exist: a "Cumulative coverage" table at the end of
`matrix-<library>.md`, a second table in `matrix-<library>.tex` (labelled `tab:cumulative-<library>`), and
`matrix-<library>-cumulative.csv`.

## Findings and rejections

In bare mode a document the parser rejects is counted as rejected (the Accepted column), not as a finding: the input
may contain comments, trailing commas or mutations the rule rules out. Only crash-like exceptions
(`NullReferenceException`, `IndexOutOfRangeException`, `ArgumentOutOfRangeException`, `InvalidCastException`,
`AccessViolationException`, `DivideByZeroException`) are findings; they are saved in `Json-fuzzer/fuzz-out/failures`.
To see why documents were rejected, add `--SaveRejections N` (without `--Coverage` is quickest): the run then prints
the number of rejections per reason and saves the first N rejected documents, with their exceptions, in
`Json-fuzzer/fuzz-out/rejections`. With the same `--Seed` it sees the same documents as the matrix run.

## Found during the runs: Newtonsoft rejects an empty `//` comment at the end of the input

Under Comments Skip and trailing commas Allow every generated document is valid for both libraries, yet in variant 4
(Balanced, Grammar only) Newtonsoft rejected 7,136 of 1,047,473 documents (0.68%), all with
`JsonReaderException: Unexpected end while parsing comment`. Every one of them ends in exactly `//`: a line comment
with no text, at the very end of the input (`true//`, `-30 //`, `"["//`).

| Input ends with | Newtonsoft | System.Text.Json (Skip) |
|---|---|---|
| `1//comment` | accepted | accepted |
| `1//` | **rejected** | accepted |
| `1//` followed by a line break | accepted | accepted |

The rate matches: 2% of Balanced documents end in a `//` comment (`RootEndsInLineCommentWeight`), and one in three
comments is empty (`EmptyCommentContentWeight` is one of three equal content weights), which predicts 0.67%.

The cause is in `JsonTextReader.ParseComment`: after the first `/` it steps to the second one and calls
`EnsureChars(1, false)`, which needs one more character after it, and throws "Unexpected end while parsing comment"
when there is none. When the input ends later inside a line comment (`//text`), the method ends the comment instead
of throwing.

What it means for the matrices:

- Newtonsoft's Accepted counts in Grammar only and Both stay just below 100% even where its rules accept everything
  the grammar generates. Equal gives almost the same share: 0.67% in variant 9 (71,721 of 10,650,315 documents) and in variant 10 (76,228 of
  11,336,876).
- Coverage is affected only by this one error path.
- Bare mode counts it as a rejection, not a finding, as it is an ordinary `JsonReaderException`.
- The rejected documents can be inspected by rerunning with `--SaveRejections N` (see below).

## Found during the runs: what the weighting and the comment rule change

All numbers below are focused lines / branches (the tokenizer filter) unless marked "full".

### System.Text.Json: the weighting changes nothing in Grammar only

Equal makes about 10 times as many documents as Balanced, averaging 18 characters against 110. In every rule
combination its Grammar only run still covers exactly the same lines and branches:

| Comments | Trailing commas | Grammar: Balanced | Grammar: Equal | Both: Balanced | Both: Equal |
|---|---|---|---|---|---|
| Disallow | Disallow | 430 / 215 | 430 / 215 | 506 / 274 | 507 / 275 |
| Disallow | Allow | 432 / 215 | 432 / 215 | 508 / 274 | 509 / 275 |
| Skip | Disallow | 533 / 286 | 533 / 286 | 624 / 363 | 625 / 364 |
| Skip | Allow | 511 / 286 | 511 / 286 | 626 / 363 | 627 / 364 |

`JsonDocument.Parse(string)` hands the reader the whole input as one span. A short document goes through the same
tokenizer paths as a long one. The weighting changes how often each path is hit, not which paths are hit. Both is
one line higher under Equal every time.

Equal's acceptance in Both is far lower (1.2–2.2% against 8.9–14.1% under Balanced). A few mutations break an
18-character document almost every time. That costs no coverage, because the mutations are there to reach the reject
paths.

### Newtonsoft: Balanced covers the buffer-refill code, Equal does not

Trailing commas Allow (variants 4, 5, 9 and 10):

| Comments | | Grammar: Balanced | Grammar: Equal | Both: Balanced | Both: Equal |
|---|---|---|---|---|---|
| Skip | Focused | 542 / 436 | 507 / 412 | 693 / 592 | 665 / 576 |
| Skip | Full lines | 1,025 | 942 | 1,330 | 1,257 |
| Allow | Focused | 539 / 433 | 504 / 409 | 689 / 586 | 661 / 570 |
| Allow | Full lines | 1,032 | 949 | 1,336 | 1,263 |

Comparing the covered lines of the Balanced and Equal Grammar only runs (from `raw/coverage.cobertura.xml`): under
both comment rules, 35 lines are covered only under Balanced, and none only under Equal. They are the same 35 lines,
all in `JsonTextReader`'s buffer management:

| Lines | Method |
|---|---|
| 16 | `PrepareBufferForReadData` |
| 7 | `ShiftBufferIfNeeded` |
| 3 | `ReadStringIntoBuffer` |
| 3 | `ReadChars` |
| 2 | `BlockCopyChars` |
| 2 | `ParsePostValue` |
| 2 | `ParseObject` |

`JToken.Parse` reads through a `StringReader` into a character buffer of about 1 KB. That buffer must be refilled,
shifted or grown when a document, or a single token, is longer than what is buffered. Some Balanced documents are that
long; Equal documents almost never are. In Both the mutated corpus documents reach part of this code under Equal too,
which narrows the gap to 28 lines.

So for Newtonsoft the weighting does matter, through document length. System.Text.Json does not show this, because it
has no refill code on the `Parse(string)` path.

### Newtonsoft: comments Allow and Skip cover the same tokenizer code

Trailing commas Allow (variants 4, 5, 9 and 10):

| Comments | Weighting | Grammar | Mutation | Both | Grammar (full lines) |
|---|---|---|---|---|---|
| Skip (`CommentHandling.Ignore`) | Balanced | 542 / 436 | 664 / 574 | 693 / 592 | 1,025 |
| Allow (`CommentHandling.Load`) | Balanced | 539 / 433 | 660 / 569 | 689 / 586 | 1,032 |
| Skip (`CommentHandling.Ignore`) | Equal | 507 / 412 | shared | 665 / 576 | 942 |
| Allow (`CommentHandling.Load`) | Equal | 504 / 409 | shared | 661 / 570 | 949 |

`JsonTextReader` parses comments the same way under both rules. Only `JToken`'s builder differs: it keeps the comment
as a `JComment` or drops it. The builder is outside the tokenizer filter, so the focused numbers differ only by run
noise (the runs are timed, so the document counts differ). The difference shows in the full report as 6–7 extra
lines under Allow, under both weightings.

## Folder layout

Each run's report is in

```
reports/bare/<library>/comments-<rule>/trailing-commas-<rule>/weights-<weighting>/<corpus|grammar|mutation|both>/
    run-stats.json           documents, accepted, rejected, findings, seed, arguments
    report/Summary.txt       coverage of the whole library
    report/filtered/Summary.txt   coverage of the tokenizer classes
    report/index.html, raw/  HTML report and raw Coverlet data (not in Git)
```

and the cumulative reports (see "Cumulative coverage") in

```
reports/bare/<library>/cumulative/<corpus|grammar|mutation|both|fuzzing|all>/
    run-stats.json, runs.txt, report/Summary.txt, report/filtered/Summary.txt
```

Git keeps only the `Summary.txt`, `run-stats.json` and `runs.txt` files (`reports/.gitignore`); the HTML reports
(tens of MB each) and the raw Coverlet data stay on the machine that made them.

## The runs

Run from `Json-fuzzer/`. Every command starts with
`dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --RunTime 120 --Seed 1 --ReportDir ../results/reports`
and adds:

| # | Weights | Comments | Trailing commas | System.Text.Json | Newtonsoft |
|---|---|---|---|---|---|
| 1 | Balanced | Disallow | Disallow | Grammar, Mutation, Both | N/A |
| 2 | Balanced | Disallow | Allow | Grammar, Mutation, Both | N/A |
| 3 | Balanced | Skip | Disallow | Grammar, Mutation, Both | N/A |
| 4 | Balanced | Skip | Allow | Grammar, Mutation, Both | Grammar, Mutation, Both |
| 5 | Balanced | Allow | Allow | N/A | Grammar, Mutation, Both |
| 6 | Equal | Disallow | Disallow | Grammar, Both | N/A |
| 7 | Equal | Disallow | Allow | Grammar, Both | N/A |
| 8 | Equal | Skip | Disallow | Grammar, Both | N/A |
| 9 | Equal | Skip | Allow | Grammar, Both | Grammar, Both |
| 10 | Equal | Allow | Allow | N/A | Grammar, Both |

Comments Allow with trailing commas Disallow is N/A for both libraries, so it has no run. That is 30 runs of 120 s. Rows 6–10 have no Mutation only run; see "Mutation only is shared between the weightings".

### Commands

The exact commands used, run in PowerShell from `Json-fuzzer/`, each line one command. Variants 4 and 9 have one
command per library. Each run directory's `run-stats.json` records the arguments the coverage runner passed on to the
fuzz run (`Arguments`). Those match the commands below. `--Coverage`, `--ReportDir` and `--ClassFilters` are used
by the coverage runner itself and are not recorded there.

Variant 1 (Balanced, comments Disallow, trailing commas Disallow):

```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --RunTime 120 --Seed 1 --ReportDir ../results/reports --Parser System --Weights Balanced --Comments Disallow --TrailingCommas Disallow --Mode All --ClassFilters "+System.Text.Json.Utf8JsonReader*;+System.Text.Json.JsonReaderHelper*;+System.Text.Json.BitStack;+System.Text.Json.JsonReaderState"
```

Variant 2 (Balanced, comments Disallow, trailing commas Allow):

```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --RunTime 120 --Seed 1 --ReportDir ../results/reports --Parser System --Weights Balanced --Comments Disallow --TrailingCommas Allow --Mode All --ClassFilters "+System.Text.Json.Utf8JsonReader*;+System.Text.Json.JsonReaderHelper*;+System.Text.Json.BitStack;+System.Text.Json.JsonReaderState"
```

Variant 3 (Balanced, comments Skip, trailing commas Disallow):

```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --RunTime 120 --Seed 1 --ReportDir ../results/reports --Parser System --Weights Balanced --Comments Skip --TrailingCommas Disallow --Mode All --ClassFilters "+System.Text.Json.Utf8JsonReader*;+System.Text.Json.JsonReaderHelper*;+System.Text.Json.BitStack;+System.Text.Json.JsonReaderState"
```

Variant 4 (Balanced, comments Skip, trailing commas Allow):

```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --RunTime 120 --Seed 1 --ReportDir ../results/reports --Parser System --Weights Balanced --Comments Skip --TrailingCommas Allow --Mode All --ClassFilters "+System.Text.Json.Utf8JsonReader*;+System.Text.Json.JsonReaderHelper*;+System.Text.Json.BitStack;+System.Text.Json.JsonReaderState"
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --RunTime 120 --Seed 1 --ReportDir ../results/reports --Parser NewtonSoft --Weights Balanced --Comments Skip --TrailingCommas Allow --Mode All --ClassFilters "+Newtonsoft.Json.JsonTextReader;+Newtonsoft.Json.JsonReader;+Newtonsoft.Json.Utilities.StringBuffer;+Newtonsoft.Json.Utilities.StringReference*;+Newtonsoft.Json.Utilities.BufferUtils"
```

Variant 5 (Balanced, comments Allow, trailing commas Allow):

```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --RunTime 120 --Seed 1 --ReportDir ../results/reports --Parser NewtonSoft --Weights Balanced --Comments Allow --TrailingCommas Allow --Mode All --ClassFilters "+Newtonsoft.Json.JsonTextReader;+Newtonsoft.Json.JsonReader;+Newtonsoft.Json.Utilities.StringBuffer;+Newtonsoft.Json.Utilities.StringReference*;+Newtonsoft.Json.Utilities.BufferUtils"
```

Variant 6 (Equal, comments Disallow, trailing commas Disallow):

```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --RunTime 120 --Seed 1 --ReportDir ../results/reports --Parser System --Weights Equal --Comments Disallow --TrailingCommas Disallow --Mode Grammar,Both --ClassFilters "+System.Text.Json.Utf8JsonReader*;+System.Text.Json.JsonReaderHelper*;+System.Text.Json.BitStack;+System.Text.Json.JsonReaderState"
```

Variant 7 (Equal, comments Disallow, trailing commas Allow):

```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --RunTime 120 --Seed 1 --ReportDir ../results/reports --Parser System --Weights Equal --Comments Disallow --TrailingCommas Allow --Mode Grammar,Both --ClassFilters "+System.Text.Json.Utf8JsonReader*;+System.Text.Json.JsonReaderHelper*;+System.Text.Json.BitStack;+System.Text.Json.JsonReaderState"
```

Variant 8 (Equal, comments Skip, trailing commas Disallow):

```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --RunTime 120 --Seed 1 --ReportDir ../results/reports --Parser System --Weights Equal --Comments Skip --TrailingCommas Disallow --Mode Grammar,Both --ClassFilters "+System.Text.Json.Utf8JsonReader*;+System.Text.Json.JsonReaderHelper*;+System.Text.Json.BitStack;+System.Text.Json.JsonReaderState"
```

Variant 9 (Equal, comments Skip, trailing commas Allow):

```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --RunTime 120 --Seed 1 --ReportDir ../results/reports --Parser System --Weights Equal --Comments Skip --TrailingCommas Allow --Mode Grammar,Both --ClassFilters "+System.Text.Json.Utf8JsonReader*;+System.Text.Json.JsonReaderHelper*;+System.Text.Json.BitStack;+System.Text.Json.JsonReaderState"
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --RunTime 120 --Seed 1 --ReportDir ../results/reports --Parser NewtonSoft --Weights Equal --Comments Skip --TrailingCommas Allow --Mode Grammar,Both --ClassFilters "+Newtonsoft.Json.JsonTextReader;+Newtonsoft.Json.JsonReader;+Newtonsoft.Json.Utilities.StringBuffer;+Newtonsoft.Json.Utilities.StringReference*;+Newtonsoft.Json.Utilities.BufferUtils"
```

Variant 10 (Equal, comments Allow, trailing commas Allow):

```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --RunTime 120 --Seed 1 --ReportDir ../results/reports --Parser NewtonSoft --Weights Equal --Comments Allow --TrailingCommas Allow --Mode Grammar,Both --ClassFilters "+Newtonsoft.Json.JsonTextReader;+Newtonsoft.Json.JsonReader;+Newtonsoft.Json.Utilities.StringBuffer;+Newtonsoft.Json.Utilities.StringReference*;+Newtonsoft.Json.Utilities.BufferUtils"
```

The corpus baselines, one per rule pair (each a single pass over the corpus, so `--RunTime` and `--Seed` are left
out; `--Weights Balanced` only picks the folder):

```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --ReportDir ../results/reports --Parser System --Weights Balanced --Comments Disallow --TrailingCommas Disallow --Mode Corpus --ClassFilters "+System.Text.Json.Utf8JsonReader*;+System.Text.Json.JsonReaderHelper*;+System.Text.Json.BitStack;+System.Text.Json.JsonReaderState"
```
```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --ReportDir ../results/reports --Parser System --Weights Balanced --Comments Disallow --TrailingCommas Allow --Mode Corpus --ClassFilters "+System.Text.Json.Utf8JsonReader*;+System.Text.Json.JsonReaderHelper*;+System.Text.Json.BitStack;+System.Text.Json.JsonReaderState"
```
```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --ReportDir ../results/reports --Parser System --Weights Balanced --Comments Skip --TrailingCommas Disallow --Mode Corpus --ClassFilters "+System.Text.Json.Utf8JsonReader*;+System.Text.Json.JsonReaderHelper*;+System.Text.Json.BitStack;+System.Text.Json.JsonReaderState"
```
```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --ReportDir ../results/reports --Parser System --Weights Balanced --Comments Skip --TrailingCommas Allow --Mode Corpus --ClassFilters "+System.Text.Json.Utf8JsonReader*;+System.Text.Json.JsonReaderHelper*;+System.Text.Json.BitStack;+System.Text.Json.JsonReaderState"
```
```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --ReportDir ../results/reports --Parser NewtonSoft --Weights Balanced --Comments Skip --TrailingCommas Allow --Mode Corpus --ClassFilters "+Newtonsoft.Json.JsonTextReader;+Newtonsoft.Json.JsonReader;+Newtonsoft.Json.Utilities.StringBuffer;+Newtonsoft.Json.Utilities.StringReference*;+Newtonsoft.Json.Utilities.BufferUtils"
```
```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Coverage --Bare --ReportDir ../results/reports --Parser NewtonSoft --Weights Balanced --Comments Allow --TrailingCommas Allow --Mode Corpus --ClassFilters "+Newtonsoft.Json.JsonTextReader;+Newtonsoft.Json.JsonReader;+Newtonsoft.Json.Utilities.StringBuffer;+Newtonsoft.Json.Utilities.StringReference*;+Newtonsoft.Json.Utilities.BufferUtils"
```

Then, on the machine that has the raw files, the cumulative reports are merged from the runs, and the matrices are
built from all of it. Neither command fuzzes:

```powershell
dotnet run --project Fuzzers.CLIRunner -c Release -- --Cumulative ../results/reports
dotnet run --project Fuzzers.CLIRunner -c Release -- --Matrix ../results/reports
```
