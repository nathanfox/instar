# `ranking.json`

`instar rank` and `instar run --rank` write their result to `.instar/rank/<time>/ranking.json`, for scripts and CI.
It has every survivor, ranked or not, with the model's verdict and what the ranking cost. Nothing is left out.
[Ranking survivors with AI](../README.md#ranking-survivors-with-ai) explains the ranking itself.

- **Format version:** 1, in `formatVersion`. It changes whenever a field's meaning does. New fields may be added
  without a new version, so ignore those you don't know.
- **Advice:** a verdict never changes a mutant's status, and the reports aren't touched.
- **No file:** there's none when the reports have no survivors (exit code 0, "Nothing to send"), after a dry run, or
  when the ranking couldn't start: no consent, the command not found, or a report that can't be read (exit code 4). So
  a script should check that the file is there.

For example, the likely gaps that the model is surest of, with [jq](https://jqlang.org):

```sh
jq -r '.order[] | select(.gapProbability >= 0.8) | "\(.file):\(.location.start.line) \(.reason)"' ranking.json
```

Paths are relative to the folder Instar ran in where they're under it, and full otherwise, with `/` on every system.
Those of prompts, outputs and HTML pages are relative to the ranking's own folder. Costs are in US dollars, as the
provider reports them.

## The ranking

| Field | Type | What it is |
|---|---|---|
| `formatVersion` | number | This format's version |
| `started` | text | When the ranking began, in local time: `2027-01-02T10:21:22` |
| `provider.name` | text | The provider, `claude` |
| `provider.command` | text or null | The command's full path; null if it wasn't found |
| `provider.cliVersion` | text or null | What the command said its version is; null if it wasn't asked |
| `provider.model` | text | The model asked for |
| `provider.effort` | text | The effort asked for |
| `systemPromptVersion` | number | The version of Instar's system prompt |
| `promptVersion` | number | The version of how Instar builds a survivor's prompt |
| `benchmark` | true or false | For Instar's own evaluations; false otherwise |
| `caps.maxCalls` | number | The most calls allowed (`ai.maxCalls`, `--max-calls`) |
| `caps.maxCostUsd` | number | The most the ranking could cost (`ai.maxCostUsd`, `--max-cost-usd`) |
| `caps.perCallUsd` | number | The most one call could cost |
| `mutants` | number | All mutants in the reports, each counted once when several reports have it |
| `statuses` | object | How many of them have each status, such as `"Killed": 205` |
| `survivors` | number | How many survived: those in `order` and `notRanked` together |
| `ranked` | number | How many got a verdict |
| `fromCache` | number | How many of those verdicts came from the cache |
| `cache.file` | text | The cache's file |
| `cache.read` | true or false | Whether it was read; false with `--no-cache` |
| `calls` | number | Calls made to the provider |
| `costUsd` | number | What they cost |
| `unreportedUpToUsd` | number | What calls cut off while running may have cost besides, at most |
| `stopped` | text or null | Why the ranking gave up: the cost cap, or three failed calls in a row. Else null, also when `maxCalls` was reached or the ranking was interrupted |
| `reports[].path` | text | A report that was ranked |
| `reports[].html` | text | Its HTML copy, with the verdicts in it |
| `order` | list | The survivors with a verdict, in order: likely gaps first, then likely equivalents |
| `notRanked` | list | The survivors without one, each with its `reason`. Empty only when every survivor was ranked |
| `untested` | list | Mutants that no test reaches, which are never sent |

## Each survivor

These are in each entry of `order` and of `notRanked`.

| Field | Type | What it is |
|---|---|---|
| `report` | text | The report it's from |
| `file` | text | Its source file |
| `mutant` | text | Its `id` in that report |
| `location.start.line` | number | Where the changed code starts: lines and columns count from 1 |
| `location.start.column` | number | |
| `location.end.line` | number | Where it ends |
| `location.end.column` | number | |
| `mutator` | text | The mutator's name |
| `original` | text or null | The code before the change; null if the report doesn't have it |
| `replacement` | text or null | The code after it; null if the report doesn't have it |

## Ranked survivors

These are also in each entry of `order`.

| Field | Type | What it is |
|---|---|---|
| `rank` | number | Its place, from 1 |
| `verdict` | text | `not_equivalent`, a likely gap in the tests, or `equivalent`: no test could fail on it |
| `confidence` | number | The model's confidence in the verdict, from 0 to 1 |
| `gapProbability` | number | How likely it is a gap: the confidence, or 1 minus it for `equivalent` |
| `distinguishingInput` | text | An input that would tell the mutant from the original |
| `reason` | text | The model's reason |
| `model` | text or null | The model that answered, as the provider names it |
| `models[].model` | text | A model that the call used: the provider's tool may use others for its own work |
| `models[].inputTokens` | number | Its tokens |
| `models[].outputTokens` | number | |
| `models[].cacheReadInputTokens` | number | |
| `models[].cacheCreationInputTokens` | number | |
| `models[].costUsd` | number | Its cost |
| `systemPromptVersion` | number | As for the ranking |
| `promptVersion` | number | |
| `cached` | true or false | Whether the verdict came from the cache. Its cost, attempts, time and models are then the first call's |
| `cache` | object or null | For a cached verdict, the next two fields; else null |
| `cache.kept` | text | When it was kept, in UTC |
| `cache.cliVersion` | text | The command's version then |
| `prompt` | text or null | The file with the prompt's exact text |
| `costUsd` | number | What its calls cost, failed attempts included |
| `attempts` | number | How many calls it took |
| `durationMs` | number | How long they took, in milliseconds |

## Survivors not ranked

These are also in each entry of `notRanked`.

| Field | Type | What it is |
|---|---|---|
| `reason` | text | Why: its file is excluded, a cap was reached, its call failed, and so on |
| `prompt` | text or null | The file with the prompt it was, or would have been, sent |
| `output` | text or null | For a failed call, the file with what the command wrote |

## Untested mutants

These are in each entry of `untested`.

| Field | Type | What it is |
|---|---|---|
| `report` | text | The report it's from |
| `file` | text | Its source file |
| `mutant` | text | Its `id` in that report |
| `line` | number | The line where the changed code starts |
| `mutator` | text | The mutator's name |
