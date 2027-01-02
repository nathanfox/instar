#!/usr/bin/env bash
# Runs Stryker.NET (pinned in dotnet-tools.json) over the C# EdgeCases benchmark, one run per
# (test project, library project) pair, then scores the merged reports against the //@ markers.
# Usage: bench/run-stryker.sh [extra stryker args...]
set -uo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SUITE="$ROOT/bench/EdgeCasesCSharp"
OUT="$ROOT/bench/results/stryker-$(date +%Y%m%d-%H%M%S)"
mkdir -p "$OUT"
cd "$ROOT" && dotnet tool restore > /dev/null

PAIRS=(
  "EdgeCases.Tests.XunitV3:EdgeCases.Core"
  "EdgeCases.Tests.CsCheck:EdgeCases.Core"
  "EdgeCases.Tests.NUnit:EdgeCases.Core"
  "EdgeCases.Tests.TUnit:EdgeCases.Core"
  "EdgeCases.Tests.MSTest:EdgeCases.Core"
  # Stryker can't mutate a library the test project reaches only through another project: run from the test
  # project, or from the library with --test-project, it fails with "Could not find an assembly reference to a
  # mutable assembly ... No project found". Solution mode (":sln") works, on a solution of only the library and the
  # test project (<library>.slnx): since 5.3.0 Stryker.NET refuses --project there, and would mutate every library of
  # EdgeCasesCSharp.slnx. The solution has to be in the suite's folder: Stryker.NET 5.2.0 and 5.3.0 didn't find the
  # test project's build from a subfolder.
  "EdgeCases.Tests.MSTest:EdgeCases.Inline:sln"
  "EdgeCases.Tests.MSTest:EdgeCases.Multi"
)

start=$(date +%s)
reports=()
for pair in "${PAIRS[@]}"; do
  IFS=: read -r tests lib mode <<< "$pair"; name="$tests--$lib"
  t0=$(date +%s)
  if [ "$mode" = "sln" ]; then
    dir="$SUITE"; target=(--solution "$lib.slnx")
  else
    dir="$SUITE/tests/$tests"; target=(--project "$lib.csproj")
  fi
  (cd "$dir" && dotnet stryker \
      --test-runner mtp "${target[@]}" --target-framework net10.0 \
      --reporter json --reporter html --reporter progress \
      --output "$OUT/$name" "$@" > "$OUT/$name.log" 2>&1)
  echo "exit=$? seconds=$(( $(date +%s) - t0 ))" >> "$OUT/$name.log"
  echo "$name: $(tail -1 "$OUT/$name.log")"
  r="$OUT/$name/reports/mutation-report.json"
  [ -f "$r" ] && reports+=(--stryker "$r")
done
echo "total seconds=$(( $(date +%s) - start ))" | tee "$OUT/timing.txt"

dotnet fsi "$ROOT/tools/compare/compare.fsx" --source "$SUITE" "${reports[@]}" --out "$OUT/scorecard.md"
echo "scorecard: $OUT/scorecard.md"
