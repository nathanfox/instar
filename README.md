# Instar

Instar is a mutation testing tool for F#. It makes small changes to your code, such as `<` to `<=`, and runs your
tests against each one. A change that no test notices is a *surviving mutant*: it shows code your tests run but don't
check. For C#, use [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/); Instar can [rank both
tools' survivors](#ranking-survivors-with-ai) in one list.

An *instar* is each stage between an insect's molts: the same creature in a changed form. Here, each mutant is an
instar of your code.

**Status:** v0.1.0 is being prepared, and nothing is published yet. [CHANGELOG.md](CHANGELOG.md) has what's in it and
its known limits.

**Documentation:** this page is the guide. The details are in:
- [docs/configuration.md](docs/configuration.md): every setting of `instar.json`;
- [docs/testing-platform.md](docs/testing-platform.md): moving test projects to Microsoft.Testing.Platform;
- [docs/mutators.md](docs/mutators.md): every change Instar makes, and how that compares with other tools;
- [docs/ranking-json.md](docs/ranking-json.md): the format of a ranking's `ranking.json`.

How Instar is built and why is in the [product plan](docs/product-plan.md), its [milestones](docs/milestones/) and the
[research](docs/synthesis.md) before them.

## Using it

Instar isn't on NuGet yet. Build and install it from a clone (it needs the .NET 10 SDK):

```sh
git clone https://github.com/nathanfox/instar.git
cd instar
dotnet pack Instar.slnx -c Release -o ./feed
dotnet tool install --global Instar --add-source ./feed --prerelease
```

Then, in the folder of a solution with F# projects and their tests:

```sh
instar run          # on a branch: the code you changed
instar run --full   # everything, as on a first try
```

If it can't run there, `instar doctor` says why, and what to do about it ([below](#checking-a-repository)).

**What it needs:** one solution file (`.sln` or `.slnx`) in the folder; test projects on
[Microsoft.Testing.Platform](https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-intro) ([how
to move them](docs/testing-platform.md)); and tests that pass. Instar builds everything in its own folder,
`.instar/`, and leaves your `bin/`, `obj/` and source files alone. So tests that look for a build output at its usual
path (such as `bin/Debug/<framework>/`, for example to start a console app the solution builds) don't find it under
Instar and fail with no mutant active; the error names the failing tests it can find in their output, and
`instar.log` keeps the end of that output.

**Supported platforms:**
- **Systems:** Linux, Windows and macOS. Every change to the code is tested on all three: Linux and Windows on x64, macOS on Apple
  silicon.
- **.NET SDK:** 10 or 11. The same changes are tested with SDK 10 on the three systems and with SDK 11 on Linux.
- **Test frameworks,** all on Microsoft.Testing.Platform: xUnit v3; NUnit 4 or later, with NUnit3TestAdapter 6 or
  later; MSTest; Expecto, with YoloDev.Expecto.TestSdk 0.16; and FsCheck through any of them. NUnit 3 is refused, as
  its runner can't serve a warm process. Projects for VSTest only aren't supported: a run names those it leaves out,
  and `instar doctor` gives the steps to move them.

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

**Reading the report:** open `mutation-report.html`, pick a file, and each mutant is shown in the code, with the
change, its status and the tests that reach it. The table's columns are the statuses:

| Column | What it means | In the score |
|---|---|---|
| Killed | A test failed with the mutant in place, as it should | Detected |
| Timeout | The tests hung with it, which also counts as noticing it | Detected |
| Survived | Tests ran the mutant, and all passed | Not detected |
| No cov. | No test reaches the code | Not detected |
| Errors | The mutant didn't compile, or crashed the test process | Left out |
| Ignored | No verdict that can be trusted; the report says why | Left out |

The score is the detected mutants out of the detected and not detected. Start with the survivors: each is either a
missing check, so add a test that fails with the change in place, or a change that makes no difference (an
*equivalent* mutant), which no test can catch. So 100% is rarely the goal. `instar rank` [helps tell them
apart](#ranking-survivors-with-ai). Mutants without coverage need a test that runs the code first.

**How long will it take?** `instar estimate` says, for all the code, the code you changed and each project, and which
functions would take most of the time. It builds the projects, maps which tests reach what, and runs mutants only
until it can tell: usually half a minute to two minutes of them, and up to 5% of a long run's time. On a large suite
most of its time is the mapping, which the run needs too. The figure comes with a range, as what decides a run's time
is how many mutants hang. `instar run` makes the same estimate from its first mutants and then says how much time is
left; its report lists where the time went.

```text
Estimate, with at most 8 test processes running tests at once:
  --full                                                             1 h 27 min (1 h 8 min to 1 h 47 min), 1978 mutants reached by tests
  --full --project src/FSharpLint.Console/FSharpLint.Console.fsproj  7.6 min (6.0 min to 9.2 min), 58 mutants
  --full --project src/FSharpLint.Core/FSharpLint.Core.fsproj        1 h 27 min (1 h 8 min to 1 h 46 min), 1920 mutants
```

**A time budget:** `--budget 20m` ends a run on time, builds included. The changed code's mutants go first when all
the code is mutated, then the cheapest, so most of the verdicts come early; what's left is mostly the mutants that
need a process of their own or most of a suite's tests. They're reported as not run, never as survivors, and the
score is said to be partial. The builds and the coverage run are finished whatever the budget, as nothing is known
without them.

**Options** (`instar run --help` lists them): `--full` and `--since <ref>` set the scope (above); `--project <glob>`
and `--tests <glob>` choose the projects to mutate and the test projects (repeatable); `--mutate <glob>` chooses
projects (`.fsproj`) or source files, such as `src/Parser/**` or the folder `src/Parser` (repeatable);
`--target-framework` picks the framework for multi-targeted projects (by default a library is analyzed for the first
it lists, which the run says, and tests run on all of theirs: `instar doctor` warns where the tests use another);
`--configuration <name>` picks the build
configuration (below); `--parallel <n>` caps the test processes running at once (default: half the logical
processors; test projects run side by side, and a project's mutants spread across several test processes, as many
as fit in 80% of the memory available when the run starts, each counted at its coverage run's peak plus a quarter; a
test process the kernel kills while others run, out of memory most likely, runs again alone);
`--sample <n>` and `--seed` run a random sample; `--output` moves `.instar`; `--config`
names the configuration file; `--verbose` shows more.

**Configuration:** `instar.json` in the folder ([every setting](docs/configuration.md)), with the same settings plus
mutators, thresholds, `exclude` (source files never to mutate, such as generated code; a path without wildcards names
a file or a folder) and `serialTests` (test projects whose tests write the same files, ports or folders, so each runs
in one test process at a time). Instar writes its JSON Schema to `.instar/instar.schema.json` for editors:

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

**Mutators:** sixteen, all on by default; `"mutators": { "<name>": false }` switches one off, and the report names
each mutant's (`mutatorName`). Arithmetic, Bitwise, Comparison and Equality change operators, also where an operator
is passed as a value (`List.fold (+) 0 xs`, `List.filter ((<) 0)`); Boolean, Conditional and Logical change
conditions; ModuleFunction swaps `List`, `Seq` and `Array` functions (`min` and `max`, `head` and `last`); Option and
Result swap cases; String empties a string literal or fills an empty one. [docs/mutators.md](docs/mutators.md) has
every change each mutator makes, and how they compare with other tools'. Some details:

- **Numeric:** a numeric literal where a value goes, increased by one (`0` to `1`, `1.5` to `2.5`, `1<m>` to `2<m>`),
  but not an operand of an operator Arithmetic, Comparison or Bitwise already changes, nor a pattern, an attribute or
  a `[<Literal>]`.
- **Empty:** `string x` to `""`, and a list, array, sequence or string returned from a match arm or branch to the
  empty value of its type.
- **List:** `a @ b` to `a` and to `b`, and `h :: t` to `t`.
- **Format:** a format string's or an interpolated string's text removed, its placeholders kept in order (`"one: %d"`
  to `"%d"`, `$"n: {x}"` to `$"{x}"`).
- **StringMethod:** `System.String` methods swapped (`ToUpper` and `ToLower`, `TrimStart` and `TrimEnd`, `StartsWith`
  and `EndsWith`, `PadLeft` and `PadRight`, `IndexOf` and `LastIndexOf`) where the other has the same parameters,
  case and trim calls removed (`s.Trim()` to `s`), and a String method's `StringComparison` and `StringSplitOptions`
  arguments swapped. It makes more equivalent mutants than most (4 of 10 survivors audited in four open-source
  repositories): a trim of text with no spaces changes nothing.

**Build configuration:** Debug by default, as for `dotnet test`. `--configuration Release` (or `"configuration"` in
`instar.json`) mutates and tests what you ship instead. The compiler can turn the same source into different code in
each, above all in libraries with much `inline` code, so a mutant can get another verdict. The report records the
configuration and the SDK: compare verdicts only between runs that share both. Name the projects' configuration, not
one your solution maps to it.

**Warnings as errors:** Instar first builds your code as your projects set it, then builds it with the mutants in
place and warnings not treated as errors. A mutant that only causes a warning is therefore tested like any other,
even where your own build would refuse it. Two settings still hold: warnings that `OtherFlags` lists by number
(`--warnaserror:25`), and `-warnaserror` in a `Directory.Build.rsp`.

**Timeouts:** a mutant that makes the tests hang is a Timeout, which counts as detected. Its run is stopped at its
time limit (at most 3 times the expected time plus `extraSeconds`, and at least a third of `extraSeconds`, up to 30
s), or earlier, once no test has started or finished for 5 times the slowest test's time plus a third of
`extraSeconds`. Raise `extraSeconds` if healthy mutants time out on a busy machine.

**Stopping a run:** Ctrl+C stops the tests and writes the reports with the verdicts so far; a second one, a second or
more later, exits at once without a report. Mutants that weren't run are listed as not run (`Pending` in the report)
and left out of the score, which is then said to be partial. With several test projects a partial score leans high:
one project can detect a mutant, but only all those that reach it together can call it a survivor. So for
`thresholds.break`, the mutants that have survived so far count as survivors, and the console says what that makes
the score.

**A test project that can't give verdicts** (its tests fail with no mutant active, say) doesn't stop the others. Their
verdicts are reported, and the mutants it may reach count only if other tests detect them. The run exits with 4.

**Tests that change files:** a test that's cut off, as when a mutant crashes it, can leave behind a file it would
have deleted. If the tests then fail with no mutant active, Instar moves the files added since that test's run began
into `.instar/runs/<time>/work/<test project>/left-by-tests/` and tries again. If they still fail, because an
existing file was changed, say, that test project stops there and its other mutants are reported as not run. Instar
never changes your existing files back.

**Exit codes:** 0 done (or nothing changed to mutate); 1 the score is below `thresholds.break` (in a partial report,
mutants that have survived so far count as survivors); 2 the command line or configuration is invalid, or the run
needs `--full` (no git repository, or no base branch to compare with); 4 the run can't produce verdicts (no solution,
a build that fails even after rollback, tests failing without mutants, NUnit 3), or one of several test projects
can't, with the reason and the log's path; 130 interrupted. `instar doctor` has [its own](#checking-a-repository).

**Test projects aren't mutated:** a project marked as one (`IsTestProject`), such as a library of test helpers, is
mutated only if `--project`, `--mutate` or `"mutate"` names it.

**Not yet:** a full run of a large suite still takes one and a half to three hours on a 16-vCPU machine
(FSharpx.Collections' 4,396 mutants 83 min, FSharpLint's 2,895 168 min): `instar estimate` says beforehand, and
`--budget` and Ctrl+C keep the verdicts so far.

## Checking a repository

`instar doctor`, in the solution's folder, answers "why won't Instar run here?" in a few seconds. It builds, restores
and sends nothing, and changes no file. Each check prints `ok`, `warning` or `problem`, with the fix:

```text
Instar 0.1.0
ok       .NET SDK 10.0.405
ok       Solution: FSharpx.Collections.sln
ok       Settings: no instar.json, so the defaults
problem  2 projects target net10.0, which Paket 9.0.2 doesn't know, so its restore fails:
           tests/FSharpx.Collections.Experimental.Tests/FSharpx.Collections.Experimental.Tests.fsproj
           tests/FSharpx.Collections.Tests/FSharpx.Collections.Tests.fsproj
         Fix: Update Paket to 10.0.1 or later: `dotnet tool update paket`, then `dotnet paket restore`.
...
1 problem would stop `instar run`.
```

**What it checks:**
- the .NET SDK that `global.json` selects, the solution, and `instar.json`;
- whether git can tell which code changed, as `instar run` needs without `--full`;
- each project: that MSBuild can evaluate it, that it's restored, and that the restore still matches it;
- each test project: that it's on Microsoft.Testing.Platform, with the steps to move it there if not, and that Instar
  supports its test framework's version;
- what moving a test project often leaves behind: its own `[<EntryPoint>]` beside the generated one, or
  `GenerateProgramFile`, neither of which compiles;
- Paket: its `Paket.Restore.targets`, and a version that knows the projects' frameworks;
- libraries with several frameworks: whether each would be mutated for one that the tests use, and the
  `--target-framework` that would do it;
- what's optional: Stryker.NET, if the solution has C# projects, and the command that `instar rank` uses.

It takes `run`'s options that choose the projects and how they're built, and checks what such a run would use:
`--config`, `--project`, `--mutate`, `--tests`, `--target-framework` and `--configuration`.

**Restore first.** Only the restored packages say which test platform a project uses. `doctor` doesn't restore; for a
project that isn't restored, it warns and gives the command.

**Its exit codes:** 0 nothing found that would stop a run, though there may be warnings; 2 an invalid command line; 4
a problem that would stop a run, an invalid `instar.json` included; 130 interrupted.

**One download:** if a project names an SDK that is itself a package (`Sdk="MSTest.Sdk/4.5.3"`) and it isn't in your
package folder, MSBuild downloads it to evaluate the project.

## Ranking survivors with AI

`instar rank` asks a model about each surviving mutant: is it a real gap in the tests, or equivalent to the original,
so that no test could ever fail on it? You get one list, F# and C#, likely real gaps first, each with a reason and an
input that would tell the two apart. It's advice: no survivor is hidden, no status changes, and the reports are left
as they are. It's off until you ask for it, and no code leaves your machine without your consent.

It needs the `claude` command ([Claude Code](https://claude.com/claude-code)) on your PATH, signed in. Then:

```sh
instar rank                     # the last run's report
instar rank --dry-run           # what would be sent, sent nowhere
instar run --rank               # mutate, then rank the run's survivors
instar rank .instar/runs/*/mutation-report.json "StrykerOutput/**/mutation-report.json"
```

Reports are paths or globs; with none, the last run's report is ranked. A glob also searches dot folders, but never
the ranking's own files.

**Consent** belongs to you, for this repository and this command. The first time, on a terminal, `instar rank` prints
what it would send and to which command, then asks. A yes is kept in your configuration folder, never in the
repository:
- macOS: `~/Library/Application Support/Instar/consent.json`;
- Linux: `$XDG_CONFIG_HOME/instar` or `~/.config/instar`;
- Windows: `%APPDATA%\Instar`.

Another command, or `claude` found somewhere else on PATH, asks again. Without a terminal (standard input and output
both one), as in CI or `instar rank | tee`, only `--consent` gives consent, for that run only, and nothing is kept.
`instar rank --withdraw-consent` removes what was kept. `instar.json` can't give consent: a key that tries is an
error. Until there is consent, `instar rank` and `instar run` start nothing of the provider, not even its `--version`.
`instar doctor`, which sends nothing, does ask that of `claude` found on PATH. It asks another command, or one inside
the repository, only once you have consented to it, as that can come with a clone.

**What is sent, and to which command:** one call per survivor, to the `claude` CLI (Claude Code), with
`claude -p --model <id> --effort <level> --output-format stream-json --verbose --json-schema <schema>
--system-prompt <prompt> --tools "" --strict-mcp-config --setting-sources "" --no-session-persistence
--max-budget-usd <ceiling>`. Those flags can't be changed. Each call runs in an empty folder made for it and deleted
after, with no tools, MCP servers, settings files or saved session. The prompt goes on stdin. It holds:
- the survivor's source file whole, with line numbers and its comments (past 64 KB, the 200 lines either side);
- the change, as its lines before and after, and the mutator;
- how the mutant ran;
- the names of the first 50 tests that reach it, and excerpts of those tests, up to 16 KB. C# excerpts come from the
  report's test files. F# excerpts come from your test projects' sources, found by the tests' names.

The CLI may also use its provider's other models for its own work, and what it sends them isn't shown. An answer that
didn't come from the model asked for is refused.

**The dry run** (`--dry-run`) sends nothing and asks nothing. It writes every prompt to
`.instar/rank/<time>/prompts/`, as the exact bytes a call would send, beside `summary.txt`, `command-line.txt` and
`schema.json`. It prints the command, the model, the calls and caps, the expected cost, the files whose code would go
out, and the bytes. A real ranking prints and writes the same before anything is sent.

**Settings** go in `instar.json`'s `ai` object:
- `command`: default `claude`. A path with a folder in it is relative to `instar.json`.
- `model`: a full model id, default `claude-sonnet-5-5`.
- `effort`: `low` to `max`, default `medium`.
- `maxCalls`: default 100.
- `maxCostUsd`: default 5.
- `exclude`: files whose code is never sent, as paths or globs relative to `instar.json`. A path without wildcards
  names a file or a folder, and everything under it.

`--max-calls` and `--max-cost-usd` override the caps for one ranking. Each call may cost at most $0.50, and 4 run at
a time. No call starts that could take the ranking past its cost cap. Three failures in a row stop the ranking.
Survivors left over are listed as not ranked, with the reason.

```json
{ "ai": { "model": "claude-sonnet-5-5", "maxCostUsd": 2, "exclude": [ "src/Secrets", "**/Generated/**" ] } }
```

**What you get:** the console lists the survivors in order. Likely real gaps come first, by the probability of a gap,
then likely equivalents, then those not ranked. Each shows its file and line, the mutator, the change, the verdict,
the confidence and the distinguishing input. In `.instar/rank/<time>/` there are two more outputs:
- `ranking.json`, a versioned format ([every field](docs/ranking-json.md)). For each survivor it has the report,
  file, location, change, verdict, confidence, input, reason, model, prompt file and cost. For the ranking, the
  command, CLI version, combined counts, calls, cost, and the survivors not ranked with their reasons.
- `html/`, a copy of each report's page with each survivor's verdict and reason in its details.

Mutants without coverage are listed as untested and never sent.

**The cache:** a verdict is kept in `.instar/cache/rank.jsonl` and reused when exactly the same question would be
asked again. The key is a SHA-256 of what is sent, with the provider, the command as configured, the model, the
effort and the prompts' versions. A change to the survivor's file or to a test excerpted asks again. `--no-cache`
asks again and keeps the new answers; deleting the file clears the cache. CI can keep `.instar/cache` between runs.
When every verdict is cached, nothing is started and no consent is needed.

**Exit codes** of `instar rank`:
- 0: ranked, or a dry run. Survivors over a cap are listed as not ranked;
- 2: the command line or configuration is invalid;
- 4: no consent without a terminal, the command not found, a report that can't be read or combined, or files that
  can't be written. Also when a call gave no verdict: the rest are ranked and written;
- 130: interrupted, with what was ranked written.

`run --rank` keeps the run's own exit code, whatever ranking does.

**Which model:** the default, Claude Sonnet 5.5, was chosen by an evaluation
([results](docs/milestones/m4-ai-ranking.md#t8s-results)). It's the cheapest model that met both bars:
- on the F# benchmark (AUC 0.95, and 0.9 precision on "equivalent"), Sonnet scored AUC 0.99, with "equivalent" right
  91% of the time;
- on 100 surviving mutants of four open-source F# repositories, audited by hand (AUC 0.85, precision 0.8), it scored
  AUC 0.99, with "equivalent" right 89% of the time. It found 79% of the equivalents.

Claude Haiku 5.5 costs about a tenth as much, but its "equivalent" was right only 65% of the time on those 100.
Claude Opus 5.5 was right every time, at about four times Sonnet's cost. A wrong "equivalent" is the costly mistake,
since it buries a real gap: hence ordering, never hiding.

**Cost and time** at medium effort, at API rates: Sonnet about $0.03 a survivor in real code (prompts of 20 to
70 KB) and about $0.01 in small files; Opus about $0.12 and $0.03; Haiku under half a cent. A ranking repeated within
the hour costs about a quarter, as the CLI reads its prompt cache. On a subscription login the calls count against
the plan's limits instead. A call takes 3 to 10 s, 4 at a time. The plan printed before any call gives the expected
cost.

**Stryker.NET's reports** for C#: run Stryker.NET with `--reporter json` and name its
`StrykerOutput/<time>/reports/mutation-report.json`, beside Instar's reports for a mixed solution. Stryker.NET run
once per test project puts every mutant of the library in each report. Instar combines reports of the same files
by mutant:
- detected in any is detected, so a mutant one test project kills isn't ranked;
- else survived in any is survived.

Name one Stryker.NET run's reports: reports from different runs of the same code may not fit together. Reports that
don't fit together are refused, naming both. That's a file whose source differs between them, a mutant
one has and the other lacks (another Stryker.NET version or mutator settings), or a compile error or ignored mutant
in one that has another status in the other.

**Supported releases:** Instar reads reports of schema versions 1 (`"1.3"` included) and 2, which every Stryker.NET
release has written, and refuses others, naming the report (exit 4). Tested on the C# benchmark:
- 5.2.0 and 5.1.0, every test project;
- 4.9.0, the oldest release that runs on .NET 10 SDK projects, with the MSTest project. 4.0.0 to 4.8.1 crash reading
  them, so they're untested.

Schema `"1"` (Stryker.NET 3.x) is tested on a hand-written report. A nightly CI job checks the latest release once CI
runs again.

## License

[MIT](LICENSE). Contributions are accepted under the
[Developer Certificate of Origin](https://developercertificate.org/): sign off each commit (`git commit -s`).
See [CONTRIBUTING.md](CONTRIBUTING.md) for building, testing and conventions.
