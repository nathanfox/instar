# M4's pilot: measured usage

From `tools/rank-eval/out/pilot/20261223-061608/calls.jsonl` (not in git), written by `pilot.fsx`.
Tokens are the asked model's: in = input + cache writes + cache reads. The CLI's other models (its own
Haiku) are counted apart. Costs are as the CLI reports them, at API rates.

## Per model

| Model | Calls | Not asked | Verdicts | Failed | Agree with the truth | In, mean (max) | Out, mean (max) | Cost | Cost a call, mean (max) | The CLI's other models | Time, median (max) |
|---|---|---|---|---|---|---|---|---|---|---|---|
| claude-haiku-5-5 | 15 | 0 | 15 | 0 | 14 of 15 | 20,432 (64,667) | 1,880 (12,387) | $0.0585 | $0.0039 ($0.0120) | $0.0000 | 5.8 s (59.6 s) |
| claude-sonnet-5-5 | 15 | 0 | 15 | 0 | 15 of 15 | 10,472 (32,588) | 620 (1,595) | $0.6973 | $0.0465 ($0.1380) | $0.0165 | 5.9 s (15.4 s) |
| claude-opus-5-5 | 15 | 0 | 15 | 0 | 15 of 15 | 10,467 (32,586) | 760 (2,405) | $1.4197 | $0.0946 ($0.2738) | $0.0166 | 7.4 s (26.5 s) |

In all: 45 calls sent, $2.1755.

## Per call

| Survivor | Set | Prompt bytes | Model | Verdict | Confidence | Truth | In | Out | Cost | Time | Attempts | Error |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| fsharplint-m2#1040 | acceptance | 4,133 | claude-haiku-5-5 | not_equivalent | 0.60 | not_equivalent | 5,437 | 1,297 | $0.0015 | 6.8 s | 1 |  |
| fsharplint-m2#1040 | acceptance | 4,133 | claude-sonnet-5-5 | not_equivalent | 0.80 | not_equivalent | 2,977 | 865 | $0.0209 | 7.9 s | 1 |  |
| fsharplint-m2#1040 | acceptance | 4,133 | claude-opus-5-5 | not_equivalent | 0.85 | not_equivalent | 2,969 | 1,379 | $0.0517 | 15.0 s | 1 |  |
| fsharplint-m2#1756 | acceptance | 19,057 | claude-haiku-5-5 | equivalent | 0.60 | not_equivalent | 20,347 | 1,365 | $0.0036 | 8.3 s | 1 |  |
| fsharplint-m2#1756 | acceptance | 19,057 | claude-sonnet-5-5 | not_equivalent | 0.80 | not_equivalent | 10,433 | 570 | $0.0455 | 7.2 s | 1 |  |
| fsharplint-m2#1756 | acceptance | 19,057 | claude-opus-5-5 | not_equivalent | 0.90 | not_equivalent | 10,425 | 882 | $0.0961 | 11.4 s | 1 |  |
| fsharplint-m6#1768 | acceptance | 27,813 | claude-haiku-5-5 | not_equivalent | 0.85 | not_equivalent | 23,102 | 2,311 | $0.0045 | 10.8 s | 1 |  |
| fsharplint-m6#1768 | acceptance | 27,813 | claude-sonnet-5-5 | not_equivalent | 0.85 | not_equivalent | 11,806 | 918 | $0.0547 | 8.2 s | 1 |  |
| fsharplint-m6#1768 | acceptance | 27,813 | claude-opus-5-5 | not_equivalent | 0.88 | not_equivalent | 11,806 | 1,152 | $0.1129 | 12.9 s | 1 |  |
| fsharplint-m6#263 | acceptance | 73,683 | claude-haiku-5-5 | equivalent | 0.75 | equivalent | 64,667 | 994 | $0.0101 | 5.8 s | 1 |  |
| fsharplint-m6#263 | acceptance | 73,683 | claude-sonnet-5-5 | equivalent | 0.93 | equivalent | 32,588 | 730 | $0.1380 | 7.2 s | 1 |  |
| fsharplint-m6#263 | acceptance | 73,683 | claude-opus-5-5 | equivalent | 0.88 | equivalent | 32,586 | 790 | $0.2738 | 10.5 s | 1 |  |
| fsharpx-m6#386 | acceptance | 13,908 | claude-haiku-5-5 | not_equivalent | 0.85 | not_equivalent | 13,805 | 1,086 | $0.0025 | 6.7 s | 1 |  |
| fsharpx-m6#386 | acceptance | 13,908 | claude-sonnet-5-5 | not_equivalent | 0.70 | not_equivalent | 7,155 | 566 | $0.0321 | 6.8 s | 1 |  |
| fsharpx-m6#386 | acceptance | 13,908 | claude-opus-5-5 | not_equivalent | 0.97 | not_equivalent | 7,147 | 572 | $0.0635 | 7.0 s | 1 |  |
| fsharpx-m6#1291 | acceptance | 30,900 | claude-haiku-5-5 | not_equivalent | 0.97 | not_equivalent | 26,382 | 928 | $0.0043 | 4.5 s | 1 |  |
| fsharpx-m6#1291 | acceptance | 30,900 | claude-sonnet-5-5 | not_equivalent | 0.97 | not_equivalent | 13,447 | 329 | $0.0554 | 4.4 s | 1 |  |
| fsharpx-m6#1291 | acceptance | 30,900 | claude-opus-5-5 | not_equivalent | 0.99 | not_equivalent | 13,444 | 271 | $0.1085 | 4.9 s | 1 |  |
| fsharpx-m2#707 | acceptance | 49,970 | claude-haiku-5-5 | not_equivalent | 0.85 | not_equivalent | 39,809 | 12,387 | $0.0120 | 59.6 s | 1 |  |
| fsharpx-m2#707 | acceptance | 49,970 | claude-sonnet-5-5 | not_equivalent | 0.90 | not_equivalent | 20,157 | 1,595 | $0.0956 | 15.4 s | 1 |  |
| fsharpx-m2#707 | acceptance | 49,970 | claude-opus-5-5 | not_equivalent | 0.85 | not_equivalent | 20,151 | 2,405 | $0.2054 | 26.5 s | 1 |  |
| argu-m6#686 | acceptance | 19,186 | claude-haiku-5-5 | not_equivalent | 0.85 | not_equivalent | 17,792 | 1,691 | $0.0034 | 7.3 s | 1 |  |
| argu-m6#686 | acceptance | 19,186 | claude-sonnet-5-5 | not_equivalent | 0.93 | not_equivalent | 9,143 | 493 | $0.0396 | 5.1 s | 1 |  |
| argu-m6#686 | acceptance | 19,186 | claude-opus-5-5 | not_equivalent | 0.97 | not_equivalent | 9,143 | 442 | $0.0771 | 6.2 s | 1 |  |
| argu-m6#266 | acceptance | 56,071 | claude-haiku-5-5 | not_equivalent | 0.80 | not_equivalent | 49,616 | 1,539 | $0.0081 | 7.7 s | 1 |  |
| argu-m6#266 | acceptance | 56,071 | claude-sonnet-5-5 | not_equivalent | 0.90 | not_equivalent | 25,063 | 708 | $0.1070 | 8.5 s | 1 |  |
| argu-m6#266 | acceptance | 56,071 | claude-opus-5-5 | not_equivalent | 0.93 | not_equivalent | 25,063 | 726 | $0.2117 | 9.6 s | 1 |  |
| fstoolkit-m6#17 | acceptance | 20,552 | claude-haiku-5-5 | not_equivalent | 0.97 | not_equivalent | 16,727 | 756 | $0.0028 | 4.8 s | 1 |  |
| fstoolkit-m6#17 | acceptance | 20,552 | claude-sonnet-5-5 | not_equivalent | 0.99 | not_equivalent | 8,623 | 746 | $0.0400 | 5.9 s | 1 |  |
| fstoolkit-m6#17 | acceptance | 20,552 | claude-opus-5-5 | not_equivalent | 0.98 | not_equivalent | 8,619 | 768 | $0.0794 | 8.6 s | 1 |  |
| EdgeCases#8 | fsharp-bench | 4,659 | claude-haiku-5-5 | not_equivalent | 0.90 | not_equivalent | 6,913 | 1,008 | $0.0014 | 4.6 s | 1 |  |
| EdgeCases#8 | fsharp-bench | 4,659 | claude-sonnet-5-5 | not_equivalent | 0.97 | not_equivalent | 3,714 | 510 | $0.0174 | 5.1 s | 1 |  |
| EdgeCases#8 | fsharp-bench | 4,659 | claude-opus-5-5 | not_equivalent | 0.97 | not_equivalent | 3,710 | 657 | $0.0374 | 7.4 s | 1 |  |
| EdgeCases#10 | fsharp-bench | 4,566 | claude-haiku-5-5 | equivalent | 0.97 | equivalent | 6,791 | 686 | $0.0012 | 3.9 s | 1 |  |
| EdgeCases#10 | fsharp-bench | 4,566 | claude-sonnet-5-5 | equivalent | 0.99 | equivalent | 3,652 | 372 | $0.0158 | 4.1 s | 1 |  |
| EdgeCases#10 | fsharp-bench | 4,566 | claude-opus-5-5 | equivalent | 0.98 | equivalent | 3,650 | 338 | $0.0306 | 5.6 s | 1 |  |
| EdgeCasesPaket#5 | fsharp-bench | 2,818 | claude-haiku-5-5 | equivalent | 0.97 | equivalent | 4,751 | 657 | $0.0009 | 3.3 s | 1 |  |
| EdgeCasesPaket#5 | fsharp-bench | 2,818 | claude-sonnet-5-5 | equivalent | 0.99 | equivalent | 2,636 | 217 | $0.0102 | 3.3 s | 1 |  |
| EdgeCasesPaket#5 | fsharp-bench | 2,818 | claude-opus-5-5 | equivalent | 0.98 | equivalent | 2,623 | 210 | $0.0196 | 4.0 s | 1 |  |
| EdgeCasesCSharp:src/EdgeCases.Core/Arithmetic.cs:19:11 | csharp-bench | 3,654 | claude-haiku-5-5 | equivalent | 0.97 | equivalent | 5,679 | 654 | $0.0011 | 3.0 s | 1 |  |
| EdgeCasesCSharp:src/EdgeCases.Core/Arithmetic.cs:19:11 | csharp-bench | 3,654 | claude-sonnet-5-5 | equivalent | 0.99 | equivalent | 3,092 | 396 | $0.0145 | 4.0 s | 1 |  |
| EdgeCasesCSharp:src/EdgeCases.Core/Arithmetic.cs:19:11 | csharp-bench | 3,654 | claude-opus-5-5 | equivalent | 0.99 | equivalent | 3,088 | 521 | $0.0311 | 5.9 s | 1 |  |
| EdgeCasesCSharp:src/EdgeCases.Core/Async.cs:39:28 | csharp-bench | 3,130 | claude-haiku-5-5 | not_equivalent | 0.97 | not_equivalent | 4,657 | 836 | $0.0010 | 4.8 s | 1 |  |
| EdgeCasesCSharp:src/EdgeCases.Core/Async.cs:39:28 | csharp-bench | 3,130 | claude-sonnet-5-5 | not_equivalent | 0.98 | not_equivalent | 2,589 | 283 | $0.0105 | 3.0 s | 1 |  |
| EdgeCasesCSharp:src/EdgeCases.Core/Async.cs:39:28 | csharp-bench | 3,130 | claude-opus-5-5 | not_equivalent | 0.99 | not_equivalent | 2,581 | 294 | $0.0209 | 4.5 s | 1 |  |

## The evaluation, estimated again

Per model, a straight line through the answered calls' cost and time against prompt size (bytes sent:
system prompt, prompt and schema), applied to each saved prompt's size.

| Model | Cost a call | Time a call |
|---|---|---|
| claude-haiku-5-5 | $0.0006 + $0.0001 a KB | 3.9 s + 0.25 s a KB |
| claude-sonnet-5-5 | $0.0075 + $0.0018 a KB | 4.6 s + 0.08 s a KB |
| claude-opus-5-5 | $0.0167 + $0.0035 a KB | 6.7 s + 0.12 s a KB |

| D10 option | Calls | Cost | Time, 4 at a time |
|---|---|---|---|
| A: three sets; Haiku ×3, Sonnet ×3, Opus ×1 | 1008 | $34.56 | 34 min |
| B: three sets; Sonnet ×3 | 432 | $19.61 | 11 min |
| C: the F# benchmark only; Haiku ×3, Sonnet ×3, Opus ×1 | 161 | $1.66 | 3 min |

Option A by set and model:

| Set | Model | Calls | Cost |
|---|---|---|---|
| fsharp-bench | claude-haiku-5-5 | 69 | $0.08 |
| fsharp-bench | claude-sonnet-5-5 | 69 | $0.93 |
| fsharp-bench | claude-opus-5-5 | 23 | $0.66 |
| csharp-bench | claude-haiku-5-5 | 63 | $0.07 |
| csharp-bench | claude-sonnet-5-5 | 63 | $0.80 |
| csharp-bench | claude-opus-5-5 | 21 | $0.57 |
| acceptance | claude-haiku-5-5 | 300 | $1.50 |
| acceptance | claude-sonnet-5-5 | 300 | $17.88 |
| acceptance | claude-opus-5-5 | 100 | $12.09 |
