# Instar

An *instar* is each stage between an insect's moults: the same creature in a changed form. Here, each mutant is an instar of your code.

A side project exploring mechanisms for a mutation testing framework: F# first, ideally
"universal" across .NET languages and possibly beyond.

Status: building v0.1. M0, the foundations, M1, the F# engine as a product, M2, cost control, and M6, new mutators, are
done; M4, AI survivor ranking, is next ([milestones](docs/milestones/)). The proofs of concept are in `poc/<name>/`, their synthesis in
[docs/synthesis.md](docs/synthesis.md), and the product plan in [docs/product-plan.md](docs/product-plan.md). The
original ideas are in [docs/brainstorm.md](docs/brainstorm.md).

## Using it

Instar isn't on NuGet yet. Build and install it from a clone (it needs the .NET 10 SDK):

```sh
dotnet pack Instar.slnx -c Release -o ./feed
dotnet tool install --global Instar --add-source ./feed --prerelease
```

Then, in the folder of a solution with F# projects and their tests:

```sh
instar run
```

**What it needs:** one solution file (`.sln` or `.slnx`) in the folder; test projects on
[Microsoft.Testing.Platform](https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-intro) (the
default for new .NET 10 test projects); and tests that pass. Instar builds everything in its own folder, `.instar/`,
and leaves your `bin/`, `obj/` and source files alone. So tests that look for a build output at its usual path
(such as `bin/Debug/<framework>/`, for example to start a console app the solution builds) don't find it under Instar
and fail with no mutant active; the error names the failing tests it can find in their output, and `instar.log` keeps the
end of that output.

**What it mutates:** by default, the code you changed: every mutant whose top-level function, member or value overlaps
a line changed since your branch left the base branch (`origin/HEAD`, else `main`, `master`, `origin/main` or
`origin/master`), with staged,
unstaged and new files included. `--since <ref>` measures from another ref; `--full` mutates everything, as a
scheduled CI run would. It needs a git repository: outside one, pass `--full`. In CI, fetch the history
(`actions/checkout`'s `fetch-depth: 0`) so the merge base can be found. The score then covers the changed code only.

**What it does:** it finds the test projects and the F# projects they reach, builds them once with every mutant
compiled in behind a runtime switch (mutants that don't compile are rolled back), and runs each mutant with only the
tests that reach it, in a test process kept warm between mutants. Then it prints a summary:

```text
File                                  Score  Killed  Timeout  Survived  No cov.  Errors  Ignored
----------------------------------  -------  ------  -------  --------  -------  ------  -------
src/EdgeCases.Core/Arithmetic.fs     81.82%       9        0         2        0       0        0
...
All files                            91.56%     205        1        17        2       6        0

Mutation score: 91.56% (206 of 225 detected), at or above the high threshold, 80%.

Survived (17):
  src/EdgeCases.Core/Arithmetic.fs:14:10  Comparison: `<` -> `<=`
  ...
```

and writes `.instar/runs/<time>/` with `mutation-report.html` (opens offline), `mutation-report.json` (the
[mutation-testing report schema](https://github.com/stryker-mutator/mutation-testing-elements), as Stryker writes)
and `instar.log`.

**How long will it take?** `instar estimate` says, for all the code, the code you changed and each project, and which
functions would take most of the time. It builds the projects, maps which tests reach what, and runs mutants only until
it can tell: usually half a minute to two minutes of them, and up to 5% of a long run's time. On a large suite most of its time is
the mapping, which the run needs too. The figure comes with a
range, as what decides a run's time is how many mutants hang. `instar run` makes the same estimate from its first mutants
and then says how much time is left; its report lists where the time went.

```text
Estimate, with at most 8 test processes running tests at once:
  --full                                                             1 h 27 min (1 h 8 min to 1 h 47 min), 1978 mutants reached by tests
  --full --project src/FSharpLint.Console/FSharpLint.Console.fsproj  7.6 min (6.0 min to 9.2 min), 58 mutants
  --full --project src/FSharpLint.Core/FSharpLint.Core.fsproj        1 h 27 min (1 h 8 min to 1 h 46 min), 1920 mutants
```

**A time budget:** `--budget 20m` ends a run on time, builds included. The changed code's mutants go first when all the
code is mutated, then the cheapest, so most of the verdicts come early; what's left is mostly the mutants that need a
process of their own or most of a suite's tests. They're reported as not run, never as survivors, and the score is said
to be partial. The builds and the coverage run are finished whatever the budget, as nothing is known without them.

**Options** (`instar run --help` lists them): `--full` and `--since <ref>` set the scope (above); `--project <glob>`
and `--tests <glob>` choose the projects to mutate and the test projects (repeatable); `--mutate <glob>` chooses
projects (`.fsproj`) or source files, such as `src/Parser/**` (repeatable); `--target-framework` picks the framework
for multi-targeted projects; `--configuration <name>` picks the build configuration (below); `--parallel <n>` caps
the test processes running at once (default: half the logical
processors; test projects run side by side, and a project's mutants spread across several test processes, as many
as fit in 80% of the memory available when the run starts, each counted at its coverage run's peak plus a quarter; a
test process the kernel kills while others run, out of memory most likely, runs again alone);
`--sample <n>` and `--seed` run a random sample; `--output` moves `.instar`; `--config`
names the configuration file; `--verbose` shows more.

**Configuration:** `instar.json` in the folder, with the same settings plus mutators, thresholds, `exclude` (source
files never to mutate, such as generated code) and `serialTests` (test projects whose tests write the same files,
ports or folders, so each runs in one test process at a time). Instar writes its JSON Schema to `.instar/instar.schema.json`
for editors:

```json
{
  "$schema": ".instar/instar.schema.json",
  "mutate": [ "src/Core/*.fsproj" ],
  "exclude": [ "**/Generated/**" ],
  "since": "develop",
  "configuration": "Release",
  "mutators": { "String": false },
  "thresholds": { "high": 80, "low": 60, "break": 50 },
  "timeouts": { "baselineSeconds": 600, "extraSeconds": 30 }
}
```

**Mutators:** sixteen, all on by default; `"mutators": { "<name>": false }` switches one off, and the report names each
mutant's (`mutatorName`). Arithmetic, Bitwise, Comparison and Equality change operators, also where an operator is passed
as a value (`List.fold (+) 0 xs`, `List.filter ((<) 0)`); Boolean, Conditional and Logical change conditions;
ModuleFunction swaps `List`, `Seq` and `Array` functions (`min` and `max`, `head` and `last`); Option and Result swap
cases; String empties a string literal or fills an empty one. Added in M6:

- **Numeric:** a numeric literal where a value goes, increased by one (`0` to `1`, `1.5` to `2.5`, `1<m>` to `2<m>`), but
  not an operand of an operator Arithmetic, Comparison or Bitwise already changes, nor a pattern, an attribute or a
  `[<Literal>]`.
- **Empty:** `string x` to `""`, and a list, array, sequence or string returned from a match arm or branch to the empty
  value of its type.
- **List:** `a @ b` to `a` and to `b`, and `h :: t` to `t`.
- **Format:** a format string's or an interpolated string's text removed, its placeholders kept in order (`"one: %d"` to
  `"%d"`, `$"n: {x}"` to `$"{x}"`).
- **StringMethod:** `System.String` methods swapped (`ToUpper` and `ToLower`, `TrimStart` and `TrimEnd`, `StartsWith`
  and `EndsWith`, `PadLeft` and `PadRight`, `IndexOf` and `LastIndexOf`) where the other has the same parameters, case
  and trim calls removed (`s.Trim()` to `s`), and a String method's `StringComparison` and `StringSplitOptions` arguments
  swapped. Of the new mutators it makes the most equivalent mutants (4 of 10 survivors audited on the acceptance
  repositories): a trim of text with no spaces changes nothing.

**Build configuration:** Debug by default, as for `dotnet test`. `--configuration Release` (or `"configuration"` in
`instar.json`) mutates and tests what you ship instead. The compiler can turn the same source into different code in
each, above all in libraries with much `inline` code, so a mutant can get another verdict. The report records the
configuration and the SDK: compare verdicts only between runs that share both. Name the projects' configuration, not one
your solution maps to it. Where that configuration turns warnings into errors, a mutant that causes a warning doesn't
compile, and is left out of the score like any other compile error.

**Timeouts:** a mutant that makes the tests hang is a Timeout, which counts as detected. Its run is stopped at its time
limit (at most 3 times the expected time plus `extraSeconds`), or earlier, once no test has started or finished for 5
times the slowest test's time plus a third of `extraSeconds`. Raise `extraSeconds` if healthy mutants time out on a busy
machine.

**Stopping a run:** Ctrl+C stops the tests and writes the reports with the verdicts so far; a second one, a second or more
later, exits at once without a report. Mutants that weren't run are listed as not run (`Pending` in the report) and left
out of the score, which is then said to be partial. With several test projects a partial score leans high: one project
can detect a mutant, but only all those that reach it together can call it a survivor. So for `thresholds.break`, the
mutants that have survived so far count as survivors, and the console says what that makes the score.

**A test project that can't give verdicts** (its tests fail with no mutant active, say) doesn't stop the others. Their
verdicts are reported, and the mutants it may reach count only if other tests detect them. The run exits with 4.

**Tests that change files:** a test that's cut off, as when a mutant crashes it, can leave behind a file it would have
deleted. If the tests then fail with no mutant active, Instar moves the files added since that test's run began into
`.instar/runs/<time>/work/<test project>/left-by-tests/` and tries again. If they still fail, because an existing file
was changed, say, that test project stops there and its other mutants are reported as not run. Instar never changes your
existing files back.

**Exit codes:** 0 done (or nothing changed to mutate); 1 the score is below `thresholds.break` (in a partial report,
mutants that have survived so far count as survivors); 2 the command line or configuration is invalid, or the run needs
`--full` (no git repository, or no base branch to compare with); 4 the run can't produce verdicts (no solution, a build
that fails even after rollback, tests failing without mutants, NUnit 3), or one of several test projects can't, with the
reason and the log's path; 130 interrupted.

**Test frameworks:** xUnit v3, NUnit 4, MSTest, Expecto (YoloDev's adapter with MTP) and FsCheck through them, all on
Microsoft.Testing.Platform. NUnit 3 is refused (its runner can't serve a warm process); VSTest-only projects aren't
supported yet.

**Not yet:** a full run of a large suite still takes one to two and a half hours on a 16-vCPU machine (FSharpLint's
2,895 mutants 138 min, FSharpx.Collections' 4,396 93 min): `instar estimate` says beforehand, and `--budget` and Ctrl+C keep the verdicts
so far. No AI survivor ranking yet (M4), for Instar's survivors and those in Stryker.NET's reports for C#.

## Licence

[MIT](LICENSE). Contributions are accepted under the
[Developer Certificate of Origin](https://developercertificate.org/): sign off each commit (`git commit -s`).
See [CONTRIBUTING.md](CONTRIBUTING.md) for building, testing and conventions.
