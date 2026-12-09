# Instar: synthesis of PoCs 0–4

- **Date:** 2026-12-07
- **Inputs:** [brainstorm.md](brainstorm.md) and the five PoC write-ups:
  - PoC 0: [the C# benchmark](../bench/EdgeCasesCSharp/README.md)
  - PoC 1: [the warm host](../poc/warm-host/README.md)
  - PoC 2: [typed schemata](../poc/typed-schemata/README.md)
  - PoC 3: [the IL lab](../poc/il-lab/README.md)
  - PoC 4: [the AI judge](../poc/ai-judge/README.md)
- **Status:** a recommendation. The decisions in §4 and §6 are the project owner's to make.
- **Update 2026-12-08:** the real-world trial (§7 step 1) ran on four F# repositories. Results and their bearing on
  the C# decision are in §8; §1, §6 and §7 note where they change the picture.

## 1. Summary

- **Instar's core works for F#, and it beats every existing F# option on the benchmark.** It combines source
  schemata from the F# compiler service (PoC 2) with the user's own test process kept warm (PoC 1):
  - **Results:** 92% of sites get a mutant, with zero wrong verdicts, across all five test frameworks, Expecto
    included.
  - **Speed:** 2–46 ms per mutant warm (median per test project), against 154–572 ms for a fresh process.
  - **Builds:** one in-place build, with no project file edited.
  - **Against the alternatives:** Mutato is the best of them, at 79% site coverage and with no Expecto support.
- **The language-neutral layers are proven; the language-specific ones aren't shared.**
  - **Shared:** the warm host ran C# unchanged. The AI judge, the declared-mutant gate and the scorer don't care
    about the language.
  - **Not shared:** site discovery and splicing stay per language. IL mutation (PoC 3), the one language-neutral
    front end, is clearly worse than source schemata on F# and than Stryker.NET on C#.
- **Recommendation for C#:** don't build a C# front end now. Stryker.NET already does C# well (97% of sites, zero
  wrong verdicts). Make Instar read and enrich Stryker.NET's reports instead (§4).
- **Evaluation is where AI helps, and only as advice.**
  - An LLM judge ranks survivors almost perfectly. Sonnet and Opus reached precision 0.94–1.00 on "equivalent".
  - It can still be confidently wrong: Haiku called a killable mutant equivalent at 0.97 confidence. So it should
    order a list of survivors, never hide one.
  - Compiled-code comparison (TCE) is sound on the CLR, but its yield is low.
- **The benchmark improved along the way.** Each new tool found gaps in it: 6 test or marker gaps (4 from PoC 3, 2
  from PoC 4), and 9 markers that hold only under unstated preconditions, now marked `equiv-given`. A second tool is the real check on a
  benchmark.
- **The biggest unknown isn't technical correctness, it's real code.** Everything so far ran on two small
  synthetic suites, on macOS, under Microsoft.Testing.Platform (MTP). The next step should be a trial on real F#
  repositories (§6).
- **Trial result (§8):** the generator held up on 6,970 real mutants (one rollback). The warm host gave correct
  verdicts after two framework guards. Run time on large suites, not correctness, is the problem now.

## 2. What each layer established

| Layer | Question | Evidence | Verdict |
|---|---|---|---|
| L1 Generate | Where are the sites, and which mutants are valid? | **PoC 2** (FCS typed tree): 92% of F# sites. The type filter removed string `+`, unit-of-measure `*`↔`/` and format strings before compiling. **PoC 3** (IL): 82% of F# sites and 83% of C#, behind both. **PoC 4** (LLM proposals): 97% type-check, and found 2 gaps no rule-based mutator found | FCS source schemata for F#. LLM proposals are a promising extra source |
| L2 Apply | How does mutated code get into the program? | **PoC 2:** generated inline operators keep operand text in place (`a +.%? b`), and an injected MSBuild target swaps files into the build. One rollback round; the build took 1.1× a plain one. `inline` mutants can be switched in calling assemblies (4 of 4 sites). **PoC 3:** IL schemata work, but need a startup hook for `deps.json` | Source schemata plus an injected target. IL as a fallback |
| L3 Deliver and run | How do tests learn the active mutant, and run? | **PoC 1:** MTP server mode keeps the user's test process warm. Mutant runs take 2–46 ms warm against 154–572 ms cold, across 12 projects (F#, Paket, C#; Expecto, xUnit v3, NUnit, MSTest, FsCheck, TUnit, CsCheck). Exactly one FSharp.Core per process. Crashes and timeouts restart the process, followed by a clean baseline. Once-per-process code is detected and run cold | Proven, and language-neutral |
| L4 Evaluate | Which results are trustworthy, equivalent or redundant? | **PoC 3 TCE:** JIT-level comparison is sound, provided original and clones run in one process and one assembly. Zero false equivalents, but it found only 1 of 20 marked equivalents, plus 9 duplicates and 5 dead branches. **PoC 4 judge:** ranking AUC ≈ 1.0, with precision ≥ 0.9 for Sonnet and Opus. **PoC 4 gate:** declared must-kill mutants as a CI check, exact on the benchmark | Judge as advisory ranking; gate as a feature; TCE as a later optimisation |
| L5 Report | What does the developer see? | Every PoC wrote the Stryker `mutation-testing-elements` schema, scored by one shared `compare.fsx`. The `//@` marker language grew `kind(text)` keys and `equiv-given` | Stryker schema as the interchange format |

### Traps worth keeping (each broke a PoC run)

- **Hosts and processes.**
  - **Exited processes:** `MtpServerProcess.ProcessId` is 0 after the process exits, and killing "pid 0" as a
    process tree sends `SIGSTOP` to the caller's whole process group. Keep the `Process` handle you launched.
  - **Restarts:** after a crash, clear the active mutant and run a baseline in the new process before the next
    mutant.
  - **Once-per-process code:** this includes the test executable's module values (`.cctor`s of
    `<StartupCode$…>`). FsCheck and test runners run code inside `Lazy` factories of their own, so a `Lazy` counts
    only when its factory is user code.
- **F# splicing.**
  - **Shadowed operators:** `open Checked` changes what `+` means. A generated operator must call the operator the
    site resolved to, which the typed tree records.
  - **Signature files:** `X.fsi` pairs with `X.fs` by path (graph type checking), so a moved `X.fs` needs its
    signature moved too.
  - **List-to-seq coercion:** it happens only when a named function is applied directly, not through an `if`
    expression.
  - **Mutated `inline` functions:** a mutation can break callers in other assemblies, so rollback has to map errors
    through the function's name.
- **IL.**
  - **Unlisted references:** a reference added after the build isn't in `deps.json`. A startup hook loads it.
  - **Comparing compiled code:** addresses differ between processes, and `JitDisasmDiffable` hides string and call
    differences.
  - **Float identities:** `x + 0.0` isn't `x` (signed zero).

## 3. Against existing tools (F# benchmark)

| | Sites with a mutant | Wrong verdicts | Frameworks that ran | Notes |
|---|---|---|---|---|
| **Instar (PoC 1 + 2)** | **92%** (149 of 162) | **0** | **5 of 5**, plus Paket | One build; warm host |
| Mutato 0.9.1 | 79% (99 of 125, excluding Expecto-only sites) | 0 | 4 of 5 (crashes on Expecto) | Closed source |
| Sabota 0.3.0 (patched) | 59% | 0 | 5 of 5 after workarounds | One build per mutant (779 s); hangs on infinite loops |
| Stryker.NET PR #3968 | 31% | 25 false survivors | 1 of 5 out of the box | VSTest only |

On C#, Stryker.NET 5.2.0 reached 97% of sites with zero wrong verdicts. Instar has no C# source front end, and
its IL path reached 83% with 4 wrong verdicts.

Wall times aren't compared here. The research ran the other tools in a Docker sandbox, while the PoCs ran on the
host.

## 4. The C# decision

PoC 3 settled that IL isn't the way: it was 13.7 points behind Stryker.NET with more wrong verdicts. That leaves
three options:

| Option | What it means | For | Against |
|---|---|---|---|
| **A. Roslyn front end** | Port PoC 2's approach to C# on Roslyn, run on the shared host | One tool for mixed F#/C# solutions. Could fix Stryker's gaps (libraries reached only transitively; numeric literals) | Rebuilds what Stryker.NET already does well: weeks of work to reach parity with a maintained tool |
| **B. Build on Stryker.NET** | Instar reads Stryker.NET's JSON reports for C# (and can launch Stryker), then adds its evaluation layer: AI ranking of survivors, the declared-mutant gate, one combined report with F# | Cheap: the schema is already Instar's format. Puts effort where Instar is different. Stryker could also adopt ideas such as the once-per-process detection | Depends on Stryker's release cadence and limits. Two engines, two configs |
| **C. F# only** | No C# at all | Focus | Gives up the "universal" goal, and mixed solutions |

**Decided 2026-12-09: B.** The owner chose option B after the real-world trial (§8); the product plan is in
[product-plan.md](product-plan.md).

**Recommendation: B now, with A left open.** The evidence says Instar's edge for C# is in L3–L5, not in
generating C# mutants. Option B delivers that edge cheaply and keeps the F#-first focus. Revisit A if mixed-solution
users ask for one engine, or if Stryker's transitive-library gap blocks real projects.

## 5. Proposed architecture for a first real version

| Layer | Component | From | Change needed |
|---|---|---|---|
| L1/L2 F# | FCS typed-schemata generator and injected MSBuild target | PoC 2 | More mutators (numeric literals, list operators `@`/`::`, method swaps, statement removal). A configuration file. Multi-target analysis per framework |
| L1 extra | LLM mutant proposals, filtered by FCS and run as schemata | PoC 4 | Feed proposals into the schemata build instead of rebuilding per proposal. Opt-in, with consent before any code is sent |
| L3 | Warm MTP host with once-per-process detection and restart baselines | PoC 1 | Run only the tests that cover each mutant (each mutant currently runs the whole suite). A fallback for VSTest-based projects (see §6) |
| L4 | Declared-mutant gate (`declared.txt`, or `//@` markers in code) | PoC 4 | Settle the declaration format |
| L4 | AI survivor ranking | PoC 4 | Advisory only. SDK or user-supplied agent CLI. Consent and data handling |
| L4 (later) | TCE for duplicates; infection pruning (M8, not yet tested) | PoC 3; brainstorm | Only if run time becomes the bottleneck |
| L5 | Stryker-schema JSON and its HTML report | All | Also merge Stryker.NET's C# reports (option B) |
| — | IL mutation | PoC 3 | Kept as a lab tool, not shipped |

## 6. Risks and unknowns

- **Real-world code.** The trial (§8) answered this for F#: builds and verdicts hold up. Run time on large suites
  is the remaining risk, and wall-clock tests had to be disabled in two of the four repositories.
- **VSTest.** The warm host needs MTP. .NET 10 defaults to it, but many existing F# repositories still use VSTest.
  Those need either a process-per-mutant fallback or a migration step.
- **Platforms.** Everything ran on macOS (arm64). Windows and Linux are untested, and the PoC 1 `SIGSTOP` trap is
  Unix-specific.
- **Compiler coupling.** The generator pins FCS 43.13.404 (the .NET 10 band). Each new F# version needs checking
  against the traps in §2.
- **Mutator breadth.** The 13 sites PoC 2 missed all need mutators it doesn't have yet.
- **AI features.**
  - Cost and plan limits: about $1 per 90 judge calls here.
  - Non-determinism: Sonnet was stable on 17 of 18 sites.
  - Sending user code anywhere needs explicit consent.
- **The benchmark.** It is small (162 F# sites, 132 C# sites), and each new tool has found gaps in it. Expect more.

## 7. Recommended next steps

1. **Real-world trial (the deciding experiment). Done; see §8.** Join PoC 2 and PoC 1 behind one command line. Run it on three
   open-source F# repositories with MTP-capable test projects. Measure:
   - site coverage
   - build and run time
   - failures
   - and, without markers, a hand audit of a sample of survivors

   This answers whether the core holds outside the benchmark.
2. **Decide on option B for C#.** If agreed, prove that a Stryker.NET C# report and an Instar F# report merge into
   one HTML report, and that the AI ranking runs over Stryker's survivors.
3. **Productise the core** (`dotnet tool install instar`):
   - configuration
   - per-test coverage selection
   - the VSTest fallback
   - the extra mutators
   - Windows and Linux CI
4. **Optional speed work, measured first:** infection pruning (M8) and TCE duplicate removal.

## 8. Real-world trial (2026-12-08)

Full write-up, measurements and evidence: [poc/real-world-trial/README.md](../poc/real-world-trial/README.md).

| Repository | Framework | Mutants | Rollback | Build plain / instrumented | Run | Audit (real gap / equivalent / tool error) |
|---|---|---|---|---|---|---|
| Argu | xUnit v3 | 559 | 0 | 3.1 / 3.8 s | all; score 60.6% | 16 / 4 / 0 |
| FSharpx.Collections | Expecto + FsCheck, Paket | 3,602 | 0 | 8.7 / 15.6 s | 5 sampled (whole suite: ~11.5 h projected) | not done |
| FsToolkit.ErrorHandling | Expecto | 609 | 0 | 14.1 / 14.1 s | all; score 81.8% | 20 / 0 / 0 |
| FSharpLint | NUnit (moved to 5.0.0) | 2,200 | 1 site | 5.3 / 5.9 s | 329 sampled | 9 / 2 / 0, plus 9 detected by another project |

### What held

- **L1/L2.** One rollback in 6,970 mutants; instrumented builds 1.0–1.8× a plain build. Four constructs needed
  generator fixes: compiler-generated members (an FCS hang), Seq swaps that broke inference, resumable code (FS3512)
  and multi-targeted projects. A mutated `||` in a `[<TailCall>]` function (FS3569) was correctly rolled back.
- **L3 verdicts.** Warm and cold agreed on all 559 Argu mutants. Per-test selection agreed with whole-suite runs
  (0 of 488 differ on Argu; 537 of 542 on FsToolkit, the 5 being hangs caught by different timeouts). Every rerun
  after a host change was identical.
- **Survivors are real.** 45 of 51 audited survivors are killable through the public API, each shown by a probe;
  6 are equivalent; no tool errors.

### What the trial added

- **Traps** (in addition to §2):
  - NUnit 3.14 under NUnit3TestAdapter's MTP runner serves one request per process; later runs fail at the
    assembly level, which a naive host scores as kills. Guard: rerun a non-test failure with no mutant and stop if it
    persists. NUnit 4 and 5 are fine.
  - Selecting a test the suite skips runs it (NUnit `[Explicit]`). Select only tests that passed in the baseline.
  - Expecto's adapter ignores `Id=` filters, so tests are selected by display name; graph filters were ignored by
    every framework tried.
  - Test code can start child processes that load the instrumented assembly and inherit the coverage file.
  - The mutant check sits in hot loops: it must be a plain memory read (217 s → 38 s on FSharpx).
  - Wall-clock assertions in tests fail under instrumentation.
- **Cost is the open problem.** Selection gives ~3× but leaves three costs: once-per-process mutants (443 of
  FSharpLint Core.Tests' 1,855, a fresh 64 s suite each), mutants reached by most tests, and hangs timed against the
  whole suite. FSharpx and FSharpLint could only be sampled on a laptop.
- **Sampling needs care.** Sampling per test project overstated FSharpLint's survivors: 9 of 20 audited were killed
  by a project that hadn't run them.

### Implications for the C# decision (§4)

- **The language-specific part was the cheap part.** The F# generator's real-code failures were four constructs,
  fixed within the trial. Everything expensive (framework compatibility, selection, once-per-process cost, hang
  timeouts, sampling semantics) is in L3, which is language-neutral and would serve C# too.
- **That strengthens option B over A.** A Roslyn front end (A) would duplicate the part that already works, while
  the work Instar still needs is in the host. Stryker.NET already has answers for C# here (per-test coverage
  analysis, separate handling of static mutants), so for C# Instar should consume its reports rather than compete.
- **It also reorders §7.** Before productising, the host needs cost control for large suites: selection for
  fresh-process mutants, timeouts scaled to the selected tests, better `Lazy` detection, and a framework
  compatibility list. Option B's merge-and-rank proof (§7 step 2) doesn't depend on any of that and can go in
  parallel.
