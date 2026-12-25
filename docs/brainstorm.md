# Instar: mechanism brainstorm

- **Date:** 2026-12-07
- **Status:** brainstorm. No framework or PoC code has been written yet. Section 7 lists the shortlist of proof-of-concept (PoC) candidates waiting for a decision.
- **Builds on:** the research repo `../fsharp-mutate-research` (private): [evaluation.md](../../fsharp-mutate-research/docs/evaluation.md), [results.md](../../fsharp-mutate-research/docs/results.md), [expecto-investigation.md](../../fsharp-mutate-research/docs/expecto-investigation.md), [edge-case-plan.md](../../fsharp-mutate-research/docs/edge-case-plan.md). This document doesn't repeat that work.
- **Acceptance benchmark:** `samples/EdgeCases` (170 `//@`-marked sites, five test frameworks), `samples/EdgeCasesPaket`, scored by `tools/compare/compare.fsx`. Untrusted third-party tools run only in `tools/sandbox`.
- **Verification:** every tool, paper and package claim was checked on the date above with web searches, the GitHub API or the NuGet API, and is cited in [References](#references). Claims I couldn't confirm are marked *unverified*. Ideas marked *(own idea)* had no prior art turn up in this session's searches. Those searches were not exhaustive.

## 1. Summary

- **A mutation tool is five separable layers:** discover sites, apply mutants, deliver the active mutant to tests, evaluate results, report. The mechanisms in the brief mostly occupy *different* layers, so the real question is which combination to build, not which single mechanism wins (§2).
- **The riskiest open problem isn't generating mutants. It's running them.** Mutato proved that one instrumented build plus runtime switching works for F#. What failed in the research was test hosting: Expecto under Mutato (two FSharp.Core copies), and xUnit v3 under the Stryker PR (the separate process never received the mutant). Stryker.NET 5.x already runs mutants inside the user's *own* Microsoft.Testing.Platform (MTP) test process, keeping it warm across mutants [4]. If that pattern works for all five F# frameworks, it removes the load-context problem by design.
- **Source-level schemata via FSharp.Compiler.Service (FCS) remains the best mutant generator for F#.** Typed information resolves the inference hazards. One untested hypothesis would be a clear gain over Mutato: `inline` bodies carry their mutant switch into the calling assembly, so they *can* be switched at runtime.
- **IL is attractive as an evaluation layer more than as a generator.** Compiled-output comparison ("trivial compiler equivalence", TCE) finds about 30% of equivalent mutants in C and about 54% in Java [12][13]. Nobody has measured it on the CLR. As a generator, IL is language-neutral but inherits a long tail of compiler-generated junk, and every previous .NET IL mutator is dead.
- **Runtime patching (Harmony, profiler ReJIT, hot reload) is feasible on .NET 10 but has nothing to win over schemata for F#.** JIT inlining defeats detours, F# `inline` defeats them at compile time, and F# hot reload is still behind an experimental compiler flag [24]. I recommend parking it.
- **Declared mutants and AI help most once an engine exists.** The most testable AI question is whether an LLM can tell equivalent survivors from real test gaps. The benchmark already has 10 equivalent sites and 7 planted gaps to measure that.
- **Recommended PoCs, in order** (revised after deciding C# is in scope early): (0) a C# counterpart to the EdgeCases benchmark with a Stryker.NET baseline, (1) a warm in-process test host, proven on both F# and C#, (2) a typed-schemata generator for F#, (3) an IL lab, which also decides how Instar handles C#, (4) an AI equivalence judge plus declared mutants. Details are in §7.

## 2. The layers

| Layer | Question it answers | Mechanisms in this doc |
|---|---|---|
| L1 Generate | Where are the mutation sites, and which mutants are valid? | FCS typed tree (M1), IL scan (M2), tree-sitter (M9), LLM (M7), developer declarations (M6) |
| L2 Apply | How does mutated code get into the program? | Source schemata + one compile (M1), IL rewrite (M2), runtime patch (M4) |
| L3 Deliver and run | How does the test process learn the active mutant, and run only relevant tests? | Environment variable or memory-mapped switch, startup hooks, MTP server mode, process per mutant (M5) |
| L4 Evaluate | Which results are trustworthy, equivalent or redundant? | TCE and duplicates (M3), infection pruning (M8), LLM judge (M7) |
| L5 Report | What does the developer see? | Stryker `mutation-testing-elements` JSON [47], PDB mapping (M3) |

A "universal" framework (M9) mostly means sharing L3–L5 across languages while L1–L2 stay per language.

## 3. Constraints carried over from the research

- One instrumented build plus runtime switching. One build per mutant is too slow (Sabota: 779 s on EdgeCases, against Mutato's 54 s).
- Expecto is essential. Never mix FSharp.Core copies across load contexts in a test process.
- .NET 10 test projects use MTP, so don't assume VSTest. Separate test processes (xUnit v3) must receive the active mutant.
- `inline` bodies are copied into calling assemblies.
- Code that runs once per process (`lazy`, module values, static initialisers) needs a fresh process.
- Infinite loops need per-mutant timeouts.
- Real solutions use `Directory.Build.props`, central package management and Paket, so build in place and never copy projects out of the tree (Sabota's failure).

**New constraint found today:** FSharp.Compiler.Service pins FSharp.Core to an *exact* version. FCS 43.13.404 requires FSharp.Core `[10.1.404]`, the .NET 10 band. FCS 43.13.101 requires `[11.0.101]`, the .NET 11 band (both checked on NuGet). Any tool that hosts FCS therefore carries its own exact FSharp.Core. The tool's process and the test process must stay separate, and anything injected into the test process must not depend on FSharp.Core at all.

## 4. Benchmark categories used below

The edge-case notes in each mechanism use the 12 categories from `edge-case-plan.md` §3:

1. Operators and inference, including statically resolved type parameters (SRTP)
2. Patterns
3. Constants
4. Computation expressions (CEs)
5. Option, Result and unions
6. Collection functions
7. Loops and recursion
8. Code that runs once per process
9. Object-oriented F#
10. Layout
11. Rare features (`.fsi`, `#if`, quotations)
12. Inlining across projects

Plus the tooling scenarios: five frameworks, multi-targeting, central package management, Paket.

Marker totals in `src/`: 170 sites. Of those, 161 are `*=killed`, 10 are equivalent (`boundary=equiv` ×8, `modulefn=equiv` ×2) and 7 are planted survivors. The rest are `dropped`, `none` or `nocover` cases.

## 5. Mechanisms

### M1. Source-level mutant schemata via FSharp.Compiler.Service

**How it works**

1. **Load projects** with Ionide.ProjInfo, which gives exact compiler options per project and handles central package management and Paket.
2. **Find sites in the untyped tree** (`SynExpr`), which keeps the source shape. Create the checker with `keepAssemblyContents=true` and use the **typed tree** (`FSharpExpr`) to answer type questions for each site's range [10]. For example: is this `+` on `string`, on a unit-of-measure float, or on an SRTP type parameter? Does `List.min` resolve to `FSharp.Collections.ListModule.Min`? Is this inside a quotation or a `[<Literal>]`?
3. **Splice the source text:** replace each site's range with `(if __Instar.On 42 then <mutated> else <original>)`. Parenthesised single-range splices keep the offside rule intact.

   FCS no longer offers a public "compile this AST" entry point; `Compile` only takes `argv` [10]. Printing a modified AST through Fantomas is possible, but its output isn't guaranteed to be valid, and its tree model changes between versions [11]. So text splicing is the safer route, and it's what Mutato appears to do.
4. **Build in place:** one MSBuild build of the real solution, swapping the project's `Compile` items for the spliced copies in `obj/` through an injected target (`CustomBeforeMicrosoftCommonTargets` or a generated `Directory.Build.targets` import). Nothing is copied out of the tree.
5. **Recover from compile errors:** type-check with FCS first and drop mutants that produce errors. Map any remaining `fsc` errors back to a mutant id through the error range, then remove those mutants and rebuild (Stryker's "rollback" [2]). Do this per mutant, not per line: the Stryker PR lost valid mutants on lines that also held broken ones.
6. **The switch helper** `__Instar` is a tiny, public, dependency-free class compiled into the project. It reads the active id from a memory-mapped file, the Stryker 5 pattern [3][4], and records coverage.

**Edge cases**

- **Better than the research tools:**
  - **Cat. 1:** typed info filters string `-`, unit-of-measure `*`→`/` and SRTP-breaking swaps *before* compiling. That's the 7 `arith=dropped|killed` and 4 `string=dropped|killed` markers.
  - **Cat. 5 and 6:** union cases (`Some`/`None`, `Ok`/`Error`) and resolved module functions come straight from the typed tree. Mutato's gap here was a missing rule, not a limit of the architecture.
  - **Cat. 12 (hypothesis):** an `inline` function's body is copied into callers *including* the `__Instar.On 42` call. As long as callers are compiled against the instrumented library in the same build, the inlined copies stay switchable at runtime. The helper must be public, because inline bodies can only reference values the caller can access. Mutato mutated only 1 of 4 sites in `Helpers.fs`. **This is the biggest testable hypothesis in this doc.**
- **Needs care:**
  - **Cat. 2:** patterns can't contain a switch. Mutate `when` guards and arm results instead. The typed tree lowers `match` to decision trees [10], so take pattern structure from the untyped tree.
  - **Cat. 4:** a switch inside a CE must keep CE semantics. `if c then yield a else yield b` works, but implicit yields and an `if` without `else` don't. Mutato handled this, so it's solved, but fiddly.
  - **Cat. 8:** module values and `lazy` evaluate once, under whatever mutant is active at the first touch. The helper must notice mutants hit during static initialisation and send them to a fresh process.
  - **Cat. 10:** multi-line lambdas and long pipelines need splices that respect indentation, or splicing at sub-expression level only.
- **Handled for free:**
  - **Cat. 3:** the typed tree marks literals and attribute arguments.
  - **Cat. 11:** quotations are identifiable; inactive `#if` branches aren't in the tree; `.fsi` files are unaffected because the helper doesn't appear in signatures.

**Speed:** one instrumented compile per project, plus at most one rollback round, plus test time per mutant. That's the same order as Mutato (54 s for 4 suites on a 2-CPU sandbox). Typed-tree checking adds a few seconds per project.

**PoC effort:** about 2–3 weeks for arithmetic, comparison, boolean, Option/Result and module-function mutators on EdgeCases, with a simple runner.

**Risks**

- FCS churn: the AST changes between versions, for example `SynComponentInfo` in FCS 11.0.100 [10].
- The exact FSharp.Core pin (§3).
- The FCS language version must match the user's SDK.
- Typed-tree ranges are sometimes imprecise.
- Stryker dropped F# partly because FCS pulled in a vulnerable transitive dependency (evaluation.md §3), so dependencies need active upkeep.
- This mechanism is the most F#-specific work in the doc.

**Prior art:**

- Mutant schemata: Untch, Offutt & Harrold (ISSTA 1993) [1].
- Stryker.NET mutant schemata and rollback [2][3]; Stryker4s "mutation switching" on `ACTIVE_MUTATION` [6].
- mutaml: OCaml, a ppx inserts every mutant at once, selected by `MUTAML_MUTANT` [7]. It's the nearest functional-language analogue.
- Mutato (closed source; results.md).
- The Stryker.NET F# PR #3968 (evaluation.md).

### M2. IL-level mutation with Mono.Cecil

**How it works:** read the compiled assembly and its portable PDB with Mono.Cecil, which is maintained (last commit 2026-11-12, 0.11.6) and reads and writes PDB sequence points [15]. Mutate opcodes and calls, for example `add`→`sub`, `blt`↔`bge`, `call ListModule::Min`→`Max`, `FSharpOption::Some`→`ldnull`. There are two ways to apply them:

- **(a) Per-mutant assemblies:** write one mutated DLL per mutant, then reload. This was Faultify's model: Cecil opcode swaps written to disk, with no PDB mapping [14].
- **(b) IL schemata *(own idea in this form)*:** inject `if (Switch.Id == 42) { mutated } else { original }` branches into IL once, then switch at runtime exactly like M1. This keeps "one build" without any compiler.

**Edge cases**

- **Good:**
  - **Cat. 10:** layout is irrelevant, because no source is rewritten.
  - **Cat. 11:** quotations live in serialised resources and are untouched.
  - **Cat. 6:** calls to module functions are easy to swap.
  - **Cat. 12:** inlined copies already exist in the calling assembly's IL, with sequence points that point back to `Helpers.fs`, so mutating the copies works. The catch is that each call site becomes its own mutant.
- **Bad:**
  - **Cat. 1 (unrealistic mutants):** units of measure are erased, so `*`→`/` on a `float<m>` is valid IL even though it would never compile as source. The benchmark expects `dropped`; an IL tool would report killed or survived.
  - **Cat. 3:** `[<Literal>]` values are inlined as `ldc` constants at each use, and the benchmark expects `none`.
  - **Cat. 2:** matches become decision trees, and guards can't be told apart from compiled patterns.
  - **Cat. 4:** `task`/`seq` become state machines and generated classes full of compiler branches, which means junk mutants.
  - **Cat. 9:** generated `Equals`/`CompareTo`/`GetHashCode` on records and unions add more junk. You can filter it via `CompilerGeneratedAttribute` and hidden sequence points.
- **Same as M1:** cat. 7 and 8 behave the same way, depending on the runner.

**Source mapping:** F# places debug points by syntax. Leaf expressions get one point each, match arms get none, and pipelines get one per stage [16]. So mapping is by line, sometimes coarser. That matches how the benchmark scores (file, line, kind), so IL mutants *can* be scored. But the developer sees "line 12, `blt`→`bge`" rather than a source diff, unless the reporter rebuilds the expression text from the source span.

**Speed:** rewriting with Cecil takes milliseconds per mutant, with no compiler.

- Variant (a) needs a fresh process per mutant, about 0.5–1.5 s each to start a test host: roughly 3–5 minutes on EdgeCases. That's an estimate.
- Variant (b) runs at schemata speed.

**PoC effort:** about 1 week for operators, comparisons and module calls, with filters.

**Risks**

- The filtering rules depend on the compiler version.
- Unrealistic mutants.
- Developers can't act on a mutant that has no source equivalent.
- Signed assemblies.
- The track record: Faultify, NinjaTurtles and VisualMutator are all dead (evaluation.md).

**Prior art**

- **Faultify:** Cecil, .NET, dead [14].
- **PIT for Java:** bytecode mutation, the canonical success story, reported per line [8].
- **Mull for C/C++:** mutates LLVM IR, injects every mutant into one binary behind a `getenv` flag, and uses the Clang AST to filter junk IR mutants [9][56]. The key lesson: an IR tool needs the *source* tree to stay usable.

### M3. Evaluating compiled output: TCE, duplicates, PDB mapping

**How it works**

- **TCE:** compile each mutant with optimisations on, then compare its output with the original and with other mutants. Identical to the original means equivalent; identical to another mutant means duplicate. Papadakis et al. found more than 7% of C mutants equivalent and more than 21% duplicates with `gcc -O`, catching about 30% of all equivalent mutants [12]. With Java bytecode (javac plus Soot) it found about 54% of equivalents and 5.4% duplicates [13]. No CLR study turned up.
- **Three possible levels for .NET:**
  1. **Source-mutant TCE:** recompile each mutant's file in Release and compare the IL of the methods it touched. This is accurate but costs one F# compile per mutant, which is exactly what we're avoiding. It's tolerable only for the few survivors, since equivalence only matters for survivors.
  2. **IL-schemata specialisation *(own idea)*:** in an M1 or M2 schemata build, rewrite `__Instar.On 42` to a constant, fold dead branches with a small IL simplifier, and hash each method. It's cheap, but it only sees what the F# optimiser already did *before* IL, so it catches only trivial cases.
  3. **JIT-level TCE *(own idea)*:** have RyuJIT compile the original and the mutated method and compare the machine code. The JIT does constant folding, algebraic simplification and dead-code removal. This needs confirmation that `DOTNET_JitDisasm`/`JitStdOutFile` work in release runtimes; I believe they do since .NET 7, but that's unverified.
- **PDB mapping:** use Cecil sequence points [15]. Mutants on the same line can be grouped, and unmappable mutants (hidden points `0xFeeFee` [16]) are dropped as junk.

**Edge cases:** the benchmark's 10 equivalents are *semantic*, such as boundary swaps where no input sits on the boundary. TCE catches only *syntactic* or optimiser-visible equivalence, so expect few of the 10. Duplicates are the more likely gain, because they save test runs. Cat. 1: TCE could also flag mutants made identical by inlined generic arithmetic.

**Speed:** level 1 costs one compile per survivor; levels 2 and 3 take milliseconds per method.

**PoC effort:** 3–5 days on top of M2's Cecil code.

**Risks**

- Low yield on real equivalents, so it may end up as a "nice to have".
- JIT output depends on tiering. Use full opts with tiered compilation off.
- False equivalence would hide a real gap. Comparing identical code can't produce one, but bugs in the comparison could, so test it adversarially.

**Prior art:** TCE [12][13]. universalmutator compiles each mutant and applies TCE to drop invalid and redundant ones [48].

### M4. Runtime mutation without rebuilding

**M4a. Method detours (Harmony / MonoMod)**

- **How it works:** inside the test process, build a mutated copy of a method (for example from Cecil IL, or with a Harmony transpiler) and detour the original to it. Unpatch it for the next mutant.
- **Status:**
  - Lib.Harmony 2.4.3 (2026-10-11) is built on MonoMod.Core. Its CI tests net8, net9 and net10 on Windows, Linux and macOS, x64 and arm64 [17].
  - MonoMod has runtime support up to .NET 11 and arm64 helpers [18].
  - Harmony 3 (rc.10) adds "hosting", where the runtime's own hot reload or a profiler installs the method body instead of Harmony's detour [17].
- **Edge cases:**
  - **JIT inlining:** "Harmony cannot patch these [inlined] methods and your patches will simply be non-functional" [17]. Callers that the JIT has already inlined are blind to the patch. Tier-1 code can inline across assemblies even when R2R code doesn't [28]. The workarounds are a Debug build, patching all callers, or `NoInlining`.
  - **Cat. 12:** F# `inline` is resolved at compile time, so patching the library has no effect. You have to patch each caller copy.
  - **Cat. 8:** static initialisers have already run, so it still needs fresh processes.
  - **Cat. 4 and 9:** closures and state machines are separate methods, which are patchable but are compiler junk, as in M2.

**M4b. Profiler ReJIT**

- **How it works:** a native profiler, loaded with the `CORECLR_PROFILER` environment variables, calls `RequestReJIT` with new IL. Only future calls are affected [19].
- **Inlining:** `RequestReJITWithInliners` (ICorProfilerInfo10) also re-JITs the methods that inlined the target [19]. Datadog's tracer *comments it out* because it was "always failing with Fatal error. Internal CLR error (0x80131506)", and blocks inlining through the `JITInlining` callback instead [20].
- **Platform support:** OpenTelemetry's .NET auto-instrumentation runs ReJIT in CI on Linux and macOS arm64, with arm64 labelled "experimental" [21].
- **Cost:** it's the production-grade route, but it means native C++ code, per-platform builds and the same F# `inline` problem.

**M4c. Hot reload deltas (`MetadataUpdater.ApplyUpdate`)**

- **How it works:** apply metadata, IL and PDB deltas to a running process. It requires `DOTNET_MODIFIABLE_ASSEMBLIES=debug` and Debug-built assemblies, and affects only new invocations [23]. Roslyn emits deltas for C# and VB.
- **F#:** no hot reload today. Issue #11636 has been open since 2021. An umbrella PR (#19941) emits Edit-and-Continue deltas behind `--test:HotReloadDeltas`, with several supporting pieces merged in July–August 2026, but there's no SDK integration [24].
- **Mutation via hot reload:** the only effort found is a design-stage issue in the Passenger C# IDE, opened 2026-12-05 [24]. No shipped tool.

**Speed (all three variants):** applying a patch takes microseconds to milliseconds, and the per-mutant cost is just test time. In theory this is the fastest option. In practice the inlining workarounds (Debug builds, re-JIT of callers) eat into it.

**PoC effort:** M4a about 1 week; M4b about 3–4 weeks (native code); M4c blocked for F#.

**Risks**

- Relies on runtime internals, including tiered compilation, W^X and arm64.
- Security tools may flag code that detours methods.
- Silent non-application: an inlined caller makes a patched mutant look "survived", the same class of false result as the Stryker PR's xUnit v3 bug.

**Prior art**

- PIT redefines classes in a child "minion" JVM through `Instrumentation`, which it says is "orders of magnitude faster than starting a new jvm". It doesn't re-run static initialisers [8].
- No shipped .NET mutation tool patches at runtime (search not exhaustive).
- Shimming libraries: Pose (dead since 2022), Poser 2.1.2, and Microsoft Fakes (now an MTP extension) [55].

**Assessment:** IL schemata (M2b) and source schemata (M1) get the same "no rebuild per mutant" benefit without fighting the JIT. Runtime patching only pays off where you can't rebuild at all, such as a third-party binary. That's not this project's use case.

### M5. Delivering the mutant and hosting tests (own addition)

This is where the research tools failed, so it gets its own entry.

**Options**

| Option | How | Pros | Cons |
|---|---|---|---|
| **H1** Tool-owned in-process host | The tool loads test assemblies into its own process with custom AssemblyLoadContexts (Mutato, older Stryker) | Fastest | FSharp.Core and load-context mixing (Mutato and Expecto); one host to maintain per framework |
| **H2** Warm user process via MTP server mode | Start the user's *own* test executable with `--server jsonrpc` [25]. Keep it alive and send `testing/runTests` with a test list or filter for each mutant. The switch helper reads the active id from a memory-mapped file the tool rewrites between runs | Runs in the user's own process with the user's own FSharp.Core. Any MTP framework works, so Expecto through YoloDev's VSTestBridge [27]. Per-test filters come built in | The server advertises `multiRequestSupport: false`, and the spec says to exit after each request [25]. Stryker.NET 5 nevertheless reuses the host in production [4]. Behaviour per framework is unproven, F# especially |
| **H3** Process per mutant | Run the test executable with `INSTAR_ACTIVE=42` and a filter | Simplest, and always correct for cat. 8 | About 0.5–1.5 s startup per mutant |
| **H4** Startup hook or MTP extension | `DOTNET_STARTUP_HOOKS` injects a dependency-free controller into *any* .NET process, children included [22]. An MTP in-process extension (`ITestSessionLifetimeHandler`, auto-registered by a NuGet package) is the in-framework alternative [26] | Reaches processes the tool doesn't launch directly, which was the xUnit v3 failure mode | Disabled in trimmed and NativeAOT apps [22]. Only needed when the switch isn't compiled into the code, which is the case for runtime patching (M4) |

**Recommended combination:** H2 for normal mutants. H3 as the fallback, and always for mutants hit during static initialisation (cat. 8) or after a timeout kill (cat. 7). Per-test coverage comes from the same switch helper (Stryker's `perTest` mode [5]): the tool runs only the tests that cover a mutant, and reports `NoCoverage` without running anything. The helper must be plain C# or IL with no FSharp.Core reference (§3).

**Edge cases:**

- **Five frameworks:** all of them, if H2 holds. Expecto works because no foreign FSharp.Core is ever loaded.
- **Cat. 7:** a timeout kills the host, which is then restarted.
- **Cat. 8:** fresh process.
- **Multi-targeting:** one host per target framework.

**Speed:** with a warm host, per-mutant overhead should be tens of milliseconds (to measure). H3 costs about 1 s per mutant.

**PoC effort:** about 1 week. Stryker's MTP runner is open source and is the reference design [4].

**Risks:**

- Relies on undocumented multi-request behaviour.
- Test frameworks that cache state between runs in one process (xUnit fixtures, static caches) could leak state between mutants.

### M6. Declared mutants: attributes, comments and sidecar files

**How it works:** a developer, or an AI, declares "this mutant must be killed" (or "is equivalent", or "don't mutate here"). The engine runs only the declared mutants, which makes the check deterministic and cheap enough for every CI run. Possible designs:

| Design | Example | Anchored to |
|---|---|---|
| Attribute on the test (mutannot) | `[<ShouldCatch("""<unified diff>""")>]` on an xUnit `[<Fact>]` [29] | A test; the diff anchors to source text |
| Sidecar file (FsBreaks) | `.breaks` file: `-` original text, `+` replacement, optional `in Module.function`, `guarded by <project>` [30] | Exact source text, which must match once or the break is "stale" |
| Comment marker on the code *(own idea, generalised from the benchmark's `//@`)* | `x >= limit //@ boundary=killed; *=killed` | Line plus mutation kind. Works with any engine's generated mutants, needs no patch text, and survives reformatting better than diffs |
| Attribute on the function | `[<Mutant("a + b", "a - b")>]` | Function. F# attribute arguments must be constants, so this is strings again, and clumsy |

The `//@` format is already a declared-verdict language that compare.fsx can score. Turning it into a CI gate ("fail if a declared-`killed` mutant survives") is mostly glue on top of an engine. `equiv` markers can also persist human or AI equivalence judgments, so they aren't re-litigated on every run.

**Edge cases:** whatever the executing engine supports. With per-mutant rebuilds (mutannot, FsBreaks) all categories work, but slowly. With M1 the declared mutants are just a filter.

**Speed:** only a handful of mutants, so it's fast even with rebuilds.

**PoC effort:** 2–4 days on top of an engine.

**Risks:**

- Declarations rot as code changes. Text anchors go stale; line anchors drift.
- Adoption cost.
- It overlaps with property-based testing.

**Prior art:**

- mutannot (unified-diff attribute, rebuilds patched copies, MTP support only for xUnit v3 and NUnit) [29].
- FsBreaks (text replace, rebuild, restore; `check` type-checks one file with FCS; `suggest` is rule-based) [30].
- Suppression comments: Stryker's `// Stryker disable` [31] and PIT's `@DoNotMutate` (taken from a search result, not opened) [32].
- Academic:
  - Keles's declarative framework for hand-crafted mutants (arXiv, Mar 2026) [33].
  - Etna's hand-written mutant "tasks" for property-based testing (ICFP 2023) [34].
- No mainstream tool lets developers declare mutants a test must kill; mutannot and FsBreaks are the only ones.

### M7. AI-assisted mutation

Three separate uses, with very different risk:

| Use | Mechanism | Prior art | Main risk |
|---|---|---|---|
| **Generate** domain mutants | LLM proposes `(range, replacement, rationale)`. FCS type-checks the proposals and survivors join the schemata build | Meta ACH: 9,095 mutants in Kotlin, 73% of generated tests accepted [35]. LLMorpheus: placeholders in JS, on StrykerJS [36]. Wang et al.: LLM mutants find more real bugs (88% vs 42%) but are 26.6 percentage points more often non-compilable [37] | Non-compiling output (worse in F#, where LLMs are weaker), cost, non-determinism |
| **Judge** survivors as equivalent or a real gap | Classify each survivor with the code, mutant and covering tests in the prompt | Tian et al., ISSTA 2024: LLMs +35.7% F1 over 10 earlier techniques [38]. ACH's detector: precision 0.79 and recall 0.47, rising to 0.95/0.96 with pre-processing [35] | A false "equivalent" *hides a real gap*, so the judge must stay advisory, with precision as the metric that matters |
| **Suggest** the killing test | Feed the survivor back into the prompt | MuTAP [39], ACH [35] | Tests that over-fit to the mutant |

**Edge cases:** an LLM ignores layout, so it needs a robust splicer (M1). Cat. 5 and 6, domain operations, are where it should add value. Cat. 1 needs the type-checker filter.

**Speed:** seconds per API call. Only survivors need judging.

**PoC effort:** 3–5 days for an offline experiment.

**Risks:**

- Sending source code to an external service. Acceptable for the synthetic benchmark; for real code it needs explicit consent or a local model.
- The benchmark's `//@` markers reveal the answers, so strip them before prompting.
- Mutahunter, an LLM-based language-agnostic tool on tree-sitter, has been effectively dormant since April 2025 [40].
- Mutato exposes an MCP server that "only reads and runs" for agents [41]. That's agent *integration*, not AI mutation.

### M8. Infection pruning with schemata (own addition, existing prior art)

**How it works:** in one coverage run, the switch helper evaluates *both* the original and the mutated expression wherever that is side-effect free (operators, comparisons, pure function calls), and records whether any test produced a different value ("infection").

- A mutant that never infects state can't be killed, so it's reported as survived without running any tests. Weak mutation [42] shows these are sound survivors, as long as evaluating the mutant has no side effects and an exception counts as infection.
- Infected mutants can be grouped by the state they produce, which shares test runs between them.

**Prior art:**

- Just, Ernst & Fraser, ISSTA 2014, implemented in Major for Java: skipping uninfected mutants and partitioning by infected state cut runtime by about 40% [43].
- Split-stream execution: MuVM (ICST 2016) [44] and AccMut, which forks only when state differs, 2.56× faster [45]. These need `fork()`, which .NET can't do cheaply.

**Edge cases:**

- It also finds the benchmark's boundary *survivors* where no test hits the boundary (`boundary=survived` ×5) without running a single test.
- **Cat. 4 and 9:** it can't double-evaluate effectful expressions (Option constructors are fine; calls with side effects are not).

**Speed:** one instrumented run replaces many runs for uninfected mutants.

**PoC effort:** about 1 week on top of M1.

**Risks:** the two evaluations must be side-effect free, so a mistake turns into a false "survived". Exceptions need a policy.

### M9. "Universal" architectures

| Option | Shape | Reality check |
|---|---|---|
| **U1** Shared .NET core + per-language front ends | Core does project loading, scheduling, the M5 host, coverage, timeouts, the result store and the Stryker-schema report. Front ends: FCS for F#, Roslyn for C# and VB | The proven shape: Stryker uses one shared report schema across its JS, .NET and Scala tools [47], and PIT can emit it through a plugin [54]. For C#, Stryker.NET already exists and is maintained (5.2.0, 2026-11-29 [2]). A Roslyn front end only pays off if the shared core is better than Stryker's |
| **U2** IL as the common layer | One M2 front end for every .NET language | Gets C# and VB "for free" with poor source UX (M2). Best used as a *fallback* front end plus the M3 evaluation layer |
| **U3** tree-sitter beyond .NET | Syntactic front end for any language, with compile-error rollback | Already done well: Trail of Bits' **mewt** (2026, Rust core on tree-sitter, eight-plus languages, SQLite state, edits files in place and runs the test command per mutant) [49]. Also universalmutator (regex or Comby rules plus TCE) [48]. **tree-sitter-fsharp** exists but still calls itself WIP [50]. Without types, F# inference gives a high compile-error rate. Contributing an F# grammar profile to mewt would be cheaper than building U3 |

**Recommendation:** U1. Make the *core* language-neutral from day one (the M5 host, a mutant-descriptor format, the report), with FCS as the first front end and IL (U2) as the second, mainly for evaluation. Treat "beyond .NET" as out of scope, since mewt already covers it. "Universal" then means "any .NET language through a shared host", which is the part no current tool does well for F#.

### Ideas for later (not mechanisms in their own right)

- **Diff-based runs:** mutate only changed lines, with at most one mutant per line, and suppress "arid" nodes. Surface survivors as code-review comments, as Google does [46].
- **Minimal and subsuming mutant sets:** cut redundant mutants [52]; higher-order mutants [53].
- **Scratch-copy builds:** the cargo-mutants design [51], a useful contrast to building in place.

## 6. Comparison

Scale: ✓ handles it, ~ partly or with work, ✗ breaks or isn't applicable. "Speed" is relative to Mutato (54 s on EdgeCases). The edge-case columns use category numbers from §4.

| Mechanism | Layer | Inference / UoM (1) | Patterns (2), CEs (4) | Option, unions, collections (5, 6) | Once per process (8) | Cross-assembly `inline` (12) | Layout (10) | Speed | PoC effort | Main risk | Language reach |
|---|---|---|---|---|---|---|---|---|---|---|---|
| M1 FCS schemata | Generate + apply | ✓ typed filter | ~ guards and arms; CE care | ✓ | ~ needs detection | ✓? hypothesis | ~ splicing | ≈ Mutato | 2–3 wk | FCS churn, F#-only effort | F# |
| M2 IL (Cecil) | Generate + apply | ✗ unrealistic mutants | ✗ decision-tree and state-machine junk | ✓ calls | ~ | ✓ per call site | ✓ n/a | ≈ (schemata) to 3–5× (per DLL) | 1 wk | Junk tail, dead track record | All .NET |
| M3 TCE / PDB mapping | Evaluate + report | ✓ | ✓ | ✓ | n/a | n/a | n/a | ms per method | 3–5 d | Low yield on real equivalents | All .NET |
| M4a Harmony | Apply | as M2 | as M2 | as M2 | ✗ | ✗ per caller | ✓ | Fastest in theory | 1 wk | JIT inlining, silent no-op | All .NET |
| M4b ReJIT | Apply | as M2 | as M2 | as M2 | ✗ | ✗ | ✓ | Fastest in theory | 3–4 wk | Native code, CLR fatal errors | All .NET |
| M4c Hot reload | Apply | — | — | — | ✗ | ✗ | — | — | Blocked | No F# deltas | C#/VB |
| M5 Warm MTP host | Deliver + run | n/a | n/a | n/a | ✓ via H3 fallback | n/a | n/a | Biggest lever on the per-mutant floor | 1 wk | Undocumented multi-request | All MTP frameworks |
| M6 Declared mutants | Generate (manual) | engine | engine | engine | engine | engine | engine | Few mutants | 2–4 d | Rot, adoption | Any |
| M7 AI | Generate + evaluate | ~ with type check | ~ | ✓ domain | n/a | n/a | needs splicer | API latency | 3–5 d | False "equivalent", privacy | Any |
| M8 Infection pruning | Evaluate | ✓ | ~ pure only | ~ | n/a | ✓ | n/a | Skips many runs | 1 wk | Soundness | As M1 |
| M9 U1/U2/U3 | Architecture | — | — | — | — | — | — | — | Design | Scope creep | — |

## 7. Ranked shortlist of PoCs

Each PoC lives in its own throwaway folder `poc/<name>/` and targets .NET 10, scored against the research repo's benchmark. "Done" means the criteria below are measured and written up, pass or fail.

### 0. `bench/EdgeCasesCSharp`: a C# benchmark and a Stryker.NET baseline (prerequisite)

- **Why:** C# is in scope early (decided 2026-12-07), and no "universal" claim can be measured on an F#-only benchmark. Unlike F#, C# already has a maintained tool, Stryker.NET 5.2.0, so its scorecard is the bar to beat.
- **Setup:** a C# solution (147 marked sites as built) using the same `//@` markers. It covers the C# counterparts of the F# categories:
  - operators, including checked arithmetic and string `+`
  - `switch` expressions and patterns
  - `const` values and attribute arguments
  - `async` and iterator state machines (`yield`)
  - nullable types and LINQ
  - loops
  - static constructors and `Lazy<T>`
  - records and object-oriented code
  - expression trees, the counterpart to quotations
  - `#if`
  - source generators
  - `[MethodImpl(AggressiveInlining)]` across assemblies (JIT inlining only; C# has no compile-time `inline`)

  It uses the same five-framework layout where frameworks exist (xUnit v3, NUnit, MSTest, TUnit, FsCheck or CsCheck), on MTP.
- **Tooling change:** `compare.fsx` currently scans only `.fs`/`.fsi` files. Adding `.cs` takes two lines. Copy the script into Instar rather than editing the finished research repo.
- **Done when:** the baseline passes, every marker is checked by hand, and a Stryker.NET 5.2.0 scorecard exists.
- **Status: done (2026-12-07).** See [bench/EdgeCasesCSharp/README.md](../bench/EdgeCasesCSharp/README.md).
  - **The benchmark:** 147 marked sites, 157 tests across five frameworks (xUnit v3, NUnit, MSTest, TUnit, CsCheck), all on MTP.
  - **Stryker.NET 5.2.0 baseline:** 0 wrong verdicts, 4 of 132 sites with no mutant, 2 unexpected mutants (on `case` labels). 63 s on the host.
  - **Gap:** Stryker can't mutate a library that tests reach only indirectly, except in solution mode.
  - **For PoC 1:** Stryker's *preview* MTP runner, which keeps the test host warm, gave identical correct `Arithmetic.cs` verdicts under all five C# frameworks. That's evidence the warm-host pattern works for C#; F# and Expecto remain the open question.
  - **For PoC 3:** the bar for C# is high. IL mutation has to come close to 0 wrong verdicts and 3% missed sites to justify not using Stryker for C#.
  - **Scoring script:** `tools/compare/compare.fsx` is now Instar's copy, extended for C#. It still scores the research repo's F# reports identically.

### 1. `poc/warm-host`: a warm in-process host for all five frameworks (M5)

- **Why first:** it de-risks the layer where every existing tool failed, it's language-neutral (the core of U1), and it doesn't depend on any generator.
- **Setup:** hand-instrument a copy of EdgeCases' `Arithmetic.fs`, `Init.fs` and `Loops.fs` with a C# switch helper that reads a memory-mapped file. Drive each test executable through MTP server mode. Fall back to process per mutant.
- **Hypothesis:** keeping the user's own MTP test process warm across mutants gives correct verdicts for Expecto, xUnit v3, NUnit, MSTest and FsCheck with no FSharp.Core mixing, at a per-mutant overhead under 100 ms.
- **Success criteria:**
  - `Arithmetic.fs` verdicts are identical and correct under all five test projects, plus Expecto in `EdgeCasesPaket`. Zero false survivors; the Stryker PR had 25.
  - `Init.fs` once-per-process mutants are detected and run in a fresh process, with all 4 sites correct.
  - `Loops.fs` infinite-loop mutants are killed by timeout, and the host restarts and continues.
  - The LoadTracer startup hook from the research repo shows exactly one FSharp.Core, from the test's bin folder, in every test process.
  - Measured per-mutant overhead: warm host vs process per mutant.
- **C# check:** the same host, unchanged, gives correct verdicts on a hand-instrumented C# file from PoC 0 under at least xUnit v3 and NUnit.
- **Kill criterion:** if repeated `runTests` is unreliable for any framework, record which one. Process per mutant then becomes the baseline and its cost is the number to beat.
- **Status: done (2026-12-07); every criterion met.** See [poc/warm-host/README.md](../poc/warm-host/README.md).
  - **Scope:** 12 test projects: F# under Expecto, xUnit v3, NUnit, MSTest and FsCheck; Paket under Expecto and NUnit; C# under xUnit v3, NUnit, MSTest, TUnit and CsCheck.
  - **Verdicts:** 0 false kills and 0 false survivors, warm and cold. `Arithmetic` verdicts are identical under every framework.
  - **Once-per-process:** detected (`lazy` and a module value) and run in a fresh process. Stack overflows and the infinite loop are handled by restarting the server.
  - **FSharp.Core:** exactly one copy, from the test bin folder, in all 102 traced F# processes.
  - **Overhead:** median per mutant is 2–46 ms warm against 154–572 ms cold.
  - **Kill criterion:** not triggered. Servers advertise `multiRequestSupport: false`, but sequential `runTests` requests work under every framework.
  - **Lesson:** `MtpServerProcess.ProcessId` is 0 after exit. Killing "pid 0" as a process tree sends `SIGSTOP` to the host's own process group, which caused an intermittent freeze. Keep the launched `Process` handle; never kill by an id that might be 0.

### 2. `poc/typed-schemata`: FCS-driven schemata generator (M1)

- **Hypothesis:** typed-tree site selection plus parenthesised text splicing compiles all EdgeCases projects in one in-place build with at most one rollback round. It mutates `inline` bodies so they're switchable in calling assemblies.
- **Setup:** mutators for arith, boundary, negate, logic, cond, string, modulefn, option and result. Load projects with Ionide.ProjInfo. Build in place via an injected MSBuild target. Run tests with the PoC 1 host if it's ready, otherwise process per mutant.
- **Success criteria:**
  - At least 80% of the sites that should get a mutant get one. Mutato reached 79%, Sabota 59%, the Stryker PR 31%.
  - No mutant at any `none` site.
  - Every `dropped` marker is dropped, by the type filter or by rollback, and no valid mutant on the same line is lost.
  - All 4 `Helpers.fs` inline sites are mutated and scored correctly (Mutato managed 1 of 4).
  - Zero wrong verdicts from `compare.fsx`.
  - Works in place on EdgeCases (central package management, `Directory.Build.props`, multi-targeting) and on EdgeCasesPaket.
  - The instrumented compile takes no more than 2× a plain build.
- **Status: done (2026-12-07); every criterion met.** See [poc/typed-schemata/README.md](../poc/typed-schemata/README.md).
  - **Site coverage:** 92% of sites (149 of 162). The misses are mutators the PoC didn't include: numeric literals, list operators, method calls.
  - **Verdicts:** 0 wrong verdicts on EdgeCases (215 correct plus 10 equivalent) and on EdgeCasesPaket. No mutant at a `none` site; every `dropped` marker honoured.
  - **Inline:** all 4 `Helpers.fs` inline sites are switchable in calling assemblies.
  - **Build:** one in-place build with a single rollback round, 1.1× a plain build. Project loading and type-checking add 2.4 s.
  - **Splicing:** operators become generated `inline` custom operators whose leading character keeps F#'s precedence, so operand text never moves.
  - **Traps found:**
    - `open Checked` shadows `+`, so a naive switch silently drops overflow checks.
    - `X.fsi` pairs with `X.fs` by path.
    - Coercion to `seq` happens only at direct function application.
    - A mutated public `inline` function fails in its callers' assemblies.

### 3. `poc/il-lab`: IL mutation, PDB mapping and TCE (M2 + M3)

- **Hypothesis A:** Cecil-level mutation with compiler-generated and hidden-sequence-point filtering reaches useful site coverage at a tolerable junk rate. If so, IL is a viable fallback front end for any .NET language.
- **Hypothesis B:** comparing compiled output finds duplicate and equivalent mutants cheaply on the CLR, where TCE hasn't been measured before.
- **Setup:** EdgeCases.Core and EdgeCases.Inline, plus one small C# file (about 10 sites) to check language neutrality. Per-mutant DLLs, run with process per mutant. Optional stretch: apply the same mutants with Harmony (M4a), and count how many are silently defeated by inlining.
- **Success criteria:**
  - Coverage of at least 70% of marked sites, scored by file, line and kind.
  - Junk at most 20%: mutants that map to no line, a hidden point or compiler-generated code.
  - A count of unrealistic mutants (unit-of-measure and `[<Literal>]` sites).
  - Report how many of the 10 `equiv` sites and how many duplicates IL-level and JIT-level comparison find, with **zero** false equivalents.
- **Decision rule:** if coverage reaches 70% and junk stays at or under 20%, keep IL as the U2 fallback; otherwise use it for evaluation only.
- **C# decision (now central):** score IL mutants on the PoC 0 C# benchmark against Stryker.NET's scorecard. If IL comes within about 10 points of Stryker's site coverage with no more wrong verdicts, C# support can come from IL plus the shared host. Otherwise Instar needs a Roslyn front end, or should hand C# to Stryker.NET and focus on F#.
- **Status: done (2026-12-07).** See [poc/il-lab/README.md](../poc/il-lab/README.md).
  - **Approach:** IL schemata, run through the PoC 1 warm host rather than per-mutant DLLs. A startup hook supplies the switch assembly.
  - **Coverage:** 82% of F# sites and 83% of C# sites.
  - **Junk:** 63% (F#) and 44% (C#) of raw candidates are filtered automatically. At most 15% and 5% of the kept mutants are junk.
  - **Unrealistic mutants:** 5 (units of measure, a literal pattern, `nameof`, list-pattern internals).
  - **TCE:**
    - **Design:** JIT-level TCE works on the release runtime. It needs the original and its clones in one process and one assembly, because addresses aren't stable across processes and `JitDisasmDiffable` hides them.
    - **Results:** it found 1 of the 20 marked `equiv` sites (`v + 0`), 9 duplicates and 5 dead C# branches, with **zero false equivalents**.
  - **Decision (F#):** keep IL as the U2 fallback. PoC 2's source schemata stay primary: 92% coverage and no wrong verdicts, against 82% and 5.
  - **C# check:** IL is 13.7 points below Stryker.NET, with 4 wrong verdicts against 0, so IL is ruled out as Instar's C# front end. Whether Instar does C# at all waits for PoC 4 and a synthesis across the PoCs. The options are a Roslyn front end on the PoC 1 host, building on Stryker.NET's reports, or F# only.
  - **Benchmark gaps found and fixed:**
    - `abs` removal survived.
    - A negation survived on symmetric test data.
    - A marker couldn't tell `First`→`Last` from `First`→`FirstOrDefault`; `compare.fsx` now has `kind(text)` keys.
    - The F# suites are now copied into `bench/`, like the C# one.

### 4. `poc/ai-judge`: LLM equivalence judge, mutant proposals and declared mutants (M7 + M6)

- **Hypothesis:** an LLM can separate equivalent survivors from real test gaps well enough to *rank* survivors, though not to hide them. LLM-proposed F# mutants, filtered by FCS type-checking, find gaps that rule-based operators miss.
- **Setup:**
  - Strip the `//@` markers.
  - Present the 17 survivor-type sites (10 equivalent, 7 planted gaps), each with its mutant and covering tests, three times each.
  - Ask for mutant proposals for 3–4 Core files.
  - Express the 7 planted gaps as declared `killed` mutants and run them as a CI-style gate.
  - Calls run through the headless Claude Code CLI (`claude -p`) on the user's existing login, not the API (decided 2026-12-07). That avoids separate API billing; the cost is about 70 calls against plan limits. The CLI flags used:
    - `--model` (compare Opus, Sonnet and Haiku), `--effort`
    - `--system-prompt` to replace the agent prompt with a plain judge prompt
    - `--json-schema` for structured verdicts
    - `--output-format json` for usage per call
    - `--no-session-persistence`
  - **Isolation:** the code is embedded in the prompt, and file tools are disabled (`--disallowed-tools`), each run in an empty scratch folder, so the judge can't open the marked originals. Neither this session nor subagents spawned from it can act as the judge, because they have seen the answers.
  - Record the CLI version alongside the results. Avoid `--bare`, which appears to skip OAuth login; confirm with one test call first.
  - Only synthetic benchmark code is sent. If Instar ever ships an AI feature, it should call the SDK (`Anthropic` 13.17.0 on NuGet) or let users plug in their own agent CLI.
- **Success criteria:**
  - Precision on "equivalent" of at least 0.9, with recall reported.
  - Verdicts stable across the 3 runs.
  - At least 70% of proposed mutants pass the FCS type check.
  - A hand-judged count of proposals that survive and are genuinely useful.
  - The declared-mutant gate fails on exactly the 7 planted gaps.
- **Status: done (2026-12-07).** See [poc/ai-judge/README.md](../poc/ai-judge/README.md).
  - **Judge:** 18 sites (the 11 marked `equiv` plus the 7 planted gaps), 90 isolated `claude -p` calls, $1.02.
    - Precision on "equivalent" was Opus 1.00, Sonnet 0.94 and Haiku 0.83, against a verified any-input ground truth.
    - No model ever called a planted gap equivalent, and the ranking AUC was about 1.0.
    - Haiku made one false "equivalent" at 0.97 confidence, so the judge must stay advisory.
  - **The judges found that 6 of the 11 `equiv` markers rely on unstated preconditions:** `lo ≤ hi`, sorted input, unique IDs, no signed zeros. Each counterexample was executed.
  - **Proposals:** 31 of 32 (97%) type-checked with FCS. The tests killed 25. Of the 6 survivors, 2 are new test gaps no rule-based mutator produced (circle area against circumference at `r = 2`, and a symmetric `countWhere` test).
  - **Gate:** a sidecar `declared.txt` runs only the declared mutants (18 of 231) through PoC 2 and PoC 1. It fails on exactly the 7 planted gaps and passes all 5 controls.

**Not shortlisted:**

- M4a, M4b and M4c: §5 explains why; M4a survives only as PoC 3's stretch goal.
- M8: valuable, but it needs PoC 2's engine first.
- M9: a design decision, not a PoC.

## 8. Package versions (NuGet, 2026-12-07)

| Package | Latest stable | Note |
|---|---|---|
| FSharp.Compiler.Service | 43.13.404 | Pins FSharp.Core 10.1.404 (.NET 10 band); 43.13.101 is the .NET 11 band (FSharp.Core 11.0.101) |
| FSharp.Core | 10.1.404 for .NET 10 | 11.0.101 is out (2026-11-10) for .NET 11 |
| Fantomas.Core | 8.1.3 | 9.0.0-alpha-002 prerelease |
| Ionide.ProjInfo (+ .FCS) | 0.76.0 | |
| Mono.Cecil | 0.11.6 | |
| Lib.Harmony | 2.4.3 | 3.0.0-rc.10 |
| MonoMod.RuntimeDetour | 25.3.6 | |
| Microsoft.CodeAnalysis.CSharp | 5.12.0 | |
| Microsoft.Testing.Platform | 2.5.3 | |
| ICSharpCode.Decompiler | 11.2.0.10050 | For showing IL mutants as source-like text |
| TreeSitter.DotNet | 1.3.0 | |
| Expecto / YoloDev.Expecto.TestSdk | 11.1.1 / 0.16.1 | Don't use the unlisted 1.0.0 (it targets Expecto 9) |
| Anthropic (C# SDK) | 13.17.0 | |

Local SDK: 10.0.401.

## 9. Open questions for you

1. Which PoCs to build. **All PoCs (0–4) done 2026-12-07. The synthesis is in [synthesis.md](synthesis.md).** Recommended order: 0 → 1 → 2 → 3, with 4 able to run at any time, since it's independent and cheap.
2. ~~Is C# in scope early?~~ **Yes** (2026-12-07), which adds PoC 0 and a C# decision to PoC 3.
3. ~~PoC 4 budget~~: it runs on `claude -p` with the user's existing login, not the paid API (2026-12-07).
4. ~~GitHub~~: done, private repo `nathanfox/instar` (2026-12-07).

## References

Research repo (private): [evaluation.md](../../fsharp-mutate-research/docs/evaluation.md), [results.md](../../fsharp-mutate-research/docs/results.md), [expecto-investigation.md](../../fsharp-mutate-research/docs/expecto-investigation.md), [edge-case-plan.md](../../fsharp-mutate-research/docs/edge-case-plan.md).

1. Untch, Offutt, Harrold. "Mutation analysis using mutant schemata." ISSTA 1993, pp. 139–148. https://doi.org/10.1145/154183.154265
2. Stryker.NET mutant schemata and rollback. https://stryker-mutator.io/docs/stryker-net/technical-reference/mutant-schemata/ (release 5.2.0, 2026-11-29: https://github.com/stryker-mutator/stryker-net/releases)
3. Stryker.NET `MutantControl.cs`. https://github.com/stryker-mutator/stryker-net/blob/master/src/Stryker.Core/Stryker.Core/InjectedHelpers/MutantControl.cs
4. Stryker.NET MTP runner: persistent server connection per assembly, mutant id through a memory-mapped file (read 2026-12-07). https://github.com/stryker-mutator/stryker-net/blob/master/src/Stryker.TestRunner.MicrosoftTestPlatform/MicrosoftTestingPlatformRunner.cs
5. Stryker.NET configuration (`coverage-analysis: perTest`). https://stryker-mutator.io/docs/stryker-net/configuration/
6. Stryker4s mutation switching. https://stryker-mutator.io/blog/mutation-switching/
7. mutaml (OCaml). https://github.com/jmid/mutaml
8. PIT FAQ (class redefinition, static initialisers). https://pitest.org/faq/ and https://github.com/hcoles/pitest
9. Mull: how it works. https://mull.readthedocs.io/en/latest/HowMullWorks.html and https://github.com/mull-project/mull
10. FCS typed tree docs. https://fsharp.github.io/fsharp-compiler-docs/fcs/typedtree.html
11. Fantomas: generating code. https://fsprojects.github.io/fantomas/docs/end-users/GeneratingCode.html
12. Papadakis, Jia, Harman, Le Traon. "Trivial Compiler Equivalence…" ICSE 2015. https://doi.org/10.1109/ICSE.2015.103, PDF: https://orbilu.uni.lu/bitstream/10993/20289/1/ICSE15.pdf
13. Kintis et al. "Detecting Trivial Mutant Equivalences via Compiler Optimisations." IEEE TSE 44(4), 2018. https://orbilu.uni.lu/bitstream/10993/31623/1/07882714.pdf
14. Faultify docs. https://faultify.github.io/Faultify/print.html
15. Mono.Cecil (portable PDB support). https://github.com/jbevain/cecil
16. F# debug emit. https://github.com/dotnet/fsharp/blob/main/docs/debug-emit.md
17. Harmony repo, inlining edge cases, v3 hosting. https://github.com/pardeike/Harmony, https://harmony.pardeike.net/articles/patching-edgecases.html, https://harmony.pardeike.net/v3/articles/hosting.html
18. MonoMod. https://github.com/MonoMod/MonoMod
19. `RequestReJIT` and `RequestReJITWithInliners`. https://learn.microsoft.com/en-us/dotnet/framework/unmanaged-api/profiling/icorprofilerinfo4-requestrejit-method, https://learn.microsoft.com/en-us/dotnet/core/unmanaged-api/profiling/icorprofilerinfo10-requestrejitwithinliners-method
20. dd-trace-dotnet `rejit_handler.cpp`. https://github.com/DataDog/dd-trace-dotnet/blob/master/tracer/src/Datadog.Tracer.Native/rejit_handler.cpp
21. OpenTelemetry .NET auto-instrumentation. https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation
22. Startup hooks design doc and trimming options. https://github.com/dotnet/runtime/blob/main/docs/design/features/host-startup-hook.md, https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/trimming-options
23. `MetadataUpdater.ApplyUpdate`. https://learn.microsoft.com/en-us/dotnet/api/system.reflection.metadata.metadataupdater.applyupdate
24. F# hot reload: issue #11636 and PR #19941. Passenger proposal #2649. https://github.com/dotnet/fsharp/issues/11636, https://github.com/dotnet/fsharp/pull/19941, https://github.com/Zaneris/passenger/issues/2649
25. MTP server-mode protocol. https://github.com/microsoft/testfx/blob/main/docs/mstest-runner-protocol/001-protocol-intro.md
26. MTP extensions architecture. https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-architecture-extensions
27. YoloDev.Expecto.TestSdk releases (MTP through VSTestBridge). https://github.com/YoloDev/YoloDev.Expecto.TestSdk/releases
28. ReadyToRun overview and tiered compilation. https://github.com/dotnet/runtime/blob/main/docs/design/coreclr/botr/readytorun-overview.md, https://github.com/dotnet/runtime/blob/main/docs/design/features/tiered-compilation.md
29. mutannot. https://github.com/svenvanheugten/mutannot
30. FsBreaks. https://github.com/OnurGumus/FsBreaks
31. Stryker disable comments. https://stryker-mutator.io/docs/stryker-js/disable-mutants/, https://stryker-mutator.io/docs/stryker-net/ignore-mutations/
32. PIT advanced options (`@DoNotMutate`). Taken from a search result; the page wasn't opened. https://pitest.org/quickstart/advanced
33. Keles. "A Declarative Framework for Hand-Crafted Mutation Analysis and Management." arXiv 2603.07065, 2026. https://arxiv.org/abs/2603.07065
34. Shi et al. "Etna." ICFP 2023. https://doi.org/10.1145/3607860
35. Foster et al. "Mutation-Guided LLM-based Test Generation at Meta." FSE Companion 2025. https://arxiv.org/abs/2501.12862
36. Tip, Bell, Schäfer. "LLMorpheus." IEEE TSE 2025. https://arxiv.org/abs/2404.09952
37. Wang et al. "A Comprehensive Study on Large Language Models for Mutation Testing." arXiv 2406.09843 v5, 2026. https://arxiv.org/abs/2406.09843
38. Tian et al. "Large Language Models for Equivalent Mutant Detection: How Far Are We?" ISSTA 2024. https://arxiv.org/abs/2408.01760
39. Dakhel et al. "Effective test generation using pre-trained LLMs and mutation testing" (MuTAP). IST 171, 2024. https://arxiv.org/abs/2308.16557
40. Mutahunter. https://github.com/codeintegrity-ai/mutahunter
41. Mutato agents and MCP docs. https://mutato.dev/docs/agents
42. Howden. "Weak Mutation Testing and Completeness of Test Sets." IEEE TSE SE-8(4), 1982. https://doi.org/10.1109/TSE.1982.235571
43. Just, Ernst, Fraser. "Efficient mutation analysis by propagating and partitioning infected execution states." ISSTA 2014. https://doi.org/10.1145/2610384.2610388
44. Tokumoto et al. "MuVM." ICST 2016. https://doi.org/10.1109/ICST.2016.18
45. Wang et al. "Faster mutation analysis via equivalence modulo states" (AccMut). ISSTA 2017. https://arxiv.org/abs/1702.06689
46. Google: Petrović & Ivanković, "State of Mutation Testing at Google", ICSE-SEIP 2018 (https://doi.org/10.1145/3183519.3183521); "Practical Mutation Testing at Scale", IEEE TSE 2021 (https://arxiv.org/abs/2102.11378); "Does Mutation Testing Improve Testing Practices?", ICSE 2021 (https://arxiv.org/abs/2103.07189). Ideas for later: diff-based mutation, one mutant per line, arid-node suppression, survivors as code-review findings.
47. mutation-testing-elements report schema. https://github.com/stryker-mutator/mutation-testing-elements/tree/master/packages/report-schema
48. universalmutator (Groce et al., ICSE 2018 demo, https://doi.org/10.1145/3183440.3183485). https://github.com/agroce/universalmutator
49. Trail of Bits, mewt and MuTON. https://github.com/trailofbits/mewt, https://blog.trailofbits.com/2026/04/01/mutation-testing-for-the-agentic-era/
50. tree-sitter-fsharp. https://github.com/ionide/tree-sitter-fsharp
51. cargo-mutants design. https://github.com/sourcefrog/cargo-mutants/blob/main/DESIGN.md
52. Ammann, Delamaro, Offutt. "Establishing Theoretical Minimal Sets of Mutants." ICST 2014. https://researchr.org/publication/AmmannDO14
53. Jia & Harman. "Higher Order Mutation Testing." IST 51(10), 2009.
54. PIT to mutation-testing-elements plugin. https://github.com/Wmaarts/pitest-mutation-testing-elements-plugin
55. Pose (https://github.com/tonerdo/pose); Microsoft Fakes on MTP (https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-extensions-fakes)
56. Denisov & Pankevich. "Mull It Over: Mutation Testing Based on LLVM." ICSTW 2018. https://doi.org/10.1109/ICSTW.2018.00024
