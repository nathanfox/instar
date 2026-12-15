# Spikes

Short experiments that settle a question before product code depends on the answer. Like `poc/`, each is kept as
the record behind a decision and isn't changed afterwards. The empty `Directory.Build.props` and
`Directory.Packages.props` here keep the root build settings out.

| Spike | Question | Answer | Recorded in |
|---|---|---|---|
| [`fcs-43.14/`](fcs-43.14/) | Does FSharp.Compiler.Service 43.14.102 work with Ionide.ProjInfo 0.76.0, whose FCS adapter was built against 43.13.404? Does it find the same mutation sites? | Yes, and yes: the PoC 2 generator's unchanged source, built against 43.14.102, loads and type-checks the benchmark and all four acceptance repositories with no errors, and generates byte-identical output (7,206 mutants) | [M1, T1](../docs/milestones/m1-fsharp-engine.md#progress) |
| [`build-isolation/`](build-isolation/) | Can the instrumented build write all its output to `<repo>/.instar/build` instead of the user's `bin/` and `obj/`? | Yes, on all six targets, with `-p:ArtifactsPath` on restore, project loading and build; test assemblies found through MSBuild (per framework when `<TargetFrameworks>` is used). See its `results.md` for four rules the product must follow | [M1, T2](../docs/milestones/m1-fsharp-engine.md#progress) |
| [`test-groups/`](test-groups/) | Can each framework's tests be grouped (class, fixture, Expecto list) from Microsoft.Testing.Platform's server mode, and can a fresh server run one group? | Yes: discovery reports `location.type` for every test in all five benchmark frameworks and three acceptance test projects; a group run alone in a new server gave exactly its results (Expecto selected by display name); a launch takes about 100 ms. See its `results.md` | [M2, T3](../docs/milestones/m2-cost-control.md#progress) |
| [`result-streaming/`](result-streaming/) | Does each framework report a test's result as it finishes through server mode, so a hung run can be told by its silence? | Yes, all five: results arrive in batches about 0.2 s after the test finishes, and a test still running is reported as `in-progress`, so a hang names its test. See its `results.md` | [M2, T4](../docs/milestones/m2-cost-control.md#progress) |
