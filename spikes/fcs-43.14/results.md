# T1 spike results: FCS 43.14.102

- **Date:** 2026-12-10
- **Platform:** macOS arm64, .NET SDK 10.0.401
- **Old:** the PoC 2 generator as recorded: FSharp.Compiler.Service 43.13.404, FSharp.Core 10.1.404
- **New:** the same source built by this spike: FSharp.Compiler.Service 43.14.102, FSharp.Core 11.0.102
- **Both:** Ionide.ProjInfo and Ionide.ProjInfo.FCS 0.76.0 (versions checked in the loaded DLLs)
- **Command:** `spikes/fcs-43.14/run.sh`

The new build compiled with no warnings: no FCS API the generator uses changed.

| Target | Projects type-checked (errors) | Mutants, old | Mutants, new | Output |
|---|---|---|---|---|
| edgecases | 4 (0) | 231 | 231 | identical |
| edgecasespaket | 1 (0) | 5 | 5 | identical |
| argu | 1 (0) | 559 | 559 | identical |
| fstoolkit | 3 (0) | 609 | 609 | identical |
| fsharpx | 2 (0) | 3602 | 3602 | identical |
| fsharplint | 2 (0) | 2200 | 2200 | identical |

"Identical" means every generated file (instrumented sources, the operator modules, the per-project `.targets`
glue) is byte-identical once each output folder's own path is normalized. So FCS 43.14.102 with the 0.76.0 adapter
loads and type-checks every target, and finds and renders exactly the same mutants as the PoC did.

Not covered here: compiling the generated code (M1 T6 and T10) and SDK 11's MSBuild (T10).
