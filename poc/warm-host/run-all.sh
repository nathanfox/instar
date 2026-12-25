#!/usr/bin/env bash
# Runs the PoC 1 matrix: every test project of every fixture, warm and cold, with the research repo's (private)
# LoadTracer startup hook recording assembly loads. Then scores the warm and cold reports with
# tools/compare/compare.fsx.
# Run ./make-fixtures.sh first.
set -uo pipefail
shopt -s nullglob
HERE="$(cd "$(dirname "$0")" && pwd)"
RESEARCH="${RESEARCH:-$HERE/../../../fsharp-mutate-research}"
# The F# benchmarks are Instar's copies (bench/), fixed after PoC 3; the research repo keeps the originals.
BENCH="$HERE/../../bench"
OUT="$HERE/results/$(date +%Y%m%d-%H%M%S)"
mkdir -p "$OUT/raw"
TRACER_DIR="$HERE/fixtures/LoadTracer"
dotnet build "$RESEARCH/tools/investigate/LoadTracer" -c Release -o "$TRACER_DIR" -nologo -v q > /dev/null
dotnet build "$HERE/Host" -c Release -nologo -v q > /dev/null
HOST="$HERE/Host/bin/Release/net10.0/Host.dll"

run() { # fixture, test project, manifest, original source root
  local dll="$HERE/fixtures/$1/tests/$2/bin/Debug/net10.0/$2.dll"
  echo "== $1 / $2"
  mkdir -p "$OUT/raw/$1"
  dotnet "$HOST" --tests "$dll" --manifest "$HERE/instrumented/mutants-$3.json" --source "$4" \
    --out "$OUT/raw/$1" --load-tracer "$TRACER_DIR/LoadTracer.dll" > "$OUT/raw/$1/$2.stdout" 2>&1
  local rc=$?
  grep -E '^(baseline|covered|warm baseline|warm  #|cold  #)' "$OUT/raw/$1/$2.stdout" | grep -v -E '^(warm|cold)  #.*(Killed|Survived) '
  [ $rc -eq 0 ] || echo "HOST FAILED (exit $rc) for $1/$2: see $OUT/raw/$1/$2.stdout"
}

for t in Expecto XunitV3 NUnit MSTest FsCheck; do run fs "EdgeCases.Tests.$t" fs "$BENCH/EdgeCases"; done
for t in Inventory.Tests Inventory.Tests.NUnit; do run paket "$t" paket "$BENCH/EdgeCasesPaket"; done
for t in XunitV3 NUnit MSTest TUnit CsCheck; do run cs "EdgeCases.Tests.$t" cs "$HERE/../../bench/EdgeCasesCSharp"; done

# Score: only the instrumented files count, so every other marked file is excluded.
score() { # fixture, source root, mode, files kept
  local src=$2 keep=$4 args=() excl=()
  for f in "$OUT/raw/$1"/*."$3".json; do args+=(--stryker "$f"); done
  [ ${#args[@]} -gt 0 ] || { echo "$1 $3: NO REPORTS to score"; return; }
  while IFS= read -r f; do
    rel="${f#$src/}"; [[ " $keep " == *" $rel "* ]] || excl+=(--exclude "$rel")
  done < <(grep -rl '//@' "$src/src")
  dotnet fsi "$HERE/../../tools/compare/compare.fsx" --source "$src" "${args[@]}" ${excl[@]+"${excl[@]}"} --out "$OUT/scorecard-$1-$3.md" > /dev/null
  echo "$1 $3: $(grep -E '^\| (Correct|Equivalent|False kills|False survivors|Reported no-coverage)' "$OUT/scorecard-$1-$3.md" | sed 's/^| //; s/ | /=/; s/ |$//' | tr '\n' ';')"
}
for mode in warm cold; do
  score fs "$BENCH/EdgeCases" $mode "src/EdgeCases.Core/Arithmetic.fs src/EdgeCases.Core/Init.fs src/EdgeCases.Core/Loops.fs"
  score paket "$BENCH/EdgeCasesPaket" $mode "src/Inventory/Stock.fs"
  score cs "$HERE/../../bench/EdgeCasesCSharp" $mode "src/EdgeCases.Core/Arithmetic.cs"
done
echo "results: $OUT"
