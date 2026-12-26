# Survivor audit: Argu

- **Run:** `results/argu/20261208-053613` (warm and cold, verdicts identical)
- **Sample:** 20 of 149 survivors, drawn by `summarize.fsx` with `Random(1)` (`survivor-sample.md` in the run folder)
- **Method:** [`probe.fsx`](probe.fsx) and [`probe2.fsx`](probe2.fsx) call the *instrumented* `Argu.dll` from the trial
  build, once with no mutant and once with `INSTAR_ACTIVE=<id>` ([`../run-probe.sh`](../run-probe.sh)). A difference in
  output proves the mutant is killable through the public API, so its survival is a test gap. Raw output:
  [`probe-output.txt`](probe-output.txt), [`probe2-output.txt`](probe2-output.txt). Where no input can show a
  difference, the evidence is the code.

## Result

| Verdict | Count | Mutants |
|---|---|---|
| Real test gap | 16 | #44, #145, #201, #206, #273, #308, #329, #373, #381, #389, #413, #473, #484, #530, #541, #559 |
| Equivalent | 4 | #294, #391, #460, #462 |
| Tool error | 0 | |

## Real test gaps

| # | Site | Mutant | Observable difference (probe) |
|---|---|---|---|
| 44 | `ParseResults.fs:40` | `Array.tryLast` → `tryHead` in `getResult` | `--name a --name b`, `GetResult Name` returns `a` instead of `b`. Tests only call `GetResult` on arguments given once |
| 145 | `Cli.fs:299` | `mcp.IsLast && IgnoreUnrecognizedArgs` → `\|\|` | A `[<MainCommand; Last>]` parser given `a b --opt 1 c` no longer reports "should appear after all other arguments" |
| 201 | `PreCompute.fs:95` | `"int16"` → `""` | Usage prints `--small <>` for an `int16` field. No test uses `int16` |
| 206 | `PreCompute.fs:100` | `"uint64"` → `""` | Same for `uint64` |
| 273 | `PreCompute.fs:343` | `"Separator"` → `""` | Error for `[<Separator; MainCommand>]` reads "incompatible attributes '' and 'MainCommand'" |
| 308 | `PreCompute.fs:487` | `"<"` → `""` | A primitive main command's name becomes `a> b>`, as shown in "missing parameter" errors |
| 329 | `PreCompute.fs:585` | `ArgumentType = SubCommand` → `<>` | Usage of any parser with a main command gains `[<subcommand> [<options>]]` |
| 373 | `UnParsers.fs:43` | `isFirstToken <- false` → `true` | The usage synopsis line is no longer wrapped |
| 381 | `UnParsers.fs:78` | `if aI.IsRest` negated | Every non-rest option gets `...` in usage |
| 389 | `UnParsers.fs:138` | `", "` → `""` | `--port, -p` prints as `--port-p` |
| 413 | `UnParsers.fs:241` | hidden-case `Seq.filter` removed | A directly declared `[<Hidden>]` case appears in usage. The two `Hidden` tests only cover *inherited* hidden cases, which a different filter (`UnParsers.fs:283`) handles |
| 473 | `Utils.fs:130` | `vars.Length > 0` → `>=` | `results.Contains(fun (_: int) -> Flag)` returns `true` instead of rejecting the non-constructor lambda |
| 484 | `Utils.fs:149` | `""` → `"Instar was here"` | `PrintCommandLineArgumentsFlat [ Name "" ]` emits `--name ` instead of `--name ""` |
| 530 | `Utils.fs:346` | `i >= 0` → `i < 0` | Wrapped usage lines keep a trailing space |
| 541 | `Utils.fs:353` | `Replace("\r", "\n")` → `Replace("\r", "")` | A usage text with a lone `\r` is joined onto one line |
| 559 | `Utils.fs:383` | `pos + 1` → `pos - 1` | Wrapped usage continuation lines start with the previous word's last letter (`n the width…`) |

The tests check usage output through 12 `PrintUsage` calls. None of them covers a wrapped line, an `int16` or `uint64`
field, alternative names, a directly hidden case or main-command naming.

## Equivalent mutants

| # | Site | Mutant | Why no test can kill it |
|---|---|---|---|
| 294 | `PreCompute.fs:404` | `current = None` → `Some(Unchecked.defaultof<_>)` | `current` is read only through `getCurrent ()`, which runs lazily after `current <- Some uai` (line 542). The initial value is observable only if Argu's own protocol is broken, and no public API can do that |
| 391 | `UnParsers.fs:142` | `assert (parsers.Length > 0)` → `>= 0` | A main command needs arity ≥ 1. A nullary `[<MainCommand>]` is rejected at parser creation ("unsupported arity 0", [`probe2-output.txt`](probe2-output.txt)), so both forms of the assertion always hold |
| 460 | `Utils.fs:94` | `GetCustomAttributes(t, true)` → `false` | `TryGetAttribute` is only called on the template type (CliPrefix, HelpFlags, HelpDescription). Templates must be F# unions, which can't inherit from a user type, so the `inherit` flag finds nothing extra |
| 462 | `Utils.fs:96` | `Array.last` → `Array.head` | All three attributes looked up through it are `AllowMultiple = false`, so the array has at most one element |

None of the four depends on an unstated precondition the way the benchmark's `equiv-given` markers do. #294 and #391
are guarded by Argu's own validation, and #460 and #462 by .NET attribute rules.
