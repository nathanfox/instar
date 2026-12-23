# rank-eval: M4's evaluation sets

The survivors that M4's ranking is measured on ([D10](../../docs/milestones/m4-ai-ranking.md#d10-the-evaluation)),
with their labels, and the judge's prompt for each by [D4](../../docs/milestones/m4-ai-ranking.md#d4-what-is-sent)'s
rules. Built in M4 T1 with no model calls; T8's evaluation reads them.

| Path | What it is |
|---|---|
| `fsharp-bench.json` | The F# benchmark's 23 survivors (EdgeCases 21, EdgeCasesPaket 2) from one `scripts/benchmark.sh` run, with two truths: as marked, and for any input (PoC 4's) |
| `csharp-bench.json` | The C# benchmark's 21 survivors: Stryker.NET 5.2.0's seven reports combined by mutant (D8's rule), with the same two truths |
| `acceptance.json` | The 100 audited survivors of `acceptance/*/survivor-audit.md` (M2) and `new-mutators-audit.md` (M6), labelled by the audit |
| `labels/` | The two benchmark sets' labels, by hand: one row per survivor, with a counterexample wherever the "for any input" truth is not_equivalent |
| `reports/` | The benchmark run's two Instar reports, their absolute root rewritten to `/bench/<suite>` |
| `results/counterexamples.md` | Each counterexample's output on the original and on the mutant |
| `results/sizes.md`, `results/prompts.tsv` | Prompt sizes and F# test excerpts' hit rates, summed up and per prompt |
| `Common.fsx` | Reading both tools' reports, the sets' format, the benchmark's comment stripping and leak check |
| `sets.fsx`, `counterexamples.fsx`, `prompts.fsx` | The three steps below |
| `judge-one.fsx` | One judge call on a saved prompt through the product's provider (`Instar.Ai`'s `claude`, with its isolation), after a `dotnet build src/Instar.Ai`; `--dry-run` sends nothing (M4 T3's smoke call) |
| `pilot.fsx` | M4's pilot (D10): 15 survivors, each asked once of Haiku, Sonnet and Opus through the product's provider, one call at a time under a total cap; each call to `out/pilot/<time>/calls.jsonl`, the summary and the evaluation's estimate redone to `results/pilot.md` (`--dry-run` sends nothing; `--summarise` rebuilds the summary) |
| `evaluate.sh` | M4's evaluation (T8, D10's option A): `instar rank` over each set with Haiku and Sonnet three times and Opus once, the benchmarks with `INSTAR_RANK_BENCHMARK=1` (comments stripped, the leak check run), the 100 from copies of their reports keeping only them; every run planned first, its cap 1.25 times its expected cost, nothing sent unless the caps fit `--max-total`; resumable (`--out` an earlier folder) |
| `score.fsx` | Scores `evaluate.sh`'s rankings against the labels: PoC 4's measures with a bootstrap interval, stability, the last 20, cost and time, exit criteria 1 and 3, and D10's rule; writes `results/eval.md` and `results/eval-calls.tsv` |
| `results/eval.md`, `results/eval-calls.tsv` | The evaluation's scores, and each verdict (without the models' text) |
| `results/pilot.md` | The pilot's measures per model and per call, and the evaluation's calls, cost and time estimated again from them |
| `out/` | Prompts, rebuilt test sources, counterexample builds and `judge-one.jsonl`, the pilot's calls (ignored by git) |

## Rebuilding

```bash
scripts/benchmark.sh --out /tmp/bench                        # only to take the F# set from a new run
dotnet fsi tools/rank-eval/sets.fsx [--bench /tmp/bench]     # the three sets, every label checked
dotnet fsi tools/rank-eval/counterexamples.fsx               # about 90 s: 32 counterexamples, 64 processes
dotnet fsi tools/rank-eval/prompts.fsx [--reference]         # prompts in out/prompts/, results/sizes.md
```

`sets.fsx` fails unless every survivor has exactly one label and every label one survivor. It also checks that each
label's truth as marked agrees with the line's `//@` marker, and that the 18 sites PoC 4 judged keep
`poc/ai-judge/sites.json`'s two truths. For the acceptance set it checks that each audited mutant is at the place and
of the mutator the audit names, and still Survived in its report.

The acceptance reports and the C# benchmark's Stryker.NET reports aren't in git. The acceptance reports are on the
laptop only, under `.vm-runs/`. Stryker.NET writes a `.gitignore` beside its reports. So each entry names its reports
by path from the repository's root with their SHA-256, and the scripts refuse a report whose hash differs. Losing the
acceptance reports means a VM session to remake them.

`prompts.fsx` rebuilds each acceptance repository's tree under `out/sources/` by `git archive` at its pinned commit
(from `acceptance/<repo>/repo.json`), with `local.patch` applied. The clones under `--clones` (default `~/checkout`)
are only read. The FSharpLint clone's working tree holds an older form of its patch, so it isn't used as it stands.

## An entry

Every entry has `id`, `language`, the mutant (`file`, `start`, `end`, `mutator`, `original`, `replacement`,
`binding`, `statusReason`) and `reports` (each report's `path`, `sha256`, the mutant's id there and its `status`).
The benchmark sets add `suite`, `root`, `marker` (the line's `//@` marker as the file has it now), `truthMarked`,
`truthAnyInput`, `poc4Site`, `counterexample` and `note`. The acceptance set adds `repository`, `commit`, `audit`,
`auditItem`, `truth` and `hashSeed`: FSharpx's #386 and #1523 only move a hash seed. They're real gaps by the
audit's rule, and D10 scores them both ways.

Truths are `equivalent` or `not_equivalent`. "As marked" counts `equiv` and `equiv-given` as equivalent. "For any
input" is the judge's own question.

## What T1 found

- **Two C# `equiv` markers hold only without overflow.** `Layout.cs:9` (`OrderByDescending` → `OrderBy` before
  `Sum`) and `Linq.cs:17` (`OrderBy` → `OrderByDescending` before `Sum`): LINQ's `Sum` is checked, so the order
  decides whether a partial sum overflows. Both counterexamples ran. They are `equiv-given` in all but name; the
  benchmark's markers are unchanged, since `compare.fsx` scores the two alike.
- **The C# baseline predates PoC 4's marker changes.** In two files the reports' `source` has older comments and
  markers than the files now (`Arithmetic.cs:18`, `Async.cs:11` and `:41` were `equiv`, now `equiv-given`); the code
  is the same. The sets take markers from the files as they are now, and the prompts take the source from the reports.
- **Two benchmark survivors have no covering tests in the report:** `Init.fs:8` and `:17`, module-level values
  reached only from the static initializer (`coveredBy` is null). Their prompts name no tests and have no excerpt.
  None of the four repositories' 1,723 reference survivors lacks covering tests.
- **One C# mutant spans three lines** (`Layout.cs:7` to `:9`). Its replacement carries `//@` markers from the lines
  it covers, so the comment stripping and the leak check cover replacements too.
- **Counterexamples must not print a value that differs between processes:** string hash codes are randomised per
  process, so `GetHashCode` is compared within the expression.
