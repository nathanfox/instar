# M2: Cost control

- **Date:** 2026-12-12
- **Status:** decisions D1–D12 settled 2026-12-13 (all recommendations accepted); T1 done 2026-12-13; T2 done
  2026-12-13; T3 code done 2026-12-13, its acceptance checks running; T8 done 2026-12-15; T6 done 2026-12-15; T4 code done 2026-12-15, its VM check next; D13 proposed 2026-12-13, from T2's compiler finding, for the owner to settle before T11
- **Parent:** [product plan §5](../product-plan.md#5-milestones), milestone M2 (size L)
- **Goal:** full runs on real suites become affordable, and partial runs stay honest. Once-per-process mutants, hangs
  and pipeline mutants stop dominating run time; `instar run` mutates changed code by default; `instar estimate` says
  what a run will cost before it's spent; `--budget` stops on time; and no mutant is called a survivor unless every
  test project that covers it ran it. FSharpx.Collections and FSharpLint, which the trial could only sample, run to
  completion and become reference suites.
- **Inputs:** [product plan §6.2 and §6.3](../product-plan.md#62-cost-control), M1's
  [To M2 list](m1-fsharp-engine.md#to-m2) (each item placed [below](#what-m2-inherits-from-m1)), the
  [acceptance suite's M2 plan](../../acceptance/README.md#how-m1-and-m2-will-run-the-suite), and the
  [real-world trial's](../../poc/real-world-trial/README.md) timings.

## Where the time goes

From the trial (PoC host, this laptop: Apple M4, 10 cores, 16 GB, macOS) and M1's acceptance runs (the installed
tool, same laptop). M1's host has the trial's cost structure: only the bugs changed.

| Repository | Mutants now | Test projects | What costs time | Run time so far |
|---|---|---|---|---|
| Argu | 569 | 1 (141 tests) | 251 mutants are once-per-process (fresh process, whole suite: median 370 ms), 159 of them from per-instance `Lazy` fields the detector over-flags; 13 timeouts dominate | 5.0 min (M1) |
| FsToolkit | 609 | 3 (2,293, 2 and 456 tests) | Selection cut mutant time 2,512 → 826 s and 339 → 88 s; 49 hangs and 34 crashes in task state-machine code | 22.2 min (M1) |
| FSharpx.Collections | 3,623 | 2 (1,007 and 1,286 tests, FsCheck) | Warm baseline 36 s for the main project; the whole suite per mutant projected to ~11.5 h for its 1,163 covered mutants; the Experimental suite takes 99 s. Selection never measured | Sampled only (5 mutants) |
| FSharpLint | 2,206 | 3 (1,027, 29 and 14 tests) | Core.Tests: 1,855 covered mutants; 443 once-per-process at ~64 s each (~7.9 h); pipeline mutants select 885 of 1,023 tests and take 122–131 s when killed, 216 s when they hang; a hanging once-per-process mutant waits 343 s; the per-test map takes 131 s | Stopped after 29 of 150 sampled mutants in 31 min |

Three observations shape the decisions:

- **A killed mutant runs every selected test.** FSharpLint's mutant #291 ran 885 tests and all 885 failed, taking
  131 s. One failure was enough (D4).
- **A hang costs its whole limit,** and the limit grows with the tests run: the whole suite's for once-per-process
  mutants (D3).
- **Once-per-process mutants run the whole suite,** because the warm process's per-test map can't see which tests
  depend on code that ran before them (D2).

## Exit criteria

From the product plan's M2 row, made checkable. The numbers (3 hours, 5 minutes, 30 s) were proposed with the
decisions and settled with them on 2026-12-13.

1. **Complete runs.** FSharpx.Collections (both test projects) and FSharpLint (all three, Core.Tests included) run
   with the installed tool and `--full` on the long-run hardware (D1): every covered mutant gets a final verdict,
   none is left not run, and each run finishes within 3 hours (D12). Each report becomes the repository's
   `expected-verdicts.tsv` after a survivor audit like the trial's: 20 random survivors, each proved a real gap
   through the public API or argued equivalent, with no tool errors.
2. **Once-per-process mutants run selected tests.** On Argu and FSharpLint, mutants reached from once-per-process
   code run in fresh processes with only the tests that reach them, not the whole suite. Their verdicts match the
   whole suite's: all of Argu's against its expected verdicts, and 60 random FSharpLint ones run both ways.
3. **`--since` runs in minutes.** On each acceptance repository, a scripted change to one function, committed on a
   branch: `instar run` (changed code being the default, D5) mutates only that change's mutants, finishes within
   5 minutes on the long-run hardware, and gives those mutants the same verdicts as the complete run.
4. **Estimates.** `instar estimate`'s figure for a full run is within ±30% of the wall-clock time of the matching
   `instar run --full`, on the same machine with the same settings, for all four acceptance repositories.
5. **Budgets.** `instar run --full --budget 10m` on FSharpLint ends within the budget plus 30 s. The
   report and the console list every mutant it didn't run as not run; none counts as a survivor; the score is
   labelled partial.
6. **Nothing lost.** Argu and FsToolkit still match their expected verdicts by key and class (Argu's additions
   included) on SDK 10 and SDK 11 (D10); the benchmark still meets M1's criteria 1, 2 and 5
   (`scripts/benchmark.sh`); and FSharpx.Collections and FSharpLint build instrumented under SDK 11.

## Decisions

**Settled by the owner on 2026-12-13: every decision takes the recommended option,** along with the exit criteria's
numbers and the review levels under [Tasks](#tasks). The options considered are kept below as the record. Facts were
checked on 2026-12-12 ([below](#facts-checked-on-2026-12-12)). D13 came later, from T2, and is proposed, not settled.

### D1. Where the long runs happen

M2 needs multi-hour runs (FSharpx, FSharpLint), repeated as each cost change lands, with timings stable enough to
judge estimates (criterion 4). The laptop is ruled out by heat: the owner stopped three trial runs. GitHub-hosted
runners are ruled out by the product plan (§11): private-repository minutes, small runners and a 6-hour job limit.

The AKS cluster today has one node pool of one `Standard_B2pls_v2` node (2 Arm vCPUs, burstable, 4 GiB), and is
stopped (read from its configuration, not started). As it stands it can't do these runs: it would need a new node
pool.

| Option | For | Against |
|---|---|---|
| **A. An on-demand Azure VM, created by a script for each session and deleted at its end:** Linux x64, `Standard_D16as_v6` (16 vCPUs, 64 GiB), $0.726 an hour in East US 2. The script installs SDK 10 and 11, copies the packed tool and `acceptance/`, clones the pinned repositories from their public URLs, runs `acceptance/run.fsx`, and copies the results back; auto-shutdown as a backstop (recommended) | One machine with nothing else on it, so timings compare from run to run; no image, registry or Kubernetes objects; the same scripts as on the laptop; a 3-hour run costs about $2 | A provisioning script to write and keep; a few minutes of setup per session; the VM must not be forgotten (the script deletes it, auto-shutdown catches the rest) |
| B. AKS: add a node pool of that size, scaled to zero between runs, and run each acceptance run as a Kubernetes Job from a container image | Uses the existing cluster; several repositories at once, one per node | An image and a registry to keep; Job specs and getting results out of pods; the system node runs whenever the cluster does; pods sharing a node skew timings unless pinned one per node |
| C. As A, on Spot (`D16as_v6` $0.134 an hour) | About 80% cheaper | An eviction loses a multi-hour run, and Instar can't resume one. Fine for exploring, not for reference runs |
| D. As A, on Arm64 (`D16ps_v6`, 16 Cobalt 100 vCPUs, $0.562 an hour) | Cheaper; the laptop's architecture | x64 is what CI and most users run, and the laptop already covers Arm64 |

**Recommended: A, on demand.** The owner approves each session that starts the VM, with its expected hours and cost.
Timings from the VM are reported as the VM's, apart from laptop timings. The size is a guess until T2's profile; 16
vCPUs leave room for D8's parallel servers. With the long runs off the laptop, Argu and FsToolkit regression runs can
move to the VM too, which ends the heat pauses for them.

### D2. Selection for once-per-process mutants

Code that runs once per process (module-level values, static initialisers, a `lazy` bound at module level) runs
during the first test that touches it. Later tests read the stored value, so the warm per-test map can't say which
tests depend on it. Today each such mutant gets a fresh process running the whole suite (M1's host: a limit of 5 ×
the suite, at least 15 s): 251 on Argu, 443 at ~64 s on FSharpLint's Core.Tests.

In F#, a file's top-level values are initialised together, on first access to any of them. A test run alone in a
fresh process therefore reaches every once-per-process site it depends on, plus the rest of those files' sites: a
safe over-approximation.

| Option | For | Against |
|---|---|---|
| A. Per-test coverage in fresh processes: each test alone in a new process, once per run | The finest selection available | One process per test: about 1,023 for Core.Tests, perhaps 20–30 minutes |
| **B. Per-group coverage in fresh processes:** one fresh process per test group (a class or fixture for xUnit, NUnit and MSTest; a top-level test list for Expecto), recording which groups reach each once-per-process site; a mutant then runs the tests of those groups (recommended) | Safe; Core.Tests has about 128 fixtures, so a few minutes, spent once and shared by all 443 mutants | Coarser than A: a group that touches a shared table selects all its tests |
| C. Static analysis: from the typed tree, find the code that reads each module value, probe it, and let the warm map say which tests reach a reader | No extra processes | Misses reads from test code, other assemblies, reflection and inlined values; each miss is a false survivor |
| D. Keep the whole suite and rely on D4 and D8 | No new code here | Survivors still pay the whole suite: 3 of FSharpLint's 8 sampled fresh-process mutants survived |

**Recommended: B,** with A chosen for a project when the estimate (D6) says it's cheaper (few tests, cheap start-up).
Two changes go with it:

- **A fresh server, not a plain process.** A once-per-process mutant starts a new MTP server-mode process with the
  mutant active and runs its selected tests through the same requests as a warm run. Selection, timeouts (D3) and
  stopping at the first failure (D4) then work the same way, and M1's exit-code ambiguity disappears: verdicts come
  from test results, not from whether exit code 1 meant xUnit's own runner's failures or an unhandled failure.
- **Better `Lazy` detection** (plan §6.2.5). The generator knows from the typed tree whether a `lazy` is bound at
  module level or inside a member, class or closure, so it marks sites in per-instance `Lazy` values (159 of Argu's
  251 flags), and the host ignores the once-per-process flag for them. The runtime stack check stays for everything
  else.

### D3. Timeouts

Today a warm run's limit is at least 3 s and at most 20 × the expected time or 3 × it plus 30 s, with the expected
time from the selected tests' solo times. A fresh process's limit is 5 × the whole suite (343 s on FSharpLint). A hang
waits out the whole limit, and a pipeline mutant's limit is large because its expected time is. Stryker.NET's rule,
for comparison: (start-up + the covering tests' time) × 1.5 + 3 s.

| Option | For | Against |
|---|---|---|
| A. Scale the fresh-process limit to the selected tests, as the warm one is, plus the start-up time measured in the coverage pass | Small; follows from D2 | A hang still costs its whole limit |
| **B. A, plus stall detection:** the server reports each test's result as it finishes; if none finishes within a stall limit (a multiple of the slowest selected test's solo time, plus a constant), the run is a Timeout at once, not at the end of its limit (recommended) | A hang in a long selection is caught in seconds, not minutes, and hang costs become predictable for the estimate | Needs per-test results streamed by each framework (to check for Expecto through YoloDev, and NUnit); frameworks that run tests in parallel finish several together; a test that legitimately slows under a mutant could be cut early, so the multiple stays generous |
| C. Stryker.NET's tighter rule | Cheaper hangs | More false Timeouts under load, which matters with D8's parallel servers |

**Recommended: B.** The multiples come from T2's measurements, and the stall detector's verdicts are compared with
plain limits on FsToolkit (49 hangs) and Argu (13).

### D4. Stopping at the first failing test (new: not in the plan)

One failing test kills a mutant, but the host runs every selected test. Microsoft.Testing.Platform's server mode has
`$/cancelRequest` (in the client sources Instar compiles in); whether each framework stops promptly when a run request
is cancelled is untested.

| Option | For | Against |
|---|---|---|
| **A. Cancel the run request at the first failed test** (recommended where a framework honours it) | A killed mutant costs about one test plus the cancellation; most mutants are killed (Argu 326 of 559, FsToolkit 415 of 609) | Only the first killing test is known; a framework that ignores cancellation needs a server restart, which costs more than finishing |
| B. Run the selected tests in batches, fastest first, and stop between batches | Works without cancellation; allows an order | A request per batch (~40 ms each); smaller savings |
| C. Run all selected tests, as now | Every killing test is known | Killed mutants pay full price |

**Recommended: A for frameworks that honour cancellation, B for those that don't,** decided by a spike per framework
(xUnit v3, NUnit, MSTest, Expecto). Verdicts don't change, only cost: a mutant with a failing test is killed either
way. The report's `killedBy` (an M1 carry-over) records the first failing test.

### D5. `--since` and the changed-code default

The plan makes changed code the default (§6.3.3) with `--full` for everything, and adds `--since <ref>` (§6.2.4). M1
D5 left the default to M2, before any release.

| Question | Recommendation |
|---|---|
| Default scope | **Changed code, as the plan says;** `--full` runs everything. The alternative, Stryker.NET's model (everything unless `--since`), surprises nobody coming from Stryker, but a first local run on a large repository then spends hours, which is the trial's lesson. When nothing has changed, `instar run` says so, prints the full run's estimate, and exits 0 |
| What changed | The working tree (staged, unstaged and untracked files in the mutated projects) against the merge base of `HEAD` and the base ref. The base ref: `--since <ref>`, else `since` in `instar.json`, else `origin/HEAD`, else `main`, else `master` |
| Granularity | **A mutant is in scope when its enclosing top-level binding overlaps a changed line** (sites already record their binding). Lines alone miss a changed condition's effect on an unchanged line of the same function; whole files (Stryker.NET's choice) run a 1,000-line file for a one-line edit |
| Changed tests | Not in M2. Stryker.NET also runs mutants covered by changed test files, but that needs each test's source file, which not every framework reports. Worth having with v0.2's verdict reuse |
| The rest of the report | **No reuse in v0.1:** out-of-scope sites aren't instrumented, so the report holds only the changed code's mutants, and the score is labelled as changed code's. Plan §6.2.4 says "reuse the last full run's results for the rest", but §6.3.6 puts verdict reuse in v0.2; §6.2.4 was amended to match on 2026-12-13 |
| Fixed costs | A `--since` run still restores, builds and runs the coverage pass. The per-test map over every test (131 s on FSharpLint) is skipped when the estimate says running the few in-scope mutants without it is cheaper |
| Errors | No merge base, as in a shallow CI clone: exit 4, suggesting `fetch-depth: 0`. Not a git repository: changed code can't be found, so `--full` or `--since` is required (exit 2) |
| Narrowing | `--mutate <glob>` and `exclude` patterns in `instar.json` (§6.3.3), for areas such as a parser or for logging and generated code |
| Scripts | `scripts/benchmark.sh` and `acceptance/run.fsx` pass `--full` |

### D6. `instar estimate`

After the coverage pass Instar knows each mutant's selected tests and their solo times, which mutants run in fresh
processes, and start-up times. It can't know which mutants will be killed early (D4) or hang (D3), and those decide
most of the variance: hangs dominated Argu's run time, and 49 of FsToolkit's 609 mutants hung.

| Option | For | Against |
|---|---|---|
| A. A model only: selected tests' times, start-ups, request overheads and a hang allowance, divided by the parallelism | Costs only the coverage pass | Kills and hangs are guesses; ±30% is unlikely across four different repositories |
| **B. The model, calibrated on a small stratified sample:** a random sample from each cost class (warm, warm with most tests selected, fresh process), about 2% of mutants and at most 2 minutes, scales each class's model by what it measured (recommended) | Measures kill and hang rates on the machine at hand; `instar run` does the same as its first step and keeps the sample's verdicts, so a run wastes nothing | `instar estimate` spends the sample; a small sample can miss rare hangs, so the estimate is printed as a range |
| C. Per-mutant times from the previous run's report | Accurate for unchanged code | Needs an earlier run; belongs with v0.2's verdict reuse |

**Recommended: B.** The output, as the plan describes: the full run, the default changed-code scope and each project,
with fixed costs (builds, coverage) apart from mutant time, as a point estimate and a range. Every `instar run` prints
its estimate first and the remaining time as it goes. Cost hotspots (§6.3.5) come from the same per-mutant numbers:
every report lists the mutants that took most of the time, grouped by file and binding.

### D7. `--budget`

| Question | Recommendation |
|---|---|
| What it covers | The run's whole wall-clock time, builds and coverage included: what a user means by "20 minutes" |
| Order | **Cheapest first, as the plan says** (changed code first when the scope is wider). That gives the most verdicts per minute, and the classes left out (fresh-process and pipeline mutants) are named in the summary and the hotspot list. The alternative, random order, makes a partial score an unbiased sample, but finds fewer survivors in the same time |
| At the deadline | Mutants in flight are cancelled and count as not run, so the run ends on time; the reports are then written |
| A budget used up by builds and coverage | The run still finishes its fixed steps (nothing is known without them), runs no mutants, and says so |
| Exit code | D9 |

### D8. Parallelism

Today test projects run one after another, each in one warm server, with the framework's own parallelism inside it.

| Option | For | Against |
|---|---|---|
| A. Test projects in parallel (plan §6.2.6) | Simple: projects share no server | Most of FSharpLint's cost is one project |
| **B. Several warm servers per test project, with mutants spread across them; `--parallel <n>` caps the test processes running at once** (recommended, with A) | Scales the project that dominates; Stryker.NET's model | Each server needs its own control file and hit map (MutantControl already takes both per process); tests that share files, ports or folders can interfere across servers of one project, giving false kills or timeouts (FSharpLint's functional tests write fixture `obj/` files); memory |
| C. Shards across machines (`--shard i/n` and a merge) | No ceiling | A merge step and orchestration that one VM doesn't need; later, with the CI story |

**Recommended: A and B.** The default `--parallel` is half the logical cores, as in Stryker.NET (5 on this laptop);
`parallel` per test project in `instar.json`, where 1 opts a project out. Timings from runs with a lower cap than the
estimate assumed are labelled (plan §6.3.4). Verdicts from serial and parallel runs are compared on all four
repositories before parallel becomes the default.

### D9. Verdict completeness

Plan §6.2.7 and §6.3.7, and M1's carry-overs (Ctrl+C, `killedBy`, rollback errors):

| Case | Recommendation |
|---|---|
| Out of scope (`--since`, `--mutate`, `exclude`) | Not instrumented, not listed; the report's `config` names the scope |
| Not run by choice (`--sample`) | Ignored, with the reason (as in M1) |
| Not run because of the budget, or interrupted | Pending ("not run: budget reached", "not run: interrupted"); left out of the score, as the schema's metrics do |
| Covered by several test projects, not all of which ran it | Never Survived: Pending unless a project that ran it detected it. The combining rank gets "not run" above Survived |
| `--tests` restricted | Every verdict is relative to the tests run; the console and the report's `config` say so |
| Thresholds on a partial run | **The `break` threshold applies to the verdicts there are,** with the score labelled partial, so a CI step with a budget can still fail. The alternatives: a partial run never fails the threshold (exit 0 with a warning), or a new exit code 5 for "incomplete" |
| Ctrl+C | The first stops starting mutants, cancels those in flight, stops the test processes through their own handles, writes the reports with the rest Pending, and exits with 130; a second exits at once |
| Report details | `killedBy` with the failing test (D4); a CompileError mutant's `statusReason` names the compile error that rolled its site back |

### D10. SDK 11 acceptance

M1 moved the SDK 11 acceptance runs here (owner's choice, T11). The SDK 11 risk is at compile time: generated code
must compile with F# 11's compiler as well as F# 10's. Verdicts don't depend on the SDK while the tests run on the same
runtime (the repositories' tests target `net10.0`).

| Option | For | Against |
|---|---|---|
| **A. Argu and FsToolkit complete runs on SDK 11 on the VM, compared with their expected verdicts; FSharpx.Collections and FSharpLint built instrumented on SDK 11** (`tools/build-check`) (recommended) | The compile risk covered on all four; a full verdict check where references exist; about 30 minutes of VM | No SDK 11 verdicts for FSharpx and FSharpLint |
| B. All four complete runs on SDK 11 | Complete | Doubles the long runs |
| C. On the laptop | No VM needed | SDK 11 isn't installed there; heat |

*Amended 2026-12-13:* "verdicts don't depend on the SDK" is wrong for inline and resumable code. On the same runtime,
SDK 10.0.405's F# compiler moved 44 of FsToolkit's verdicts from SDK 10.0.401's ([T2's finding](#progress),
[D13](#d13-the-build-configuration-mutation-runs-use)). T12's SDK 11 runs therefore explain every difference from SDK
10's verdicts rather than assume there are none, and every acceptance run records the SDK it used.

### D11. Where M3 and M6 sit

The plan lets M3 (Stryker.NET merge) and M4 (AI ranking) proceed in parallel with M2, since they need only M1's
report model, and puts M6 (mutators) after M1 and before M5's release. For one developer, "in parallel" means one
after another.

| Option | For | Against |
|---|---|---|
| **A. M2, then M3, then M6, then M4 and M5** (recommended) | M2 takes the plan's first risk (§10: run time on large suites) first. M6's exit criterion (acceptance verdicts change only where a new mutator adds mutants) needs complete references for all four repositories, which M2 makes, and its new mutants add run time that M2's work pays for. M3 is small and needs no hardware. M4 then ranks the survivors of the final mutator set | The merge, the most visible v0.1 feature after the engine, waits for M2 |
| B. M3 first, then M2 | A quick, visible result | Delays the main risk; M3 removes none of M2's uncertainty |
| C. M6 before M2 | The long references are made once, with the final mutators | M6's acceptance check would need the long runs before M2 makes them affordable |
| D. M3's tasks while M2's long runs execute on the VM | Uses waiting time | Two milestones open at once, with mixed reviews |

With A, product plan §5 gets the order written in: done on 2026-12-13.

### D12. What "end to end" means for FSharpx and FSharpLint

| Option | For | Against |
|---|---|---|
| A. Complete: every covered mutant gets a final verdict, however long it takes | Simple | Says nothing about cost: a 20-hour run would pass |
| **B. Complete within 3 hours each on D1's machine** (recommended) | Makes cost the thing measured; about $2 a run | The number is a guess until T2's profile: revisit it after T2, before the engine tasks |
| C. Complete within a bound on the laptop | What a developer has | Heat; the plan says CI hardware |

### D13. The build configuration mutation runs use

*Proposed 2026-12-13, from T2's finding; not settled.* `instar run` builds the instrumented solution in Debug (fixed in
the code). T2 found that the configuration and the compiler together decide which compiled path inline code takes.
Built in Debug by SDK 10.0.401, FsToolkit's inline task builders were kept as `__debug` copies, so most task
computation expressions in its tests ran the builders' dynamic fallback (`BindDynamic`): 33 compiled state machines
in the IcedTasks test assembly. SDK 10.0.405 compiles them as state machines in Debug too (956), as Release builds
always have, and the fallback barely runs. Same source, same 606 instrumented sites, different code under test: 44
verdicts moved (42 to NoCoverage). Debug and Release builds can differ the same way, since only the consumer's
compiler and configuration decide how inline code from a library is compiled.

| Option | For | Against |
|---|---|---|
| A. Debug, as now | `dotnet test`'s default, so verdicts describe the tests as most developers run them; no change | Can test paths a shipped (Release) build doesn't take, as SDK 10.0.401 did; the user can't choose |
| **B. Debug by default; a `configuration` setting and `--configuration` to choose another; the report records the configuration and the SDK** (recommended) | Keeps the default that matches how suites are usually run; a project whose shipped behaviour differs (inline-heavy libraries) can run Release; every verdict says what it was built with | One more setting; a reference's verdicts hold for one configuration |
| C. Release by default | Closest to shipped code | Differs from how most suites are run; Release-only project settings (warnings as errors, signing, trimming) can break or change the instrumented build |

**Recommended: B.** Settle it before T11, whose reference runs depend on it.

## Tasks

Each task gets a `/code-review` of its diff before it's committed, and `scripts/benchmark.sh` locally on macOS at its
end; M2 ends with a review of the whole milestone. Every VM session (D1) and every laptop acceptance run needs the
owner's go-ahead first, with a pause between runs.

Review levels (settled 2026-12-13):

- **Medium** for most tasks, as in M0 and M1, where it found 5–10 real findings a task at a cost in proportion to the
  diff.
- **High for T3, T5 and T6,** where a bug gives wrong verdicts silently: a test missing from a selection is a false
  survivor, a mishandled cancellation can lose or misread a result, and servers sharing files can cause false kills.
  High reports more findings, some uncertain, so each is checked before it's fixed or dismissed.
- **Medium for the whole-milestone review,** as at M0's and M1's close; the high reviews have already covered the
  riskiest code.

| # | Task | Needs | Done when |
|---|---|---|---|
| T1 | **Long-run hardware** (D1): a script that creates the VM, installs SDK 10 and 11, copies the packed tool and `acceptance/`, runs `acceptance/run.fsx` on a pinned repository, copies the results back and deletes the VM; auto-shutdown as a backstop | D1 | Argu runs on the VM and matches its expected verdicts by key and class; the VM is gone afterwards |
| T2 | **Cost profile:** each mutant's time, cost class (warm, warm with most tests selected, fresh process), tests run and outcome in the report's data; then M1's tool on all four repositories on the VM (FSharpx and FSharpLint sampled, stratified by class) | T1 | A table of time per class per repository, recorded here; D3's multiples and D12's bound revisited against it |
| T3 | **Fresh servers and per-group coverage** (D2): once-per-process mutants in a fresh MTP server with selected tests; per-group (or per-test) coverage in fresh processes; per-instance `Lazy` sites marked by the generator | T2, D2 | Exit criterion 2; Argu and FsToolkit unchanged by key and class; the benchmark unchanged |
| T4 | **Timeouts** (D3): fresh-process limits scaled to the selection; stall detection where the framework streams results | T3, D3 | Unit tests of the limits; stall detection checked against plain limits on FsToolkit's and Argu's hangs, verdict for verdict |
| T5 | **Stopping at the first failure** (D4): a spike per framework on `$/cancelRequest`, then cancellation or batches; `killedBy` | T3, D4 | Each benchmark framework's behaviour recorded; killed mutants' time measured before and after on FSharpLint's pipeline mutants; verdicts unchanged on the benchmark, Argu and FsToolkit |
| T6 | **Parallelism** (D8): test projects in parallel; several servers per project; `--parallel` and per-project `parallel` | T3, D8 | Serial and parallel verdicts identical on all four repositories (or each difference explained and the project opted out); the speed-up recorded |
| T7 | **Verdict completeness** (D9): Pending for budget-cut and interrupted mutants, the combining rule, Ctrl+C, the partial label, thresholds on partial runs, rollback errors in `statusReason`; *added from T2:* a test project whose baseline fails no longer discards the other test projects' verdicts (FSharpLint lost 77 min that way), and tests that change files in the source tree (FSharpLint's `InvalidConfig`) can't carry a crashed mutant's change into later runs | D9 | Tests for each row of D9; an interrupted run on the benchmark writes a valid partial report and leaves no test process behind, on Linux and macOS (Windows through the in-process path) |
| T8 | **Scope** (D5): changed code by default, `--since`, `--full`, `--mutate`, `exclude`; the benchmark and acceptance scripts pass `--full` | D5 | Tests on a scratch git repository for each row of D5; exit criterion 3 on the VM |
| T9 | **`instar estimate`** (D6): the model, the calibration sample, the range, the estimate printed first by `run`, the remaining time, cost hotspots in the reports | T3–T6, D6 | Exit criterion 4 on the VM (the full runs from T11 and T12 serve as the actual times) |
| T10 | **`--budget`** (D7) | T7, T9, D7 | Exit criterion 5 on the VM |
| T11 | **Long acceptance runs:** FSharpx.Collections and FSharpLint complete on the VM; survivor audits (20 random survivors each); `expected-verdicts.tsv` for both; the acceptance README updated. FSharpLint's site 1550 is expected to get a verdict where the trial recorded CompileError (M1 T6); T11b's 27 additions go in with the rest, marked | T3–T7, T9, D12 | Exit criterion 1 |
| T12 | **Regression and SDK 11** (D10): Argu and FsToolkit on SDK 10 and SDK 11 on the VM; FSharpx.Collections and FSharpLint built instrumented under SDK 11 | T8, D10 | Exit criterion 6 |
| T13 | **Close M2:** whole-milestone review; README and CONTRIBUTING (the VM script, the new options); this document's results and what M3 inherits; product plan §5's milestone list updated | T1–T12 | Exit criteria 1–6 checked and recorded |

T1 and T2 come first: every later task is judged against T2's numbers, and T2's profile can change D2, D3 and D12.

## What M2 inherits from M1

| M1's To M2 item | Where it goes |
|---|---|
| Criterion 1 on Windows, from the nightly | Met in the nightly of 2026-12-12 (run 49025172035); recorded in M1's Results |
| Acceptance on SDK 11 | D10, T12 |
| FSharpx.Collections and FSharpLint complete runs, with T11b's 27 additions and site 1550 | T11 |
| Plan §6.2 and §6.3 | D2–D9, T3–T10 |
| Exit code 1 from a cold run | D2: fresh servers give verdicts from test results |
| `killedBy` and rollback errors not recorded | D4 and D9, T5 and T7 |
| Case sensitivity assumed from the operating system | Not in M2: M5 (hardening) |
| Ctrl+C has no handling | D9, T7 |
| `--target-framework` defaults to the first framework | Not in M2: M5, with `instar doctor` naming multi-targeted projects |
| CI costs | Unchanged: the long runs use the VM, not Actions minutes |
| Before going public | Unchanged, still open |

## Not in M2

- Verdict reuse across runs and running mutants covered by changed tests (v0.2; D5).
- Shards across machines (D8), and a PR-comment format (v0.3).
- Merging Stryker.NET reports (M3), AI ranking (M4), new mutators (M6), `instar doctor` and the release (M5).
- Case sensitivity and the `--target-framework` default (M5).
- A VSTest fallback (v0.2).

## Risks

| Risk | Mitigation |
|---|---|
| Per-group coverage misses a test, giving false survivors | Group selection is a superset of what each test reaches alone; exit criterion 2 runs FSharpLint's mutants both ways; the T11 audits check survivors through the public API |
| A framework ignores cancellation or doesn't stream results | T5's spike per framework; batches (D4 B) and plain limits (D3 A) as fallbacks |
| Parallel servers interfere through shared files or ports | Serial and parallel verdicts compared on every repository (T6); the per-project opt-out; the foreign-failure guard |
| Cost levers pay less than hoped on FSharpLint: its once-per-process tables feed the whole lint pipeline, so many fresh-process mutants may still select most tests | T2 measures first; D12's bound is revisited then; D4 and D8 help regardless of selection |
| Verdicts differ between the trial's macOS laptop and the Linux VM | The class rule tolerates Killed ↔ Timeout; T1 compares Argu first, and any other difference is explained before it counts |
| ±30% estimates are out of reach when hangs dominate | Stall detection (D3) makes hangs cheap and predictable; the calibration sample (D6); a range beside the point estimate |
| Cloud cost overruns or a forgotten VM | The script deletes it; auto-shutdown; the owner approves each session with its expected cost |
| Changed-code scope misses an effect from an unchanged binding (a type or signature change) | Bindings, not lines; `--full` in scheduled CI runs (plan §3) |
| Laptop heat during task checks | Long runs on the VM; on the laptop only the benchmark and short runs, with the owner's go-ahead |
| A compiler update moves verdicts in inline or resumable code (T2: SDK 10.0.405 moved 44 of FsToolkit's) | Acceptance runs record their SDK; differences with a recorded cause go in a repository's `changes.tsv` (acceptance README); D13 |
| A suite depends on the usual build layout or writes into the source tree (T2: FSharpLint's functional tests) | The baseline failure names the failing tests and logs their output; the README says so; T7 for files the tests change |

## Facts checked on 2026-12-12

- **Packages:** every pin is still NuGet's latest stable: FSharp.Compiler.Service 43.14.102, FSharp.Core 11.0.102,
  Ionide.ProjInfo 0.76.0, Microsoft.Testing.Platform.ServerMode.Client.Sources 2.5.3 (Microsoft.Testing.Platform
  2.5.3), Argu 6.2.5, xunit.v3 4.0.4, NJsonSchema 11.6.2 and MinVer 8.0.0; the tools Fantomas 8.1.3 and
  dotnet-stryker 5.2.0 (2026-11-29, relevant to M3); the viewer `mutation-testing-elements` 3.9.0. M2 needs no
  upgrade.
- **SDKs:** 10.0.405 and 11.0.101, both released 2026-12-08 and supported until 2028-11-14; .NET 8 and 9 reached end
  of support on 2026-11-10. This laptop has SDK 10.0.401 and no SDK 11.
- **Test frameworks in the acceptance patches:** NUnit 5.0.0 is the latest stable (5.1.0-beta.1 is out),
  NUnit3TestAdapter 6.4.0, YoloDev.Expecto.TestSdk 0.16.1 (the latest listed; a 1.0.0 is on NuGet but unlisted),
  Expecto 11.1.1. The patches keep their pins: moving one moves the reference.
- **Microsoft.Testing.Platform server mode:** the client sources define `$/cancelRequest` (D4).
- **Stryker.NET** (documentation in a local clone, 2026-12-06): `--since` works per file and gives other mutants no
  result; `with-baseline` reuses a stored report (v0.2's verdict reuse); concurrency defaults to half the logical
  processors; timeouts are (start-up + covering tests' time) × 1.5 + 3 s.
- **Azure** (retail price list, East US 2, Linux, pay as you go): `Standard_D16as_v6` $0.726 an hour (Spot $0.134),
  `Standard_D16ps_v6` $0.562 (Spot $0.104), `Standard_D8as_v6` $0.363. The AKS cluster: one node pool, one
  `Standard_B2pls_v2` node, stopped (read with `az aks list`, not started).
- **FSharpLint's Core.Tests:** 128 `[<TestFixture>]` attributes over 87 files (counted in the local clone, for D2's
  estimate).

## Progress

| Task | Status | Notes |
|---|---|---|
| Decisions | Settled 2026-12-13 | Proposed 2026-12-12; the owner accepted every recommendation, the exit criteria's numbers and the review levels. Product plan §5 (order), §6.2.4 (no verdict reuse in v0.1) and §11 (long-run hardware), and the acceptance README, updated to match |
| T1 | Done 2026-12-13 | [`scripts/vm-run.sh`](../../scripts/vm-run.sh) runs acceptance repositories on the VM (D1), from the laptop. **Before creating anything** it checks that the Azure CLI is signed in, that no earlier session's group is left over, that the size is offered in the region unrestricted, and that the family and the region have the vCPU quota; that each run names a repository with expected verdicts and an SDK the VM gets. It then shows what it will create, the expected hours and cost and the backstop, and asks (`--yes` once the owner has approved the session). **The session:** it packs Instar, creates a resource group of its own (`rg-instar-longrun-<time>`, tagged `purpose=instar-longrun`) with the VM (Ubuntu 24.04 x64, `Standard_D16as_v6`, NVMe, 64 GiB disk), a key pair made for the session only, SSH allowed only from the laptop's public IP, and Azure's auto-shutdown at the expected hours plus one, set once the VM exists; copies the packed tool, `acceptance/`, `global.json` and [`scripts/vm-session.sh`](../../scripts/vm-session.sh), which runs detached on the VM (so a dropped connection doesn't end a long run): it installs SDK 10.0.405 and 11.0.101 and the tool, records the machine, and runs `acceptance/run.fsx` for each `<name>[:<sdk>]`, cloning from the public URL at the pin. The laptop follows its log, copies the results into `.vm-runs/<time>/` (ignored by git), and deletes the group, whether the session passed, failed or was interrupted (a second Ctrl+C is ignored while it deletes), then checks that it's gone. `--cleanup` deletes leftover session groups, only ones with the tag. Exit codes: 0 passed, 1 a comparison failed, 2 a usage error or failed step, 3 the group couldn't be deleted. **Quota found:** East US 2 allows 20 vCPUs per region; the two deallocated `Standard_B2s` VMs count 4 of them, so a D16as_v6 takes all 16 left, and the script stops before creating anything if another VM in the region is using some. **Run** (the owner's go-ahead, 2026-12-13): **Argu passes on the VM**, status for status: 569 mutants (the trial's 559 and the 10 additions), no missing or extra keys, no class change, no move inside the detected class; 60.81%, as on the laptop. The VM: AMD EPYC 9V74, 16 vCPUs (8 cores, 2 threads each), 62 GiB. Setup took about 2 minutes (VM, SDKs, tool, clone); the run 8.4 min against the laptop's 5.0 (Instar's run 505 s: builds and analysis 18 s, the rest testing): one test project, so one warm server, and the laptop's Apple M4 cores are faster one for one. The whole session, deletion included, took 13.5 min, about $0.17; the group was gone afterwards. For T2 and D12: until D8's parallel servers, a run uses a few of the VM's 16 vCPUs, and serial times on the VM run about 1.7 × the laptop's. Code review (medium): 9 findings, all fixed before the run: a run that stopped before making its folder ended the whole session (later runs never started); a failed step exited with 1, the code for a failed comparison; the auto-shutdown time was fixed before the question and the packing, so waiting there shortened the backstop, and the local deadline didn't match it; a run's SDK wasn't checked against the VM's before creating it, nor `INSTAR_VM_SDKS`'s characters; `--hours 08` crashed on octal; a second Ctrl+C could cut the deletion short without the manual command; a variable shadowed the VM size. Also, a session that never started is now caught at once, not at the deadline. **macOS:** `scripts/benchmark.sh` locally (macOS arm64, SDK 10.0.401, at 11c11df): both suites pass with M1's scorecards: EdgeCases 149 of 162 sites, 91.59%, EdgeCasesPaket 3 of 3, no false kills or survivors, criterion 5 holding on both |
| T2 | Done 2026-12-13 | **Code.** The report's data, in Instar's own fields: per mutant, `testsCompleted` and `instar.costs`, one entry per test project reaching it with its cost class (`warm`; `warmWide`, half the suite or more selected, or the whole suite; `fresh`, once-per-process, cold) and its run (mode, status, tests, selected tests, expected time, limit, duration, elapsed); per test project, `instar.testProjects` (tests, coverage run, warm start, warm baseline, per-test map, restarts). A hidden `--sample-per-class <n>` (with `--seed`) runs at most n mutants of each class in each test project, for profiling; the others are Ignored with a reason, and a survivor is Ignored too if another test project that reaches it didn't run it. [`tools/cost-profile/profile.fsx`](../../tools/cost-profile/profile.fsx) turns a report into time per class, each class projected to all its covered mutants, and D3's ratios (time over expected). `acceptance/run.fsx` takes `--sample-per-class` and a `config` from `repo.json` (FSharpx's 900 s baseline limit), and `scripts/vm-run.sh` takes `<name>/<n>` and writes each run's profile. Code review (medium): 5 findings, all fixed: the config's output folder landed outside the clone, a linked file's mutant was withheld under `--sample`, the per-test map's time wasn't zero with selection off, and fallback cold runs were counted as warm and mixed into the fresh D3 ratio. **VM session 1** (2026-12-13, 2 h 10 min, about $1.60, the VM deleted at the end): Argu passed status for status (8.7 min); FsToolkit failed with 44 class changes (25.2 min; see the finding); FSharpx ran 20 mutants per class (94 min). Time per class on the VM, each class's mean projected to all its covered mutants, test projects one after another: <br>• **Argu** (141 tests, every mutant run): warm 242 (median 65 ms), warm-wide 2 (131 ms), fresh 253 (741 ms); 17 s fixed; **500 s** in all. <br>• **FsToolkit** (every mutant run): ErrorHandling.Tests (2,293 tests) warm 418 (48 ms), fresh 2 (2.8 s), 197 s fixed, of which 191 s is the per-test map; IcedTasks.Tests (456) warm 64 (42 ms), warm-wide 9 (537 ms), 42 s fixed; AsyncSeq.Tests (2) warm-wide 3; **23.3 min** in all. <br>• **FSharpx** (sampled): Experimental.Tests (1,286 tests) warm 1,418 (41 ms, 56 s projected), fresh 123 (136 s each, a whole cold suite: **4.97 h**), 12.5 min fixed; Collections.Tests (1,007) warm 1,145 (42 ms; projected 49.6 min, but one 51 s timeout among 20 runs is 98% of that), fresh 23 (47 s, 30.3 min), 269 s fixed; **6.6 h** in all. <br>**Early reading:** hangs dominate warm time (77% of Argu's, 94% of FsToolkit's), so D3's stall detection pays; warm runs that finish take a median 0.13–0.5× their expected time, a 90th percentile about 1.0× and a 99th at most 1.8× (one outlier at 10×), far inside today's limits; fresh runs take 0.8–0.95× the coverage run on FSharpx, so a 5× fresh limit is generous; FSharpx serial is twice D12's 3 hours, almost all in fresh mutants, T3's and T6's target. No warm-wide mutant in FSharpx. **Finding: the compiler moves verdicts.** FsToolkit's 44 class changes (42 to NoCoverage, 2 Timeout to Survived) came from the SDK update (10.0.401 to 10.0.405, both laptop and VM), not from T2 or the platform: the laptop reproduced them exactly; T1's committed build gave the same; the same build on SDK 10.0.401 (installed apart) reached 109 mutants from IcedTasks.Tests as M1 did, against 73. Generated sources and resolved packages were identical, and both builds hold the same 606 sites; the difference is where the compiler puts them. All 44 sites are in the task builders' dynamic fallback (`BindDynamic` and friends), which SDK 10.0.401's Debug builds ran (`__debug` copies, 33 compiled state machines in the IcedTasks test assembly) and SDK 10.0.405's don't (956 state machines). The new verdicts are accurate for the code as compiled now. FsToolkit is re-baselined: `acceptance/fstoolkit/changes.tsv` holds the 44 with their SDK 10.0.405 statuses, `run.fsx` applies it and marks them, and both session 1's report and the laptop's pass. Runs now record their SDK. D10 amended; D13 proposed. **VM session 2** (FSharpLint, 20 per class): the first attempt stopped after a minute (about $0.10): `--target-framework` filtered every test project, though it's documented, and applied in analysis, only for projects that target several frameworks; FSharpLint's libraries are analysed for net9.0 and its tests target net10.0 only (fixed in fdd6809). The second (2 h 20 min, about $1.70, the VM deleted) ran Console.Tests and Core.Tests (77 min), then FunctionalTest's baseline failed, and the run wrote no report (T7 now covers that), so this profile comes from `instar.log`'s line per mutant, a warm run selecting at least half the suite counted as warm-wide: <br>• **Console.Tests** (29 tests, 564 covered, 299 of them fresh): warm (median 0.4 s), warm-wide (0.1 s), fresh 3.6 s each (about 17 min for all 299); 12 s fixed. <br>• **Core.Tests** (1,027 tests, 1,856 covered, 443 fresh): warm median 0.7 s (max 28 s); warm-wide 91 s each, the whole warm suite (the lint pipeline, 836–886 tests); fresh 84 s median, a whole cold suite, and 2 of 20 hung to the 419 s limit (36% of fresh time); 4.8 min fixed (coverage run 84 s, warm baseline 74 s, per-test map 129 s). Fresh mutants alone project to **14.4 h**; the other 1,413's split between warm and warm-wide was lost with the report, so Core.Tests is **15 to 50 h** serial. <br>• **FunctionalTest** (the trial: 14 tests, 749 covered, about 3.5 s a mutant): not run. **Finding: suites that rely on the usual build layout.** FunctionalTest starts FSharpLint's console from `src/FSharpLint.Console/bin/Debug/<framework>/`, where Instar's artifacts folder never puts it, so its baseline fails on any fresh clone: on the laptop, 4 of its 14 tests failed without Instar, and all passed with the console built in place. M1 T2's spike, which saw them pass, most likely found an earlier in-place build in its clone, and so tested a console without the mutants. FSharpLint's `local.patch` now also looks in the artifacts layout (checked in both layouts: 13 pass, 1 skipped by the patch). Along the way, `InvalidConfig` writes `fsharplint.json` into the source tree and deletes it afterwards; a run that crashes in between leaves it, and every later run fails, which under Instar would be false kills (T7). The baseline failure said only "exit code 2": it now names the failing tests (Microsoft.Testing.Platform's and xUnit v3's own runner's lines, the first five) and logs the coverage run's output (its last 200 lines), and a failing warm baseline names its tests too; the README says what such suites need. Code review (medium) of these changes: 6 findings, 5 fixed: output already read was dropped when a child process held the pipes open (now read as it comes), standard output and error were joined without a line break, colour codes would hide a failing test's line, the patch missed the `debug` folder of a single-framework build, and the README promised more output than a warm baseline logs. Left as upstream's: the patch's folder choice sorts names as text, which picks net9.0 over net8.0 as wanted. **D3 revisited** (numbers for T4): warm runs that finish take a median 0.13–0.5× their expected time, a 90th percentile about 1.0× and a 99th at most 1.8× (one run at 10×), so today's warm limit (3× plus `extraSeconds`, at least 3 s) stays as the stall detector's backstop; fresh runs take 0.64–1.13× the coverage run (FSharpx, FSharpLint), against a 5× limit, so 2–3× is enough, set in T4 under T6's parallel load; and hangs are where the time goes (77–94% of warm time on Argu and FsToolkit, 29–49% of fresh time on FSharpx, 36% on Core.Tests), so stall detection stays D3's first lever. **D12 revisited:** unchanged at 3 hours. Serial today: Argu 8 min, FsToolkit 23 min, FSharpx 6.6 h, FSharpLint at least 15 h. FSharpx fits with T6's parallelism alone (16 cores); FSharpLint needs T3 (fresh mutants run in a server with their selected tests), T5 (a kill among 885 tests stops at the first failure) and T6 together, which makes it the bound's real test, as the risk table says. If it's still over after T6, the bound is revisited with those measurements. VM sessions for T2: about $3.40 in all. **Benchmark** (`scripts/benchmark.sh` on macOS, at 9e34ffa, SDK 10.0.405): passes; EdgeCases 149 of 162 sites, 215 correct of 231 mutants, 91.59%, no false kills or survivors; EdgeCasesPaket 3 of 3; criterion 5 holds on both |
| T3 | Done 2026-12-14 (local benchmark run pending with T8's) | **Spike** ([`spikes/test-groups/`](../../spikes/test-groups/results.md)): every framework tried (the benchmark's five, Argu, FSharpLint's Core.Tests, FsToolkit) reports each test's class, fixture or Expecto list as `location.type` in server-mode discovery, and a group runs alone in a fresh server (Expecto selected by display name); a launch takes about 100 ms. **Once-per-process reasons:** MutantControl now writes `once N` for a static initialiser and `lazy N` for a hit only inside a Lazy factory. The generator marks sites in a `lazy` held per call or per object (a function, lambda, member, or a class's instance `let`), not at module level or in a `static let`. **Found while planning:** Argu builds its lazies inside functions but caches the result in a `static let`, so a per-instance `lazy` can still be computed once per process: such mutants run warm first, only a warm kill counts, and anything else is decided in a fresh process. **Fresh servers** (D2): a mutant that needs a fresh process starts a new server-mode process with the mutant active from the start and runs its tests through requests, so verdicts come from test results; each run has a control file of its own, whose hit map says whether the site ran. Which tests: a fresh-process coverage map runs each test alone (D2's A, when that many launches cost at most 30 s) or each group (B), and a mutant runs the tests of the units that reached it; the map is built only when it costs less than running each such mutant with the whole suite (small suites run the whole suite: on the benchmark, 1 to 2 fresh mutants per project). A warm mutant whose site never ran, even with the whole suite, now goes to a fresh process before it's Ignored. Cold runs (exit codes) remain only for when the warm server can't restart. Hidden options for checks: `--fresh-tests auto\|selected\|all\|both` and `--sample-class`; `acceptance/run.fsx` and the VM scripts pass them (`argu+both`, `fsharplint/60,fresh+both`). Reports gain the mode `fresh` and each test project's fresh-map time and units; the cost profile reads them. **Benchmark:** unchanged (EdgeCases 91.59%); a new benchmark test runs xUnit's fresh mutants with selected tests and with the whole suite: same verdicts. Code review (high): 10 findings, all fixed: the map's time was counted in a mutant's time too; a per-instance `lazy` mutant surviving warm could be a false survivor (now confirmed fresh); fresh runs shared one control file, so a straggling process could write into the next run's hits; discovery in the warm server could leave it busy after a timeout (now in a process of its own); a failed discovery fell back to a process per test on a large suite; a failure partway through the map left it half-built; a fresh run that hangs or crashes without its site seen to run was Ignored where M1's cold run counted it (kept as detected); the map's cost ignored mutants likely to go fresh; a run's time included the process's exit; two malformed run specs were accepted locally. All 346 tests pass. **VM session 3** (2026-12-14, about 3 h, about $2.30, the VM deleted): **exit criterion 2 met.** Argu with `--fresh-tests both`: its expected verdicts status for class (PASS, 60.81%), and all 252 fresh mutants in the same class with their selected tests as with the whole suite. FSharpLint with 60 random fresh mutants per test project, both ways: 180 compared, all in the same class (Console.Tests 60, Core.Tests 60, FunctionalTest 60, its first run with the patched console lookup). FsToolkit: PASS, unchanged. What selection buys: on Core.Tests (1,027 tests; 413 mutants now run fresh: 396 from static initialisers, 17 from lazies, and 30 per-instance lazies tried warm first), the 125-group map took 294 s and a selected fresh run took a median 3.6 s (mean 16.7 s, 19 tests) against 76 s (mean 86 s) for the whole suite: its fresh mutants go from about 9.9 h to about 2 h. Console.Tests and FunctionalTest gain little (6 and 11 of 29 and 14 tests). **Found: on Argu the map doesn't pay.** Its once-per-process sites are in `ArgumentParser<'T>`'s static initialisation, which every test reaches, so every selection was the whole suite and the 104 s per-test map bought nothing; and a fresh server run (mean 2.1 s) costs more than M1's plain cold process (1.5 s), so Argu's fresh mutants take about 4 to 5 minutes longer than in T2. The map's cost rule can't know beforehand that selection won't shrink; for T9's estimates and T6's parallelism, which can spread both costs |
| T8 | Done 2026-12-15 (FSharpx's and FSharpLint's verdicts to check against T11's references) | **Changed code by default** (D5): `instar run` mutates the mutants whose top-level declaration (outermost binding, member, or module `do`, which sites now record) overlaps a line changed since the merge base of `HEAD` and the base ref: `--since`, else `since` in `instar.json`, else `origin/HEAD`, `main`, `master`, and last `origin/main` and `origin/master` (a GitHub Actions pull-request checkout has neither `origin/HEAD` nor a local `main`; added in review to D5's list). Staged, unstaged and untracked files count (an untracked file as a whole; a deletion marks the lines on both sides). Out-of-scope sites aren't instrumented. The console says the scope and that the score covers changed code; with nothing to mutate it says so and exits 0 before building. Not a git repository, or no base ref: exit 2, asking for `--full` or `--since`; no merge base (a shallow clone): exit 4, suggesting `fetch-depth: 0`. `--full` and `--since` can't be combined. **Narrowing:** `mutate` entries (and `--mutate`, `--project`) ending in a project file choose projects as before; other entries choose source files (`src/Parser/**`), so M1's configurations keep working (D5 named `--mutate` but `instar.json`'s `mutate` already listed projects; one list taking both is this task's choice); a source-file pattern that matches nothing is an error, and so are filters that leave no mutant; `exclude` in `instar.json` lists source files never to mutate. The report's `config` records the file filters. `scripts/benchmark.sh`, `acceptance/run.fsx` and the in-process benchmark tests pass `--full`. **Exit criterion 3's tooling:** `acceptance/run.fsx --change repo` commits the prepared clone as `instar-base`, appends a comment to one line of one function (each `repo.json`'s new `change`), commits that on a branch, runs with `--since instar-base`, and checks that every reported mutant is in the reference, in the changed file and in the same class; the VM scripts take `<name>@change`. **The per-test map is skipped** when the mutants it would serve cost less with the whole suite: (warm mutants) × (warm baseline) against the baseline plus 0.1 s per test (the measured cost of a solo request was 0.05 to 0.22 s); a per-class sample always maps. On M2's measurements it skips FsToolkit's map for one changed function (7 mutants, 2,293 tests) and FSharpLint's for one mutant, keeps FSharpx's for nine, and keeps every full run's (the benchmark's included). Without the map, a mutant's covering tests and cost class are unknown (left out of the report, not reported empty), and the fresh-process map learns from its first unit whether to select by display name (Expecto). Its code review (medium): 6 findings, all fixed or documented: the cost counted skipped tests the map doesn't run; mutants were classed warm-wide without the map; the fresh map would have paid a second launch per Expecto unit; the log didn't give the map's estimate; covering tests go unreported (documented above); and a hang without selection waits out the whole suite's limit (documented in the code, for D6). **Left to T9 (estimates):** printing the full run's estimate when nothing changed, and weighing the map against the selection it would give (D6). **Tests:** git on scratch repositories for each of D5's rows that git decides (edits committed, staged and unstaged against the merge base, while `main` moves on; untracked and ignored files; deletions; the base-ref order; no merge base; no repository; diff parsing); declaration lines; settings and options; and an end-to-end benchmark test on the Paket suite in a new repository: nothing changed (exit 0, no build), one function changed (only its line's mutants), `--full` (all), a mistyped `--mutate` (exit 4). **VM session 4** (2026-12-14, exit criterion 3 before the map skip, about $0.35, the VM deleted): every run reported only the changed function's mutants, none outside its file. Argu 16 mutants, PASS, **0.6 min**; FsToolkit 8, PASS, 5.1 min, of which ErrorHandling.Tests' per-test map was about 190 s; FSharpx 9 (all killed; no reference yet), 7.0 min: Experimental.Tests' coverage run 112 s though it reaches none of them, and Collections.Tests 251 s (coverage 52 s, warm baseline 48 s, map 169 s); FSharpLint 1 (killed; no reference yet), 6.1 min, Core.Tests 304 s for that one mutant (coverage 84 s, baseline 74 s, map 129 s). The map skip brings FsToolkit to about 2 min and FSharpLint to about 4.4; FSharpx keeps its map (cheaper than nine whole-suite runs) and needs T6's parallel test projects to come under 5 minutes, so exit criterion 3 is checked again after T6. **Benchmark** (`scripts/benchmark.sh` on macOS, at c9ce4c5, with T3): passes, unchanged: EdgeCases 215 of 231 correct, 91.59%; EdgeCasesPaket 3 of 3; criterion 5 on both. Code review (medium): 10 findings, all fixed: untracked files were missed when Instar runs in a subfolder (git printed them relative to it); a path with a space wasn't matched (git ends that diff header with a tab); the user's diff prefixes and `diff.relative` would have broken path matching; GitHub Actions pull-request checkouts had no base ref; a mistyped file pattern left nothing to mutate and a changed-code run exited 0; "nothing to mutate" blamed the changes when the file filters had removed them; `--change` rewrote a whole file's line endings; a missing `since` from `instar.json` was blamed on `--since`; each site scanned every changed file; an added line reading `++ x` could pass for a diff header. All 361 tests pass. **VM session 8** (2026-12-15, after T6, about 25 min, about $0.30, the VM deleted; at 2d09d8e): again only the changed function's mutants, none outside its file. Argu 16, PASS, 0.4 min (Instar 23 s); FsToolkit 8, PASS, 2.0 min (117 s; the map skipped); FSharpLint 1 (killed), 4.9 min (Instar 289 s: Core.Tests' coverage run 83 s, warm baseline 80 s, the one mutant with the whole suite 76 s, the map skipped); **FSharpx 9 (all killed), 5.6 min (Instar 324 s): over the 5 minutes.** Its critical path is Collections.Tests, one step after another: build and analysis 52 s, coverage run 52 s, warm baseline 55 s, per-test map 163 s (1,006 tests one at a time), the nine mutants under 1 s (6 tests each); Experimental.Tests' coverage run (125 s, reaching none of them) now runs beside it. The same verdicts as the complete run can't be checked for FSharpx and FSharpLint until T11 gives them references. **Open:** FSharpx's time. **Two changes for it:** the warm server starts beside the coverage run, which it doesn't depend on, where there are 4 or more processors (fewer, and they'd slow each other, and their times set the time limits); a serial project starts it after anyway. If the coverage run fails or finds nothing to test in that project, the start is cancelled: before the launch nothing starts, during the baseline the process is stopped. Until the coverage run gives the project's memory, the warm server runs outside the budget, as the coverage run does; a coverage run killed beside others runs again alone, the warm server stopped and started again after. And the per-test map runs **class first** when the covered mutants are fewer than a quarter of the tests (a changed-code run): each group (class, fixture or Expecto list, from the discovery the fresh-process map already used, now shared) runs as one request, and only the tests of groups reaching a covered mutant run alone; a group that fails, hangs or reports fewer results has its tests run alone. Discovery's time counts toward the map that asked first. A hidden `TestMap` host option (`PerTest`, `ClassFirst`) is for checks. **Tests:** a benchmark test maps four mutants of each fixed-input framework both ways (the same tests reaching each, the same verdicts, groups run first); another runs a test project that reaches none of its mutants, with one test process and with four. Code review (medium): 8 findings, all fixed: only the run mutants were targets, so a sample's left-out and the once-per-process mutants lost their tests and classes; the early start's memory was unbudgeted (now documented, with the coverage run's); a coverage run "run again alone" ran beside the idle warm server; a start cancelled before its slot still launched a process; the early start overlapped on machines too small for it; a stop during the baseline didn't end as a cancellation; discovery's time could move between maps unnoted; the tests never overlapped the two. All 399 tests pass. **VM session 9** (2026-12-15, about 15 min, about $0.20, the VM deleted; at 281b02e): **both under 5 minutes**, with session 8's verdicts: FSharpx 3.6 min (Instar 218 s, was 324): Collections.Tests' warm baseline beside its coverage run (66 s each), then 127 groups and 193 of 1,006 tests alone in 90 s (was 163); FSharpLint 3.4 min (Instar 207 s, was 289): Core.Tests' warm baseline beside its coverage run (87 and 88 s), then its one mutant with the whole suite, 69 s. **Exit criterion 3:** met on time and scope for all four (Argu 0.4 min, FsToolkit 2.0, FSharpLint 3.4, FSharpx 3.6); the verdicts match the references for Argu and FsToolkit, and FSharpx's and FSharpLint's are checked when T11 records theirs. **Benchmark** (`scripts/benchmark.sh` on macOS, at f0b00e8): passes, unchanged: EdgeCases 149 of 162 sites, 215 of 231 correct, 91.59%, no false kills or survivors (41 s; 34 s at T6's close, one run each); EdgeCasesPaket 3 of 3; criterion 5 on both |
| T6 | Done 2026-12-15 | **Test projects at once, and several test processes per project** (D8, A and B). `--parallel <n>` (and `parallel` in `instar.json`; default half the logical processors) caps the test processes running tests at once across the whole run: every run of tests (a coverage run, a baseline, a mutant's request, a fresh or cold process) takes a shared slot while it runs, and a project's own limit too; only these leaf calls do, so no slot is held while waiting for another, and an idle warm server holds none. **Per project:** warm servers, each with its own control file, share the warm mutants from a queue; their number grows with the warm work (about the square root of work over baseline, since each extra server costs a baseline to start: 2 for xUnit's 96 warm mutants on the benchmark, up to the limit on a full FSharpLint run, 1 for a single mutant); workers without a server take fresh-process mutants; the fresh-process map runs its units at once (the first alone, which learns Expecto's display-name selection). A worker whose server broke leaves warm mutants to the healthy servers (they run cold only when none is left); a server that can't start is left out. Outcomes are reported in the mutants' order, and each mutant's time is its time running tests, not waiting. **Opt-out:** `serialTests` in `instar.json` names test projects whose tests write the same files, ports or folders: one test process at a time (FSharpLint's FunctionalTest, whose InvalidConfig writes a shared `fsharplint.json`, is marked so in its `repo.json`). **Across projects:** test projects run as tasks side by side; the first that can't produce verdicts cancels the others, and every project's reason is reported; console lines name their project; the report's initial phase ends at the last coverage run. `--parallel 1` gives the serial run. **Tooling:** `acceptance/run.fsx --parallel`, VM specs `<name>…%<n>`, and [`tools/compare-reports/compare.fsx`](../../tools/compare-reports/compare.fsx), which compares two reports mutant by mutant by key and class. **Checks:** EdgeCases with `--parallel 1` and `--parallel 5`: all 231 verdicts identical (43 s against 36 s; the build dominates there); a benchmark test runs every framework's suite serially and with four processes and compares every verdict; tests for the server count, the settings, the option and cancellation. Code review (high): 10 findings, all fixed: two concurrent fresh runs could share a control file (a non-atomic counter); a fatal failure in one worker let the others drain the queue first, and one project's stop let the other projects run to the end before everything was thrown away (both now cancel); a worker whose server broke ran its share cold while others were healthy; extra servers could leak when another failed to start unexpectedly; each project blocked a thread-pool thread (now tasks); the report subtracted overlapping coverage runs as if serial; test names were read unlocked while a server could write them (now a snapshot); without the shared slots a project could run twice its limit (now a per-project gate as well); an empty `%` in a VM spec was accepted. All 375 tests pass. **VM session 5** (2026-12-14, about 3 h, about $2.20, the VM deleted; 16 vCPUs, so `--parallel` 8): each run with the default and with `--parallel 1`, compared with `compare.fsx`. Whole runs: <br>• **Argu:** 3.1 min against 13.1 (**4.2×**); all 569 mutants the same status, both PASS. <br>• **FsToolkit:** 7.9 min, PASS, against 25.1 serial in sessions 1 and 3 (**3.2×**). <br>• **FSharpLint,** 20 per class (167 mutants): 19.2 min against 63.9 (**3.3×**); 2,205 of 2,206 the same status. <br>• **FSharpx,** 20 per class (80 mutants): 23.2 min against 48.2 (**2.1×**); 3,622 of 3,623 the same status. FSharpx gains least because its fresh mutants run Experimental.Tests' whole suite (1,279 tests) in a cold process that already uses several cores: alone 128 s, eight at once about 380 s each. <br>**Two differences, both a crash in the parallel run where the serial run had a survivor** (the report shows Ignored, as another test project reaching it left it out of its sample): FSharpLint #587 (`ParseFile.fs` 55:43, `Some(Unchecked.defaultof<_>)`) crashed its warm server (`MtpServerConnectionClosedException`), where serially it survived 836 tests in 83 s; FSharpx #889 (`PersistentVector.fs` 179:18, `<` to `<=`) crashed its fresh process after 188 s, where serially it survived 1,279 tests in 129 s. The log can't say why: a crash's exit code and standard error aren't kept, and a warm crash's duration is recorded as 0. **Suspected for #587: the previous mutant on that server left it dying.** The serial run shows the same pattern: Core.Tests' warm server restarted twice there, each time on the first try of #424 and #1668 (a hang or crash before their sites ran, where the parallel run killed them in under a second), and the full-suite retry gave them their kills; their first try's note is lost. Which mutant follows which on a server depends on the run, so a process that a mutant leaves broken blames the next one, which in #587's case is a false detection. #889 ran in a process of its own, so it isn't that; FSharpx's property tests draw new inputs each run, and the load slowed the run 1.5×. Not yet explained, so T6's exit criterion is open. **Measurement under load:** each mutant's time is its time in a slot, but the CPU is shared, so warm-wide runs on Core.Tests took 1.4× and fresh whole-suite runs on FSharpx 3× as long as alone; the time limits come from coverage runs measured under the same load (Core.Tests' fresh limit 276 s against 189 s), which kept them consistent. With `--parallel 1` and several test projects, phases made of many runs (the fresh-process map: 562 s against 135 s) count their waits for the one slot, so the serial run's fixed costs are overstated; neither run's per-class projection is a serial time (for T9). **Fixes after session 5:** a warm crash is tried once more on the restarted process and counts only if that crashes too (whether its site ran is the retry's), so a process an earlier mutant left dying no longer blames the next one; a mutant that really crashes the process now pays two restarts, each with a baseline, which a false detection would cost more than. A crashed process's exit code, with its signal on Unix (SIGABRT for .NET's stack overflow, SIGKILL for the out-of-memory killer), goes in the note, and what it wrote to standard error since the run began goes to the log (a fresh process that exits before connecting back logs the client's message, which holds both); a warm crash's time is recorded, not 0; when a warm try is followed by another (the full suite, or a fresh process), the note keeps each try's outcome. The per-test and fresh-process maps' times are time running tests, summed over the fresh map's units, not wall time with the waits for a slot. `profile.fsx` says when a report's run had several test processes at once and that its projection then overstates a serial run. Code review (high): 9 findings, 8 fixed: standard error written for earlier mutants would have been logged as a crash's; a stack overflow's trace could be read before it arrived; a second crash counted the first try's hit; a fresh process that died starting up lost its exit code; a hang was waited on and logged as an exit; the fresh note dropped the selected try; signal names applied on Windows; the client's label was repeated. Kept: the second restart for a real crash (above). **The benchmark's comparison flaked** (2 of 13 runs): one mutant in EdgeCases' FsCheck suite, which tests Arithmetic.fs with properties only, was killed in one run and survived in the other, either way round. FsCheck draws new inputs each run, so a mutant that only some inputs kill gets either verdict, serially too; the test now compares the four other frameworks, whose inputs are fixed. The same may explain FSharpx #889, whose suite is property-based too. **VM session 6** (2026-12-14, about 50 min, about $0.65, the VM deleted; at fbf9c04), the parallel samples again against session 5's serial reports: **FSharpLint now matches status for status** (all 2,206; 19.8 min), so #587 was the crash blamed on the wrong mutant. **FSharpx doesn't** (23.8 min): its new exit codes show that two fresh processes of Experimental.Tests, each running the whole suite (1,279 tests), were killed with SIGKILL (exit code 137) after 190 and 205 s, which on a 64 GB VM with eight test processes at once is most likely the out-of-memory killer. One of them, #890 (`PersistentVector.fs` 179:18, `<` to `>=`, next to session 5's #889), survived serially, so it is a false detection; the other was a kill either way. The quick failures (`MtpServerErrorException` within 3 s) are the same mutants as serially. So session 5's #889 was most likely the same, not FsCheck's inputs. **Open for T6:** parallel fresh processes of a memory-hungry suite can exhaust memory, and the process the kernel kills gets a crash verdict. **Fixes after session 6:** the run's test processes share a memory budget as well as slots: 80% of the memory available when the run starts (`MemAvailable` on Linux, at most the runtime's limit, which a container sets; half that limit elsewhere). Each test project's coverage run is sampled for its peak working set, and a process of its own (a fresh or cold run, a step of the fresh-process map) holds that plus a quarter while it runs; a warm server holds it while it lives, so its runs wait for a slot only. A project's first warm server is granted over the budget if need be; another starts only if it fits, else the console says so. A run is let in whenever no other run holds a slot, so a budget smaller than one process still makes progress, and waiters are served in order. A test process killed with SIGKILL (exit code 137 on Unix, Instar's own kills after a time limit being timeouts) while another run held a slot runs again with every slot of the run, so nothing else runs meanwhile, and that run's verdict counts; killed with nothing else running, it's the mutant's doing. This covers warm servers, fresh processes (one that dies before connecting back included, from the client's message), cold runs and the coverage run. Reports give each test project's `peakMemory`, and the cost profile shows it. Code review (high): 8 findings, all fixed: extra warm servers were refused whenever any run was waiting, though memory was free; warm servers over the budget made every run wait for the others; the budget ignored a container's limit; a server that failed to start or broke kept its memory; a process killed before connecting back wasn't recognised; a kill with nothing else running was run again alone; the first server's memory was given back before it stopped; a coverage run killed beside others failed its project. **VM session 7** (2026-12-15, about 30 min, about $0.40, the VM deleted; at 9630650): FSharpx's parallel sample **matches its serial run status for status** (all 3,623), in 25.6 min against 48.2 serially (**1.9×**; 23.2 min before the budget, with the false crashes). The budget was 49 GB; Experimental.Tests' coverage run peaked at 9.3 GB, so about 12 GB a process and at most 4 of its own at once (Collections.Tests 878 MB); no process was killed. **Exit criterion met:** serial and parallel verdicts are the same on all four repositories (Argu and FSharpLint in sessions 5 and 6, FsToolkit against its reference, FSharpx here), and the speed-ups are recorded (Argu 4.2×, FsToolkit 3.2×, FSharpLint 3.3×, FSharpx 1.9× on 16 vCPUs). **Benchmark** (`scripts/benchmark.sh` on macOS, at e56ae11): passes, unchanged: EdgeCases 149 of 162 sites, 215 of 231 correct, 91.59%, no false kills or survivors, in 34 s; EdgeCasesPaket 3 of 3; criterion 5 on both. VM sessions for T6: about $3.25 in all |
| T4 | Code done 2026-12-15; its check on FsToolkit's and Argu's hangs next | **Spike** ([`spikes/result-streaming/`](../../spikes/result-streaming/results.md)): all five frameworks report each test within about 0.2 s of its end, and a test still running as `in-progress`, so a hang names its test; Expecto and NUnit, D3's doubts, included. **Stall detection** (D3 B): a mutant's run, warm or in a fresh server, is stopped as a Timeout once no test has started or finished for **5 × the longest silence to expect, plus a third of `extraSeconds`** (10 s by default), at least 3 s. The longest silence to expect is the slowest selected test's time, or the warm baseline's own longest silence when that's more (start-up and fixtures, which no test is charged for), or that of the selected groups' runs in the fresh-process map. The slowest test counts and not only the silence, as a test that runs beside others in the baseline can be left running alone when a mutant ends those early. Five times rather than T2's 2–3, as T6 measured runs at up to 3 times their time alone. The time limit stays as the cap, so short runs, whose limit is 3 s, are unchanged. The note says how long the silence was and which tests were running. **Fresh-process limits** (D3 A) have scaled with the selection since T3. `extraSeconds` lengthens both limits. **For checks:** a hidden `--stalls stop\|ignore\|check`; `check` records a stall and lets the run go on, so one run compares the two rules: a run that stalled and then finished would have been a wrong Timeout. `acceptance/run.fsx` passes it, as do the VM scripts (`argu~check`). Reports gain `stallLimit`, `silence` and `stalledAt` per run, and the cost profile how near healthy runs came to the limit. **Known limit:** on a machine short of memory a healthy run can be silent for minutes (FSharpLint's Core.Tests, 10 GB, on a 16 GB laptop: 181 s, where its slowest test takes 18 s); the time limit would have stopped that run as well. **Tests:** the host's test project runs itself as the application under test, with a test that hangs or is slow on request: stopped on a stall, at the time limit without one, a recorded stall that goes on to the limit, and one that finishes. Code review (medium): 6 findings, all fixed: the limit ignored `extraSeconds`; with no constant for fast tests, a pause of 3 s in a long suite would have been a Timeout; only the last result of a test reported several times was timed; a stall before a crash wasn't recorded; the time saved counted a fresh process's launch; a test depended on timer precision |
| T5, T7, T9–T13 | Not started | |
