# Tiny

The smallest F# solution `instar run` can test: one library, one xunit.v3 test project, a few mutants and survivors.
M4 T4's process tests (`tests/Instar.Cli.Tests/ConsentProcessTests.fs`) copy it to a temporary folder, with the
repository's `global.json`, and run `instar run --rank` on the copy with a fake `claude` first on PATH.
