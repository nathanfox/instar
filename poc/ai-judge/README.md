# PoC 4: ai-judge

Throwaway proof of concept for mechanisms M7 (AI-assisted mutation) and M6 (declared mutants) in
[docs/brainstorm.md](../../docs/brainstorm.md). It has three parts:

1. An LLM judges surviving mutants: equivalent, or a real test gap.
2. An LLM proposes domain-level mutants, which FCS type-checks and the tests then run.
3. A CI-style gate fails when a declared must-kill mutant survives.

All model calls go through the headless Claude Code CLI (`claude -p`, version 2.1.319) on the user's existing login,
not the paid API. Only the synthetic benchmark's code is sent.

## What's here

| Path | Purpose |
|---|---|
| `sites.json` | The 18 survivor-type sites of the F# benchmark: the mutant, the covering tests' search terms, and two ground truths (see below) |
| `judge.fsx` | Builds a prompt per site and runs the judge calls in isolation. Writes `calls.jsonl` and the exact prompts |
| `score.fsx` | Precision and recall on "equivalent", stability across runs, ranking AUC |
| `propose.fsx` | Asks for up to 8 mutants per file for four Core files |
| `Checker/` | For each proposal: anchor check, then FCS type check, then (with `--run`) rebuild and run every test project |
| `gate/` | `declared.txt` (sidecar declarations), `gate.fsx` and `gate.sh`: the declared-mutant gate on PoC 2's schemata and the PoC 1 host |
| `results/` | `20261207-180259/` (judge calls, prompts, score), `proposals/`, `gate/` |

## Isolation

The benchmark states the answers in two places: in `//@` markers, and in comments such as "Planted gap: x = 10 is
never tested". So the judge sees the source and the test excerpts with **all** comments removed. Comment lines
become empty lines so the line numbers stay true. `judge.fsx` refuses to send any prompt whose benchmark text still
contains `equiv`, `planted`, `gap`, `never tested`, `surviv` or `//@`.

Each call runs with these settings:

- in an empty folder, so no project memory or `CLAUDE.md` is found
- `--tools ""`: no tools
- `--strict-mcp-config`: no MCP servers
- `--setting-sources ""`: no settings files
- `--no-session-persistence`
- `--system-prompt`: a plain judge prompt instead of the agent's

`--bare` is avoided, because it skips the keychain, where the macOS login lives. Neither this session nor its
subagents acted as the judge, since they have seen the answers.

## 1. The judge

The prompt has three parts:

- the source file
- the mutant as a before/after line
- excerpts of every test that mentions the function

It asks whether the mutant is equivalent: no possible input or call sequence makes return values, exceptions or side
effects differ. The answer is structured: verdict, confidence, a distinguishing input, and a reason.

There are 18 sites: the 11 the benchmark marks `equiv`, and its 7 planted gaps. Sonnet judged each site 3 times,
Opus and Haiku once each, with `--effort medium`: 90 calls.

### The ground truth moved

For six of the 11 sites marked `equiv`, the models found inputs that change the behaviour. Running them confirmed
it. The benchmark's `equiv` markers mean "equivalent under unstated preconditions":

| Site | Counterexample (executed) | Unstated precondition |
|---|---|---|
| `Arithmetic.fs:14`, `clamp`: `n < lo` → `n <= lo` | `clamp 5 3 5` returns 3, the mutant 5 | `lo ≤ hi` |
| `Helpers.fs:11` and `:12`, generic `clampTo` | `clampTo 0.0 1.0 -0.0`: `1.0/result` gives −∞, the mutant +∞ | no signed zeros (`bounded` really uses floats) |
| `Properties.fs:7`, `insertSorted`: `y < x` → `y <= x` | `insertSorted 1 [1; 0]` gives `[0;1;1]`, the mutant `[1;0;1]` | sorted input |
| `Collections.fs:21`, `tryFind` → `tryFindBack` | duplicate IDs | unique IDs (the source comment says so) |
| `Objects.fs:63`, `GetHashCode` | the hash value changes, though the equality contract still holds | hash values are never compared directly |

So results are scored against two truths:

- **For any input**, the judge's own question, where 5 sites are equivalent.
- **As marked**, where 11 are.

### Results (run `20261207-180259`)

| Model | Calls | Said "equivalent" | Precision, any input | Recall, any input | Precision, as marked | Recall, as marked | Ranking AUC (any input) |
|---|---|---|---|---|---|---|---|
| Opus | 18 | 5 | **1.00** | 1.00 | 1.00 | 0.45 | 1.00 |
| Sonnet (3 runs) | 54 | 16 | **0.94** | 1.00 | 1.00 | 0.48 | 1.00 |
| Haiku | 18 | 6 | 0.83 | 1.00 | 1.00 | 0.55 | 0.98 |

- **No model ever called a planted gap equivalent**, in any run.
- **There were two false "equivalent" verdicts.** One was Sonnet (1 run of 3) on the `GetHashCode` site. The other
  was Haiku on `clamp`'s `lo > hi` case, **at 0.97 confidence**.
- **Stability:** Sonnet gave the same verdict in all 3 runs on 17 of 18 sites. The exception is the `GetHashCode`
  site, the most debatable one.
- **Ranking:** sorting survivors by the judge's probability of "equivalent" puts every real gap below every
  equivalent mutant (AUC 1.00 for Opus and Sonnet).
- **Cost:** $1.02 for the 90 calls, as reported by the CLI; median 4.3 s per call.

## 2. Mutant proposals

Sonnet proposed 8 mutants for each of `Collections.fs`, `OptionResult.fs`, `Patterns.fs` and `Objects.fs`, asked for
domain-level faults rather than operator swaps. The checker anchors each proposal to its line, type-checks the
mutated file with FCS 43.13.404, then rebuilds the solution and runs all five test projects. A mutant counts as
killed if any project fails.

| Outcome | Count |
|---|---|
| Proposals | 32 |
| Anchored and type-correct | **31 (97%)**; the other one quoted two lines as `original` |
| Killed by the tests | 25 |
| Survived | 6 |

Hand-judging the 6 survivors:

- **2 are new test gaps** that no rule-based mutator in PoC 2 or 3 produced:
  - **`Objects.fs:42`, circle area `π * r * r` → `2.0 * π * r`, the circumference.** The only test uses `r = 2.0`,
    exactly where area and circumference are both 4π.
  - **`Collections.fs:23`, `Seq.filter pred` → `Seq.filter (pred >> not)`.** The test counts `x > 2` in
    `[1; 2; 3; 4]`, two elements on each side, so inverting the predicate gives the same count.
- **4 sit on the benchmark's planted gaps** (`>`→`>=` twice, `>=`→`>`, `n / d`→`n % d`), which the rule-based tools
  also find.

## 3. The declared-mutant gate

`gate/declared.txt` is a sidecar file: one line per site, naming the mutation kinds that must be killed. It declares
the 7 planted gaps as must-kill, plus 5 control sites the tests do kill. `gate.sh` works in four steps:

1. Builds PoC 2's schemata for a copy of the benchmark.
2. Selects only the declared mutants: 18 of 231.
3. Runs them through the PoC 1 warm host for all five test projects.
4. Exits 1 if a declared mutant survived.

**Result:** it fails on exactly the 7 planted gaps and passes all 5 controls (`results/gate/gate.txt`).

## Against the success criteria

- **Precision on "equivalent" ≥ 0.9, recall reported:** met by Opus (1.00) and Sonnet (0.94); not by Haiku (0.83).
  Recall is 1.00 for all three against the any-input truth.
- **Verdicts stable across 3 runs:** 17 of 18 sites (Sonnet).
- **≥ 70% of proposals pass the FCS type check:** met, with 97%.
- **Hand-judged useful survivors:** 2 new test gaps, plus 4 rediscovered planted gaps.
- **The gate fails on exactly the 7 planted gaps:** met.
- **Hypothesis, "rank survivors well enough, but not to hide them":** supported.
  - Ranking is near perfect.
  - A false "equivalent" still happens, and at high confidence (Haiku, 0.97). The judge must stay advisory: it can
    order a survivor list, but must not drop entries from it.
- **The brainstorm's budget was "about 70 calls"; this used 94** (90 judge, 4 proposal).

## Findings for the benchmark (fixed since)

- **The `equiv` markers conflated two things.** Six of the 11 were "equivalent given a precondition the code doesn't
  enforce". A tool that reasons about all inputs, like these judges, calls them killable, and it's right. They're
  now marked `equiv-given`, with the precondition stated. Three C# sites got the same treatment.
- **Two more test gaps.** `circle 2.0` made area equal circumference, and `countWhere`'s test data was symmetric
  around the predicate. Both tests are stronger now, and both proposals are killed when rechecked.

See [bench/README.md](../../bench/README.md). `sites.json` keeps the markers as they were when the judge ran.

## Changes after code review (2026-12-07)

A high-effort review led to ten robustness fixes. None of the cases arose in the published run, and rechecking
reproduced it. The judge's score is byte-identical. The gate again fails on exactly the 7 planted gaps. The checker
gives every proposal the same status, except the two new-gap proposals, which the strengthened benchmark tests now
kill.

- **Gate.**
  - Build, generation and host failures exit 2; a surviving declared mutant exits 1. A broken setup no longer looks
    like a test gap.
  - Reports left in a reused output folder are deleted before the run.
  - Each declaration collects its own mutants, even when two declarations cover the same line.
- **Checker.**
  - Builds and test runs time out. A hanging mutant counts as killed.
  - An aborted FCS check is reported as `check-aborted`, not as type-correct.
  - Anchoring and replacing happen in the code part of the line, before any `//@` marker, which the model never
    saw.
- **Judge and proposals.**
  - `judge.fsx` refuses to append to an existing `calls.jsonl`, exits 1 if a call fails three times, and checks
    that each site in `sites.json` still matches the source.
  - `score.fsx` counts a site as stable only if every run has a verdict for it.
  - `propose.fsx` retries like the judge, reads stderr concurrently, and saves after each file.

## Limits of this PoC

- 18 judged sites and 32 proposals is a small sample. The precision figures rest on 5 to 16 "equivalent" verdicts
  per model.
- One run each for Opus and Haiku, so their stability isn't measured.
- The proposals came from one model (Sonnet), for four files.
- Proposals run one at a time, with a rebuild each: about 7 s per proposal. Feeding them into PoC 2's schemata would
  remove the rebuilds.
- In Instar itself, a shipped AI feature should call the SDK or let users plug in their own agent CLI. It would also
  need the user's consent before sending their code anywhere.
