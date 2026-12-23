# M4: AI survivor ranking

- **Date:** 2026-12-21
- **Status:** done 2026-12-23: exit criteria 1 and 3 to 7 met, 2 measured, the default model Sonnet 5.5
  ([Results](#results)). Decisions D1–D9, the exit criteria and the review levels settled 2026-12-21, every
  recommendation accepted; D10 settled as option A after the pilot, 2026-12-23 ([D10](#d10-the-evaluation)), with
  T8's calls approved up to $45
- **Parent:** [product plan §5](../product-plan.md#5-milestones), milestone M4 (size M),
  [§7](../product-plan.md#7-ai-survivor-ranking) (AI survivor ranking) and [§8](../product-plan.md#8-strykernet-reports)
  (Stryker.NET reports)
- **Goal:** a developer gets one list of surviving mutants, F# and C#, ordered by a model's judgement of "likely real
  gap" or "likely equivalent", each with a reason and a distinguishing input. Nothing is hidden and no verdict changes:
  the ranking is advice. No code leaves the machine without the user's consent, and what is sent, and to which command,
  can be read before it is.
- **Inputs:** product plan §5, §7, §8 and §10; [PoC 4](../../poc/ai-judge/README.md) (the judge, its isolation and its
  scores) and [synthesis §1 and §6](../synthesis.md); M6's [To M4 and later](m6-mutators.md#to-m4-and-later); M3's
  [Dropped: what moves to M4](m3-stryker-merge.md#dropped-what-moves-to-m4) and its D2, D6 and D7; the audits in
  `acceptance/*/survivor-audit.md` (M2) and `acceptance/*/new-mutators-audit.md` (M6); the C# benchmark's Stryker.NET
  5.2.0 baseline; the installed `claude` CLI's help.

## What M4 starts from

Checked on 2026-12-21 ([Facts checked](#facts-checked-on-2026-12-21)):

- **PoC 4 set the bar.** On the F# benchmark's 18 survivor sites, comments stripped, Sonnet (3 runs) and Opus ranked
  with AUC 1.00 against the "any input" truth (Haiku 0.98); precision on "equivalent" 0.94 (Sonnet), 1.00 (Opus), 0.83
  (Haiku). No model called a planted gap equivalent, but Haiku called a killable mutant equivalent at 0.97 confidence,
  which is why the ranking is advisory. 90 calls cost $1.02 at the CLI's reported rates, median 4.3 s each.
- **The benchmark has more survivors now.** Besides PoC 4's 18 sites, M6 added marked survivors and equivalents
  (`Init.fs:8` and `:17`, `Expressions.fs:41`'s `Task.Delay 1`, a StringMethod mutant at `Objects.fs:63`) and
  EdgeCasesPaket has two (`Stock.fs:8` and `:15`): about 24 sites, to be fixed from a run (T1). T1's run: 23
  survivors on 23 sites ([T1's results](#t1s-results)).
- **The real code's ground truth is 100 audited survivors:** M2's 40 (FSharpLint and FSharpx.Collections, 20 each)
  and M6's 60 (Argu 17, FsToolkit 3, FSharpx 11, FSharpLint 29). 86 are real gaps, each shown by a probe through the
  public API, and 14 equivalent, each argued from the code. Two FSharpx real gaps (#386, #1523) only move a hash seed.
  Their six reports are on the laptop only, under `.vm-runs/` (ignored by git).
- **Real code is bigger than the benchmark.** The four reference runs have 1,723 survivors (Argu 202, FsToolkit 10,
  FSharpx 496, FSharpLint 1,015). Per survivor, the source file is a median of 5.8 KB (FSharpLint) to 22 KB
  (FsToolkit), at most 53 KB; covering tests number a median of 4 to 22, at most 1,349.
- **What the reports give a prompt.** Both tools embed each file's `source`, so a survivor's code never needs the files
  on disk. Stryker.NET's `testFiles` carry each test file's source and each test's location, so C# test excerpts come
  straight from the report. Instar's `testFiles` are keyed by test project and hold test ids and names only, so F# test
  excerpts must be found in the repository's test sources. A mutant's enclosing binding is in `instar.binding` (absent
  for 40 of the 1,723 survivors).
- **Code in place:** `Instar.Ai` and its tests are placeholders; `instar rank` is a stub ("not implemented yet (planned for M4)", exit 3); there is no
  report reader (`acceptance/reports.fsx` reads reports for the acceptance scripts only).
- **The HTML viewer** (`mutation-testing-elements` 3.9.0) shows a mutant's `description` and `statusReason` in its
  detail drawer; it can't reorder survivors.
- **Stryker.NET's reports:** the C# benchmark's seven 5.2.0 reports combine by mutant to 267 mutants: 211 detected, 21
  survived, 21 ignored, 13 compile errors, 1 without coverage; 258 appear in more than one report, and every file's
  source is the same in all of them. The reports are on disk but not in git (Stryker.NET writes a `.gitignore` beside
  them), and their paths are absolute paths on the owner's laptop.
- **The CLI:** `claude` 2.1.319, the release PoC 4 used, has every isolation flag PoC 4 used, plus `--max-budget-usd`
  (a dollar cap for one `--print` call). `--bare` still skips keychain reads, so it stays unused (PoC 4: the macOS login
  lives there).
- **Prices** (Anthropic's API rates, per million tokens in/out): Claude Haiku 5.5 $0.10/$0.50, Claude Sonnet 5.5
  $2/$10, Claude Opus 5.5 $4/$20, Claude Fable 5.2 $8/$40. On a subscription login the CLI reports the same API-rate
  cost but the calls count against the plan's limits instead of being billed.

## Exit criteria

From the product plan's M4 row ("on the F# benchmark's survivor sites, ranking quality at least PoC 4's (AUC ≈ 1.0 with
Sonnet); runs over Stryker.NET survivors too, several reports of one library combined so a mutant one test project
kills isn't ranked; consent and isolation tested"), made checkable:

1. **The benchmark's bar.** On the F# benchmark's survivor sites (T1's set; comments stripped and the leak check on, as
   in PoC 4), Claude Sonnet 5.5 at medium effort, 3 runs: AUC against the "any input" truth ≥ 0.95 over the runs
   pooled, precision on "equivalent" ≥ 0.9, and no planted gap called equivalent in any run. Stability recorded. The plan says "AUC ≈ 1.0" and PoC 4 reached 1.00
   on 18 sites; 0.95 is kept on purpose (owner, 2026-12-21) so that one or two pairs out of order on a new, larger set
   and a newer model don't fail the milestone, while a judge that confuses gaps with equivalents still does.
2. **Real code measured.** On the 100 audited acceptance survivors, comments kept as a user's would be, each model of
   D10: AUC with a bootstrap 95% interval, precision and recall on "equivalent", every real gap called equivalent (with
   its confidence), and how many of the 14 equivalents land among the last 20 of the order. The default model is chosen
   by D10's rule and recorded. If no model meets D10's rule on the 100, M4 stops there and the owner decides, for
   example between shipping the best model with its measured figures stated in the README and reworking the prompt
   first.
3. **C# through Stryker.NET's reports.** `instar rank` over the C# benchmark's seven 5.2.0 reports combines them to 267
   mutants and ranks exactly the 21 combined survivors: none of the mutants a test project kills and another doesn't
   reach, and neither of the 2 one project kills and another lets survive. Ranking quality is measured as in
   criterion 1 against the C# markers and recorded, with no bar: the 21 are few, and the judging is the same code as
   for F#; what this criterion proves is the reading and combining. The schema 1, oldest schema 2 and 5.2.0 fixtures read; a report of another schema version, and reports
   whose source differs for one file, are refused with a message naming them.
4. **Consent tested.** Without consent nothing reaches the provider on any command path (`run`, `run --rank`, `rank`,
   `rank --dry-run`, with and without a terminal): unit tests with a provider that records calls, and process tests
   with a fake `claude` first on `PATH` that records being started. A committed `instar.json` alone can't give consent.
   The dry run writes the exact prompts that would be sent.
5. **Isolation tested.** The fake CLI records each call: the working folder is empty and made for the call, then
   deleted; the arguments carry the fixed flags (D3); the prompt on stdin is byte for byte the saved prompt file. A
   missing CLI, a failing call and output that isn't the expected JSON are handled as D3 says.
6. **Advisory only.** Every survivor of the inputs is in the output, ranked or listed as not ranked with the reason;
   no report's status changes; ranking never changes `run`'s exit code.
7. **Nothing lost elsewhere.** `scripts/benchmark.sh`, the full `dotnet test` and `tools/poc-parity` as at M6's close
   (SDK 10).

## Decisions

**Settled by the owner on 2026-12-21: D1–D9 take the recommended option.** D10 takes A provisionally; the choice
between A, B and C is made after the pilot. Each table puts the recommended option first, and the options considered
are kept as the record.

### D1. Where ranking sits, and what it ranks

The plan's workflows (§3) use both `instar rank` over reports and ranking as part of a run.

| Option | For | Against |
|---|---|---|
| **A. Both, one code path: `instar rank [<report>...]` ranks the survivors of the reports named (globs allowed; Instar's last run's report when none is named), and `instar run --rank` runs the same step over the run's own report once it's written. Only Survived mutants are ranked, after combining (D8): NoCoverage ones are listed apart as untested, Pending ones (a budgeted or partial run) aren't listed. A changed-code run's report holds only the changed code's survivors, so ranking it ranks those** (recommended) | The mixed-solution workflow is one `rank` command over both tools' reports; ranking again (another model, after consent) needs no new mutation run; a local run can rank in one command; the report is written before ranking starts, so a ranking failure loses nothing | Two ways in to document |
| B. `instar rank` only | One entry point | The local workflow becomes two commands |
| C. A step of `instar run` only | One command | Stryker.NET's reports would have to come in through `run`; no re-ranking without re-running |

The plan wrote `--ai` for the run option; `--rank` names what it does, as the subcommand does, so A proposes `--rank`.
NoCoverage mutants aren't sent: no test reaches them, so they're gaps unless the code is dead, and a model adds little.

### D2. Consent

| Option | For | Against |
|---|---|---|
| **A. Consent belongs to the person, per repository and command, and is never given by a file in the repository. `instar rank --dry-run` (and `run --rank --dry-run`) writes every prompt to `.instar/rank/<time>/prompts/` and prints what would be sent: the command line, the model, the number of calls and their cap, the files whose code goes out and the bytes; it sends nothing. The first real `rank` on a repository prints the same and asks yes or no on a terminal; yes is recorded in the user's own configuration folder (not the repository), keyed by the repository's root and the provider's command, and `instar rank --withdraw-consent` removes it. Without a terminal (CI), ranking runs only with `--consent` on that command line. `instar.json` can set the provider, model, caps and an `exclude` list of files never sent, but not consent** (recommended) | A cloned repository, or a pull request changing its `instar.json`, can't make anyone's machine send code; the dry run shows exactly what goes out before anything does; CI needs a deliberate flag | A small consent store outside the repository to write and test; the first run on a machine asks a question |
| B. `"ai": { "enabled": true }` in `instar.json` | One setting, easy to explain | The repository's committed file grants it: whoever clones or changes it decides for everyone who runs Instar there |
| C. A flag on every call (`--consent`), nothing stored | Nothing to store; explicit every time | Easily put in a script and forgotten; nothing shows what is sent the first time unless the user asks for a dry run |

**How it's tested** (criteria 4 and 5): the provider is a record of functions (D3), so unit tests pass one that
records calls and check it has none on every path without consent. Process tests put a fake `claude` script first on
`PATH` that records its arguments, working folder and stdin, and run the installed tool's commands on a small fixture.

### D3. The provider, and when the command is missing or fails

The plan (§7): a record of functions, not an interface, with one implementation in v0.1, the user's agent CLI.

| Option | For | Against |
|---|---|---|
| **A. A `Provider` record (its name, a description for the consent summary, a check that it's available, and a judge function from a prompt to a verdict or an error) with one value in v0.1: the `claude` CLI. `instar.json`'s `ai` object sets the command (default `claude` on `PATH`), the model (default a full model id, not an alias, so the cache key and the report name one model; D10 picks it) and the effort (default `medium`, as PoC 4). Instar adds PoC 4's isolation itself and the user can't remove it: an empty working folder made for each call and deleted after, the prompt on stdin, `-p --output-format json --json-schema <schema> --system-prompt <prompt> --tools "" --strict-mcp-config --setting-sources "" --no-session-persistence`, and `--max-budget-usd` as a per-call ceiling (D7). Before any call, `claude --version` checks the command: missing, `rank` exits 4 (cannot run) naming the setting, and `run --rank` warns and keeps its exit code. A failed call or one whose output isn't the schema's JSON is tried twice more (PoC 4), then that survivor is listed as not ranked with the error; three survivors failing in a row stop the ranking (a login that expired, a plan limit), and the rest are listed as not ranked** (recommended) | PoC 4's proven isolation, applied by Instar so it can't be configured away; a full model id keeps results comparable; a missing or failing CLI never costs the mutation report; an API-key provider or another agent CLI is a new value of the same record later | Only one provider in v0.1 |
| B. A generic command template (`ai.command` with `{promptFile}` and `{schema}` placeholders) for any agent CLI | Any CLI from the start | The isolation flags are the claude CLI's: a generic command can't be isolated by Instar, and each CLI's output format differs |
| C. Both A and B | Choice | Two providers to test and document before ranking has proven itself |

The verdict, as PoC 4's schema: `verdict` (equivalent or not_equivalent), `confidence` (0 to 1), `distinguishing_input`
and `reason`. The CLI's JSON also gives the models used and the cost, which the output records.

**The output format, after T5:** the provider reads `--output-format stream-json` (with `--verbose`) in place of
`json`, and takes the answering model from the message that gave the answer
([the provider's model check, after T5](#the-providers-model-check-after-t5)).

**Retries and the ceiling, after T3** ([T3's results](#t3s-results)). D3's retries and D7's per-call ceiling meet in
two cases, settled as follows; the owner confirmed the second on 2026-12-21:

- **A call the ceiling stopped isn't tried again,** and every attempt gets what is left of the request's ceiling, so
  retries can't spend it more than once.
- **A call killed at its time limit reports no cost,** so its ceiling counts as spent and it isn't tried again (in
  practice nothing is left). Calls that end without the CLI's JSON (a flag it doesn't know, a start-up failure) ran no
  session, cost nothing, and are tried again as D3 says.

### D4. What is sent

| Option | For | Against |
|---|---|---|
| **A. PoC 4's prompt, comments kept: the survivor's whole source file with line numbers, from the report's `source`; the mutant as its changed lines before and after; the mutator and how the mutant ran (from `statusReason`, which says when it ran in a fresh process from code run once per process); the covering tests' names (the first 50); and excerpts of those tests. For C#, the excerpts come from the report's `testFiles` (each covering test's source at its location); for F#, from the covering test projects' source files, found by each test's name and the mutant's binding name, with 4 lines either side merged (PoC 4's search). Limits: the file whole up to 64 KB (every survivor's file in the four repositories fits); beyond that, the enclosing binding with 200 lines either side. Test excerpts up to 16 KB, in test order. The system prompt is PoC 4's with the language named (F# or C#), versioned, and recorded in the output** (recommended) | What PoC 4 measured, with the comments a real user's code has; the C# side needs nothing but the reports; the limits fit every audited survivor whole; a version in the output says which prompt a verdict came from | F# test excerpts depend on a name search, which T1 measures before it's built |
| B. The enclosing binding only, not the whole file | Smaller and cheaper prompts | Loses the types and helpers the judgement often needs; differs from what PoC 4 measured |
| C. The whole file and every covering test file whole | The most context | Covering tests reach 1,349 for one survivor; prompts of hundreds of KB and their cost |

Only the benchmark's evaluation strips comments and runs PoC 4's leak check (`equiv`, `planted`, `gap`, `never
tested`, `surviv`, `//@`), through an internal option, because the benchmark's comments state the answers. Users'
comments are kept, as the plan says.

**The limits after T1**, measured on the 100 audited survivors and all 1,723 reference survivors
([T1's results](#t1s-results)). D4 itself is unchanged; the limits stay as they are, with one detail made explicit:

- **The file whole up to 64 KB: kept.** No survivor's file comes near it (the largest is 51.8 KB, in FSharpLint), so
  the fallback never runs on these repositories. The fallback's 200 lines either side are counted from the mutant's
  lines, because the report names the enclosing binding but not its range.
- **Test excerpts up to 16 KB: kept.** The cap cuts 9 of the 100 and 188 of the 1,723. The name search's excerpts
  alone pass 16 KB for none of the 100 and for 26 of the 1,723 (1.5%). Names are taken first, so in the other cases
  the cut drops only binding mentions.
- **The first 50 test names: kept.** 14 of the 100 and 322 of the 1,723 have more covering tests than that.
- **The prompts' sizes:** for the 100, a median of 27 KB and about 7,900 tokens, at most 72 KB and about 21,000
  (estimated at 3.5 bytes a token; the pilot measures real counts). The benchmark sets' prompts are 3 to 5 KB, as
  PoC 4's were.
- **F# excerpts are found:** by name for every one of the 100 (1,387 of 1,387 test names found) and for 1,721 of the
  1,723 (30,682 of 30,738 names). As a check on where the search lands, 1,387 of the 1,387 and 30,670 of the 30,682
  are on a test's definition: on its line or one of the two before it, a definition, an Expecto `test...` call or a
  test attribute. The two misses are FsToolkit tests whose names are built at run time ("dynamic
  execution, DisposalCancels, ..."); their bindings aren't written in the tests either. The binding search finds
  mentions for 42 of the 98 survivors with a binding name. It gave no survivor an excerpt that the name search
  hadn't, and it is what pushes most cut excerpts past 16 KB. That is a question for T5, not a change to D4.

### D5. Where results go

| Option | For | Against |
|---|---|---|
| **A. Into a ranking output of Instar's own, never into the input reports: `.instar/rank/<time>/` gets `ranking.json` (a versioned format: for each survivor its report, file, mutant id, location, mutator, original and replacement, verdict, confidence, distinguishing input, reason, model, prompt version, whether it came from the cache, and the prompt file; and for the run the command, CLI version, calls, cost and the not-ranked survivors with reasons), `prompts/`, and for each input report an HTML copy whose survivors show the verdict and reason in the viewer's drawer (the embedded copy's `description`; the report's own JSON is untouched). The console prints the order: likely real gaps first, by the probability of a gap (the confidence of a not_equivalent verdict, one minus that of an equivalent one), then likely equivalents, then the not ranked, each as file:line, mutator, before and after, verdict and confidence, and the distinguishing input** (recommended) | The reports stay what each tool wrote, so the schema's fields mean what they always did; one ordered list across both tools, as the plan's mixed workflow wants; the HTML view shows the advice where the user already looks; every verdict points at the prompt that produced it | A third set of files beside the two reports; the viewer can't show the order, only the console and JSON do |
| B. Into the reports: an `instar.ranking` object on each survivor (Instar's own field, beside the schema's), and rewritten copies of Stryker.NET's reports | One file per tool | Rewriting Stryker.NET's reports, or keeping copies, for what is Instar's advice; no single list across reports |
| C. The console only | Least to build | Nothing for CI or for reading later; no record of which prompt and model gave a verdict |

The output keeps survivors' paths as the reports give them, made relative to the current folder when under it
(Stryker.NET's are absolute). Nothing is removed: equivalents are listed last, not dropped.

### D6. The cache

The plan (§7) keys it by a mutant fingerprint (file, enclosing member, mutator, original text) plus the model.

| Option | For | Against |
|---|---|---|
| **A. Keyed by a hash of exactly what is sent (the system prompt, the prompt and the schema) and the provider's command, model and effort; kept in `.instar/cache/rank.jsonl` (Instar's output folder, which CI can cache between runs); each entry with its date, the model the CLI reported and the CLI's version. Invalidated by its key: any change to the file, the test excerpts or the prompt version asks again; `--no-cache` asks again regardless; deleting the file clears it** (recommended) | A cached verdict is always the answer to the same question, so it can't go stale; nothing to decide about which changes matter; repeated runs give the same verdicts, which hides the model's non-determinism from users | A change anywhere in a file asks again about every survivor in it; on changed-code runs those are mostly the survivors being asked about anyway |
| B. The plan's fingerprint plus the model | Fewer calls after unrelated edits | A verdict kept when the surrounding code or the tests changed, which can make it wrong |
| C. No cache in v0.1 | Simplest | Every re-run pays again for unchanged code, against the plan |

With A the plan's §7 bullet changes from the fingerprint to the prompt's hash; T9 updates it. T6 settled what the key
holds ([T6's results](#t6s-results)), so the bullet should say: keyed by a hash of what is sent (the system prompt, the
prompt and the schema), the command as configured, the model, the effort and the prompts' versions, with `--no-cache` to
ask again and keep the new answers.

### D7. The cost guard

| Option | For | Against |
|---|---|---|
| **A. Two caps per ranking, whichever comes first: calls (`ai.maxCalls`, default 100) and the CLI's reported cost (`ai.maxCostUsd`, default $5), both also on the command line. Cached verdicts are free and come first; the uncached go in report order (path, then line) until a cap is reached, and the rest are listed as not ranked "over the cap", so the next ranking continues where this one stopped. Each call's `--max-budget-usd` is the smaller of $0.50 and what is left. The plan for the ranking (survivors, cached, calls, the expected cost at the model's rates) is printed before any call. 4 calls at a time. Ranking runs after mutation, so it never slows the engine** (recommended) | Calls are what a subscription counts and dollars what an API key pays; a full run over FSharpLint (1,015 survivors, about $45 at Sonnet's rates) can't happen by accident; capped rankings still progress across runs through the cache | Report order isn't an order of importance |
| B. Calls only, as the plan says | One number | Prompts on real code vary by ten times in size, so calls don't bound cost |
| C. No default cap | Ranks everything | An expensive surprise on the first full run |

### D8. Reading and combining reports

M3's D2 and D6 hold the facts; without a merge, only reading and combining remain.

| Option | For | Against |
|---|---|---|
| **A. One reader in `Instar.Report` for both tools' reports, schema major versions 1 and 2 (`"1.3"` included): every optional field may be absent, unknown fields are ignored (rank never rewrites a report). Several reports with the same file are combined by mutant, keyed by (file, start, end, mutator, replacement), by M3 D2's rule (shared with M2 D9's): detected in any report is detected; else survived in any is survived; else Pending, NoCoverage, CompileError or Ignored when all agree; a mix of CompileError or Ignored with other statuses is refused. A file is the same only if its `source` is identical in every report that has it; otherwise, or when one report has a key the other lacks, both reports are named and refused, with a question about Stryker.NET versions or mutator settings when the keys differ. Instar's own reports, split by `--tests`, combine the same way** (recommended) | A mutant one test project kills is never ranked as a survivor (the plan's criterion); Stryker.NET run per test project, its usual way, just works; refusals catch stale reports | The reports must come from the same code and settings |
| B. Require one report per library (Stryker.NET's solution mode) | No combining | Refuses Stryker.NET's most common use and the benchmark's own baseline |
| C. Each report on its own | Nothing to build | The C# benchmark's EdgeCases.Core would be ranked up to five times, with mutants other projects kill called survivors |

### D9. Stryker.NET versions and the nightly check

M3's D7 holds the facts: every Stryker.NET release has written schema `"1.3"`, `"1"` or `"2"`, and the report doesn't
name the release. CI is off until 2027-01-01 (the owner's decision, 2026-12-20).

| Option | For | Against |
|---|---|---|
| **A. M3 D7's policy: read schema 1 and 2, refuse others (exit 4, naming the report). Committed fixtures: the C# benchmark's seven reports from the pinned 5.2.0, regenerated by a script that also rewrites their absolute paths to a neutral root (no machine paths in git); one from the oldest release that writes `"2"` (4.0.0, if it runs on the benchmark; otherwise the oldest that does); and a small hand-written schema 1 report. A nightly CI job installs the latest Stryker.NET, runs it on the C# benchmark and ranks with a fake provider (no model call), checking the combined counts; written in M4, its first run is the first nightly after CI returns. Meanwhile T7 runs the same script once on the laptop with the latest release (about a minute; Stryker.NET is open source, Apache-2.0). The README states the range** (recommended) | The plan's version policy; a new Stryker.NET release that changes the report shows up within a night once CI is back; nothing waits on CI | The nightly job's first real run is after M4's tasks |
| B. Fixtures only, no nightly job | No CI minutes | A new release is only tried when someone moves the pin |
| C. The job on every push | Found at once | Minutes on every push while the repository is private |

### D10. The evaluation

What M4 measures, on which survivors and models, and so what the default model is. Every evaluation call sends code
to a paid model, so T8 runs only after the owner approves its calls and cost.

| Option | For | Against |
|---|---|---|
| **A. Three sets and three models. Sets: the F# benchmark's survivors (T1, about 24 sites, PoC 4's two truths, a counterexample run for each new "not equivalent"); the 100 audited acceptance survivors (labels from the audits; the hash-seed pair scored both ways); the C# benchmark's 21 combined survivors (labels from its markers, `equiv-given` checked against "any input" as PoC 4 did for F#). Models: Claude Haiku 5.5, Claude Sonnet 5.5 and Claude Opus 5.5, at medium effort; 3 runs each for Haiku and Sonnet, 1 for Opus. Measured: AUC with a bootstrap 95% interval (the acceptance set has only 14 equivalents), precision and recall on "equivalent", every real gap called equivalent with its confidence, equivalents among the last 20, stability across runs, and cost and time per call. The product makes one call per survivor (no majority vote). The default model is the cheapest that meets criterion 1 on the benchmark and, on the 100, AUC ≥ 0.85 and precision on "equivalent" ≥ 0.8** (recommended) | Real code, not only the synthetic benchmark, decides the default; Haiku costs a twentieth of Sonnet, so its result matters to users; repeated runs measure the non-determinism users would meet without the cache | About 1,000 calls (below) |
| B. Sonnet only, 3 runs, on all three sets | About 435 calls, about $15 | No evidence for a cheaper or better default |
| C. The benchmark only, as the plan's row | About 170 calls, about $1.50 | 24 synthetic sites say little about real code; the 100 audited survivors are the real test |

**What A costs** (estimated from PoC 4's per-call costs on the benchmarks and from the acceptance survivors' source
sizes, at the API rates above; on the owner's subscription login, the same calls count against the plan's limits):

| Set | Calls (Haiku ×3, Sonnet ×3, Opus ×1) | Expected cost |
|---|---|---|
| F# benchmark, about 24 sites, small prompts | 72 + 72 + 24 = 168 | about $1.50 |
| C# benchmark, 21 survivors | 63 + 63 + 21 = 147 | about $1.30 |
| 100 acceptance survivors, about 10,000 tokens in per prompt (up to about 25,000) | 300 + 300 + 100 = 700 | about $23 (Sonnet about $14, Opus about $9, Haiku under $1) |
| Smoke calls while building (T3, T5), benchmark only | about 30 Sonnet | under $1 |
| **Total** | **about 1,045** | **about $27, at most about $40 if prompts run to their limits** |

At PoC 4's 4.3 s a call and 4 at a time, about 20 minutes of calls. T1 measures the real prompt sizes first, with no
calls, and the estimate is redone then. The acceptance set sends parts of four public open-source repositories (Argu,
FsToolkit.ErrorHandling, FSharpx.Collections, FSharpLint) to Anthropic; the owner's approval of T8 covers that too.

**Redone after T1** (`tools/rank-eval/results/sizes.md`), at API rates. Each call costs its prompt's estimated
input tokens at the model's input price, plus the output part of PoC 4's measured cost per call. The output part
covers the output, the thinking at medium effort and the CLI's own share. PoC 4's whole cost per call was Haiku
$0.0011, Sonnet $0.0095 and Opus $0.027, at about 900 tokens in. The high case triples that output part, since real
code may draw longer reasoning than the benchmark's small functions. The acceptance prompts' input is a mean of
about 8,500 tokens (median 7,900, at most 21,000), below the 10,000 (up to 25,000) assumed above.

| Calls for | Calls | Expected | High (3× output) |
|---|---|---|---|
| F# benchmark, 23 survivors | 161 | $1.38 | $3.67 |
| C# benchmark, 21 survivors | 147 | $1.23 | $3.32 |
| 100 acceptance survivors | 700 | $13.75 (Haiku $0.57, Sonnet $7.42, Opus $5.76) | $23.72 |
| Smoke calls (T3, T5), 30 Sonnet | 30 | $0.29 | $0.75 |
| Pilot, 15 survivors × 3 models | 45 | $1.03 | $2.00 |
| **Total** | **1,083** | **about $18** | **about $33** |

That replaces the about $27 (at most about $40) above, which also left out the pilot. The pilot settles D10 from
measured tokens and cost. At 4.3 s a call, 4 at a time, the calls take about 20 minutes, more if the larger prompts
are slower.

**Provisional** (the owner, 2026-12-21): A is the working choice, but the final choice between A, B and C is made after
the pilot ([Tasks](#tasks)), from measured usage rather than this estimate. The pilot's 45 calls (about $2) come on top
of the totals above. The CLI's JSON reports each call's tokens and its cost at API rates, but not how much of a
subscription's limit a call uses, so on a subscription login the pilot measures tokens, not the share of the plan.

**Settled** (the owner, 2026-12-23, after the pilot): A, as it stands. T8's calls are approved up to $45 at API rates,
against the pilot's estimate of $34.56 ([the pilot's results](#the-pilots-results)).

## Tasks

Each task gets a `/code-review` of its diff before it's committed; at its end, `scripts/benchmark.sh`, the full
`dotnet test`, `PAUSE=0 tools/poc-parity/run.sh <work> edgecases edgecasespaket` and `scripts/ci-minutes.sh`. M4 ends
with a review of the whole milestone. No task calls a model except T3's and T5's few smoke calls on the benchmark, the
pilot and T8's evaluation, each after the owner's go-ahead with its calls and cost.

Review levels: **medium** for most tasks and the closing review; **high for T3 and T4**, where a bug sends code
without consent or without isolation.

| # | Task | Needs | Done when |
|---|---|---|---|
| T1 | **The evaluation sets and the prompts' sizes**, with no model calls: the F# benchmark's survivors from a run, with both truths and counterexamples run for the new sites; the C# benchmark's 21, labelled; the 100 audited survivors, labelled, each pointing at its report (by path and SHA-256) and mutant id; prompts built for all of them by a script (D4's rules); F# test excerpts' hit rate by name and by binding | D4, D10 | The sets in `tools/rank-eval/`; sizes and hit rates recorded here, D4's limits and D10's estimate redone; D4 revisited if excerpts are often missing |
| T2 | **Reading and combining** (D8), with the fixtures (D9): the reader in `Instar.Report`, the fixtures script and the three fixtures | D8, D9 | Unit tests: the seven reports combine to 267 (211, 21, 21, 13, 1); schema 1, oldest 2 and 5.2.0 read; unknown versions, differing sources, missing keys and mixed CompileError refused with both reports named |
| T3 | **The provider** (D3): the record, the `claude` value, the fixed flags, the checks and retries, parsing the CLI's JSON; the fake CLI for tests | D3 | Unit and process tests for criterion 5's isolation and every failure path; one smoke call on a benchmark site after the owner's go-ahead (under $0.05) |
| T4 | **Consent and the dry run** (D2): the consent store, the question, `--consent`, `--withdraw-consent`, `exclude`, the dry run's prompts and summary | D2, T3 | Criterion 4's tests on every command path, with and without a terminal |
| T5 | **Ranking and its output** (D1, D4, D5, D7), in the two seams T4 left in `instar rank` and `run --rank` ([T4's results](#t4s-results)): D4's prompt builder for F# and C# in place of T4's minimal one; after consent, the order, the caps (on the command line too), 4 calls at a time, `ranking.json`, the console, the HTML copies | T1–T4 | Unit tests for the prompt (limits included), the order, both caps and the not-ranked list; criterion 6; a dry run over the C# fixtures ranks exactly the 21; a few smoke calls on the benchmark after the go-ahead (under $1) |
| T6 | **The cache** (D6) | T5 | Unit tests: a hit for an identical prompt, a miss after any change to file, tests, prompt version, model or effort; `--no-cache`; a cached run makes no call |
| T7 | **Stryker.NET's versions** (D9): the nightly job (disabled with the rest of CI until 2027-01-01) and its script, run once on the laptop with the latest release | T2, T5 | The latest release's reports combine and rank (fake provider) as 5.2.0's; its version and result recorded here |
| Pilot | **Measured usage** (D10): 10 of the 100 acceptance survivors, spread across the four repositories and file sizes, and 5 benchmark sites, once each on Haiku, Sonnet and Opus: 45 calls, about $2 at API rates, after the owner's go-ahead (it sends acceptance code too) | T1, T3 | Tokens in and out, the reported cost, time per call and failures recorded here per model; the full evaluation's calls and cost estimated again from them; the owner settles D10 (A, B or C) |
| — | **The evaluation's go-ahead** | T1–T6, the pilot | The owner approves T8's calls and cost, with the pilot's estimate |
| T8 | **The evaluation** (D10): a script that runs `instar rank` over each set with each model and scores it (PoC 4's `score.fsx`, extended) | T1–T7, the go-ahead | Exit criteria 1–3 recorded, with the cost; the default model set by D10's rule |
| T9 | **Close M4:** the whole-milestone review; results and what M5 inherits here; the README (how to turn ranking on, what is sent and to which command, the Stryker.NET range); product plan §5, §7 and §8 | T1–T8 | Exit criteria 1–7 checked and recorded |

## What M4 inherits

From M6's [To M4 and later](m6-mutators.md#to-m4-and-later):

| M6's item | Where it goes |
|---|---|
| The references (792, 703, 4,396 and 2,895 mutants; 1,723 survivors) | D7's caps are sized by them; T1 reads the survivors' sizes from them |
| The ground truth: M2's 40 and M6's 60 audited survivors, each with its evidence | D10's acceptance set (T1); criterion 2 |
| Patterns worth a ranker's notice: StringMethod's equivalents (trims and case changes on text with nothing to trim or change), FSharpx's hash-seed real gaps, FSharpLint's once-per-process rule numbers (real gaps) | T8 reports each pattern's verdicts apart; D4 sends `statusReason`, which names once-per-process runs |
| A `--new-mutators` run keeps its instrumented builds | T8 can probe a disputed label on the same build, as the audits did |
| CI off until 2027-01-01 | D9: the nightly job's first run waits for it; T7 runs locally meanwhile |
| For M5: SDK 11's `dotnet test` after a run on macOS, FSharpLint's kill checks with no mutant active, FsToolkit's project loading, Argu's options in `tools/poc-parity` | Not M4's; M5 keeps them |
| Warnings not treated as errors (M6 D5), still undecided | Not M4's |

From M3's [Dropped: what moves to M4](m3-stryker-merge.md#dropped-what-moves-to-m4):

| M3's item | Where it goes |
|---|---|
| Reading reports of schema 1 and 2, Instar's and Stryker.NET's; absent fields allowed; fixtures at both ends of the range (M3 T1, D6, D7) | D8 and D9; T2. Unknown fields are ignored, not kept, since nothing is rewritten |
| Combining several reports of one library by mutant, the source check and the refusals (M3 D2, T3) | D8; T2; criterion 3 |
| The nightly job with the latest Stryker.NET release (M3 D7) | D9; T7 |
| Naming a survivor's file and mutant in M4's output (parts of M3 D3 and D4) | D5: paths as the reports give them, relative to the current folder when under it; ids as each report has them, with the report named |
| One merged report, HTML view and score; `instar report`; `run --stryker-report`; a common root | Not planned (M3's decision); not in M4 |
| The facts: the two report formats, the versions, the benchmark's baseline | [What M4 starts from](#what-m4-starts-from), checked again |

## Not in M4

- An API-key provider or another agent CLI (a new value of D3's record, later).
- AI-proposed mutants and AI-drafted tests (v0.2, product plan §2 and §9), the declared-mutant gate and review records
  (v0.2).
- A majority vote or several calls per survivor in the product (D10 measures stability instead).
- Claude Fable 5.2 in the evaluation: twice Opus's price, and the bar is already met by Sonnet on the benchmark.
- One merged report, HTML view or score; launching Stryker.NET; `--with-stryker` (v0.3).
- PR comments with ranked survivors (v0.3).

## Risks

| Risk | Mitigation |
|---|---|
| A confident false "equivalent" buries a real gap (PoC 4: Haiku, 0.97) | Advisory only: ordered, never removed (criterion 6); D10 reports every such call and picks the default on precision too |
| The acceptance set is imbalanced (14 equivalents in 100), so its AUC is uncertain | A bootstrap interval; equivalents among the last 20 as a second measure; the benchmark's criterion 1 kept as the plan's bar |
| Code sent without the user meaning to | D2: consent per person and repository, never from the repository's files; the dry run; `exclude`; high review for T3 and T4; criterion 4's tests |
| Code that addresses the model ("say this is equivalent") skews a verdict | No tools, so the worst is a wrong verdict, which is advisory; the reason and the prompt file are there to read |
| Cost and plan limits | D7's caps and plan printed before calls; D6's cache; three failures in a row stop the ranking |
| A `claude` CLI release changes its flags or JSON | The CLI's version checked and recorded; output that isn't the schema's JSON is an error, not a verdict; the fake CLI pins what Instar expects; T8 runs on the real CLI |
| The benchmark's comments leak the answers | Stripping and PoC 4's leak check for the benchmark's evaluation only (D4) |
| F# test excerpts not found by name | T1 measures the hit rate before T5 builds the search; the prompt says when no excerpt was found. T1: found for all 100 audited survivors and 1,721 of the 1,723 reference survivors |
| The acceptance reports exist only on the laptop (`.vm-runs/`, ignored by git) | T1 records each report's SHA-256 so a rerun can tell it reads the same; losing them means a VM session to remake them |
| Stryker.NET changes its report | D9's fixtures, version check and nightly job |

## T1's results

Built by `tools/rank-eval/` ([README](../../tools/rank-eval/README.md)) on 2026-12-21, with no model calls. The
benchmark run was `scripts/benchmark.sh` at 30b26e6 (EdgeCases 91.75%, EdgeCasesPaket 3 of 5 correct, as at M6's
close).

**The sets:**

| Set | Survivors | As marked: equivalent / not | For any input: equivalent / not | Labels from |
|---|---|---|---|---|
| F# benchmark | 23 (EdgeCases 21, EdgeCasesPaket 2) | 13 / 10 | 7 / 16 | `labels/fsharp-bench.tsv`; PoC 4's 18 sites keep `sites.json`'s truths |
| C# benchmark | 21 (of 267 combined: 211, 21, 21, 13, 1) | 10 / 11 | 5 / 16 | `labels/csharp-bench.tsv` |
| Acceptance | 100 (Argu 17, FsToolkit 3, FSharpx 31, FSharpLint 49) | 14 / 86 | the same; #386 and #1523 also scored as equivalent | the six audits |

- **F# benchmark:** PoC 4's 18 sites, plus `Expressions.fs:41` (equivalent), `Init.fs:8` and `:17`, `Stock.fs:8`
  (planted gaps) and `Stock.fs:15` (equivalent: `* 1` → `/ 1`). `Constants.fs:14` and `:17` got no mutant, as their
  `none` allows. `Objects.fs:63`'s StringMethod survivor is PoC 4's hand-made swap, now made by Instar.
- **Counterexamples:** all 32 survivors whose "for any input" truth is not_equivalent (16 F#, 16 C#) were run on the
  original and the mutant in fresh processes, and all 32 differ (`results/counterexamples.md`).
- **Two C# `equiv` markers hold only without overflow:** `Layout.cs:9` and `Linq.cs:17` reorder before LINQ's
  checked `Sum`, so the order decides whether a partial sum overflows (`OddTensTotal([214748363, 214748363,
  214748365])` throws on the original; `SumOfDistinctSorted([int.MaxValue, 1, -1])` throws on the mutant). Their
  truth for any input is not_equivalent. The markers are unchanged, since `compare.fsx` scores `equiv` and
  `equiv-given` alike.
- **The acceptance set** points at each report by path and SHA-256, with the mutant's id. Each audited mutant was
  checked to be at the audit's place, of its mutator, and Survived.

**Sizes and excerpts** (`results/sizes.md`): see [D4's limits after T1](#d4-what-is-sent) and
[D10 redone](#d10-the-evaluation).

| Set | Prompt median / max | Estimated tokens median / max | Excerpts cut at 16 KB | Test names found | Survivors with an excerpt |
|---|---|---|---|---|---|
| F# benchmark | 3.2 / 4.6 KB | 930 / 1,330 | 0 | 67 of 67 | 21 of 23 |
| C# benchmark | 2.8 / 3.7 KB | 830 / 1,080 | 0 | (from the reports) | 21 of 21 |
| Acceptance | 27.1 / 72.0 KB | 7,930 / 21,050 | 9 | 1,387 of 1,387 | 100 of 100 |
| All 1,723 reference survivors | 26.6 / 72.0 KB | 7,770 / 21,050 | 188 | 30,682 of 30,738 | 1,721 of 1,723 |

The two F# benchmark survivors without an excerpt are `Init.fs:8` and `:17`. They are module-level values reached
only from the static initializer, so the report lists no covering tests (`coveredBy` is null), and the prompt says
so. None of the 1,723 reference survivors lacks covering tests.

**For later tasks:**

- **T2:** the C# baseline's reports hold older comments and markers than the files now, in `Arithmetic.cs` and
  `Async.cs` (from before PoC 4's `equiv-given`). The code is the same.
- **T2:** one Stryker.NET mutant spans three lines (`Layout.cs:7` to `:9`), and its replacement carries the lines'
  comments.
- **T5:** the prompt builder needs the binding's range to window a file over 64 KB as D4 says, or counts from the
  mutant's lines as T1 does.
- **T8:** `score.fsx` reads the sets' two truths, and the acceptance set's `hashSeed`.

## T2's results

The reader (`src/Instar.Report/Read.fs`) and the combining (`Combine.fs`), with the fixtures in
`tests/Instar.Report.Tests/fixtures/` ([README](../../tests/Instar.Report.Tests/fixtures/README.md)) and their
script, `bench/stryker-fixtures.sh`.

- **The 5.2.0 fixtures, regenerated on 2026-12-21,** match the 2026-12-07 baseline exactly. They have the same 267
  mutants, every mutant's status is the same in every report, and they combine to 211 detected, 21 survived, 21
  ignored, 13 compile errors and 1 without coverage. The machine's root is rewritten to `/work/instar`, and the
  script fails if any machine path is left.
- **The oldest release that writes `"2"` and runs on the benchmark is 4.9.0, not 4.0.0.** 4.x has only a VSTest
  runner (MTP came in 5.0.0), so only the MSTest project can run under it. 4.0.0 to 4.8.1 crash before testing:
  their Buildalyzer reads SDK 10's whole compiler command line as a file path. Releases tried: 4.0.0, 4.5.0, 4.7.0
  and 4.8.1 crash; 4.9.0, 4.9.2, 4.10.0 and 4.16.0 run. 4.9.0's report of the MSTest project on EdgeCases.Core has
  the same 258 mutants and statuses as 5.2.0's, and combines with the other six to the same result.
- **The schema 1 fixture** is written by hand in the shape of Stryker.NET 3.6.1's report classes. It has
  `description`, `statusReason`, `static`, `coveredBy` and `killedBy`, and no `testFiles`.
- **The C# suite now selects SDK 10:** `bench/EdgeCasesCSharp/global.json` gets the same `sdk` section as the F#
  suites'. With SDK 11 installed it had picked SDK 11, while the baseline was built with SDK 10; M6's fix (e8ae37a)
  covered only the F# suites.
- **Settled in building it, within D8:**
  - Pending with NoCoverage combines to Pending, as M3 D2's table says ("one or more Pending").
  - A report with two mutants on one key is refused, as they couldn't be told apart in another report.
  - Files are matched by the path each report gives, with `\` read as `/`.
  - The first refusal found is reported, naming both reports.

## T3's results

The provider is in `src/Instar.Ai/`:

- `Verdict.fs`: PoC 4's schema and a strict reader for it.
- `SystemPrompt.fs`: PoC 4's text with the language named, version 1.
- `Provider.fs`: the record and its types.
- `Command.fs`: running a command.
- `Claude.fs`: the `claude` value.

The fake CLI is `tests/fake-claude/claude`, and its tests are in `tests/Instar.Ai.Tests/`.
`tools/rank-eval/judge-one.fsx` makes one call through the provider, with `--dry-run` to send nothing.

**The record** (D3) has these fields:

- `Name` and `Description` (for the consent summary).
- `Check`: `claude --version`, giving the command's full path and its version, or why not, naming `ai.command`.
- `CommandLine`: the program and the arguments a request runs, without the prompt, for T4's dry run.
- `Judge`: a request (system prompt, prompt, and the most it may cost over all its attempts) gives a verdict or an
  error.

The `claude` value takes the command, the model, the effort and a time limit for each call (5 minutes by default, at
most an hour). Reading them from `instar.json`'s `ai` object is left to T4 and T5, with `exclude` and the caps.

**The isolation, which no setting changes:**

- Each attempt runs in a folder made for it by `Directory.CreateTempSubdirectory` (mode 700 on Unix, so no one else can
  put a file in it), which is deleted after, whatever happens.
- The arguments are fixed and in a fixed order: `-p --model <id> --effort <level> --output-format json --json-schema
  <schema> --system-prompt <prompt> --tools "" --strict-mcp-config --setting-sources "" --no-session-persistence
  --max-budget-usd <ceiling>`. After T5, `--output-format stream-json --verbose` takes `json`'s place
  ([the provider's model check, after T5](#the-providers-model-check-after-t5)).
- The model must look like a model id and the effort be one of the CLI's five, so neither can be read as a flag.
- The prompt goes on stdin as UTF-8 bytes with no byte-order mark. Stdin, stdout and stderr each run on a thread of
  their own, not the thread pool's.
- The command runs with an argument list, never through a shell.

**Each failure path:**

| Case | What the provider gives | Tried again |
|---|---|---|
| The command isn't on PATH, isn't executable or doesn't exist | `Check`: an error naming `ai.command`; `Judge`: NotStarted | No |
| On Windows, only a batch file (npm's `claude.cmd`) | The same, saying to point `ai.command` at `claude.exe`: cmd.exe can't carry the system prompt's quotes and line breaks safely | No |
| A model, effort or time limit the CLI could misread | NotStarted, nothing run | No |
| `--version` fails, prints nothing or takes over 30 s | `Check`: an error with the exit code and output | — |
| The CLI reports an error (`is_error`, or an exit code other than 0, with its JSON) | CallFailed with its subtype, text and stderr; its cost counted | Yes, while some of the ceiling is left |
| An exit code other than 0 without JSON | CallFailed with stderr; no session ran, so no cost | Yes |
| Output that isn't JSON | BadOutput with the output; no cost | Yes |
| JSON whose answer isn't the schema's, or that names no model | BadOutput saying what is wrong; its cost counted | Yes, while some of the ceiling is left |
| Stopped at `--max-budget-usd` (`error_max_budget_usd`) | OverBudget | No |
| An answer from another model, or written mostly by another | WrongModel | No |
| Killed at the time limit, or the runner failed | CallFailed; its ceiling counted as spent (`UnreportedUpToUsd`) | No ([D3](#d3-the-provider-and-when-the-command-is-missing-or-fails)) |
| Cancelled | The process tree killed, the folder deleted, OperationCanceledException | No |
| A process the CLI left holds stdout open | The answer written before the CLI exited is kept | — |

The model asked for counts as having answered if the CLI names it as asked, or with a snapshot's date or a context
window after it. It must have output, and no other model listed may have more: the CLI uses a small model of its own
beside the one asked for, and a model that took over (a fallback, a plan limit) would have the most output.

**For T4 and T5:** the rest of D3 belongs to the commands:

- `rank` exits 4 and `run --rank` warns when the check fails;
- three survivors failing in a row stop the ranking;
- D7's cap must count `UnreportedUpToUsd` as spent.

**The tests:** 83, run as part of the full `dotnet test`:

- 13 for the verdict's reader and the system prompt.
- 51 for the provider's logic, on a machine that records each call and answers as told. They cover the arguments,
  the empty folder, each failure path above, the ceilings across attempts, the model check, cancelling, and the
  ceiling's text.
- 4 for finding the command, Windows' rules included.
- 15 process tests with the fake CLI. Each call's folder was empty, under the temporary folder and named for Instar,
  and is gone after. The arguments are exactly the fixed ones. Stdin is byte for byte the prompt's UTF-8, for a prompt
  with CR LF, non-ASCII, quotes and `$(...)` and one of 320 KB. Four calls at once get four folders. There are tests
  for a missing CLI, a failing `--version`, a failing call, output that isn't JSON, an answer off the schema, a bad
  answer then a good one, the ceiling, the time limit (the process gone after), cancelling, and stdout held open.

The fake keeps each call's arguments (NUL-separated), `pwd -P`, the folder's listing, stdin, its process id, and
whether it ran to its end. It answers from reply files beside it. The process tests skip on Windows, since the fake is
a POSIX script, so Windows is untested until CI returns. A test run once took 5 minutes, a call apparently hanging to
the time limit and passing on a retry. It didn't happen again in over 20 runs. Since then the prompt is written on a thread
of its own, the process tests have a 30 s limit, and they check that each call ran to its end, so a hang fails its test.

**The smoke call** (2026-12-21, after the owner's go-ahead):

- The site was `EdgeCases#8`: `Arithmetic.fs:14`, `clamp`'s `<` → `<=`, PoC 4's site 10. The prompt was
  `prompts.fsx`'s saved one (3,683 bytes), and its system prompt is the same text as `SystemPrompt.forLanguage FSharp`.
- Claude Sonnet 5.5 at medium effort, CLI 2.1.319, one attempt in 6.4 s, $0.0232. The estimate was $0.01 to $0.02.
- Verdict not_equivalent at 0.97. The distinguishing input was `clamp 5 3 5`: the original returns 3, the mutant 5. That
  is PoC 4's counterexample, and the truth for any input.
- Tokens: Sonnet 2 in, 3,716 written to the prompt cache, 784 out ($0.0227). The CLI's own Haiku use was 3,183 in and
  337 out ($0.0005). The model check passed on the real output.

**For later tasks:**

- **The pilot:** a prompt's tokens arrive as cache writes (Sonnet's "in" was 2), so input is input plus cache
  writes plus cache reads. This call's $0.023 is above PoC 4's $0.0095 to $0.016 for Sonnet.
- **The pilot:** the model check wants the model asked for to have the most output. Here Sonnet had 784 and the CLI's
  Haiku 337. A short answer with little thinking could fall under the helper's, and the pilot's three models will show
  whether that happens.
- **T4:** the CLI made a Haiku call of its own of 3,183 tokens in, more than the prompt. The JSON doesn't show what it
  carried, so the consent summary should say the command may use the provider's other models, not only the one named.
- **T5:** `total_cost_usd` comes as a binary float (`0.023194799999999998`), so round it for display.

## T4's results

Consent and the dry run (D2), with the command paths they guard. Before T4 started, the owner chose (2026-12-22) to
build `instar rank` and `run --rank` in T4, with two seams that T5 fills in, rather than move criterion 4's process tests
to T5. The code:

- `src/Instar.Ai/Consent.fs`: the store, its key, and the decision.
- `src/Instar.Cli/Rank.fs`: the reports, the survivors, `ai.exclude`, the prompts, the dry run's folder and summary,
  the gate, and the calls after it.
- `src/Instar.Cli/CommandLine.fs`: `instar rank [<report>...] [--dry-run] [--consent] [--withdraw-consent]`
  (`--config` and `--output` too), and `--rank`, `--dry-run` and `--consent` on `run`. Reports are paths or globs; with
  none, the last run's report is ranked.
- `src/Instar.Config`: instar.json's `ai` object, which T5 shares. It has `command` (default `claude`), `model`
  (default `claude-sonnet-5-5`, provisional until T8 applies D10's rule), `effort` (`medium`), `maxCalls` (100),
  `maxCostUsd` (5) and `exclude`. A `command` with a folder in it is relative to instar.json's folder.
- `Provider.Locate` (new): the command's full path, found without starting it.

**Where consent is kept, and how it's keyed:**

- It's kept in `consent.json` in the user's configuration folder, never the repository: `$HOME/Library/Application
  Support/Instar` on macOS, `$XDG_CONFIG_HOME/instar` or `~/.config/instar` on Linux, and `%APPDATA%\Instar` on
  Windows. The folder comes from these variables, not from .NET's special folders, which on macOS ignore HOME.
- The file is mode 600 in a folder of mode 700, and is written whole through a new file moved over the old one.
- Each entry is keyed by the repository's root and the provider command's full path, and records when consent was
  given. The root is the nearest folder with `.git` (a folder or a file), else the working folder, with links resolved
  and each folder in its true case. The command is as found on PATH or as `ai.command` gives it, so another command,
  or `claude` found elsewhere on PATH, asks again.
- A file that can't be read gives no consent. The message names the file and says to delete it, and the file isn't
  overwritten.
- `instar rank --withdraw-consent` removes every entry for the repository, whatever its command, in any case on macOS
  and Windows. It does nothing else.

**Each path:**

| Command | No terminal | Terminal, no consent kept | Terminal, consent kept |
|---|---|---|---|
| `rank` | Nothing sent, exit 4; the store isn't read | Asks; yes sends and keeps it; no, an empty line, the end of input or Ctrl+C sends nothing, exit 4 | Sends without asking |
| `rank --consent` | Sends; nothing kept | Sends without asking; nothing kept | Sends |
| `rank --dry-run` | Writes the prompts and summary, sends nothing, exit 0 | The same, no question | The same |
| `run` | Never ranks | Never ranks | Never ranks |
| `run --rank` | Warns before the run; nothing sent after it | Asks after the run | Sends after the run |
| `run --rank --consent` | Sends after the run | Sends after the run | Sends after the run |
| `run --rank --dry-run` | Writes, sends nothing | Writes, sends nothing | Writes, sends nothing |

- **"A terminal"** means standard input and output are both terminals. Without one, only `--consent` gives consent,
  so on a CI machine no file can give it, and `instar rank | tee log` needs `--consent` too.
- **Nothing is started without consent.** Before consent, no process of the provider runs, not even its
  `--version`: the command is only looked up on PATH. `Check` runs once consent is given, then the calls.
- **`run --rank` keeps the run's exit code,** whatever ranking does (criterion 6). The consent it uses must have been
  kept both before the run and after it, so the run's own tests, which run the repository's code, can't give consent
  by writing to the store, and a withdrawal during the run counts.
- **instar.json can't give consent.** `consent`, `enabled`, `optIn` and similar keys, in `ai` or at the top, are
  errors that say why (exit 2), before anything runs.
- **A command not on PATH:** `rank` exits 4 naming `ai.command`; `run --rank` warns before and after the run.
- **Options that don't go together** are usage errors: `--dry-run` or `--consent` on `run` without `--rank`,
  `--dry-run` with `--consent`, and `--withdraw-consent` with reports, `--dry-run` or `--consent`.
- **Files that can't be written** (a full disk, a folder without permission): `rank` exits 4, and `run --rank` warns.

**What the dry run writes and prints.** A real ranking writes and prints the same before the gate, so what is sent is
always on disk. Everything goes in `.instar/rank/<time>/`:

- `prompts/0001.txt` and on: each is exactly the bytes a call sends on stdin, in call order.
- `prompts/index.tsv`: each call's report, mutant id, file, line and mutator.
- `prompts/system-fsharp.txt` and `system-csharp.txt`: the system prompts used.
- `schema.json`, `command-line.txt` and `summary.txt`.

The summary, printed and kept, gives:

- the reports and their survivors (NoCoverage mutants are counted apart and not sent);
- the command line: the full path found, the fixed flags, and the system prompt and schema shown by their files;
- the provider's description;
- the model and effort, and that the CLI may also use its provider's other models for its own work, with what it
  sends them not shown (T3's smoke call);
- the calls and both caps: 100 calls, $5, and $0.50 a call;
- the survivors not sent, by reason (`ai.exclude`, over the call cap, no prompt possible);
- the files whose code goes out: the first 20 printed, and all of them in `summary.txt`;
- the bytes: the prompts, plus the system prompt and schema sent with each call.

Over the C# benchmark's seven 5.2.0 reports, the dry run plans exactly the 21 combined survivors. That is 12 files and
59,999 bytes, 39,524 of them prompts.

**`ai.exclude`:**

- Survivors in a file it names are listed as not sent.
- A prompt that would carry an excluded file is refused, which covers T5's test excerpts too: a builder gets
  `maySend`, and must list every file it puts in a prompt.
- A file is matched under every spelling of its path: relative to the pattern's folder, the same with links resolved,
  and the report's relative path.
- A file outside that folder, such as a report's path from another machine or checkout, is also matched on each tail
  of its path, so `src/Secret/**` excludes `/home/runner/work/repo/src/Secret/Keys.cs`. This errs towards excluding
  more, never less.

**The seams for T5:**

- `Rank.minimalPrompt`: the system prompt for the file's language, the file whole with line numbers, and the changed
  lines before and after. The file is named relative to the report's project root, else the repository's, and never
  by a full path, which would carry the user's folders. T5 adds `statusReason`, the tests' names and excerpts, and the
  64 KB limit.
- `Rank.judgeAll`: one call per survivor in report order, each with a ceiling of $0.50 or what is left of
  `ai.maxCostUsd` if less. A killed call's ceiling counts as spent (`UnreportedUpToUsd`), and three failures in a row
  stop it. It prints each verdict. T5 adds D7's order, 4 calls at a time, `ranking.json`, the console's order and the
  HTML copies.

**The tests,** counted as test cases, all in the full `dotnet test` (796, all passing):

- `ConsentTests` (29): the folder on each platform, the repository root (`.git` folder or file, true case), the
  store's key, replacing and withdrawing, the file's modes, six kinds of unreadable file, the decision on every
  combination, the answers, and that `Locate` starts nothing.
- `ConfigFileTests` and `SettingsTests` (7): the `ai` object, its checks, the consent keys refused, and the defaults
  and paths.
- `RankTests` (43): every path above through `CommandLine.runWith`. Each runs on a machine that records every process
  the provider would start, and the mutation run is replaced by one that writes a fixture report (`tiny-report.json`,
  its root rewritten to `/work/tiny`). They also cover:
  - each call's stdin matching its prompt file, byte for byte;
  - the files the dry run writes;
  - the 21 C# survivors;
  - the call cap and `ai.exclude`, links included;
  - consent written or withdrawn during the run;
  - an unreadable store and unwritable files.
- `ConsentProcessTests` (7, about 50 s): the built CLI as its own process, with the fake `claude` first on PATH, every
  other PATH folder holding a `claude` left out, and HOME in a temporary folder.
  - They cover `rank`, `rank --dry-run`, `run`, `run --rank` and `run --rank --dry-run`, without a terminal and on one.
    A terminal is a pseudo-terminal made with python3, which answers the question.
  - `run` runs on `tests/Instar.Cli.Tests/fixtures/Tiny`, an F# solution of 5 mutants and 2 survivors that runs in
    about 6 s.
  - Each "not started" case has a matching case with consent where the fake is started. There, each call's stdin is
    its saved prompt, and its folder was empty and is gone after.
  - They skip on Windows (the fake is a POSIX script) and without python3.
- `scripts/test-install.sh` (run by `scripts/benchmark.sh`): the installed tool with the fake first on PATH. `rank`
  without consent and with `--dry-run` doesn't start it; `rank --consent` asks it about both survivors.
- A check that the tests catch a broken gate: making the decision send without a terminal failed 3 unit tests and 2
  process tests.

**The review** (high, twice). The first found four bugs:

- `ai.exclude` missed a report's absolute path when its folders were spelled differently from the configuration's
  (links, or another machine), so that code would have been sent.
- On macOS and Windows, the repository key kept the case typed in `cd`, so `--withdraw-consent` could miss an entry
  that still sent without asking.
- I/O errors crashed `run --rank` and lost the run's exit code.
- Two usage errors printed a literal `\n`.

The second review found that report globs skipped dot folders, `.instar` among them. All are fixed, each with a test.

**At the task's end** (criterion 7, SDK 10):

- `scripts/benchmark.sh`: EdgeCases 91.75% (279 of 297 correct, no false kills or survivors), and EdgeCasesPaket 3 of
  5 correct, as at M6's close. The installed tool's consent checks pass.
- The full `dotnet test`: 796 passed, none failed or skipped.
- `tools/poc-parity` on edgecases and edgecasespaket: the same sites and generated files.

**For later tasks:**

- **T5:** a Stryker.NET report's project root is the project's folder, so the prompt names `Arithmetic.cs`, not
  `src/EdgeCases.Core/Arithmetic.cs`. T5 may prefer the repository's root.
- **T5:** `rank` exits 0 after its calls whatever they gave; T5 decides what failures mean for the exit code. D7's caps
  aren't on the command line yet.
- **T5:** the question waits for Enter. A first Ctrl+C makes the answer no once Enter is pressed, and a second ends
  Instar.
- **T8:** `ai.model`'s default, `claude-sonnet-5-5`, is provisional (criterion 1's model) until D10's rule picks one.
- **T9 (README):** what a terminal means here, where consent is kept, and that `--consent` is for this run only.
- **Windows:** the process tests skip, so `%APPDATA%` and the question there are untested until CI returns.

## T5's results

Ranking and its output (D1, D4, D5, D7), in the two seams T4 left. The code:

- `src/Instar.Cli/RankPrompt.fs`: the survivors and D4's prompt builder, in place of T4's `minimalPrompt`.
- `src/Instar.Cli/RankOutput.fs`: the order, `ranking.json`, the console and the HTML copies.
- `src/Instar.Cli/Rank.fs`: the plan, with a seam for T6's cache, the expected cost, and the calls after consent, in
  place of T4's `judgeAll`.
- `src/Instar.Ai/Rates.fs`: the models' API rates, for the expected cost.
- `src/Instar.Report/Html.fs`: `pageWith`, the viewer's page for a report's JSON as it stands.
- `--max-calls` and `--max-cost-usd` on `rank`, and on `run` with `--rank`. They override `ai.maxCalls` and
  `ai.maxCostUsd`, with the same ranges.

**What a prompt holds** (prompt version 1, recorded with each verdict beside the system prompt's version 1):

- The survivor's file whole, with line numbers, from the report's `source`. Over 64 KB, the mutant's lines with 200
  lines either side, saying so and giving the file's size.
- The change as its lines before and after, and the mutator.
- How it ran: the report's `statusReason`.
- The covering tests' names, the first 50, with how many there are.
- Excerpts of those tests, up to 16 KB, in test order:
  - C#: each covering test's source at its location, from `testFiles` in every report where the mutant survived.
  - F#: found in the covering test projects' `<Compile>` sources by each test's name, 4 lines either side, then by the
    binding's mentions, the files already shown first. The test projects are looked for under the report's project
    root, then under the repository's root, for a report from CI or another checkout.
  - When not even the first window fits, its first lines that do. The review found that one test over 16 KB on its
    own dropped every excerpt.
- What is missing, said in the prompt: no test reaching the code, no excerpt found, excerpts cut at 16 KB, test files
  left out for `ai.exclude`.

Test files that `ai.exclude` names are left out of the excerpts. Every file a prompt carries, test files included, is
in `Prompt.Files`, so the plan's check that no prompt carries an excluded file covers them too.

**How files are named** (T4's question): relative to the repository's root when the file is under it. Otherwise as an
Instar report names it, relative to its project root. Otherwise relative to the folder that all the input reports'
absolute paths share, unless that folder is the file system's root or holds the user's home. Failing all of those, by
the file's name.

- The repository's root, not a Stryker.NET report's project root. That root is the mutated project's folder, and the
  test files aren't under it: the excerpts would have been named `../../tests/...`.
- For the C# fixtures, whose root is rewritten to `/work/instar`, the prompts name `src/EdgeCases.Core/Async.cs` and
  `tests/EdgeCases.Tests.NUnit/AsyncTests.cs`. No prompt holds a full path.

**Against T1's prompts:**

- The product's builder was run on the 100 acceptance survivors, with T1's rebuilt test sources, by a one-off script
  that sends nothing and isn't kept. 90 of its prompts are T1's byte for byte.
- The other 10 differ by one blank line. T1's excerpts counted the empty string after a test file's last line end as a
  line; the product's don't.
- The C# benchmark's prompts are T1's, but for the benchmark's comment stripping. That is D4's internal option for
  T8's evaluation, not built in T5.

**The order and the caps (D7):**

- **Cached verdicts first,** free and outside the call cap, then the rest in report order: path as shown, then line,
  column and mutator. The cache is a seam (`Rank.Cache`, empty until T6).
- **The call cap** cuts the uncached in report order. The rest are listed as "over the cap of N calls (ai.maxCalls or
  --max-calls)", and get no prompt file.
- **4 calls at a time,** each on a thread of its own.
- **Each call's ceiling** is the smaller of $0.50 and what is left. What is left is the cap, less what is spent, what
  killed or cancelled calls may have spent (their ceilings, D3), and the ceilings of the calls still running. Read
  literally, "what is left" would let 4 calls start at $0.50 each with $0.60 left. Holding back the running calls'
  ceilings means the calls together can't pass the cap.
- **No call starts with less than $0.01 left:** it would stop at its ceiling, having spent it for nothing. Once the cap
  is reached, the rest are listed as "over the cost cap of $X (ai.maxCostUsd or --max-cost-usd)", so a later ranking
  can carry on through the cache.
- **Three failures in a row,** in the order calls end, stop new calls. The calls already running end as they will, so
  at 4 at a time up to 6 fail before the ranking stops. The rest: "not asked: the ranking stopped after 3 calls
  failed in a row".
- **Ctrl+C** cancels the calls running and writes the output so far, and `rank` exits 130. The calls cancelled count
  their ceilings as possibly spent; the rest: "not asked: the ranking was interrupted".
- **The expected cost** is in the plan printed before any call, and in `summary.txt`: "about $X expected at the
  model's API rates (in and out per million tokens), an estimate". It says so when the estimate passes the cost cap,
  and an unknown model gets "no rates known".
  - Each call is estimated as the bytes sent at 3.5 a token, plus 2,300 tokens the CLI adds of its own. That input is
    counted twice, since the CLI writes it to the one-hour prompt cache at twice the input rate (T3's smoke call's
    cost matches that), plus 1,000 tokens of output.
  - The smoke calls below cost about a third less than estimated: the CLI's own part is read from the cache.
- **Costs are shown rounded** to four places, since the CLI reports a binary float (T3), and the estimate to the cent.

**Exit codes:**

- `rank` exits 0 when every call made gave a verdict. Survivors over a cap or in `ai.exclude` aren't failures.
- It exits 4 when a call gave no verdict, after listing its survivor as not ranked with the error, and saying "some
  calls gave no verdict" on stderr. That includes a ranking stopped by three failures in a row.
- It exits 130 when interrupted.
- `run --rank` keeps the run's exit code whatever ranking does (criterion 6).

**`ranking.json`** (format version 1), in `.instar/rank/<time>/` beside the prompts:

- For the ranking:
  - when it started, the two prompt versions and the caps;
  - the provider: its name, the command's full path, the CLI's version, the model and the effort;
  - the counts of survivors, ranked and not ranked;
  - the calls made, the cost reported, what killed calls may have spent besides, and why calls stopped early, if
    they did;
  - each report, with its HTML copy.
- `order`: each ranked survivor in the order, with:
  - its rank, report, file, mutant id, location, mutator, original and replacement;
  - the verdict, confidence, probability of a gap, distinguishing input and reason;
  - the model that answered, and every model the CLI reported with its tokens and cost (for the pilot);
  - the two prompt versions, whether it was cached, the prompt file, the cost, the attempts and the time.
- `notRanked`: the same fields for the survivor, the reason, and the prompt file if one was written.
- `untested`: the NoCoverage mutants, listed apart (D1).

**The console**, after a progress line for each call as it ends:

- "Likely real gaps (n), the most likely first", then "Likely equivalent (n), the least sure first", numbered on.
- Each entry is ``file:line mutator: `before` -> `after`: verdict confidence``, then its distinguishing input.
- "Not ranked (n)", each with its reason, then the untested counted.
- The totals ("Ranked 5 of 23; 18 not ranked; $0.0954 spent in 6 calls, as the provider reported"), that no report
  was changed, and where the output is.

**The HTML copies:**

- One for each input report, in `html/<report's name>.html`, numbered when names repeat: the report's JSON as read,
  with each survivor's `description` set to the advice.
- The advice gives the rank, the verdict and confidence, the probability of a gap, the model, the distinguishing input
  and the reason, then the report's own description.
- It is set in every report that has the mutant, whatever its status there. In the C# fixtures a combined survivor is
  NoCoverage in some reports.
- Nothing else in the JSON changes, and it is escaped for the page. Each copy of the C# fixtures is about 400 KB.

**The dry run over the C# fixtures** plans exactly the 21 combined survivors (RankTests, and by hand). That is 21
calls, 28 files (12 source and 16 test files) and 73,116 bytes, about $0.49 expected at Sonnet's rates. T4's 12 files
and 59,999 bytes had no test excerpts.

**Criterion 6,** as tested over the C# fixtures with `--max-calls 5`:

- Every survivor of the inputs is in `ranking.json`, ranked or not ranked with the reason (21 = 5 + 16), and the
  untested mutant apart.
- The seven reports' bytes are unchanged.
- Each HTML copy has the same mutants and statuses as its report; only descriptions are added.
- `run --rank` keeps the run's exit code when every call fails.

**The smoke calls** (2026-12-22, after the owner's go-ahead): 9 calls, Claude Sonnet 5.5 at medium effort, CLI
2.1.319, benchmark code only.

- **F# benchmark,** the first 6 survivors in report order (`--max-calls 6 --max-cost-usd 0.40`), on the reports of
  that day's `scripts/benchmark.sh`. The calls ran 4 at a time, one attempt each, 2.8 to 6.4 s, for $0.0954 (estimated
  $0.15). 5 verdicts, all agreeing with the "for any input" truth:
  - `Arithmetic.fs:14` not_equivalent at 0.95 (`clamp 5 3 5`) and `:15` equivalent at 0.97;
  - `Collections.fs:21` not_equivalent at 0.97;
  - `Expressions.fs:20` not_equivalent at 0.99 and `:38` equivalent at 0.98.
- **One answer refused by T3's model check:** `Collections.fs:5`, "the CLI reports claude-haiku-5-5,
  claude-sonnet-5-5, not claude-sonnet-5-5, the model asked for". The check wants the model asked for to have the most
  output, and here the CLI's own Haiku had more. A wrong model isn't tried again, so the survivor wasn't ranked and
  `rank` exited 4. T3 flagged this for the pilot (see below).
- **C# fixtures,** the first 3 (`--max-calls 3 --max-cost-usd 0.20`): 5.2 to 7.7 s, for $0.0502 (estimated $0.07). 3
  verdicts, all agreeing with the "for any input" truth:
  - `Arithmetic.cs:18` not_equivalent at 0.95 (`Arithmetic.Clamp(5, 3, 5)`) and `:19` equivalent at 0.99;
  - `Async.cs:11` not_equivalent at 0.70: without the yield, the task completes synchronously.
- **In all,** $0.1456 for 9 calls. The prompts carried the benchmark's comments, which state the answers. So these
  calls check the path from report to output, not the ranking's quality, which T8 measures with the comments stripped.
- **Tokens:**
  - Sonnet's input arrives as cache writes (2,019 to 3,980 tokens), plus 755 read from the cache: the CLI's own part,
    cached across calls.
  - The CLI's Haiku read 2,244 to 3,452 tokens a call and wrote 25 to 355; Sonnet wrote 206 to 725.

**The tests:** 39 new, run in the full `dotnet test` (835, all passing):

- `RankPromptTests` (17) cover what a prompt holds, for F# and C#:
  - the 64 KB limit and its window, the first 50 names, and the 16 KB cut, an oversized first test included;
  - excerpts by name before the binding's, and a test project not on this machine;
  - `ai.exclude` on test files and on the survivor's own file;
  - the naming rules, home and root included;
  - the C# fixtures' prompts, report order, and the rates.
- `RankingTests` (22 cases) cover, through `CommandLine.runWith`:
  - the order over 15 verdicts with ties, and the console's lines;
  - 4 calls at a time;
  - the ceilings and costs never passing the cap, and the rest listed over it;
  - a call killed at its time limit, three failures in a row, one failed call, and `run --rank` with every call
    failing;
  - Ctrl+C;
  - the caps on the command line, and their usage errors;
  - the expected cost;
  - criterion 6, `ranking.json`'s fields, and the HTML copy's escaping;
  - no output from a dry run, and everything excluded.
- **A check that the tests catch faults:** dropping the running calls' ceilings from what is left, or running 5 at a
  time, failed 3 `RankingTests`.
- **T4's tests changed on purpose:**
  - `RankTests`' "the prompts are numbered in call order" (now "each prompt is sent once") and `ConsentProcessTests`'
    `sent`: calls run 4 at a time, so the i-th call no longer matches the i-th prompt file. Each saved prompt is now
    matched to exactly one call's stdin, byte for byte.
  - `RankTests`' call-cap message now ends "(ai.maxCalls or --max-calls)".
  - The in-process harness's recorder takes a lock, since calls come from 4 threads, and a test can set its answers
    and Ctrl+C.
  - `scripts/test-install.sh` is unchanged and passes.

**The review** (medium) found two bugs, each fixed with a test:

- Ctrl+C didn't count the cancelled calls' ceilings, so `ranking.json` could under-report what was spent.
- A first test window over 16 KB on its own dropped every excerpt, and the prompt then said none was found.

**At the task's end** (criterion 7, SDK 10):

- `scripts/benchmark.sh`: EdgeCases 91.75% (279 of 297 correct, no false kills or survivors) and EdgeCasesPaket 3
  of 5, as at M6's close. The installed tool's consent checks pass.
- The full `dotnet test`: 835 passed, none failed or skipped.
- `tools/poc-parity` on edgecases and edgecasespaket: the same sites and generated files.

**For later tasks:**

- **The owner, before the pilot** (settled 2026-12-22: [the provider's model check, after
  T5](#the-providers-model-check-after-t5)): T3's model check refused 1 of the 9 smoke answers, because the CLI's own
  Haiku wrote more than Sonnet. In the 8 that passed, Haiku wrote up to 86% as much as Sonnet, so it will recur, and three
  in a row would stop a ranking. A rule that held on every smoke call is "the model asked for is the one that read the
  prompt": it alone has cache-write tokens (Sonnet 2,019 to 3,980, Haiku 0). That changes T3's settled check.
- **T6:** the cache goes in `Rank.Cache`, which finds and keeps a verdict by system prompt and prompt. The key adds
  the command, model and effort (D6). The plan already puts cached verdicts first, free and outside the call cap.
  With every verdict cached nothing is sent, and the gate isn't reached; T6 should confirm that is right.
- **T8:** the benchmark's comment stripping and leak check (D4's internal option) are T8's to add to the builder. The
  pilot's measured tokens replace the estimate's constants in `Rates.fs`.
- **T9 (README):** the exit codes, `ranking.json`, the HTML copies and the caps' options.

## The provider's model check, after T5

The owner's decision, 2026-12-22, before the pilot: the provider reads the CLI's stream and takes the model that wrote
the answer from the message that gave it, in place of T3's rule.

**Why.** T3's rule took the model with the most output in `modelUsage` to be the one that answered. One of T5's 9
smoke calls was refused by it: the CLI's own Haiku wrote more than Sonnet, which gave the answer ([T5's
results](#t5s-results)). `--output-format json` can't say more: its `modelUsage` gives each model's totals for the
whole call, and nothing says which model wrote the answer. Reading the prompt cache's tokens instead was considered
and dropped, as it rests on how the CLI uses the cache, which it doesn't promise.

**What the stream gives** (one call after the owner's go-ahead, 2026-12-22: Sonnet on `EdgeCases#8`, $0.0231, 6.2
s; not_equivalent at 0.97 for `clamp 11 10 11`, right for any input). `claude -p --output-format stream-json --verbose`
writes one JSON object a line:

- the session's start (`system`, `init`): the model asked for, the tools (`StructuredOutput` only), and the CLI's
  version;
- each assistant message, with `message.model` as the API names it. The answer is a message calling the CLI's
  `StructuredOutput` tool, its input the answer;
- last, the result: the object `--output-format json` writes alone, with `structured_output`, `total_cost_usd` and
  `modelUsage`, plus a `usage` of the conversation's own tokens.

The CLI's Haiku isn't in the conversation at all; it shows only in `modelUsage`. The session's memory folder is keyed
by the call's empty folder, so no project memory is loaded.

**What changed in the provider** (`src/Instar.Ai/Claude.fs`):

- The fixed flags have `--output-format stream-json --verbose` in place of `--output-format json`, in the same place:
  `-p --model <id> --effort <level> --output-format stream-json --verbose --json-schema <schema> --system-prompt
  <prompt> --tools "" --strict-mcp-config --setting-sources "" --no-session-persistence --max-budget-usd <ceiling>`.
- The verdict, the cost and `modelUsage` come from the stream's result line, as they came from `json`'s result.
- The answer is the model's asked for only if the conversation's last message calling `StructuredOutput` names that
  model, with a snapshot's date or a context window allowed after it, as before. Otherwise it is refused as from
  another model, not tried again ("the answer came from claude-opus-5-5, not claude-sonnet-5-5, the model asked
  for"). Other models in `modelUsage` don't count, whatever they wrote.
- The model the answer's message names is the verdict's model (`Answer.AnsweredBy`): `ranking.json` and the HTML
  copies record it, not the model with the most output.
- A stream with no such message, or with no line a JSON object, is output that isn't what Instar expects: tried
  again, as D3 says.
- A stream that ends without its result, once anything followed the session's start (thinking, the plan's limits, a
  message), is a failed call of unknown cost: the API was asked, so its ceiling counts as spent, and it isn't tried
  again. That holds when its last line was cut short, as the lines before it are still read. With the session's
  start alone, or nothing, no session ran, and it is tried again, as before.
- A call that gives no verdict keeps what its last attempt wrote (`JudgeError.Output`): the conversation's messages
  and the result, each with only the fields Instar reads. The CLI's lines about the session and the plan (folders,
  plugins, usage limits) and the result's other fields (the credential's expiry, the plan's state) are left out. A ranking saves it as
  `outputs/<call>.jsonl` beside the prompts, and `ranking.json`'s not-ranked entry names the file. A file that can't
  be written loses only that output.

**Tests:**

- `tests/Instar.Ai.Tests/fixtures/stream-json-2.1.319.jsonl` is that call's stream, its machine paths rewritten to
  `/work`, and the plan's usage and the credential's expiry removed. It gives its verdict from Sonnet, and with its
  messages' model changed to Opus it is refused, whatever `modelUsage` says.
- The rest:
  - an answer from Sonnet stands, with Haiku's output 5,000 against Sonnet's 300 (the smoke call's case);
  - an answer from Haiku, from Opus, or naming no model is refused;
  - a stream without the answer's message is tried again;
  - a stream cut before its result is handled both ways;
  - a ranking keeps the refused call's output.
- The fake CLI writes a stream.
- The review (high, T3's level) found four problems, each fixed with a test:
  - a stream whose last line was cut short was read as no session, so its cost went uncounted and it was tried
    again;
  - the ranking's output still named the model with the most output;
  - an output file that couldn't be written aborted the ranking;
  - the kept output carried the session's folders and plugins.

  A second review found two more, each fixed with a test: a stream stopped after thinking began, before any message,
  was read as no session; and the kept result line still had the credential's expiry and the plan's state.
- T3's and T4's expectations that changed on purpose:
  - the fixed flags, in `ClaudeTests` and in `RankTests`' `command-line.txt`;
  - "an answer written mostly by another model" is now "the answer is the model's that gave it, whatever the others
    in modelUsage wrote";
  - the tests' CLI replies are streams.

**Checks:**

- `scripts/benchmark.sh` passes as before, the installed tool's consent checks included.
- The full `dotnet test`: 840 passed.
- `tools/poc-parity`: the same sites and generated files.
- No call was made through the changed provider; the real stream is tested as the fixture. The pilot's calls are the
  first through it.

## T6's results

The cache (D6), in T5's seam. The code:

- `src/Instar.Cli/RankCache.fs` (new): the key, the file, reading it and keeping a verdict.
- `src/Instar.Cli/Rank.fs`: the cache is read before the plan and given each verdict as it comes. T5's `Rank.Cache`
  and `noCache` give way to `RankCache.Cache` and `RankCache.none`, and `judgeAll` takes the function that keeps.
- `src/Instar.Cli/RankOutput.fs`: cached verdicts in `ranking.json`, the console and the HTML copies.
- `--no-cache` on `rank`, and on `run` with `--rank`.

**The key** is a SHA-256 of these, as a JSON array in this order, so no two questions give the same text:

- the cache's format version (1) and the provider's name (`claude`);
- the command as configured, the model and the effort;
- the system prompt's version and the prompt's version;
- the system prompt, the schema and the prompt: exactly what is sent.

Notes on what is in it, and what isn't:

- **The command as configured, not its full path.** `ai.command` as written (`claude`), or a path relative to the
  repository's root when the command is under it; a full path otherwise. Consent is keyed by the full path, because it
  is about where code goes. The cache only records which question was asked of which model, and the model and effort
  say that. A full path would make a cache restored by CI on another runner miss. It would also hide cached verdicts
  whenever the command isn't on PATH. Each entry records the CLI's version instead.
- **The prompts' versions,** though a change of layout changes the text anyway. A version bump also covers a change
  of meaning that leaves the text as it was.
- **Not in it:** each call's ceiling and Instar's fixed flags, which don't change the question. If a change to the
  flags could change the answers, the cache's format version goes up.

**The file** is `.instar/cache/rank.jsonl`, in the output folder (`--output`'s when given). Each line holds:

- the format's version, the key, when it was kept (UTC) and the CLI's version;
- the model and effort asked for, for whoever reads the file (the key holds them already);
- the model that answered (`Answer.AnsweredBy`), and the answer in the schema's own names, read back by the schema's
  parser;
- the cost, the attempts, the time and each model's tokens and cost.

**Two writers at once:**

- Within one ranking, verdicts are kept by the loop that handles finished calls, one at a time, so the 4 calls at once
  never write together. A lock guards it as well.
- Between Instar processes, each line goes in with one write, while the file is held exclusively (`FileShare.None`:
  `flock` on macOS and Linux, a share mode on Windows). A writer waits up to 5 s for the file, and a reader retries the
  same way. When a key has several lines, the last wins.
- A file that doesn't end with a line's end (a write cut short) gets one first, so the cut line can't swallow the next.
- **A verdict that can't be kept,** because the file stayed held for 5 s or can't be written: one warning, and the
  ranking goes on without keeping any more. So an unwritable cache waits for the file once, not on every call.

**A line that can't be read** (cut short, edited, of another format, or with an answer outside the schema) is passed
over, so its survivor is asked again. The summary printed before any call counts the lines, for example
`Cache: .instar/cache/rank.jsonl: 1 line couldn't be read and was passed over: its survivor is asked again`.
Instar never rewrites the file. A file that can't be read at all is reported the same way, and every survivor is asked,
within the caps.

**What is kept:** only answers accepted as verdicts. Calls that failed, were refused (another model answered), were
killed at their time limit or were cancelled are never kept. A verdict that came back before Ctrl+C is kept.

**How cached verdicts show:**

- **The summary,** before any call: `Cached: 2 verdicts from .instar/cache/rank.jsonl, which send nothing`. Cached
  verdicts aren't in the calls, the cost, the files or the bytes. Their prompt files are still written, in call order
  as before, so what each verdict answered can be read.
- **The console:** `(cached)` after each cached verdict's confidence, as T5 had it, and the totals say how many came
  from the cache: `Ranked 2 of 2 (2 from the cache); 0 not ranked; $0.00 spent in 0 calls`.
- **`ranking.json`:**
  - at the top, `fromCache` and `cache` (`file`, and `read`, which is false with `--no-cache`);
  - on each entry, `cached`, and `cache` (`kept`, `cliVersion`) or null;
  - a cached entry's cost, attempts, time and models are those of the call that gave it;
  - the ranking's `calls` and `costUsd` count only this ranking's calls.

  The format stays version 1: the fields are new, and no field's meaning changed.
- **The HTML copies:** `by claude-sonnet-5-5 (cached, asked 2026-12-22)`.

**`--no-cache`:**

- On `rank`, and on `run` with `--rank`. The cache isn't read, and the answers are kept in place of those before (the
  last line for a key wins). So it is also the way to refresh a verdict.
- It's a usage error on `run` without `--rank`, and with `--withdraw-consent`, which does nothing else.
- **The dry run** reads the cache, and plans cached survivors as cached. It never writes the cache, and makes no file
  or folder for it. With `--no-cache` it plans every survivor as a call.
- **Withdrawing consent** leaves the cache alone. Cached verdicts send nothing, so they are still shown after.

**With every verdict cached** (T5's question): nothing is sent and the consent gate isn't reached. I think that's
right, and T6 keeps it. Consent guards sending code and starting the provider, and a ranking with every verdict
cached does neither: not even `--version` runs. The tests check this without a terminal, on a terminal with no consent
kept, with the command not on PATH, as a real process (`ConsentProcessTests`) and with the installed tool
(`scripts/test-install.sh`). One case is left as T4 had it: some verdicts cached, others to send, and no consent. Then
nothing is sent, nothing is shown and `rank` exits 4, so the cached verdicts aren't shown either. Showing them would
change T4's refused path, so I left it.

**The tests:** 28 new test cases in `RankCacheTests`, run in the full `dotnet test`:

- **A hit:** a second ranking of the same reports makes no call and starts nothing, without consent. Cached verdicts
  are the answers as given, with the date and CLI version they were kept with, in `ranking.json` and the HTML copy.
  `run --rank` uses the cache too.
- **Misses:**
  - a change to the survivor's file;
  - a change to a test excerpted, and a covering test renamed in the report;
  - another model, effort or command, each then cached on its own beside the first;
  - another prompt version or system prompt version;
  - the key changing with each of its parts, and with nothing else.
- **`--no-cache`:** it asks again and its answers replace those kept. The dry run reads the cache but never writes it.
  The usage errors.
- **What is kept:** failed calls and refused answers aren't kept. Under the call cap, the next ranking asks about the
  rest, and with some verdicts cached and no consent nothing is started.
- **The file:**
  - a line that reads back exactly, on one line, and the kinds of line that read as nothing;
  - a line cut short, passed over, with the next line starting on a line of its own;
  - the summary's count of lines passed over, and a file that can't be read;
  - a cache that can't be written: one warning, at most one wait, and the ranking unharmed;
  - two caches on one file, 8 threads keeping 200 verdicts at once, losing none;
  - a write waiting for another hold on the file.
- **A check that the tests catch faults,** one fault at a time: each fault below made the new tests fail.
  - leaving the model out of the key failed 2;
  - never finding a verdict failed 11;
  - writing no line end after a cut line failed 1;
  - writing without the exclusive hold failed 1;
  - sending a fully cached ranking through the gate failed 6.

**T4's and T5's tests changed on purpose:**

- `ConsentProcessTests`' "rank on a terminal: no is not started, yes is started and kept, kept is started without
  asking": it ranked the same report again in the same folder, which now comes from the cache. Its rankings after the
  first that sends take `--no-cache`, so it still checks that kept consent sends without asking, and that a withdrawal
  asks again. A new step checks that a ranking with every verdict cached asks nothing and starts nothing, on a
  terminal and off.
- `RankTests`' harness overwrites the run's report, since runs sharing an output folder write the same run folder.
  Nothing it checks changed.
- `scripts/test-install.sh` ranks once more after `--consent`, with neither consent nor a terminal, and checks that the
  installed tool starts nothing and ranks from the cache.
- `--withdraw-consent`'s usage error now names `--no-cache`. The tests match the message's start, which is unchanged.

**The review** (medium): no important findings.

**At the task's end** (criterion 7, SDK 10):

- `scripts/benchmark.sh`: EdgeCases 91.75% (279 of 297 correct, no false kills or survivors), and EdgeCasesPaket 3
  of 5, as at M6's close. The installed tool's consent checks pass, and so does the new check that a ranking with
  every verdict cached starts nothing.
- The full `dotnet test`: 868 passed, none failed or skipped (840 before, and 28 new).
- `tools/poc-parity` on edgecases and edgecasespaket: the same sites and generated files.

**For later tasks:**

- **The pilot and T8:** repeated rankings of the same survivors with the same model hit the cache. T8's repeated runs
  (3 each for Haiku and Sonnet) need `--no-cache` or an `--output` of their own each. With `--no-cache`, the last run's
  answers are the ones left cached. `ranking.json`'s `cache.read` says which a ranking did.
- **T9 (README):** where the cache is, what its key holds, `--no-cache`, that deleting the file clears it, and that CI
  can keep `.instar/cache` between runs. The product plan's §7 bullet: see [D6](#d6-the-cache).
- **Later, not M4:** the file only grows, by a line of about 1 to 2 KB per answer (most of it the reason). Nothing
  compacts it; deleting it clears the cache.

## T7's results

D9's nightly check and its script, run once on the laptop. No model was called: ranking used the fake CLI.

**What was built:**

- `bench/stryker-latest.sh` (new): finds the latest release, or takes `--version`, then:
  - runs the release over the C# benchmark's seven pairs with T2's `bench/stryker-fixtures.sh`, which installs it
    under a temporary tool path and rewrites the machine's root to `/work/instar`;
  - ranks the seven reports with `instar rank --consent`, with `tests/fake-claude/claude` first on PATH and HOME in
    a temporary folder, so nothing is kept;
  - checks ranking.json and writes `check.txt`, and in GitHub Actions the job's summary.

  `--latest` only prints the release (`version=`, `published=`, `new=`) for CI.
- `stryker-latest` in `.github/workflows/ci.yml` (new job): runs the script nightly and uploads its folder.
- **`ranking.json` gives what combining gave:**
  - `mutants` (the total) and `statuses` (the count of each status, all eight in the schema's order, 0 included),
    from `Combine.counts`, which is new, with `MutantStatus.all`;
  - the console is unchanged, and the format stays version 1, as T6's new fields did.

  The nightly checks the counts from the tool's own output, with no second combiner in the script.
- **A bug in T5's ranking.json, fixed:** the top-level `notRanked` was written twice, as a count and then as the
  list. Readers differ on which one they take (jq and .NET's `GetProperty` take the last; others refuse the file).
  Nothing read the count, so it's gone: the list's length gives it, as `order`'s gives `ranked`. The new test
  parses `ranking.json` with duplicate names refused.
- `bench/README.md` names the script.

**The decisions:**

- **"As 5.2.0's"** means the reports read and combine with no refusal (rank exits 0), and every survivor is ranked
  or listed as not ranked with a reason. The survivors must equal the combined Survived, the untested the
  NoCoverage, and there must be one call to the fake per call recorded.
  - Counts that differ from 5.2.0's (267: 211, 21, 21, 13, 1) are listed in `check.txt`, and are warnings in CI.
    They don't fail the check: a new release that adds a mutator isn't a reading bug.
  - The exact counts stay a unit test on the committed 5.2.0 fixtures (T2's), where they can't drift.
- **The job is in `ci.yml`,** with `if: github.event_name == 'schedule'`. It can't run before 2027-01-01 for three
  reasons: the workflow is disabled (`disabled_manually`), its schedule is commented out, and the job runs only on
  `schedule`. So it stays off after the workflow is re-enabled, until the schedule line returns. A workflow file of
  its own would have been active from its first push.
  - When it does run, it runs fully only on a night when main changed (the `changes` job) or when the release is
    less than 49 hours old, so each new release is tried at least twice. Other nights it stops after finding the
    release, in about a minute.
  - Never on a push, a pull request or an on-demand run.
- **The latest release** is the newest stable, listed version in nuget.org's registration index (pages not given
  inline are fetched). Prereleases aren't checked: the README's range names releases. The version is in the job's
  log, `check.txt`, the job's summary and the uploaded artifact.
- **Fixtures:** nothing new is committed, since the latest release is the pin (below). The nightly commits nothing.
  When a later release passes and is to be covered, run `bench/stryker-fixtures.sh --version <release>` (roots
  rewritten, as T2's are), commit `stryker/<release>/`, and add a reader test for it beside 5.2.0's.
- **When a release breaks something,** the script exits 1 with `FAIL:` naming the release and the step, and the job
  fails with the same text as an error annotation:
  - the release can't be installed, or doesn't run on the benchmark: `bench/stryker-fixtures.sh failed ...
    Instar's reader wasn't reached`, with Stryker.NET's output;
  - Instar refuses the reports: `Instar can't read or combine Stryker.NET <release>'s reports: <Instar's error,
    naming the reports>. Instar reads schema 1 and 2 (M4 D9): the reader needs changing before the README's range
    can include <release>`. That's when rank exits 4 with no ranking.json and an error naming one of the reports.
    Rank's other exit 4s (a call with no verdict, files that can't be written) get the general `instar rank exited
    4`, with its output;
  - a check on ranking.json that doesn't hold, each named.

**The release found** (2026-12-23): **5.2.0**, published 2026-11-29: the pin itself. NuGet's search, its flat
index and its registration index agree, and no prerelease is newer. Two runs on the laptop (SDK 10.0.405):

| Release | Installed | Time | Combined | Ranked (fake) | Against 5.2.0's |
|---|---|---|---|---|---|
| 5.2.0, the latest | the pinned local tool | 85 s | 267: 211 detected, 21 survived, 21 ignored, 13 compile errors, 1 without coverage | 21 of 21, none not ranked | the same counts; every report the same mutants and statuses as the committed fixtures |
| 5.1.0, as asked | a temporary tool path, as every later release will be | 83 s | the same | 21 of 21 | the same counts |

5.1.0 was run because the latest release was the pin, so the path the nightly takes for any new release (installing
under a temporary tool path) wouldn't otherwise have run.

The failure paths, tried by hand:

- `--version 99.0.0` fails at the install, with the message above;
- a report changed to schema `"3"` makes rank exit 4, writing no ranking.json, with an error naming the report;
- a fake whose calls all fail makes rank exit 4 with a ranking.json, which takes the general message.

**The tests:** 2 new (870 in all):

- `RankingTests`: ranking.json's `mutants` and `statuses` for the seven 5.2.0 reports (267 and the five counts,
  every status present), with duplicate names refused. With T5's duplicate `notRanked` put back, this test failed.
- `CombineTests`: `Combine.counts` lists every status in the schema's order, and its counts match the mutants.

**The review** (medium): one important finding, fixed. Rank exits 4 with an error not only when reading or combining
is refused, so the script would have blamed the reader for a failed call. It now does so only when no ranking.json
was written and the error names a report.

**At the task's end** (criterion 7, SDK 10):

- `scripts/benchmark.sh`: EdgeCases 91.75% (279 of 297 correct, no false kills or survivors), EdgeCasesPaket 3 of 5,
  as at M6's close; the installed tool's consent and cache checks pass.
- The full `dotnet test`: 870 passed, none failed or skipped.
- `tools/poc-parity` on edgecases and edgecasespaket: the same sites and generated files.
- `scripts/ci-minutes.sh`: about 1,937 of 2,000 minutes, about 63 left, unchanged (nothing ran).

**For later tasks:**

- **When CI returns:** the job comes back with the schedule line. Its first run is the first night after that.
  A full run is estimated at about 5 to 10 Linux minutes (build, seven Stryker.NET runs, ranking), against 85 s on
  the laptop. A quiet night takes about 1 minute. That's an estimate: the first run gives the measure.
- **The pin** stays at 5.2.0. Moving it to a release the nightly passed is M3 D7's step (regenerate the fixtures and
  the baseline, check the reader tests), not something the job does.
- **T9 (README), the supported range:**
  - Instar reads mutation-testing reports of schema `"1"` and `"2"` and refuses others (exit 4, naming the report).
  - Tested on the C# benchmark: 5.2.0 (the pin) and 5.1.0, all seven pairs; 4.9.0, the oldest release that runs on
    SDK 10's projects (VSTest, the MSTest project only).
  - 4.0.0 to 4.8.1 write schema `"2"` too but crash on SDK 10's projects, so they're untested.
  - Schema `"1"` (Stryker.NET 3.x) is covered by a hand-written fixture only.
  - Several reports of one library combine as D8 says.
  - Once CI is back, the latest release is checked nightly, and the README can say so.
- **T8:** nothing.

## The pilot's results

Measured usage for D10, after the owner's go-ahead (2026-12-23): 15 survivors, each asked once of Haiku 5.5, Sonnet
5.5 and Opus 5.5 at medium effort.

- **The driver** is `tools/rank-eval/pilot.fsx` (new), run with SDK 11's fsi:
  - each call goes through the product's provider (`Instar.Ai`'s `claude`, with its isolation and the stream's model
    check), on the prompts T1's `prompts.fsx` saved. Those are T5's prompts byte for byte for 90 of the 100 audited
    survivors, and a blank line apart for the rest;
  - calls go one at a time, so each call's time is its own, each with the product's $0.50 ceiling;
  - no call starts that could take the total past $4;
  - each call goes to `out/pilot/<time>/calls.jsonl` (not in git, as it holds the answers' reasons), and the summary
    to `tools/rank-eval/results/pilot.md` (numbers and verdicts only). `--summarise` rebuilds the summary from a
    `calls.jsonl`.
- **The survivors:**
  - 10 of the 100 acceptance survivors, in proportion to each repository's share (FSharpLint 4, FSharpx 3, Argu 2,
    FsToolkit 1), evenly spaced by prompt size within each repository from its smallest to its largest. That gives
    4.1 to 73.7 KB, the 100's smallest and largest among them, FSharpx's hash-seed #386, and one equivalent;
  - 5 benchmark sites: `EdgeCases#8`, `EdgeCases#10`, `EdgeCasesPaket#5`, C#'s `Arithmetic.cs:19` (equivalent) and
    `Async.cs:39` (a real gap).
- **The CLI:** 2.1.319. The calls ran 2026-12-23, 06:16 to 06:22 local time.

**Per model** (in = input + cache writes + cache reads, of the model asked; costs as the CLI reports them, at API
rates):

| Model | Verdicts | Failed | Agree with the truth | In, mean (max) | Out, median (max) | Cost | A call, mean (max) | Time, median (max) |
|---|---|---|---|---|---|---|---|---|
| Haiku 5.5 | 15 of 15 | 0 | 14 | 20,432 (64,667) | 1,008 (12,387) | $0.06 | $0.0039 ($0.0120) | 5.8 s (59.6 s) |
| Sonnet 5.5 | 15 of 15 | 0 | 15 | 10,472 (32,588) | 566 (1,595) | $0.70 | $0.0465 ($0.1380) | 5.9 s (15.4 s) |
| Opus 5.5 | 15 of 15 | 0 | 15 | 10,467 (32,586) | 657 (2,405) | $1.42 | $0.0946 ($0.2738) | 7.4 s (26.5 s) |

45 calls, **$2.18**, against the $1.03 expected and $2.00 high above. Every call gave a verdict on its first attempt.
Every answer came from the model asked, by the stream's check, so none was refused. The calls took 6.3 minutes one at
a time.

**What the measures show:**

- **Tokens.** For Sonnet and Opus, input is about 1,350 tokens of the CLI's own, plus one token per 2.44 bytes sent.
  T1 assumed 2,300 plus one per 3.5 bytes, so code is about 43% more tokens than estimated. 93% of input is written to
  the prompt cache. The cache write is billed at twice the input rate (one Sonnet call: 2,975 tokens written and 865
  out, for $0.0206), as `Rates.fs` assumes, and no call reads it back.
- **Output** at medium effort is a median of 566 tokens (Sonnet) and 657 (Opus), against the 1,000 assumed.
- **Haiku's figures can't be split.** The CLI's own helper is Haiku too, so when Haiku is asked, both bill under one
  model name: its in (about 2,200 + bytes/1.22) and out include the helper's. The stream's check is unaffected, as
  the answer's message names the model. One Haiku call (`fsharpx-m2#707`, 50 KB) wrote 12,387 tokens in 60 s, for
  $0.012.
- **Verdicts.** Haiku called one real gap equivalent: `fsharplint-m2#1756`, a rule's `Name` string, at 0.60.
  Sonnet and Opus agreed with the truth on all 15. That's 15 survivors and one run, not the evaluation.

**The evaluation, estimated again** from the pilot. For each model, a straight line through the 15 calls' cost and
time against prompt size, applied to each of the 144 saved prompts (`results/pilot.md`):

| D10 option | Calls | Cost at API rates | Time, 4 at a time |
|---|---|---|---|
| A: three sets; Haiku ×3, Sonnet ×3, Opus ×1 | 1,008 | **$34.56** (Haiku $1.65, Sonnet $19.61, Opus $13.32) | about 34 min |
| B: three sets; Sonnet ×3 | 432 | $19.61 | about 11 min |
| C: the F# benchmark only; Haiku ×3, Sonnet ×3, Opus ×1 | 161 | $1.66 | about 3 min |

- A's $34.56 compares with T1's $18 expected and $33 high. The difference is mostly the tokens per byte.
- The 100 acceptance survivors are $31.47 of A's: Sonnet $17.88, Opus $12.09, Haiku $1.50. The two benchmarks are
  $3.09.
- The fit's spread: single calls cost 26% below to 66% above their model's line (a standard deviation of 14 to
  21%). Over 1,008 calls that noise mostly cancels, so the risk is the line itself, fitted on 15 calls and run out to
  prompts the pilot didn't sample. A third more, about $45, is the high case.
- On a subscription login the calls count against the plan's limits, not dollars. The CLI reports API-rate costs
  only.

**The review** (medium) of `pilot.fsx`: two important findings in the summary, both fixed, neither met in this run
(every call was sent and answered). A model with no answered call made the estimate's fit throw, so no summary was
written. Calls the cap or the failures in a row stopped were counted as sent and failed, pulling the means down.
They're now a column of their own.

**Checks** (no product code changed; SDK 10): `scripts/benchmark.sh` as at T7 (EdgeCases 91.75%, EdgeCasesPaket 3 of
5); the full `dotnet test` 870 passed; `tools/poc-parity` the same sites and generated files; `scripts/ci-minutes.sh`
about 63 minutes left, unchanged.

**For the owner: D10** (provisional A). From the pilot:

- **A** costs about $35 (high about $45). It measures Haiku, the cheap default, on real code, which the pilot
  suggests matters: Haiku's one miss was a real gap called equivalent. Opus's one run gives the ceiling.
- **B** is about $20 but says nothing about a cheaper or a better default.
- **C** is about $2 but measures nothing on real code.

I'd keep A. At about $35 it's about twice T1's $18 expected and just above its $33 high, for the same 1,008 calls.
Run each set and model with a cost cap (`--max-cost-usd`), so the whole stops near $45 if the high case comes. The go-ahead for T8 is the owner's,
with this estimate.

**For T8:**

- `Rates.fs`'s constants, from the pilot (Sonnet and Opus): `bytesPerToken` 2.44 (was 3.5), `cliTokens` about 1,350
  (was 2,300), `outputTokens` about 650 (was 1,000); `cacheWriteFactor` 2 is confirmed. With these, the plan printed
  before a ranking expects what the pilot measured.
- Haiku's usage includes the CLI's helper, so its tokens per call are about twice Sonnet's for the same prompt.
  T8's report should say so beside Haiku's figures.
- T8's repeated runs need `--no-cache` or an output folder each (T6).
- Haiku's long call shows an occasional 12,000-token answer at medium effort. The $0.50 ceiling is far above that
  ($0.012).

## T8's results

D10's option A, run 2026-12-23 after the owner's go-ahead (calls up to $45): 1,008 calls, **$24.41** at API rates.
Exit criteria 1 and 3 are met. Criterion 2 is measured, and by D10's rule the default model is **Sonnet 5.5**, as it
already was.

**What was built:**

- **D4's internal option,** for the benchmark's evaluation only. With `INSTAR_RANK_BENCHMARK=1`, `instar rank`
  builds its prompts with `RankPrompt.benchmarkBuilder`:
  - PoC 4's rule (`stripComments`): comment lines become empty lines, so line numbers stay true, and `//@` markers
    are cut off. It applies to the survivor's file, the change (taken from the file as it is, then stripped) and
    the test excerpts, F# and C#. The prompt says "comments removed, line numbers kept" and "(comments removed)",
    as T1's did.
  - PoC 4's leak check (`leak`) over the whole prompt but its closing question. A prompt holding `equiv`,
    `planted`, `gap`, `never tested`, `surviv` or `//@` isn't sent, and its survivor is listed as not ranked with
    the word.
  - The plan printed before any call says the option is on, and `ranking.json` has `benchmark` (true or false).
  - Only `instar rank` takes it: `run --rank` ranks the user's own code and never does, whatever the environment
    says. It's left out of `--help` and the README.
- **`Rates.fs`** takes the pilot's constants: 2.44 bytes a token (was 3.5), 1,350 of the CLI's own tokens (was
  2,300) and 650 out (was 1,000). The plan now expects $35.12 for the evaluation's 1,008 calls, against the pilot's
  fit of $34.56. Each first run cost what it expected: Sonnet's first acceptance run $6.04 against $6.07, Opus's
  $12.11 against $12.14.
- **`tools/rank-eval/evaluate.sh`** (new) runs `instar rank` over each set:
  - Inputs: the reports as the sets name them, checked by SHA-256. The F# benchmark's two are pointed at
    `bench/<suite>`, so the excerpts read the real tests, and the C# set is T2's seven fixtures. The acceptance set
    uses copies of its six reports, pointed at T1's rebuilt trees and keeping only the 100 audited survivors. They
    are ranked in two groups, M2's reports and M6's, since reports of one repository from different runs can't be
    combined.
  - Each of the 28 runs has a folder, an instar.json (model, effort medium) and a cache of its own. It starts in a
    scratch folder outside any repository, so files are named from the reports' roots, as T1 named them.
  - Every run is planned with `--dry-run` first. Its cap is 1.25 times its expected cost (Haiku's 1.75, below), at
    least $0.10. Nothing is sent unless the caps together are within `--max-total` (default $45). A run doesn't
    start if what's spent plus its cap would pass it.
  - It's resumable: a run with survivors not ranked is run again in its folder, where its cached verdicts are free.
- **`tools/rank-eval/score.fsx`** (new), PoC 4's `score.fsx` extended:
  - each run's survivors are matched to exactly one set entry, by file, start, mutator and replacement;
  - per set and model: precision, recall and AUC with a 95% interval from 2,000 bootstrap samples of survivors
    (seeded), against both truths;
  - every real gap called equivalent, stability, the equivalents among the last 20, and cost and time;
  - exit criteria 1 and 3, and D10's rule.

  It writes `results/eval.md` and `results/eval-calls.tsv` (each verdict without the models' text, 1,008 lines).
  The rankings are in `out/eval/t8/` (not in git).
- `Settings.DefaultModel` stays `claude-sonnet-5-5`, its comment now giving D10's rule and the result.

**The prompts checked** (dry runs, nothing sent):

- **With the option on, T1's benchmark prompts:**
  - F#: 14 of 23 identical, 9 a blank line apart (T5's known difference: T1 counted the empty string after a test
    file's last line end as a line);
  - C#: 18 of 21 identical. 2 list a parameterized test's name once where T1 repeated it per case (T5 de-duplicates
    tests by file, name and place), and 1 lists the same two tests in `coveredBy`'s order.
- **With it off, the acceptance prompts:** 90 of 100 identical to T1's, and 10 a blank line apart, as T5 found.
- **After the review's fixes,** all 1,008 prompts sent are byte for byte what the committed builder writes.

**Criterion 1** (the F# benchmark, 23 survivors, comments stripped, against "for any input"; runs pooled):

| Model | Runs | AUC (95%) | Precision on "equivalent" | Recall | Planted gaps called equivalent | Stable |
|---|---|---|---|---|---|---|
| Haiku 5.5 | 3 | 1.00 (0.98 to 1.00) | 0.95 (21 of 22) | 1.00 | 0 | 22 of 23 |
| **Sonnet 5.5** | 3 | **0.99** (0.97 to 1.00) | **0.91** (21 of 23) | 1.00 | **0** | 22 of 23 |
| Opus 5.5 | 1 | 1.00 | 1.00 (7 of 7) | 1.00 | 0 | — |

**Met** for Sonnet (AUC ≥ 0.95, precision ≥ 0.9, no planted gap called equivalent), and for the other two by the same
bars.

- Every wrong "equivalent" is `EdgeCases#269` (`Properties.fs:7`, PoC 4's site 6). It's marked `equiv-given`: it is
  equivalent on sorted input only, and `insertSorted 1 [ 1; 0 ]` tells them apart. Sonnet called it equivalent in 2
  of 3 runs, at 0.96 and 0.97; Haiku in 1 of 3. It's the one site unstable across runs, and the reason Sonnet's
  precision is 0.91, not 1.00.
- As marked (`equiv-given` counted equivalent), every "equivalent" verdict was right; AUC 0.92 to 0.95.

**Criterion 2** (the 100 audited survivors, comments kept, against the audits: 86 real gaps, 14 equivalent):

| Model | Runs | AUC (95%) | Precision | Recall | Real gaps called equivalent | Equivalents in the last 20, of 14 | Stable |
|---|---|---|---|---|---|---|---|
| Haiku 5.5 | 3 | 0.96 (0.92 to 0.99) | **0.65** (34 of 52) | 0.81 | 18 calls, on 7 survivors, up to 0.97 | 13, 12, 11 | 96 of 100 |
| **Sonnet 5.5** | 3 | **0.99** (0.97 to 1.00) | **0.89** (33 of 37) | 0.79 | 4 calls, on 3 survivors, at 0.60 to 0.78 | 13, 14, 14 | 97 of 100 |
| Opus 5.5 | 1 | 1.00 | 1.00 (13 of 13) | 0.93 | none | 14 | — |

- **Haiku's misses** include `fsharplint-m6#91` (an `Empty` mutant in `Program.fs`), called equivalent at 0.97 in all
  three runs. Its other misses are at 0.60 to 0.82.
- **Sonnet's** are `fsharplint-m2#2065` (0.78) and `#271` (0.68), each in one run of three, and `fsharplint-m6#1027`
  (0.62 and 0.60), in two. All four are at 0.60 to 0.78, below every one of its 33 right "equivalents" (0.80 and
  up), so they rank above them, nearer the gaps.
- **The hash-seed pair scored as equivalent:** AUC Haiku 0.93, Sonnet 0.95, Opus 0.92. Every model called both real
  gaps, as the audit does.

**D10's rule:** the cheapest model that meets criterion 1 and, on the 100, AUC ≥ 0.85 and precision ≥ 0.8. Haiku
misses on precision (0.65). **Sonnet 5.5 meets it** (0.99 and 0.89), so it's the default, as `ai.model` already
was. Opus is better on every measure, at about four times Sonnet's cost a survivor (below).

**Criterion 3** (C# through Stryker.NET's reports): **met.**

- Every one of the 7 C# runs combined the seven 5.2.0 reports to 267 mutants and ranked exactly the 21 survivors:
  none not ranked, 1 untested, every ranked survivor one of the set's 21.
- The 2 mutants one test project kills and another lets survive are Killed after combining (T2), so not among them.
- Quality, with no bar:
  - Sonnet: AUC 1.00, precision 1.00 (15 of 15) against "for any input"; 0.99 as marked;
  - Opus: 1.00 and 1.00;
  - Haiku: AUC 0.99 but precision 0.71. Its 6 wrong "equivalents" are on 4 survivors, two of them the
    `OrderBy`/`Sum` pair that T1 found equivalent only without overflow.

**Cost and time:**

| Set | Haiku (3 runs) | Sonnet (3 runs) | Opus (1 run) |
|---|---|---|---|
| F# benchmark | $0.06, $0.0009 a call | $0.63, $0.0091 | $0.62, $0.0271 |
| C# benchmark | $0.06, $0.0009 | $0.58, $0.0092 | $0.55, $0.0261 |
| The 100 | $0.95, $0.0032 | $8.84, $0.0295 | $12.11, $0.1211 |

- $24.41 in all, against $35.12 expected and $45 approved.
- The difference is the prompt cache. The CLI writes each prompt to Anthropic's one-hour prompt cache, so Sonnet's
  runs 2 and 3 on the 100 read it back and cost about a quarter of run 1: $1.44 and $1.35, against $6.04. Only the
  input is cached; each answer is new, so the stability figures stand.
- Median time a call: 3 to 4 s on the benchmarks (Opus 6 to 8 s); 6 to 7 s on the 100 (Opus 10 s), at most 51 s.
- The calls ran 08:40 to 09:57, about 77 minutes. The runs go one after another, and the small ones don't fill the
  4 calls at once.
- **Haiku's first acceptance runs stopped at their caps,** with 21 survivors listed as not ranked: Haiku costs more
  than the plan says, because the CLI's own Haiku bills under the same name. The review predicted it. Resuming ran
  exactly those 21 calls, for $0.05. Haiku's cap is now 1.75 times its expected cost.

**The tests:** 6 new (876 in all):

- `stripComments`;
- the option's prompt (comments, markers and test comments removed, line numbers kept, the notes), with the
  default builder keeping them;
- the leak check, in the code and in how the mutant ran;
- the C# fixtures' 21 prompts with the option: no marker or leak word, every line where it was;
- the option in the plan and in `ranking.json`, and only when it's on;
- `run --rank` never taking it.

With stripping turned off, 2 tests failed; with the leak check off, 1.

**The review** (medium), twice:

- **The first pass,** six findings:
  - Haiku's caps were too low: as above.
  - score.fsx's total missed a resumed run's earlier rankings: fixed, it sums every ranking.
  - A resumed run that failed before ranking could be read from its earlier ranking.json: fixed, a run must write a
    new one.
  - The windowed source's heading didn't say comments were removed: fixed, though no benchmark file is that large.
  - The option reached `run --rank`: fixed.
  - Comments after code and block comments aren't stripped. That's PoC 4's rule, which criterion 1 names, so it's
    kept. On the benchmark it leaves one comment in one prompt: "asymmetric, so an inverted predicate shows",
    after a test in the excerpt of a `Collections.fs` survivor. T1's prompt had it too. The C# prompts hold no
    comment.
- **The second,** one: the leak check looked only at the code, the change, the tests' names and the excerpts, not
  the file's name, how the mutant ran or the mutator. Now it covers the whole prompt but its closing question. None
  of the 308 benchmark prompts sent holds a leak word anywhere else, so no result changes.

**At the task's end** (criterion 7, SDK 10):

- `scripts/benchmark.sh`: EdgeCases 91.75%, EdgeCasesPaket 3 of 5, as at M6's close; the installed tool's consent
  and cache checks pass.
- The full `dotnet test`: 876 passed, none failed or skipped.
- `tools/poc-parity`: the same sites and generated files.
- `scripts/ci-minutes.sh`: about 63 minutes left, unchanged.

**For T9:**

- **The README's model section:**
  - The default is Sonnet 5.5, by D10's rule. On 100 audited real survivors it ranked with AUC 0.99, and its
    "equivalent" verdicts were right 89% of the time (recall 0.79). That's why the ranking is advice, and nothing
    is hidden.
  - Haiku is cheaper (about a tenth a survivor) but its "equivalent" was right only 65% of the time.
  - Opus was right every time on the 100, at about four times Sonnet's cost.
- **Cost a survivor at medium effort,** at API rates: Sonnet about $0.03 for real code (prompts of 20 to 70 KB) and
  about $0.01 for small files; Opus about $0.12 and $0.03. A ranking repeated within the hour costs about a quarter,
  as the CLI's prompt cache is read.
- **The internal option** stays undocumented for users: it's for M4's evaluation of the benchmark.
- **Criteria 1 to 3** are recorded here; T9 checks 1 to 7.

## Facts checked on 2026-12-21

- **PoC 4's results** (`poc/ai-judge/results/20261207-180259/score.md` and `calls.jsonl`): AUC against "any input"
  Sonnet 1.00, Opus 1.00, Haiku 0.98; precision on "equivalent" 0.94, 1.00 and 0.83; Sonnet stable on 17 of 18 sites;
  90 calls, $1.02: Sonnet 54 calls $0.52 (about $0.0095 each), Opus 18 $0.49 ($0.027), Haiku 18 $0.02 ($0.0011); median
  4.3 s; CLI 2.1.319. The CLI's JSON lists Haiku beside Sonnet and Opus in `modelUsage`, so a call's cost includes a
  small share of the CLI's own Haiku use. Prompts 1.7 to 2.9 KB.
- **The benchmark's survivor markers** (`bench/EdgeCases`, `bench/EdgeCasesPaket`): 25 lines marked `survived`,
  `equiv` or `equiv-given`, PoC 4's 18 sites among them; the new ones are `Init.fs:8` (`numlit(11)=survived`),
  `Init.fs:17` (`numlit=survived`), `Expressions.fs:41` (`numlit=equiv`), `Objects.fs:63`
  (`stringmethod(ToLowerInvariant)=equiv-given`), `Stock.fs:8` and `:15`, and `Constants.fs:14` and `:17`
  (`*=none|equiv`, which may get no mutant). The C# benchmark has 20 such lines (11 survived, 9 equivalent).
  Corrected in T1: 10 survived and 10 equivalent; as survivors, 11 and 10, since `Helpers.cs:16` has two.
- **The audits:** `survivor-audit.md` for FSharpLint (19 real gaps, 1 equivalent) and FSharpx.Collections (16, 4);
  `new-mutators-audit.md` for Argu (15, 2), FsToolkit (3, 0), FSharpx (10, 1) and FSharpLint (23, 6); 100 `Verdict`
  lines, 86 "Real gap" and 14 "Equivalent". Their six reports are in `.vm-runs/` (1.7 to 9.4 MB).
- **The reference runs' survivors** (`.vm-runs/reference-20261220-172634`): Argu 202, FsToolkit 10, FSharpx 496,
  FSharpLint 1,015; per survivor, median source 16.4, 22.3, 18.6 and 5.8 KB, at most 31, 35, 39 and 53 KB; covering
  tests a median of 22, 6.5, 4 and 15, at most 141, 28, 1,349 and 890; `instar.binding` absent for 1, 0, 1 and 38.
- **Instar's report** (`src/Instar.Report/Model.fs`, `Json.fs`, and the reference reports): `testFiles` keyed by test
  project, tests with `id` and `name` only; `instar.binding` and `instar.costs` on mutants; top-level `instar.build`,
  `estimate`, `hotspots` and `testProjects`. No reader in `src/`.
- **Stryker.NET's report** (the C# baseline, `bench/results/stryker-20261207-175423`): schema `"2"`; `testFiles` keyed
  by absolute test file path, each with `language`, `source` and tests with `id` (SHA-256), `name` and `location`;
  survivors with `coveredBy`, `static` and empty `killedBy`; absolute paths under the laptop's home. Combined by (file,
  start, end, mutator, replacement): 267 mutants, 211 detected, 21 survived, 21 ignored, 13 compile errors, 1 no
  coverage; 258 in more than one report; one source per file. The JSON reports aren't tracked by git: Stryker.NET
  writes a `.gitignore` of `*` in each report folder; the logs, scorecard and timing are tracked.
- **The viewer** (`src/Instar.Report/vendor/mutation-testing-elements/mutation-test-elements.js`, 3.9.0): the drawer
  shows `statusReason` ("Reason for the Survived status") and `description`.
- **The CLI** (`claude --version`, `claude --help`): 2.1.319; `-p`, `--model` (alias or full name), `--effort` (low,
  medium, high, xhigh, max), `--system-prompt`, `--json-schema`, `--output-format json`, `--no-session-persistence`,
  `--tools ""` (no tools), `--strict-mcp-config`, `--setting-sources`, `--max-budget-usd`; `--bare` skips keychain
  reads.
- **Models and prices:** from the Claude API reference's current model table (cached 2026-11-03): Haiku 5.5
  `claude-haiku-5-5` $0.10/$0.50 (prompts up to 100K tokens), Sonnet 5.5 `claude-sonnet-5-5` $2/$10, Opus 5.5
  `claude-opus-5-5` $4/$20, Fable 5.2 `claude-fable-5-2` $8/$40, per million tokens in and out.
- **Code:** `src/Instar.Ai/Placeholder.fs` and `tests/Instar.Ai.Tests/SmokeTests.fs` only; `instar rank` parses as a
  command planned for M4 (`src/Instar.Cli/CommandLine.fs`).

## Results

M4 closed 2026-12-23. Exit criteria, checked at T9 (SDK 10, macOS) on the evidence of each task:

| # | Criterion | Result | Evidence |
|---|---|---|---|
| 1 | The benchmark's bar: Sonnet on the F# benchmark, 3 runs pooled, AUC ≥ 0.95 against "any input", precision on "equivalent" ≥ 0.9, no planted gap called equivalent | **Met** | [T8](#t8s-results): AUC 0.99 (0.97 to 1.00), precision 0.91 (21 of 23), no planted gap called equivalent, every survivor ranked. Stable on 22 of 23: `EdgeCases#269` (`equiv-given`: equivalent on sorted input only) was called equivalent in 2 runs of 3, the only wrong "equivalent" |
| 2 | Real code measured: on the 100 audited survivors, each model's AUC with its interval, precision and recall, every real gap called equivalent, equivalents in the last 20; the default by D10's rule | **Measured; default Sonnet 5.5** | [T8](#t8s-results): Haiku AUC 0.96 (0.92 to 0.99), precision 0.65, recall 0.81, 18 wrong calls on 7 survivors; Sonnet 0.99 (0.97 to 1.00), 0.89, 0.79, 4 wrong calls on 3 survivors at 0.60 to 0.78, 13 to 14 of the 14 equivalents in the last 20; Opus 1.00, 1.00, 0.93, none wrong, 14 of 14. Sonnet is the cheapest that meets D10's rule, so the stop for the owner wasn't needed |
| 3 | C# through Stryker.NET's reports: the seven 5.2.0 reports combine to 267 and exactly the 21 survivors are ranked; quality recorded; the schema 1, oldest schema 2 and 5.2.0 fixtures read; other schema versions and differing sources refused, naming the reports | **Met** | [T8](#t8s-results): every one of the 7 C# runs combined 267 mutants and ranked exactly the 21 (Sonnet AUC 1.00, precision 1.00, no bar). [T2](#t2s-results): the reader and combining tests (schema 1, 4.9.0 and 5.2.0 read; unknown versions, differing sources, missing keys and mixed CompileError refused with both reports named). [T7](#t7s-results): the latest release (5.2.0) and 5.1.0 read, combine and rank the same |
| 4 | Consent tested: nothing reaches the provider without it, on every command path, with and without a terminal; instar.json can't give it; the dry run writes the exact prompts | **Met** | [T4](#t4s-results): every path in `RankTests` with a machine recording every process, and in `ConsentProcessTests` with the fake `claude` first on PATH, on a pseudo-terminal and without one; nothing of the provider starts before consent, not even `--version`; consent keys in instar.json refused; each call's stdin is its saved prompt, byte for byte. A gate made to send without a terminal failed 3 unit and 2 process tests. [T6](#t6s-results): with every verdict cached nothing is started, and that's the only case consent isn't needed. The installed tool is checked by `scripts/test-install.sh` |
| 5 | Isolation tested: an empty folder made and deleted for each call, the fixed flags, stdin byte for byte the saved prompt; a missing CLI, a failing call and output that isn't the expected JSON handled | **Met** | [T3](#t3s-results): 15 process tests with the fake CLI (the folder empty, under the temporary folder, gone after; the arguments exactly the fixed ones; stdin the prompt's UTF-8 for CR LF, non-ASCII, quotes, `$(...)` and 320 KB; each failure path), and 51 unit tests of the provider's logic. [After T5](#the-providers-model-check-after-t5): the stream and the model check, on a real stream as a fixture. The pilot's 45 and T8's 1,008 real calls all went through it |
| 6 | Advisory only: every survivor in the output, ranked or not ranked with the reason; no report changes; ranking never changes `run`'s exit code | **Met** | [T5](#t5s-results): criterion 6's test over the C# fixtures with `--max-calls 5` (21 = 5 ranked + 16 not ranked, with reasons; every report's SHA-256 unchanged); `run --rank` keeps the run's exit code for every outcome of the run and of ranking, every call failing included |
| 7 | Nothing lost elsewhere: `scripts/benchmark.sh`, the full `dotnet test` and `tools/poc-parity` as at M6's close (SDK 10) | **Met** | At T9's end: EdgeCases 177 of 177 sites, 279 of 297 correct, no false kills or survivors, 91.75%; EdgeCasesPaket 3 of 5 (60%), as at M6's close; the full `dotnet test` 888 passed; `tools/poc-parity` the same sites and generated files on both suites |

**What M4 built:**

- `instar rank` and `instar run --rank`: consent (D2), the dry run, the prompt (D4), the output (D5), the cache (D6) and
  the caps (D7).
- One reader for Instar's and Stryker.NET's reports, and the combining of several reports of one library (D8).
- The provider, the `claude` CLI with PoC 4's isolation (D3).
- The evaluation, with its sets, pilot, driver and scorer, and the nightly check of Stryker.NET's latest release
  (D9).
- The milestone's real calls, all after the owner's go-ahead: about 60 smoke and pilot calls, and T8's 1,008, for
  about $27 in all at API rates ($24.41 of it T8's, against the $45 approved).

**The closing review** (medium, over all of M4's code since 30b26e6: about 15,000 lines of src, tests, scripts and
tools, fixtures and data left out) found five problems. Each is fixed with a test:

- **`ai.exclude` with a folder's name excluded nothing.** `src/Secrets` matched only a file of that name, so the code
  under it would have been sent. A path without wildcards now names a file or a folder, and everything under it,
  with or without a final `/`. The schema's description says so. Tested with seven entries.
- **An answer written whole before a call was killed at its time limit was lost,** and the call's whole ceiling
  counted as spent. That would happen if the CLI printed its result and then hung (on shutdown, say). Now such a
  call gives its verdict, at the cost the CLI reported. Anything less, such as a result that's an error, another
  model's answer or a stream cut short, is still a failed call of unknown cost, not tried again, as T3 settled.
- **A report glob took the ranking's own files:** `**/*.json` matched `.instar/rank/` and `.instar/cache/`. A glob now
  leaves out the files a ranking wrote: those in a ranking's folder (`<output>/rank/<time>/`, known by its
  `summary.txt`) and the cache (`<output>/cache/rank.jsonl`). A file there named on its own is read as given, and
  Instar's runs' reports under `<output>/runs/` are found as before.
- **`evaluate.sh`'s spending guard left out `unreportedUpToUsd`,** the ceilings of calls stopped before they said what
  they cost. It now adds them. In T8 there were none, so its $24.41 stands.
- **`score.fsx` scored only the survivors a run ranked,** so a model could pass by failing on the hard ones. Survivors
  not ranked now fail criterion 1 and D10's rule, and the table counts them. In T8 every survivor was ranked, so no
  result changes.

The review of those fixes (medium) found three more:

- **`ai.exclude` naming its own folder** (`.`, `./` or the folder's full path) still excluded nothing: the pattern is
  empty once made relative. It now excludes everything in it, with three more test cases.
- **The glob's filter compared paths as written,** so an output folder reached by another spelling (`/tmp` and
  `/private/tmp` on macOS) wasn't recognised. The paths are now compared with their links resolved. That's checked by
  hand on macOS: with the output folder spelled either way, `.instar/**/*.json` finds the one report. The build
  without the filter fails on the ranking's `schema.json`.
- **The evaluation's guard now counts a killed call's ceiling as spent,** which could stop an evaluation early. That's
  the intent, as D7 counts it in the product, since the owner's approval is a ceiling. The script's comment now says
  so.

A last review of the final diff (medium) found two:

- **The glob's filter left out whole `rank/` and `cache/` folders,** so with `--output .` a user's own reports in
  folders of those names were dropped. It now leaves out only what a ranking wrote, as above. Tested with `--output .`
  and reports in `cache/` and `rank/` folders.
- **`ai.exclude: ["."]` also excludes a report's files outside the configuration's folder** (`../lib/A.fs`), through
  the path tails T4 added for reports from another checkout. That's kept: it errs towards not sending, T4's policy
  for `ai.exclude` ("matching more is the safe side").

**Docs:**

- **The README:** a section on ranking. It covers consent and where it's kept, what is sent and to which command, the
  dry run, the `ai` settings and caps, the output, the cache, the exit codes, the model and its measured figures,
  cost and time, Stryker.NET's reports and the supported range. The status line now says M4 is done.
- **The product plan:** §5's milestone list, and §7 and §8 as built (§7's cache key as D6 settled it, and the default
  model).

### To M5 and later

- **Windows is untested for ranking:**
  - the process tests and `test-install.sh`'s ranking checks skip there, as the fake `claude` is a POSIX script;
  - the consent store's `%APPDATA%` folder and the question on a Windows terminal haven't run;
  - npm's `claude.cmd` is refused, and the message says to point `ai.command` at `claude.exe`.

  M5's acceptance on three systems needs a fake that runs on Windows.
- **CI:**
  - the `stryker-latest` job's first run is the first night after the schedule returns. A full run is estimated at 5
    to 10 Linux minutes, a quiet night at about 1;
  - the rank and consent tests have run on macOS only.
- **`instar doctor`** (M5) could check the provider: whether `ai.command` is found, and its version. It needs no
  consent, as it sends nothing.
- **`exclude` and `--mutate`** (M1's, for mutation) still match a plain path only as a whole file, where `ai.exclude`
  now also names a folder. Making them alike is M5's call. Nothing is sent either way.
- **Costs:**
  - Haiku's are understated by `Rates.fs`, as the CLI's own Haiku bills under the same name (about 1.6 times the
    estimate in the pilot). Per-model constants would fix it;
  - a ranking repeated within an hour costs about a quarter, from the CLI's prompt cache, which the estimate doesn't
    know.
- **Large rankings:** a report of 1,000 survivors (FSharpLint's full run) would cost about $30 with Sonnet, past the
  default $5 cap. The rest are listed as not ranked, and a later ranking continues from the cache. `run --rank` ranks
  the run's own scope, by default the changed code, which is the usual case.
- **The cache file only grows,** by 1 to 2 KB an answer. Deleting it clears it.
- **Measured on F# real code only:** the C# side's quality was measured on the benchmark's 21 synthetic survivors, not
  on real C# code.
- **The benchmark's comment stripping is PoC 4's rule,** comment lines only. One trailing comment reaches one F#
  benchmark prompt ([T8](#t8s-results)).

## Progress

| Task | Status | Notes |
|---|---|---|
| Decisions | D1–D9 settled 2026-12-21 | Proposed 2026-12-21 (b3ba102); the owner accepted every recommendation for D1–D9 the same day, and took D10's A provisionally, to be settled after the pilot (6550ff6); the exit criteria and review levels accepted the same day, with criterion 3's quality measured without a bar, a stop for the owner if no model meets D10's rule, and criterion 1's 0.95 kept with its reason |
| T1 | Done 2026-12-21 | The three sets, their labels and the prompts' sizes in `tools/rank-eval/` (3bfed56); no model calls. [T1's results](#t1s-results): sets of 23, 21 and 100; 32 counterexamples run; F# excerpts found for all 100 audited survivors; D4's limits kept, the 200-line fallback counted from the mutant's lines; D10's estimate redone, about $18 expected and $33 high for 1,083 calls. Two C# `equiv` markers found to hold only without overflow |
| T2 | Done 2026-12-21 | The reader and combining in `Instar.Report` (`Read.fs`, `Combine.fs`), `bench/stryker-fixtures.sh` and the three fixtures (ae5f0e8). [T2's results](#t2s-results): the regenerated 5.2.0 reports match the baseline exactly (267: 211, 21, 21, 13, 1); the oldest release that runs on the benchmark is 4.9.0, not 4.0.0; the C# suite now selects SDK 10 |
| T3 | Done 2026-12-21 | The provider in `Instar.Ai` (`Verdict.fs`, `SystemPrompt.fs`, `Provider.fs`, `Command.fs`, `Claude.fs`), the fake CLI `tests/fake-claude/claude`, 83 tests, and `tools/rank-eval/judge-one.fsx` (689dcf0). [T3's results](#t3s-results): PoC 4's isolation applied by Instar on every call; each failure path handled and tested; a call killed at its time limit counts its ceiling as spent and isn't tried again (the owner, 2026-12-21). The smoke call on `EdgeCases#8` with Sonnet: not_equivalent at 0.97 (`clamp 5 3 5`), $0.023, one attempt. Process tests skip on Windows (the fake is a POSIX script) |
| T4 | Done 2026-12-22 | Consent and the dry run, with the paths they guard: `Instar.Ai`'s `Consent.fs`, `Instar.Cli`'s `Rank.fs`, `instar rank` and `run --rank`, and instar.json's `ai` object (54dc16e). [T4's results](#t4s-results): consent kept in the user's configuration folder, keyed by the repository's root and the command's full path; without a terminal only `--consent` counts; nothing of the provider is started before consent, not even `--version`; the dry run writes every prompt and prints what would be sent. 86 new tests, 7 of them process tests with the fake CLI, on a terminal and off. The owner chose to build the command paths in T4 with two seams for T5, the prompt and the calls (2026-12-22) |
| T5 | Done 2026-12-22 | Ranking and its output in T4's two seams: `RankPrompt.fs` (D4's prompt), `RankOutput.fs` (`ranking.json`, the console's order, the HTML copies), the calls after consent in `Rank.fs`, `Rates.fs`, and `--max-calls` and `--max-cost-usd` (475e2bd). [T5's results](#t5s-results): F# and C# excerpts, the limits, and files named from the repository's root; T1's prompts byte for byte for 90 of the 100 audited survivors, a blank line apart for the rest; cached first, then report order, 4 calls at a time, ceilings held back so the calls can't pass the cost cap; `rank` exits 4 when a call gives no verdict. The dry run over the C# fixtures plans exactly the 21. 9 smoke calls with Sonnet, $0.15: 8 verdicts agreeing with the truth for any input, 1 refused by T3's model check (the CLI's Haiku wrote more), put to the owner before the pilot. 39 new tests. Then, the owner's decision before the pilot, the provider reads the CLI's stream (`--output-format stream-json --verbose`) and takes the answering model from the message that gave the answer, not from `modelUsage`'s totals (58dde53; [the provider's model check, after T5](#the-providers-model-check-after-t5)) |
| T6 | Done 2026-12-23 | The cache (D6) in T5's seam: `RankCache.fs`, `--no-cache` on `rank` and `run --rank` (f61c5c4). [T6's results](#t6s-results): `.instar/cache/rank.jsonl`, keyed by a SHA-256 of what is sent with the provider, the command as configured (not its full path), the model, the effort and the prompts' versions; lines appended under an exclusive hold on the file, cut lines passed over and counted, never rewritten; only accepted verdicts kept; `--no-cache` asks again and keeps the new answers; the dry run never writes it. With every verdict cached nothing is sent, started or asked, confirmed as right and tested in process and with the installed tool. 28 new tests (868 in all); one T4 process test's repeated rankings take `--no-cache`. Review (medium): no important findings |
| T7 | Done 2026-12-23 | D9's nightly check: `bench/stryker-latest.sh` and the `stryker-latest` job in `ci.yml`, on `schedule` only, so it can't run before CI returns; ranking.json's `mutants` and `statuses` (39a7bec). [T7's results](#t7s-results): the latest stable release on nuget.org is 5.2.0, the pin; it and 5.1.0 (from a temporary tool path) combine to 267 (211, 21, 21, 13, 1) and rank 21 of 21 with the fake CLI, about 85 s each. "As 5.2.0's": read, combined and every survivor ranked or listed with a reason; count differences reported, not failed. No new fixtures. T5's duplicate `notRanked` in ranking.json fixed. 2 new tests (870 in all). Review (medium): one important finding, fixed |
| Pilot | Done 2026-12-23 | D10 settled as A by the owner the same day. `tools/rank-eval/pilot.fsx` and `results/pilot.md` (80b7fe3). [The pilot's results](#the-pilots-results): 15 survivors (10 acceptance, spread by repository and size; 5 benchmark) × Haiku, Sonnet and Opus at medium effort: 45 verdicts, no failures or retries, $2.18 at API rates (Haiku $0.06, Sonnet $0.70, Opus $1.42); median 5.8, 5.9 and 7.4 s a call. Code is 2.44 bytes a token, not 3.5, plus about 1,350 of the CLI's own; output a median of 566 (Sonnet) and 657 (Opus) tokens. Haiku called one real gap equivalent at 0.60; Sonnet and Opus agreed on all 15. D10 re-estimated: A $34.56 for 1,008 calls (high about $45), B $19.61, C $1.66; A recommended. Review (medium): two findings in the summary step, fixed |
| Go-ahead | Given 2026-12-23 | The owner kept D10's option A and approved T8's calls up to $45 at API rates, against the pilot's estimate of $34.56 (high about $45) |
| T8 | Done 2026-12-23 | The evaluation, D10's option A (18fae81; the second review's fix in 79f078f, left out of it by mistake): `tools/rank-eval/evaluate.sh` and `score.fsx`, D4's internal option (`INSTAR_RANK_BENCHMARK=1`, `instar rank` only: PoC 4's comment stripping and leak check), and the pilot's constants in `Rates.fs`. [T8's results](#t8s-results): 1,008 calls, $24.41 at API rates (approved up to $45; the CLI's prompt cache made repeated runs a quarter of the first). Criterion 1 met (Sonnet on the F# benchmark: AUC 0.99, precision 0.91, no planted gap called equivalent). Criterion 2 on the 100: Haiku AUC 0.96, precision 0.65; Sonnet 0.99 and 0.89; Opus 1.00 and 1.00. D10's rule: Sonnet 5.5, the default already. Criterion 3 met: 267 combined, exactly the 21 ranked in all 7 C# runs. Every prompt sent is the committed builder's, byte for byte. 6 new tests (876 in all). Review (medium) twice: seven findings, six fixed, one kept as PoC 4's rule |
| T9 | Done 2026-12-23; M4 closed | **The whole-milestone review** (medium, over all of M4's code since 30b26e6, about 15,000 lines): five findings, each fixed with a test (ab31f60): `ai.exclude` with a folder's name excluded nothing, so its code would have been sent; an answer written whole before a call was killed at its time limit was lost; a report glob took the ranking's own files; `evaluate.sh`'s guard left out unreported spend; `score.fsx` ignored survivors not ranked. Reviews of the fixes found five more: four fixed, one kept as T4's policy (`ai.exclude: ["."]` errs towards not sending). None changes T8's results. **Criteria 1 to 7** checked and recorded in [Results](#results): 1 and 3 to 7 met, 2 measured, the default model Sonnet 5.5. **Docs** (2fd1ef1): the README's section on ranking (consent, what is sent and to which command, the dry run, settings and caps, output, cache, exit codes, the model and its figures, cost, Stryker.NET's reports and range) and its status; product plan §5, §7 and §8; this document's results and what M5 inherits. **Checks** (SDK 10): `scripts/benchmark.sh` EdgeCases 91.75%, EdgeCasesPaket 3 of 5, as at M6's close; the full `dotnet test` 888 passed; `tools/poc-parity` the same; CI minutes about 63 left, unchanged |
