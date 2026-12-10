# T2 spike results: redirected build output

- **Date:** 2026-12-10
- **Platform:** macOS arm64, .NET SDK 10.0.401
- **Command:** `spikes/build-isolation/run.sh <target>` for each target
- **What it does:** restore with `-p:ArtifactsPath=<repo>/.instar/build`, load and generate with the T1 spike generator
  (FCS 43.14.102, `ArtifactsPath` passed through the environment), build the test projects instrumented with the same
  property, and find each test assembly by asking MSBuild for `TargetPath`. Each must be under `.instar/build` with
  `Instar.MutantControl.dll` beside it. A snapshot of the whole repository outside `.instar/` (every folder, and every
  file's size and modification time, ignored files included) and `git status` are compared before and after Instar's
  steps. Then each test assembly runs once with no mutant active.

| Target | Mutants | Rollback rounds | Instrumented build | Tests passing (no mutant active) | Repository outside `.instar/` after Instar's steps | `git status` |
|---|---|---|---|---|---|---|
| EdgeCases | 231 | 1 (the `+` in `addGeneric`, as in PoC 2) | 8 s | 5 projects: 31, 10, 25, 31, 49 tests | 1,111 entries, none changed | unchanged |
| EdgeCasesPaket | 5 | 0 | 3 s | 2 projects: 4, 4 | 533 entries, none changed | unchanged |
| Argu | 559 | 0 | 4 s | 141 | 247 entries, none changed | unchanged |
| FsToolkit | 609 | 0 | 18 s | 2,293, 2, 456 | 1,306 entries, none changed | unchanged |
| FSharpx.Collections | 3,602 | 0 | 17 s | 1,007, 1,286 | 6,251 entries, none changed | unchanged |
| FSharpLint | 2,200 | 0 | 9 s | 1,027, 29, 14 | 1,370 entries, none changed | unchanged |

Test counts match the trial's. An earlier run of the same spike, checking only files under `bin/` and `obj/`, gave
the same results; a code review then asked for the stricter whole-tree check and the location check on the test
assemblies, and this table is from the rerun with both.

## Findings

1. **`ArtifactsPath` alone is enough.** As a global property it turns on artifacts output and moves `bin`, `obj` and
   the restore output (`project.assets.json`) under it. Paket's restore integration (EdgeCasesPaket, FSharpx) follows
   it too.
2. **Restore and project loading must use it as well.** The generator's design-time build reads `project.assets.json`,
   so the order is: restore into the artifacts folder, load with the same `ArtifactsPath`, then build.
3. **A project with `<TargetFrameworks>`, even listing one framework, has no `TargetPath`** in its outer evaluation
   (all of FsToolkit's test projects). Ask again with `-p:TargetFramework=<tfm>` for each framework; the output then
   sits in a per-framework folder (`debug_net10.0/`).
4. **Artifacts folders are keyed by project name** (`bin/<ProjectName>/debug/`), not by path. Two projects with the
   same name in different folders would collide. None of the six targets has that, but the product must detect it.
5. **A test suite can change files on its own.** FSharpLint's FunctionalTest lints two fixture projects from source,
   which rewrites `ILLink.Substitutions.xml` in their `obj/`. Running that test assembly alone does the same, as would
   plain `dotnet test`. The script therefore checks Instar's steps for isolation, and reports test side effects
   separately.
6. **Open: FSharpLint needed no rollback round here; the trial needed one** (FS3569, a `[<TailCall>]` function). Here
   FS3569 stays a warning. FSharpLint makes warnings errors only when `Configuration` isn't `Debug`, and both builds
   asked for `Debug`. The trial built through a generated solution file, this spike project by project. That
   difference is the likely cause, unconfirmed. M1 T6 settles how the product invokes the build, and must explain it.
