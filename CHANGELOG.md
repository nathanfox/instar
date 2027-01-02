# Changelog

## 0.1.0 (not released yet)

The first release: mutation testing for F#, as a .NET tool. The [README](README.md) is the guide.

### What's in it

- **`instar run`** mutates the code that changed since your branch left the main one, or everything with `--full`. It
  builds the mutants in all at once, runs each with only the tests that reach it, in a test process kept warm, and
  never touches your source files, `bin/` or `obj/`. The result is a summary, an HTML page that opens offline and a
  JSON report in the format Stryker's tools use.
- **Sixteen mutators,** each of which can be switched off. Besides operators, conditions and literals they change what
  is F#'s own: `Option` and `Result` cases, lists, module functions, format strings and operators passed as values
  ([every change](docs/mutators.md)).
- **Time under control:** `instar estimate` says beforehand how long a run will take, `--budget` ends one on time, and
  Ctrl+C stops one. The verdicts so far are kept and reported.
- **`instar doctor`** says why Instar won't run in a repository, and what to do about it. It builds, restores and
  sends nothing.
- **`instar rank`** asks Claude, through the `claude` command, which survivors are likely real gaps and which are
  equivalent to the original code. It sends nothing without your consent, has a cap on cost, and also reads
  Stryker.NET's reports for C#.
- **Settings** in `instar.json`, with a JSON Schema for editors ([every setting](docs/configuration.md)), and
  `thresholds.break` to fail a CI run on a low score.
- **Platforms:** Linux, Windows and macOS, with .NET SDK 10 or 11. Tests must be on Microsoft.Testing.Platform, with
  xUnit v3, NUnit 4 or later, MSTest or Expecto ([how to move them there](docs/testing-platform.md)).

### Known limits

Each of these was left as it is for v0.1, for the reason given.

**Runs**

- **A run stopped early skips the last check of its tests.** When a mutant's run is cut off (it hangs or crashes,
  say), Instar runs the whole test suite once more at the end, to see that nothing left behind made later mutants look
  detected. A run ended by Ctrl+C or `--budget` leaves that out, as it should stop on time. The checks made along the
  way, with the cut-off mutant's own tests, don't depend on it.
- **A time estimate can miss by more than 30%.** Replaying one large suite's run (FSharpx.Collections) with 300
  different samples, about 1 estimate in 17 did; the other three repositories measured always stayed within it. What
  decides a run's time is how many mutants hang, and a sample can miss some. The estimate comes with a range.
- **One rule for upper and lower case in paths per run.** `exclude` and `--mutate` ignore case if the solution's
  folder does. Source files on another volume, where the other rule holds, are matched by the same one; a solution
  spread over two such volumes should be rare. `ai.exclude`, which keeps files from being sent to a model, always
  ignores case.
- **Deep recursion can overflow the stack sooner in Debug.** The instrumented code uses more stack for each call, so a
  function that recurses very deeply without tail calls can fail where the original just managed (in one test, at
  50,000 calls instead of 100,000). Real tail calls are kept: in Release, functions 3 million calls deep ran as
  before.
- **Two settings still make errors of warnings** in the instrumented build, where a warning can then cost a mutant its
  verdict, or fail the build: warnings listed by number in `OtherFlags` (`--warnaserror:25`), and `-warnaserror` in a
  `Directory.Build.rsp`. Instar undoes the properties and `--warnaserror+`, but has no clean way to undo these.

**Mutators**

- **A condition that starts with `not` isn't negated.** `if not found then` and `if not (isValid x) then` get no mutant
  on the condition, so the report can't show whether your tests check it. `if found then` gets one, and so does what's
  inside the `not` where another mutator changes it, as in `if not (x < 0) then`.

**`instar doctor`**

- **It can miss a problem that only a restore or a build shows.** It does neither, so it takes a project as its last
  restore left it. If that restore failed, it only warns, as the cause may have been corrected since: the exit code is
  0 even if the next one will fail too.
- **A C# test project's own `Main` isn't looked for.** Beside the entry point that the test platform generates, it
  doesn't compile (CS0017). An F# project's `[<EntryPoint>]` is found, unless it's in a block for a version of a
  platform (`#if WINDOWS10_0_19041_0_OR_GREATER`).
- **A restore can look current when it isn't, or the reverse,** in two rare cases: with Paket, while a repository
  updates its `Paket.Restore.targets`; and where a target adds a package during the restore.
- **Paket's version is the tool manifest's.** If the property `PaketExePath` names another Paket, it can say that
  Paket is too old when it isn't.
- **Parts of a `Directory.Build.rsp` can be misjudged:** a switch that MSBuild doesn't know isn't reported, and a
  quote left open, or ended by a backslash, can be misread.

**Windows**

- **Asking for consent on a terminal isn't covered by an automated test.** `instar rank` and `instar run --rank` ask
  before they first send code to a model. The two tests that answer on a real terminal need a pseudo-terminal that the
  tests can make only on Linux and macOS. The other ranking tests run on Windows too.

**Ranking survivors with AI**

- **Claude Haiku's estimated cost is too low.** In our measurements the real cost was about 1.6 times the estimate, as
  the Claude CLI's own use of Haiku is billed under the same name. Sonnet, the default, and Opus don't have
  this problem.
- **The estimate doesn't know about the CLI's prompt cache.** Ranking the same survivors again within an hour costs
  about a quarter of what the plan says. The error is on the safe side.
- **The cache of answers only grows,** by 1 to 2 KB an answer. Delete `.instar/cache/rank.jsonl` to clear it.
- **Quality on real code was measured for F# only.** For C# it was measured on the 21 surviving mutants of a small
  benchmark written for the purpose, where it did well. Real C# code may give other results.
