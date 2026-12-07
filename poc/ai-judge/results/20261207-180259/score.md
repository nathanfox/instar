| Model | Calls | Truth | Said equivalent | Correct | Precision | Recall | Ranking AUC |
|---|---|---|---|---|---|---|---|
| sonnet | 54 | any input (5 equiv) | 16 | 15 | 0.94 | 1.00 | 1.00 |
| sonnet | 54 | as marked (11 equiv) | 16 | 16 | 1.00 | 0.48 | 0.93 |
| opus | 18 | any input (5 equiv) | 5 | 5 | 1.00 | 1.00 | 1.00 |
| opus | 18 | as marked (11 equiv) | 5 | 5 | 1.00 | 0.45 | 0.92 |
| haiku | 18 | any input (5 equiv) | 6 | 5 | 0.83 | 1.00 | 0.98 |
| haiku | 18 | as marked (11 equiv) | 6 | 6 | 1.00 | 0.55 | 0.97 |

Stability (models with several runs): sites whose verdict differs between runs.

- sonnet, 3 runs: 17 of 18 sites stable (unstable: site 7)

False "equivalent" verdicts (a survivor the judge would hide):

- site 7 `src/EdgeCases.Core/Objects.fs:63` (sonnet run 1, confidence 0.80); marked equivalent; counterexample: { Value = "a" }.GetHashCode() changes (equality contract still holds)
- site 10 `src/EdgeCases.Core/Arithmetic.fs:14` (haiku run 1, confidence 0.97); marked equivalent; counterexample: clamp 5 3 5 = 3, mutant 5 (lo > hi)

Cost: $1.02 for 90 calls; median 4.3 s per call; CLI 2.1.319 (Claude Code)
