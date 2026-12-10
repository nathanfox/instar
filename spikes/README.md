# Spikes

Short experiments that settle a question before product code depends on the answer. Like `poc/`, each is kept as
the record behind a decision and isn't changed afterwards. The empty `Directory.Build.props` and
`Directory.Packages.props` here keep the root build settings out.

| Spike | Question | Answer | Recorded in |
|---|---|---|---|
| [`fcs-43.14/`](fcs-43.14/) | Does FSharp.Compiler.Service 43.14.102 work with Ionide.ProjInfo 0.76.0, whose FCS adapter was built against 43.13.404? Does it find the same mutation sites? | Yes, and yes: the PoC 2 generator's unchanged source, built against 43.14.102, loads and type-checks the benchmark and all four acceptance repositories with no errors, and generates byte-identical output (7,206 mutants) | [M1, T1](../docs/milestones/m1-fsharp-engine.md#progress) |
