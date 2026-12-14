# Test groups in server mode: results

- **Date:** 2026-12-13
- **Question:** for M2 decision D2 (per-group coverage), can each framework's tests be grouped by class, fixture or
  Expecto list from what Microsoft.Testing.Platform's server mode reports, and can a fresh server run one group?
- **Run:** `dotnet run --project spikes/test-groups -- <test assemblies>`, on the benchmark's five test projects and
  on three acceptance test projects, built plainly (SDK 10.0.405, macOS arm64)

## Answer

Yes, for every framework tried. Discovery (`DiscoverTestsAsync`) reports `location.type` (with `location.namespace`
when the framework sets one) for every test: the class or fixture for xUnit v3, NUnit, MSTest and FsCheck, and the
test list's path for Expecto (YoloDev's adapter: `All Tests.Req Tests.requireTrue Tests`, so nested lists are separate
groups). No framework reports a parent node. A group run alone in a new server process gave exactly the group's
results, all passing. Expecto's tests are selected by display name (their uids select nothing, as the warm host already
handles); the others by uid. Launching a server took about 100 ms.

| Test project | Framework | Tests | Groups by `location.type` | Largest | Fresh run of one group |
|---|---|---|---|---|---|
| EdgeCases.Tests.Expecto | Expecto | 31 | 4 | 10 | 5 tests by display name, all passed; launch 103 ms, run 125 ms |
| EdgeCases.Tests.FsCheck | FsCheck (xUnit v3) | 10 | 2 | 7 | 3 by uid, all passed; 112 ms, 210 ms |
| EdgeCases.Tests.MSTest | MSTest | 25 | 5 | 11 | 3 by uid, all passed; 113 ms, 83 ms |
| EdgeCases.Tests.NUnit | NUnit 4 | 31 | 5 | 11 | 4 by uid, all passed; 107 ms, 178 ms |
| EdgeCases.Tests.XunitV3 | xUnit v3 | 49 | 4 | 17 | 7 by uid, all passed; 111 ms, 149 ms |
| Argu.Tests | xUnit v3 | 141 | 12 | 88 | 3 by uid, all passed; 97 ms, 230 ms |
| FSharpLint.Core.Tests | NUnit 5 | 1,027 | 125 | 70 | 3 by uid, all passed; 107 ms, 1,115 ms |
| FsToolkit.ErrorHandling.Tests | Expecto | 2,293 | 483 | 39 | 3 by display name, all passed; 106 ms, 335 ms |

## For T3

- Group by `location.namespace` and `location.type`; a test without them is a group of its own.
- Argu's groups are coarse (88 of its 141 tests in one class), so per-test coverage (D2's option A) suits it: 141
  launches of about 100 ms. FSharpLint's Core.Tests suits groups: 125 against 1,027.
- **Found while planning T3:** Argu builds its `lazy` values inside functions (`preComputeUnionArgInfo`) but caches
  the result in a `static let` of `ArgumentParser<'Template>`, so a `lazy` that's per-instance in the source is still
  computed once per process per template type. A per-instance `lazy` can't be trusted to run again for each test: T3
  runs such mutants warm first and moves them to a fresh server when their site didn't run.
