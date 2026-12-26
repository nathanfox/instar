# Instar: product plan for v0.1

- **Date:** 2026-12-09
- **Status:** draft. Decisions taken are marked **Decided**; the rest are proposals for the project owner.
- **Inputs:** [synthesis.md](synthesis.md) (PoCs 0–4 and the C# decision), the
  [real-world trial](../poc/real-world-trial/README.md), and the PoC write-ups under [`poc/`](../poc/).

## 1. Decisions so far

| Decision | Choice | Source |
|---|---|---|
| C# strategy | **Decided:** option B. Instar reads Stryker.NET's reports for C# and adds its own layers on top; no C# engine | Owner, 2026-12-09, after [synthesis §4 and §8](synthesis.md) |
| v0.1 scope | **Decided:** the F# engine, Stryker.NET report merging, and AI survivor ranking. *Revised 2026-12-18:* no report merging; AI ranking reads Instar's reports and Stryker.NET's (§8) | Owner, 2026-12-09; revised 2026-12-18 ([M3](milestones/m3-stryker-merge.md), dropped) |
| AI access | **Decided:** pluggable providers, starting with the user's own agent CLI (`claude -p`); always opt-in | Owner, 2026-12-09 |
| License | **Decided:** MIT for the whole repository, including the injected runtime; contributions under a DCO (`Signed-off-by`), no CLA; copyright stays with the owner. MIT is the F# ecosystem's norm, and Stryker.NET's Apache-2.0 doesn't constrain Instar, which only reads its report files | Owner, 2026-12-09 |
| Visibility | **Decided:** private development until v0.1; public later | Owner, 2026-12-10 ([M0 D1](milestones/m0-foundations.md#d1-visibility-and-ci-budget)) |
| Platforms | **Decided:** Linux, Windows and macOS, all tested from M0 | Owner, 2026-12-10 ([M0 D2](milestones/m0-foundations.md#d2-operating-systems-for-v01)) |
| Runtime and FCS | **Decided:** `net10.0` with `RollForward=Major`; bundle FCS 43.14.102 (F# 11); generated code stays within the user's language version | Owner, 2026-12-10 ([M0 D3](milestones/m0-foundations.md#d3-net-version-and-fsharpcompilerservice)) |
| Config format | **Decided:** `instar.json` | Owner, 2026-12-10 |
| Telemetry | **Decided:** none | Owner, 2026-12-10 |
| Long-run hardware | **Decided:** an on-demand Azure VM (Linux x64, `Standard_D16as_v6`), created by a script for each session and deleted at its end (§11) | Owner, 2026-12-13 ([M2 D1](milestones/m2-cost-control.md#d1-where-the-long-runs-happen)) |
| Milestone order | **Decided:** M2, M3, M6, then M4 and M5 (§5). *Revised 2026-12-18:* M3 dropped, so M6, M4, M5 | Owner, 2026-12-13 ([M2 D11](milestones/m2-cost-control.md#d11-where-m3-and-m6-sit)); 2026-12-18 |

## 2. What v0.1 is

One command-line tool, `instar`, installed with `dotnet tool install`, that:

1. **Mutation-tests F# projects:** generates typed mutant schemata, builds once, runs the user's MTP test projects
   warm with per-test selection, and writes a Stryker-schema report plus its HTML view.
2. **Takes in C# results from Stryker.NET, for ranking:** reads Stryker.NET's JSON reports, so their survivors are
   ranked with Instar's (item 3). It doesn't merge them into one report or score (§8).
3. **Ranks survivors with AI, as advice:** for each survivor, F# or C#, a model judges "likely real gap" or "likely
   equivalent" with a reason and a distinguishing input. The list is ordered by that judgment; nothing is ever
   hidden.
4. **Keeps runs affordable:** it estimates a run's cost before spending it, honors a time budget, and by default
   mutates only changed code. Full runs are an explicit choice, meant for CI (§6.3).

What makes it worth using, in one line: **the best F# mutation engine available, and a reviewed, ranked survivor
list for mixed F#/C# solutions.**

### Not in v0.1

- A C# engine (option A), IL mutation, and TCE (PoC 3). IL stays a lab tool.
- AI-proposed mutants and AI-drafted tests (PoC 4 part 2). Planned for v0.2, once ranking has proven itself.
- The declared-mutant gate and review records with expiry. Cheap and valuable; v0.2 (see §9).
- A VSTest fallback. v0.1 requires MTP test projects and ships an `instar doctor` check with migration guidance
  (§6.4).
- Running Stryker.NET for the user. v0.1 imports its report; a `--with-stryker` convenience can follow.
- Reusing verdicts from earlier runs when neither the mutant's code nor its tests changed. v0.2 (§6.3).

## 3. Users and workflows

| Workflow | Who | What they run | What they get |
|---|---|---|---|
| **Local check** | A developer improving tests | `instar run` in the solution folder | Mutants on the code changed since the default branch (plus uncommitted edits); HTML report; survivors ranked if AI is enabled |
| **Cost check** | Anyone, before a big run | `instar estimate` (also the first line of every run) | Expected run time for the full run and for narrower scopes (`--since`, `--project`, `--budget`) |
| **Pull request** | CI on every PR | `instar run --since main` | Only changed code mutated (bindings that overlap a changed line); survivors on the diff; non-zero exit if a threshold is broken |
| **Scheduled full run** | CI, nightly or weekly | `instar run --full` | Trend data; the cost hotspot report; from v0.2, the baseline that PR runs reuse (§6.3) |
| **Mixed solution** | A team with F# and C# | `dotnet stryker` for C# and `instar run` for F#, each with its own report; then `instar rank` over both reports | One ranked survivor list across both languages |
| **Survivor review** | A developer or reviewer | `instar rank` (or `--ai` on `run`) | Ranked survivors with reasons, distinguishing inputs, and the prompt and model used |

The pull-request workflow is where mutation testing earns its keep in practice; Google's published experience with
survivors shown in code review points the same way. It must be fast, which drives §6.2 and §6.3.

The trial set the model: mutation testing is an **incremental review tool with occasional full audits on CI
hardware**, not something that runs over the whole codebase after each change. Its projected 10-hour runs were full
audits of ordinary-sized libraries on a laptop. A typical change touches a few dozen lines and runs in minutes.

## 4. Architecture

The layers are the synthesis's (§2, §5). The product keeps the PoCs' proven designs and replaces their throwaway
scaffolding.

| Layer | Component | From | Product work |
|---|---|---|---|
| L1 Generate (F#) | FCS typed-schemata generator | PoC 2 + trial fixes | Library, not a script. Mutator registry with on/off config. New mutators (§6.1). Multi-target analysis per framework. Incremental: only changed files (`--since`) |
| L2 Apply | Injected MSBuild target, rollback | PoC 2 | Robust error mapping (incl. inference ripples, `[<TailCall>]`); a build log users can read |
| L3 Run | Warm MTP host, per-test selection, once-per-process detection, restart baselines, framework guards | PoC 1 + trial | Cost control (§6.2); scope, estimates and budgets (§6.3); framework compatibility list (§6.4); parallel test projects; cold fallback per mutant |
| L4 Evaluate | AI survivor ranking | PoC 4 | Provider (a record of functions), consent, caching, isolation, output format (§7) |
| L5 Report | Stryker schema v2 JSON + `mutation-testing-elements` HTML | All PoCs | Reading Stryker.NET's reports for ranking (§8); thresholds; a console summary; a PR-comment format |
| — | `MutantControl` runtime | PoC 1 | Stays tiny, netstandard2.0, permissively licensed (it is compiled into users' test builds) |

### Code layout

```
src/
  Instar.Cli/                  dotnet tool entry: run, estimate, rank, doctor
  Instar.Config/               instar.json + CLI options
  Instar.FSharp.Generator/     FCS discovery, typed filter, schemata rendering, rollback mapping (F#)
  Instar.Build/                MSBuild target injection, build orchestration
  Instar.Host/                 warm MTP host, selection, once-per-process, framework guards (C#)
  Instar.MutantControl/        runtime switch (C#, netstandard2.0)
  Instar.Report/               schema v2 model, reading Stryker.NET's reports, HTML, console and PR summaries
  Instar.Ai/                   providers, prompts, consent, cache, ranking
tests/
  unit and integration tests per project
bench/                         the existing F# and C# benchmarks (verdict markers)
acceptance/                    the four trial repositories, pinned commits and patches, expected outcomes
```

Instar is itself a mixed F#/C# solution, so it can **dogfood both halves of v0.1**: Instar on its F# projects,
Stryker.NET on its C# ones, and the survivors of both ranked by Instar.

## 5. Milestones

Each milestone has exit criteria that can be checked by a run. Sizes are relative (S, M, L), not dates: this is a
side project, and the trial showed that real-code surprises dominate estimates.

| # | Milestone | Size | Exit criteria |
|---|---|---|---|
| M0 | **Foundations:** repo layout above, CI on Linux, Windows and macOS, packaging as a dotnet tool, `CONTRIBUTING.md` with the DCO | S | `dotnet tool install` works from a local feed on all three OSes; CI runs unit tests |
| M1 | **F# engine as a product:** generator and host as libraries behind `instar run`; `instar.json`; HTML report | L | Benchmark: ≥ 92% of sites, 0 wrong verdicts (as PoC 2). Argu and FsToolkit: verdicts identical to the trial runs |
| M2 | **Cost control** (§6.2, §6.3) | L | FSharpLint Core.Tests and FSharpx.Collections run end to end on the long-run hardware (§11); once-per-process mutants run selected tests; `--since` runs in minutes; `instar estimate` within ±30% of the actual run time on the acceptance repositories; `--budget` stops on time and lists what it didn't run |
| ~~M3~~ | ~~**Stryker.NET merge** (§8)~~ **Dropped** (owner, 2026-12-18): one merged report and score add little over each tool's own; reading Stryker.NET's reports moves to M4 | | |
| M4 | **AI ranking** (§7), reading Instar's and Stryker.NET's reports (§8) | M | On the F# benchmark's survivor sites, ranking quality at least PoC 4's (AUC ≈ 1.0 with Sonnet); runs over Stryker.NET survivors too, several reports of one library combined so a mutant one test project kills isn't ranked; consent and isolation tested |
| M5 | **Hardening and release** | M | Acceptance suite green on all three OSes; docs; `instar doctor`; v0.1 published |
| M6 | **Mutators** (§6.1), after M1 and before M5's release | M | Each new mutator has benchmark markers and scores them correctly; the benchmark's 13 missed sites are covered; acceptance verdicts change only where a new mutator adds mutants |

**Order** (owner, 2026-12-13, [M2 decision D11](milestones/m2-cost-control.md#d11-where-m3-and-m6-sit); M3 dropped on
2026-12-18): **M2, then M6, then M4 and M5.** The reasoning below is 2026-12-13's, when M3 was still planned: M3 and M4 depend only on M1's report model and M6 only on M1's generator, but for one
developer "in parallel" means one after another. M2 takes the main risk (§10: run time on large suites) first; M6's
exit criterion needs the complete acceptance references that M2 makes, and its new mutants add run time that M2's
work pays for; M3 is small and needs no hardware; M4 then ranks the survivors of the final mutator set. M6 was split
out of M1 (M1 decision D1) so that M1 stays a port: any verdict change against the PoC is
then a bug, not a new mutator's effect.

Each milestone gets its own document in [`milestones/`](milestones/) with its decisions, tasks and progress:
[M0](milestones/m0-foundations.md) (done 2026-12-10), [M1](milestones/m1-fsharp-engine.md) (done 2026-12-12), [M2](milestones/m2-cost-control.md) (done 2026-12-18), [M3](milestones/m3-stryker-merge.md) (proposed and dropped 2026-12-18; its facts serve M4), [M6](milestones/m6-mutators.md) (done 2026-12-21), [M4](milestones/m4-ai-ranking.md) (done 2026-12-23), [M5](milestones/m5-hardening-release.md) (proposed 2026-12-23).

## 6. Engine work

### 6.1 Mutators

v0.1 keeps PoC 2's mutators and adds the ones the benchmark's 13 missed sites need (synthesis §5), in order of
cost:

1. Numeric literals (`0` → `1`, `n` → `n + 1`; units of measure preserved).
2. `string` conversion results (→ `""`) and empty-collection returns (`acc` → `[]`).
3. List operators `@` and `::`.
4. Format strings: literal text only, placeholders kept in order.
5. Operators used as values (`List.fold (+)`), via the typed tree.
6. Method calls: enum-argument and overload swaps (`OrdinalIgnoreCase` → `Ordinal`, `ToUpperInvariant` removal).

Statement removal follows in v0.2. Each new mutator gets benchmark markers before it ships.
[mutator-candidates.md](mutator-candidates.md) (2026-12-26) counts it and the other mutators Instar lacks in the
acceptance repositories, and suggests an order.

*Settled for M6 on 2026-12-19* ([M6 D1–D3](milestones/m6-mutators.md#decisions)): five new mutators, Numeric, Empty,
List, Format and StringMethod, with operators used as values mutated by the existing operator mutators; numeric
literals only in value positions, not as operands of operators already mutated; every new mutator on by default with
its off switch, unless its audit finds most of its survivors equivalent.

*Done in M6 on 2026-12-21* ([M6 results](milestones/m6-mutators.md#results)): all five ship on by default, as the audit
found none with most of its survivors equivalent (StringMethod came closest, 4 of 10). The benchmark's 13 missed sites
are covered, EdgeCases now gets a mutant at all 177 of its marked sites, and the four acceptance repositories gain 15% to
39% more mutants, recorded in their references.

### 6.2 Cost control

The trial's main finding (synthesis §8). In order of expected payoff:

1. **Per-test selection by default** (done in the trial; ~3× on FsToolkit and Argu, identical verdicts).
2. **Selection for once-per-process mutants.** Today each runs the whole suite in a fresh process (443 of
   FSharpLint Core.Tests' 1,855 mutants at ~64 s each). Options to evaluate in M2: per-test coverage taken in fresh
   processes once (one process per test, amortized across all once-per-process mutants), or an over-approximation
   by test fixture or module.
3. **Timeouts scaled to the selected tests** for fresh-process runs too (now 5 × the whole suite: 342 s on
   FSharpLint).
4. **`--since <ref>`:** mutate only changed code: mutants whose enclosing top-level binding overlaps a changed line.
   No verdict reuse in v0.1: the report holds only the changed code's mutants, and its score is labeled as changed
   code's. Reusing the last full run's results for the rest is verdict reuse, which is v0.2 (§6.3.6). *Amended
   2026-12-13 ([M2 decision D5](milestones/m2-cost-control.md#d5---since-and-the-changed-code-default)): this said
   "reuse the last full run's results for the rest", which contradicted §6.3.6.*
5. **Better `Lazy` detection:** per-instance `Lazy` fields aren't once-per-process (159 of Argu's 251 flags).
6. **Parallelism:** test projects in parallel; optionally mutants sharded across CI agents.
7. **Verdict completeness rules:** a sampled or partial run reports what it didn't run, and a mutant counts as a
   survivor only when every covering test project has run it (the FSharpLint sampling artifact).

### 6.3 Scope, estimates and budgets

The engine fixes in §6.2 lower the cost per mutant. These product behaviors decide how much is spent at all.

1. **Estimate before running** (v0.1). After the coverage pass, Instar knows each mutant's selected tests and their
   solo times. The estimate sums them, prices once-per-process mutants at a fresh process each, and adds an
   allowance for hangs from the timeout policy. `instar estimate` prints it, and every run prints it first, with
   narrower alternatives, for example "full: ~6 h; `--since main`: ~4 min; `--project Core`: ~1.5 h". Only the
   coverage pass is spent.
2. **Time budget** (v0.1). `--budget 20m` orders mutants so that changed code comes first, and cheap mutants before
   expensive ones within the same value. It stops when the budget is used. Unrun mutants are reported as not run,
   never as survivors, so a partial result stays honest.
3. **Changed code by default** (v0.1). `instar run` mutates the code changed since the default branch, plus
   uncommitted edits. `--full` runs everything; `--project` and `--mutate <glob>` target areas such as a parser or
   the business rules. Exclusion patterns cover categories such as logging and generated code.
4. **A gentle local mode** (v0.1). `--parallel <n>` caps concurrent test processes, so a local run doesn't pin every
   core for hours. Timings from capped runs are labeled as such: they aren't comparable with uncapped runs.
5. **Cost hotspots** (v0.1). Every report lists the mutants that took most of the time, such as "40 mutants in the
   lint pipeline: 60% of the run", so a team can see where an exclusion or a test refactor would pay off.
6. **Verdict reuse** (v0.2). A mutant keeps its verdict from the last run when neither its own code (file, enclosing
   member, mutator and original text) nor any of its covering tests changed. That makes repeated full runs cheap.
   Stryker.NET's baseline and PIT's history files work this way.
7. **Test restriction, with a warning.** `--tests <filter>` (for example only fast unit tests) is allowed, but every
   verdict in that report is marked as relative to the filtered test set. A mutant that survives the fast tests may
   be killed by a slow one: in the trial, 9 of 20 FSharpLint "survivors" were killed by a test project that hadn't
   run them. Restricting mutants is preferred over restricting tests, because fewer mutants give less information
   but nothing misleading.

Sampling (`--sample <n>`) stays available for estimating a score cheaply: 150 random mutants estimate a 40% score to
within about ±8 points at 95% confidence. It finds only a fraction of the gaps, and the report says so.

### 6.4 Framework compatibility

From the trial and PoC 1. `instar doctor` checks these and explains fixes:

| Framework | Warm host | Per-test selection | Notes |
|---|---|---|---|
| xUnit v3 (MTP) | Yes | By uid | Argu |
| Expecto (YoloDev 0.16.1, MTP) | Yes | By display name | Uid filters arrive as `Id=<guid>`, which the adapter ignores |
| NUnit ≥ 4 (NUnit3TestAdapter 6.x, MTP) | Yes | By uid | NUnit 3.14 fails every request after the first: refuse warm mode and explain |
| MSTest, TUnit (MTP) | Yes | To verify | PoC 1 ran them; selection untested |
| FsCheck, CsCheck | Through their host framework | — | |
| VSTest-only projects | No | — | v0.1: `doctor` explains the MTP migration; v0.2: cold fallback |

Common migration traps to document: MTP's generated entry point and `RootNamespace`; a project's own
`[<EntryPoint>]`; old Paket; `Microsoft.NET.Test.Sdk` left in; wall-clock tests.

## 7. AI survivor ranking

*As built in M4 (done 2026-12-23; [M4](milestones/m4-ai-ranking.md)):* `instar rank` and `instar run --rank`.

- **Providers:** a record of functions (not an F# interface), with one implementation in v0.1: the user's agent
  CLI. The command is configurable (`ai.command`); the default is `claude -p` with PoC 4's isolation, which no
  setting changes: an empty folder made for each call and deleted after, no tools, no MCP servers, no settings
  files, no saved session, a fixed system prompt, the prompt on stdin. The CLI's stream is read so that only an
  answer from the model asked for counts. An API-key provider can follow as another value of the same record type.
- **Consent:** off by default, and the person's, per repository and command, kept in their configuration folder,
  never in the repository: a question on a terminal, or `--consent` for one run without one (CI). `instar.json` can't
  give it, and nothing of the provider runs before it. The dry run writes every prompt and shows exactly what is sent
  (the source file, the mutant as before/after, how it ran, the covering tests' names and excerpts) and to which
  command; `ai.exclude` names files whose code is never sent. No code leaves the machine otherwise.
- **Prompt and output:** as PoC 4: a verdict (likely gap or likely equivalent), a confidence, a distinguishing input,
  and a reason. Comments are kept for real users; only M4's evaluation of the benchmark strips them, through an
  internal option, as PoC 4 did to stop the benchmark leaking answers.
- **Advisory only:** survivors are ordered, never removed, and no report changes. `ranking.json` and an HTML copy of
  each report show the verdict, the reason, and the model and prompt used.
- **Caching:** keyed by a hash of exactly what is sent (the system prompt, the prompt with the file and the tests'
  excerpts, the schema), with the provider, the command, the model, the effort and the prompts' versions (M4 D6).
  Unchanged code isn't asked again; any change to the file or the tests excerpted is.
- **Cost guard:** caps on calls (100) and cost ($5) per ranking, $0.50 a call, the expected cost printed before any
  call; ranking runs after mutation, so it never slows the engine.
- **The default model:** Claude Sonnet 5.5, by M4's evaluation (D10): the cheapest model with AUC ≥ 0.85 and
  precision on "equivalent" ≥ 0.8 on 100 audited survivors of real code (0.99 and 0.89), besides the benchmark's bar.
  Haiku 5.5's precision was 0.65.
- **For C# survivors:** the same prompt, built from the Stryker.NET report's source and covering tests.

## 8. Stryker.NET reports

*Revised 2026-12-18:* this section planned a merge of Stryker.NET's reports with Instar's into one report, HTML view
and score (M3). The owner dropped it: each tool's own report and score serve a developer as well, and what a mixed
solution gains is one ranked survivor list (§7), which needs Stryker.NET's reports read, not merged. Reading them moves
to M4. The [M3 document](milestones/m3-stryker-merge.md) keeps the facts and the options considered.

- **Input:** Stryker.NET's JSON report (`--reporter json`), schema version 1 or 2, which covers every Stryker.NET
  release so far. It carries each file's source, and mutants with status, mutator, replacement, location, a `static`
  flag, and the covering and killing tests.
- **Several reports of one library:** Stryker.NET run per test project puts every mutant of the library in each report,
  NoCoverage where that project doesn't reach it. They're combined by mutant before ranking (as M2 D9 combines test
  projects), so a mutant one test project kills isn't ranked as a survivor; a file whose source differs between them is
  refused.
- **Version policy:** Instar depends on the report schema, not on a Stryker.NET release: users run whichever they like.
  Test against a hand-written schema 1 report, the oldest release that writes schema 2 and runs on the benchmark
  (4.9.0; 4.0.0 to 4.8.1 crash on SDK 10's projects), the pinned one (5.2.0), and the current one in CI (a nightly job,
  `bench/stryker-latest.sh`, from when CI runs again); reject unknown schema versions with a clear message; allow every
  optional field to be absent; ignore fields Instar doesn't know (a ranking never rewrites a report). Built in M4.
- **Not in v0.1:** one merged report, HTML view or score; launching Stryker.NET; reconciling configuration between the
  two tools.
- **Third-party notice:** the HTML view bundles `mutation-testing-elements` (Apache-2.0); its license and notice
  ship alongside it, which an MIT project can do.

Stryker.NET is Apache-2.0 (checked in a local clone, 2026-12-09). It now has a Microsoft Testing Platform test
runner and regex mutators, so neither is a gap for Instar to fill on C#.

## 9. After v0.1

| Version | Contents |
|---|---|
| v0.2 | Declared-mutant gate (PoC 4); review records with a reason, expiring when the code changes; verdict reuse across runs (§6.3); AI-drafted tests verified by running them with and without the mutant; statement removal; VSTest cold fallback |
| v0.3 | AI-proposed mutants (PoC 4 part 2); `--with-stryker`; PR comments with survivors on the diff |
| Later | TCE for duplicate mutants; concurrency mutators and Coyote integration; embedded SQL mutation; option A, if mixed-solution users ask for one engine |

## 10. Risks

| Risk | Mitigation |
|---|---|
| Run time on large suites (§6.2, §6.3) | M2 before release; changed code by default; estimates and budgets; acceptance runs on CI hardware, not a laptop |
| FCS coupling: each F# release may move the typed tree | Pin FCS per release; run the benchmark and acceptance suite on each new FCS |
| Framework quirks producing wrong verdicts (NUnit 3.14 class of problem) | The foreign-failure guard; `doctor`; the acceptance suite covers each framework |
| Windows and Linux untested | M0 CI on all three; the PoC 1 `SIGSTOP` trap is Unix-specific and must stay guarded |
| AI cost, non-determinism, confident mistakes | Opt-in, capped, cached, advisory only; the report shows model and prompt |
| Stryker.NET schema or behavior changes | Version check; CI against its current release |
| Laptop-only hardware for heavy runs | CI runners (Linux, macOS, Windows); an on-demand Azure VM for the long runs (§11), with its timings reported separately from the laptop's |

## 11. Open decisions

Visibility, platforms, FCS version, config format and telemetry were settled on 2026-12-10, and the long-run
hardware on 2026-12-13 (§1). Still open:

1. **Name check:** "Instar" was chosen to avoid "Mutagen". Before publishing: a NuGet and trademark search.

Settled:

2. **Acceptance hardware** for the long runs (FSharpLint, FSharpx). **Decided** (owner, 2026-12-13,
   [M2 decision D1](milestones/m2-cost-control.md#d1-where-the-long-runs-happen)): an on-demand Azure VM, Linux x64,
   `Standard_D16as_v6` (16 vCPUs, 64 GiB), created by a script for each session and deleted at its end, with
   auto-shutdown as a backstop. The owner approves each session with its expected hours and cost, and timings from
   the VM are reported apart from the laptop's. Not the AKS cluster (it would need a new node pool, an image and a
   registry) and not GitHub Actions (private-repository minute limits and multi-hour runs). M1's short runs (Argu,
   FsToolkit) happened on the owner's laptop (M1 decision D8); in M2 they can move to the VM too.

3. **Build configuration for mutation runs.** **Decided** (owner, 2026-12-16,
   [M2 decision D13](milestones/m2-cost-control.md#d13-the-build-configuration-mutation-runs-use)): Debug by default,
   as for `dotnet test`, with a setting to choose another; the report records the configuration and the SDK, since both
   decide which compiled path inline code runs (an SDK update moved 44 of FsToolkit's verdicts).

FCS note: the PoCs pin FSharp.Compiler.Service 43.13.404. Instar moves to 43.14.102 (§1); M1 confirms the
benchmark and acceptance suite pass on it.
