#!/usr/bin/env bash
# M4 D9: Stryker.NET's reports as fixtures for Instar.Report's reader tests. Runs a Stryker.NET release over the C#
# benchmark as bench/run-stryker.sh does (the same (test project, library) pairs) and keeps each JSON report as
# tests/Instar.Report.Tests/fixtures/stryker/<version>/<pair>.json, with the repository's absolute root rewritten to
# /work/instar: Stryker.NET writes absolute paths, and no machine path goes into git. Fails if one is left.
# Also writes runs.txt there: the release, the runner, and each pair's exit code, time and mutant count.
#
# Usage: bench/stryker-fixtures.sh [--version <release>] [--runner mtp|vstest] [--pairs <pair,...>] [--out <folder>]
#   --version  a Stryker.NET release, installed under a temporary tool path; by default the pin in dotnet-tools.json,
#              run as the local tool
#   --runner   the test runner (default mtp); releases before 5.0 have only vstest and no --test-runner option
#   --pairs    only these pairs, named <test project>--<library> (for a release that can run only some)
#   --out      the fixture folder (default tests/Instar.Report.Tests/fixtures/stryker/<version>)
#
# Moving the pin (M3 D7): regenerate the fixtures with this script, check the reader tests and commit both.
set -uo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SUITE="$ROOT/bench/EdgeCasesCSharp"
NEUTRAL=/work/instar

usage() {
  echo "usage: bench/stryker-fixtures.sh [--version <release>] [--runner mtp|vstest] [--pairs <pair,...>] [--out <folder>]" >&2
  exit 2
}

version="" runner=mtp only="" out=""
while [ $# -gt 0 ]; do
  [ $# -ge 2 ] || usage
  case "$1" in
    --version) version="$2" ;;
    --runner) runner="$2" ;;
    --pairs) only="$2" ;;
    --out) out="$2" ;;
    *) usage ;;
  esac
  shift 2
done
case "$runner" in mtp | vstest) ;; *) usage ;; esac

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

pinned="$(sed -n '/"dotnet-stryker"/,/}/s/.*"version": *"\([^"]*\)".*/\1/p' "$ROOT/dotnet-tools.json")"
if [ -z "$version" ] || [ "$version" = "$pinned" ]; then
  version="$pinned"
  (cd "$ROOT" && dotnet tool restore > /dev/null) || { echo "dotnet tool restore failed" >&2; exit 1; }
  stryker=(dotnet stryker)
else
  dotnet tool install dotnet-stryker --version "$version" --tool-path "$work/tool" > "$work/install.txt" 2>&1 ||
    { cat "$work/install.txt" >&2; echo "cannot install Stryker.NET $version" >&2; exit 1; }
  stryker=("$work/tool/dotnet-stryker")
fi
out="${out:-$ROOT/tests/Instar.Report.Tests/fixtures/stryker/$version}"
mkdir -p "$out"
rm -f "$out"/*.json "$out/runs.txt"

# The same pairs as bench/run-stryker.sh, which explains the solution-mode one.
PAIRS=(
  "EdgeCases.Tests.XunitV3:EdgeCases.Core"
  "EdgeCases.Tests.CsCheck:EdgeCases.Core"
  "EdgeCases.Tests.NUnit:EdgeCases.Core"
  "EdgeCases.Tests.TUnit:EdgeCases.Core"
  "EdgeCases.Tests.MSTest:EdgeCases.Core"
  "EdgeCases.Tests.MSTest:EdgeCases.Inline:sln"
  "EdgeCases.Tests.MSTest:EdgeCases.Multi"
)
runnerArgs=()
# Releases before 5.0 have neither option.
[ "$runner" = mtp ] && runnerArgs=(--test-runner mtp --skip-version-check)

{
  echo "Stryker.NET $version, runner $runner, $(date -u +%Y-%m-%dT%H:%M:%SZ)"
  echo "SDK $(cd "$SUITE" && dotnet --version)"
} > "$out/runs.txt"
failed=0
for pair in "${PAIRS[@]}"; do
  IFS=: read -r tests lib mode <<< "$pair"
  name="$tests--$lib"
  if [ -n "$only" ] && [[ ",$only," != *",$name,"* ]]; then continue; fi
  if [ "$mode" = "sln" ]; then
    dir="$SUITE"; target=(--solution EdgeCasesCSharp.slnx --project "$lib.csproj")
  else
    dir="$SUITE/tests/$tests"; target=(--project "$lib.csproj")
  fi
  t0=$(date +%s)
  (cd "$dir" && "${stryker[@]}" ${runnerArgs[@]+"${runnerArgs[@]}"} "${target[@]}" --target-framework net10.0 \
      --reporter json --output "$work/$name" > "$work/$name.log" 2>&1)
  code=$?
  seconds=$(( $(date +%s) - t0 ))
  report="$work/$name/reports/mutation-report.json"
  if [ "$code" != 0 ] || [ ! -f "$report" ]; then
    echo "$name: exit $code, ${seconds}s, no report" | tee -a "$out/runs.txt"
    grep -m 3 -iE "exception|error" "$work/$name.log" >&2
    tail -20 "$work/$name.log" >&2
    failed=1
    continue
  fi
  # Absolute paths are written as JSON strings, `/`-separated on macOS and Linux.
  sed "s|$ROOT/|$NEUTRAL/|g; s|\"$ROOT\"|\"$NEUTRAL\"|g" "$report" > "$out/$name.json"
  mutants=$(grep -o '"mutatorName"' "$out/$name.json" | wc -l | tr -d ' ')
  echo "$name: exit 0, ${seconds}s, $mutants mutants" | tee -a "$out/runs.txt"
done

# No machine path may be left: the home folder, the temporary folder or the repository's own root.
for machine in "$HOME" "${TMPDIR:-/tmp}" "$ROOT" /private/var/folders; do
  machine="${machine%/}"
  if grep -l -F "$machine" "$out"/*.json 2> /dev/null; then
    echo "FAIL: a fixture still holds $machine" >&2
    exit 1
  fi
done
exit "$failed"
