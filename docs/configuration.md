# Configuration

Every setting of `instar.json`. All are optional, and so is the file: without it, Instar uses the defaults below. The
ones to look at first are `exclude`, `mutators` and `thresholds.break`.

- [The file](#the-file)
- [Paths and globs](#paths-and-globs)
- [What to mutate and test](#what-to-mutate-and-test): `mutate`, `exclude`, `tests`, `targetFramework`,
  `configuration`, `since`, `mutators`
- [How to run](#how-to-run): `parallel`, `serialTests`, `timeouts`
- [Results](#results): `thresholds`, `output`
- [Ranking survivors](#ranking-survivors): `ai`

## The file

Instar looks for `instar.json` in the folder it runs in; `--config <path>` names another. `instar run`,
`instar estimate`, `instar doctor` and `instar rank` all read it.

```json
{
  "$schema": ".instar/instar.schema.json",
  "exclude": [ "**/Generated/**" ],
  "mutators": { "String": false },
  "thresholds": { "break": 60 }
}
```

- **Comments and trailing commas** are allowed.
- **A command-line option wins** over its setting. It replaces the setting's value: `--tests` doesn't add to `tests`.
- **Mistakes are errors.** An unknown key, a key given twice or a value out of range stops Instar with exit code 2
  (`instar doctor`: 4). It lists every mistake with its line and column, and suggests the key a typo meant.

### `$schema`

- **Type:** text
- **Default:** none

Where your editor finds the JSON Schema, for completion and checks. `instar run` writes it to
`.instar/instar.schema.json` (or the folder `output` names). Instar itself doesn't use this key's value.

## Paths and globs

Settings that list files or projects take paths or globs, relative to the folder `instar.json` is in. The same
options on the command line are relative to the folder you run Instar in.

| Pattern | Matches |
|---|---|
| `*` | any characters within one folder's or file's name |
| `**` | anything, across folders |
| `?` | one character |

- Write `/` between folders on every system. On Windows `\` works too, written `\\` in JSON.
- Where a setting chooses source files, a path without wildcards names a file, or a folder and everything in it:
  `src/Parser` is the same as `src/Parser/**`.
- Upper and lower case count as they do on the disk that holds the solution's folder. `ai.exclude` always ignores
  case.

## What to mutate and test

### `mutate`

- **Type:** list of paths or globs
- **Default:** the F# projects that the test projects reach through project references
- **Option:** `--project` and `--mutate`, which replace the whole list

What to mutate. An entry that ends in `.fsproj` chooses projects; any other chooses source files within them.

```json
{ "mutate": [ "src/Core/Core.fsproj", "src/Core/Parsing/**" ] }
```

A project marked as a test project (`IsTestProject`), such as a library of test helpers, is mutated only if an entry
here or an option names it.

### `exclude`

- **Type:** list of paths or globs
- **Default:** none

Source files never to mutate, such as generated or logging code. It wins over `mutate`.

```json
{ "exclude": [ "**/Generated/**", "src/Core/Logging.fs" ] }
```

### `tests`

- **Type:** list of paths or globs
- **Default:** every test project in the solution that's on Microsoft.Testing.Platform
- **Option:** `--tests`

The test projects to run. Mutants that only other test projects would detect are then reported as survivors or as not
covered.

### `targetFramework`

- **Type:** text
- **Default:** a library is mutated for the first framework it lists, and tests run on all of theirs
- **Option:** `--target-framework`

The framework to mutate and test, such as `net10.0`, when projects target several. `instar doctor` warns when a
library would be mutated for a framework that the tests don't use.

### `configuration`

- **Type:** text
- **Default:** `"Debug"`
- **Option:** `--configuration`

The build configuration to mutate and test. `Release` tests what you ship. The compiler can turn the same source into
different code in each, above all where much of it is `inline`, so compare verdicts only between runs with the same
one. Name the projects' own configuration, not one your solution maps to it.

### `since`

- **Type:** text
- **Default:** `origin/HEAD`, or else the first of `main`, `master`, `origin/main` and `origin/master` that exists
- **Option:** `--since`; `--full` mutates everything instead

The git ref that changed code is measured from: a run mutates what changed since the commit where your branch left it.

### `mutators`

- **Type:** object with `true` or `false` for each mutator named
- **Default:** every mutator is on

Switches mutators off (or on) by name, in the mutator's exact spelling. [Mutators](mutators.md) lists them, with every
change each one makes.

```json
{ "mutators": { "Numeric": false, "String": false } }
```

## How to run

### `parallel`

- **Type:** whole number, 1 to 1024
- **Default:** half the logical processors, and at least 1
- **Option:** `--parallel`

The most test processes that run tests at once, over all test projects. Instar runs fewer if they wouldn't fit in 80%
of the memory available when the run starts.

### `serialTests`

- **Type:** list of paths or globs
- **Default:** none

Test projects to run in one test process at a time, because their tests write the same files, ports or folders.
Without it, two processes of such a project can fail each other's tests, which looks like a detected mutant.

### `timeouts.baselineSeconds`

- **Type:** whole number, 1 to 86400
- **Default:** `600`

The time limit, in seconds, of a test project's run with no mutant active. Mutants' runs are measured against that
run, so a test project that doesn't finish it gives no verdicts.

### `timeouts.extraSeconds`

- **Type:** whole number, 0 to 3600
- **Default:** `30`

How patient Instar is with a mutant's run, in seconds. Raise it if healthy mutants time out on a busy machine.

A run that takes too long is stopped and counts as a timeout, which is a detected mutant. That happens:
- at its time limit, which is at most 3 times its expected time plus this setting, and at least a third of this
  setting (kept between 3 and 30 seconds). A test's first run in a process may take a little longer;
- or earlier, once no test has started or finished for 5 times the slowest test's time plus a third of this setting.

## Results

### `thresholds.high`

- **Type:** whole number, 0 to 100
- **Default:** `80`

A mutation score at or above this percentage is shown as good.

### `thresholds.low`

- **Type:** whole number, 0 to 100
- **Default:** `60`

A score below this percentage is shown as poor. It can't be above `thresholds.high`.

### `thresholds.break`

- **Type:** whole number, 0 to 100
- **Default:** `0`

Below this percentage, `instar run` exits with 1, to fail a CI job; 0 never does. It can't be above
`thresholds.low`, which is 60 unless you set it.

### `output`

- **Type:** text
- **Default:** `".instar"`
- **Option:** `--output`

Instar's folder for its builds, reports, logs and caches, relative to `instar.json`. Instar gives a folder it creates
a `.gitignore`, so git leaves it out.

## Ranking survivors

These are for `instar rank` and `instar run --rank`, which ask a model about the surviving mutants
([how that works](../README.md#ranking-survivors-with-ai)). Nothing here switches ranking on or gives consent to send
code: only the person running Instar does that.

```json
{ "ai": { "maxCostUsd": 2, "exclude": [ "src/Secrets" ] } }
```

### `ai.command`

- **Type:** text
- **Default:** `"claude"`

The `claude` command-line tool: a name to find on `PATH`, or a path. A path with a folder in it is relative to
`instar.json`.

### `ai.model`

- **Type:** text
- **Default:** `"claude-sonnet-5-5"`

The model, as a full model id, not an alias, so each verdict names the one model that gave it.

### `ai.effort`

- **Type:** one of `"low"`, `"medium"`, `"high"`, `"xhigh"`, `"max"`
- **Default:** `"medium"`

How much effort the model puts into each answer. More costs more.

### `ai.maxCalls`

- **Type:** whole number, 1 to 100000
- **Default:** `100`
- **Option:** `--max-calls`

The most calls one ranking makes, at about one for each survivor. A verdict from the cache needs none. Survivors
beyond it are listed as not ranked.

### `ai.maxCostUsd`

- **Type:** number, above 0 and at most 1000
- **Default:** `5`
- **Option:** `--max-cost-usd`

The most one ranking may cost, in US dollars at the provider's rates. No call starts that could go past it.

### `ai.exclude`

- **Type:** list of paths or globs
- **Default:** none

Files whose code is never sent to the model. Their survivors are listed as not ranked.
