#!/usr/bin/env bash
# PoC 3 pipeline, per fixture: instrument the compiled libraries with IL schemata, copy the instrumented assemblies
# (and the switch) over the originals in every test bin folder, run each test project through the PoC 1 warm host,
# score with compare.fsx over ALL markers, then run TCE on the original assemblies.
# Run ./make-fixtures.sh first (it rebuilds clean copies, undoing the overwrite).
set -uo pipefail
shopt -s nullglob
HERE="$(cd "$(dirname "$0")" && pwd)"
# The F# benchmarks are Instar's copies (bench/), fixed after PoC 3; the research repo keeps the originals.
BENCH="$HERE/../../bench"
OUT="$HERE/results/$(date +%Y%m%d-%H%M%S)"
mkdir -p "$OUT/raw"
dotnet build "$HERE/IlLab" -c Release -nologo -v q > /dev/null
dotnet build "$HERE/../warm-host/Host" -c Release -nologo -v q > /dev/null
LAB="dotnet $HERE/IlLab/bin/Release/net10.0/IlLab.dll"
HOST="$HERE/../warm-host/Host/bin/Release/net10.0/Host.dll"
CONTROL="$HERE/fixtures/MutantControl/Instar.MutantControl.dll"

failed=0

fixture() { # name, original source root, "libraries", "test projects"
  local name=$1 src=$2 fx="$HERE/fixtures/$1" raw="$OUT/raw/$1" gen="$HERE/out/$1"
  local libs=() tests=($4)
  for l in $3; do libs+=("$fx/src/$l/bin/Debug/net10.0/$l.dll"); done
  local probe="$fx/tests/${tests[0]}/bin/Debug/net10.0"
  mkdir -p "$raw"; rm -rf "$gen"
  echo "== $name"
  # TCE first: it reads the original assemblies, which the deploy step below overwrites.
  local hostfail=0
  $LAB tce --root "$fx" --out "$gen/tce" --probe "$probe" "${libs[@]}" > "$raw/tce.log" 2>&1 || { echo "TCE FAILED"; tail -5 "$raw/tce.log"; hostfail=1; }
  tail -1 "$raw/tce.log"
  $LAB instrument --root "$fx" --out "$gen" --probe "$probe" --control "$CONTROL" "${libs[@]}" > "$raw/instrument.log" 2>&1 \
    || { echo "instrument failed"; cat "$raw/instrument.log"; return 1; }
  head -1 "$raw/instrument.log"
  cp "$gen/manifest.json" "$gen/sites.json" "$gen/tce/tce.json" "$raw/" 2>/dev/null
  for t in "${tests[@]}"; do
    local bin="$fx/tests/$t/bin/Debug/net10.0"
    for f in "$gen"/*.dll; do [ -f "$bin/$(basename "$f")" ] && cp "$f" "${f%.dll}.pdb" "$bin/"; done
    cp "$CONTROL" "$bin/"
  done
  for t in "${tests[@]}"; do
    # The IL rewrite adds a reference the test app's deps.json doesn't list; a startup hook loads the switch first.
    DOTNET_STARTUP_HOOKS="$CONTROL" dotnet "$HOST" --tests "$fx/tests/$t/bin/Debug/net10.0/$t.dll" --manifest "$gen/manifest.json" --source "$src" \
      --out "$raw" --modes warm > "$raw/$t.stdout" 2>&1
    local rc=$?
    grep -E '^(baseline|covered|warm baseline)' "$raw/$t.stdout" | sed "s/^/$t: /"
    [ $rc -eq 0 ] || { echo "HOST FAILED (exit $rc) for $t: see $raw/$t.stdout"; hostfail=1; }
  done
  local args=(); for f in "$raw"/*.warm.json; do args+=(--stryker "$f"); done
  [ ${#args[@]} -gt 0 ] || { echo "$name: NO REPORTS to score"; return 1; }
  dotnet fsi "$HERE/../../tools/compare/compare.fsx" --source "$src" "${args[@]}" --out "$OUT/scorecard-$name.md" > /dev/null
  echo "$name: $(grep -E '^\| (Sites that should|\.\.\.of which|Mutants reported|Correct|Equivalent|False kills|False survivors|Killed where|Other wrong|Reported no-coverage|Other unexpected|Mutants where none|Dropped|Mutants on unmarked)' "$OUT/scorecard-$name.md" | sed 's/^| //; s/ | /=/; s/ |$//' | tr '\n' ';')"
  return $hostfail
}

fixture fs "$BENCH/EdgeCases" "EdgeCases.Core EdgeCases.Inline EdgeCases.Sig EdgeCases.Multi" \
  "EdgeCases.Tests.Expecto EdgeCases.Tests.XunitV3 EdgeCases.Tests.NUnit EdgeCases.Tests.MSTest EdgeCases.Tests.FsCheck" || failed=1
fixture cs "$HERE/../../bench/EdgeCasesCSharp" "EdgeCases.Core EdgeCases.Inline EdgeCases.Multi" \
  "EdgeCases.Tests.XunitV3 EdgeCases.Tests.NUnit EdgeCases.Tests.MSTest EdgeCases.Tests.TUnit EdgeCases.Tests.CsCheck" || failed=1
echo "results: $OUT"
exit $failed
