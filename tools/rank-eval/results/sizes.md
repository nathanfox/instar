# Prompt sizes and test excerpts

Written by `prompts.fsx` (M4 T1), prompt version `m4-t1`, with no model calls. D4's limits: the file whole up to 64 KB, test excerpts up to 16 KB, the first 50 test names. Sizes are of what one call sends: the system prompt, the prompt and the schema. Tokens are estimated at 3.5 bytes each; the pilot measures them.

## Sizes

| Set | Survivors | Median KB | 90th pct KB | Max KB | Median tokens | Max tokens | Files over 64 KB | Excerpts, median KB | Excerpts, max KB | Excerpts cut at 16 KB | ...by name alone over 16 KB |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| fsharp-bench | 23 | 3.2 | 4.5 | 4.5 | 931 | 1331 | 0 | 0.4 | 1.8 | 0 | 0 |
|   EdgeCases | 21 | 3.6 | 4.5 | 4.5 | 1053 | 1331 | 0 | 0.4 | 1.8 | 0 | 0 |
|   EdgeCasesPaket | 2 | 2.8 | 3.2 | 3.2 | 805 | 931 | 0 | 0.7 | 1.1 | 0 | 0 |
| csharp-bench | 21 | 2.8 | 3.6 | 3.7 | 824 | 1075 | 0 | 0.3 | 1.4 | 0 | 0 |
| acceptance | 100 | 27.1 | 54.7 | 72.0 | 7931 | 21052 | 0 | 3.6 | 77.6 | 9 | 0 |
|   argu | 17 | 33.8 | 54.7 | 54.8 | 9891 | 16020 | 0 | 5.8 | 16.1 | 1 | 0 |
|   fstoolkit | 3 | 20.1 | 27.9 | 27.9 | 5872 | 8172 | 0 | 4.2 | 7.3 | 0 | 0 |
|   fsharpx | 31 | 30.2 | 43.7 | 48.8 | 8829 | 14277 | 0 | 3.2 | 77.6 | 5 | 0 |
|   fsharplint | 49 | 22.7 | 59.2 | 72.0 | 6648 | 21052 | 0 | 3.1 | 58.3 | 3 | 0 |
| reference runs | 1723 | 26.6 | 54.7 | 72.0 | 7771 | 21052 | 0 | 4.6 | 288.0 | 188 | 26 |
|   argu | 202 | 36.1 | 54.8 | 55.3 | 10567 | 16191 | 0 | 13.2 | 34.0 | 15 | 7 |
|   fstoolkit | 10 | 29.8 | 44.3 | 44.6 | 8715 | 13044 | 0 | 3.3 | 42.2 | 2 | 0 |
|   fsharpx | 496 | 30.0 | 46.8 | 64.6 | 8763 | 18890 | 0 | 3.6 | 288.0 | 63 | 19 |
|   fsharplint | 1015 | 22.3 | 59.2 | 72.0 | 6523 | 21052 | 0 | 4.6 | 59.9 | 108 | 0 |

## F# test excerpts

By name: the first 50 covering tests looked up by name in their test projects' sources. "At a test's definition": the line found, or one of the two before it, starts a definition, calls an Expecto-style `test...` function or has a test attribute (a check on where the search lands). By binding: the mutant's enclosing binding's name written as a word in those sources. "Ambiguous" counts tests found in more than one equally likely place (the first is taken). Excerpts take the tests found by name first, in test order, then the binding's mentions.

| Set | Survivors | Test names found | ...at a test's definition | Survivors with a test found by name | Bindings found | Survivors with any excerpt | ...by binding only | Ambiguous | Binding mentions, median / max lines |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| fsharp-bench | 23 | 67 of 67 (100%) | 67 of 67 (100%) | 21 of 23 (91%) | 18 of 23 (78%) | 21 of 23 (91%) | 0 of 23 (0%) | 9 | 1 / 8 |
|   EdgeCases | 21 | 61 of 61 (100%) | 61 of 61 (100%) | 19 of 21 (90%) | 16 of 21 (76%) | 19 of 21 (90%) | 0 of 21 (0%) | 9 | 1 / 8 |
|   EdgeCasesPaket | 2 | 6 of 6 (100%) | 6 of 6 (100%) | 2 of 2 (100%) | 2 of 2 (100%) | 2 of 2 (100%) | 0 of 2 (0%) | 0 | 2 / 6 |
| acceptance | 100 | 1387 of 1387 (100%) | 1387 of 1387 (100%) | 100 of 100 (100%) | 42 of 98 (43%) | 100 of 100 (100%) | 0 of 100 (0%) | 18 | 0 / 284 |
|   argu | 17 | 368 of 368 (100%) | 368 of 368 (100%) | 17 of 17 (100%) | 4 of 17 (24%) | 17 of 17 (100%) | 0 of 17 (0%) | 0 | 0 / 15 |
|   fstoolkit | 3 | 10 of 10 (100%) | 10 of 10 (100%) | 3 of 3 (100%) | 3 of 3 (100%) | 3 of 3 (100%) | 0 of 3 (0%) | 6 | 16 / 28 |
|   fsharpx | 31 | 261 of 261 (100%) | 261 of 261 (100%) | 31 of 31 (100%) | 19 of 29 (66%) | 31 of 31 (100%) | 0 of 31 (0%) | 4 | 3 / 284 |
|   fsharplint | 49 | 748 of 748 (100%) | 748 of 748 (100%) | 49 of 49 (100%) | 16 of 49 (33%) | 49 of 49 (100%) | 0 of 49 (0%) | 8 | 0 / 128 |
| reference runs | 1723 | 30682 of 30738 (100%) | 30670 of 30682 (100%) | 1721 of 1723 (100%) | 684 of 1666 (41%) | 1721 of 1723 (100%) | 0 of 1723 (0%) | 426 | 0 / 1986 |
|   argu | 202 | 5503 of 5503 (100%) | 5503 of 5503 (100%) | 202 of 202 (100%) | 34 of 200 (17%) | 202 of 202 (100%) | 0 of 202 (0%) | 0 | 0 / 137 |
|   fstoolkit | 10 | 58 of 114 (51%) | 58 of 58 (100%) | 8 of 10 (80%) | 8 of 10 (80%) | 8 of 10 (80%) | 0 of 10 (0%) | 19 | 8 / 176 |
|   fsharpx | 496 | 5085 of 5085 (100%) | 5073 of 5085 (100%) | 496 of 496 (100%) | 259 of 479 (54%) | 496 of 496 (100%) | 0 of 496 (0%) | 55 | 1 / 1986 |
|   fsharplint | 1015 | 20036 of 20036 (100%) | 20036 of 20036 (100%) | 1015 of 1015 (100%) | 383 of 977 (39%) | 1015 of 1015 (100%) | 0 of 1015 (0%) | 352 | 0 / 128 |

## The evaluation's cost (D10's option A)

At API rates. Per call: the prompt's estimated tokens at the model's input price, plus the output part of PoC 4's measured mean cost per call (Haiku $0.00113, Sonnet $0.00954, Opus $0.02715 in all, at about 902 tokens in). Haiku and Sonnet 3 runs each, Opus 1.

Expected, with PoC 4's output per call:

| Calls for | Calls | Haiku | Sonnet | Opus | Total |
| --- | --- | --- | --- | --- | --- |
| F# benchmark | 161 | $0.08 | $0.67 | $0.63 | $1.38 |
| C# benchmark | 147 | $0.07 | $0.59 | $0.57 | $1.23 |
| 100 acceptance survivors | 700 | $0.57 | $7.42 | $5.76 | $13.75 |
| Smoke calls (T3, T5), Sonnet | 30 | $0.00 | $0.29 | $0.00 | $0.29 |
| Pilot | 45 | $0.02 | $0.30 | $0.71 | $1.03 |
| **Total** | **1083** |  |  |  | **$17.68** |

High, with three times PoC 4's output per call:

| Calls for | Calls | Haiku | Sonnet | Opus | Total |
| --- | --- | --- | --- | --- | --- |
| F# benchmark | 161 | $0.22 | $1.74 | $1.71 | $3.67 |
| C# benchmark | 147 | $0.20 | $1.57 | $1.55 | $3.32 |
| 100 acceptance survivors | 700 | $1.19 | $12.06 | $10.46 | $23.72 |
| Smoke calls (T3, T5), Sonnet | 30 | $0.00 | $0.75 | $0.00 | $0.75 |
| Pilot | 45 | $0.06 | $0.53 | $1.42 | $2.00 |
| **Total** | **1083** |  |  |  | **$33.47** |
