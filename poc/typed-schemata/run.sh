#!/usr/bin/env bash
# PoC 2 pipeline, per fixture: timed plain build, generate schemata, instrumented build with rollback rounds
# (compile errors -> sites dropped -> regenerate), then every test project through the PoC 1 warm host, then
# compare.fsx over ALL markers. Run ./make-fixtures.sh first.
set -uo pipefail
shopt -s nullglob
HERE="$(cd "$(dirname "$0")" && pwd)"
# The F# benchmarks are Instar's copies (bench/), fixed after PoC 3; the research repo keeps the originals.
BENCH="$HERE/../../bench"
OUT="$HERE/results/$(date +%Y%m%d-%H%M%S)"
MODES="${MODES:-warm}"
mkdir -p "$OUT/raw"
dotnet build "$HERE/Generator" -c Release -nologo -v q > /dev/null
dotnet build "$HERE/../warm-host/Host" -c Release -nologo -v q > /dev/null
GEN="dotnet $HERE/Generator/bin/Release/net10.0/Generator.dll"
HOST="$HERE/../warm-host/Host/bin/Release/net10.0/Host.dll"
DLL="$HERE/fixtures/MutantControl/Instar.MutantControl.dll"
now() { python3 -c 'import time; print(time.time())'; }
secs() { python3 -c "print(f'{$2 - $1:.1f}')"; }

fixture() { # name, solution, original source root, test projects...
  local name=$1 sln=$2 src=$3; shift 3
  local fx="$HERE/fixtures/$name" gen="$HERE/out/$name" raw="$OUT/raw/$name" drop="$HERE/out/$name.drop"
  mkdir -p "$raw"; rm -rf "$gen"; : > "$drop"
  echo "== $name"
  local t0=$(now)
  (cd "$fx" && dotnet build "$sln" -c Debug --no-restore --no-incremental -nologo -v q -clp:NoSummary > "$raw/build-plain.log" 2>&1) \
    || { echo "plain build failed"; return 1; }
  local plain=$(secs $t0 $(now))
  t0=$(now); $GEN --root "$fx" --out "$gen" > "$raw/generate.log" 2>&1 || { echo "generate failed"; cat "$raw/generate.log"; return 1; }
  echo "generate: $(secs $t0 $(now)) s; $(grep '^generated' "$raw/generate.log")"
  local round=0 built=""
  while [ $round -le 3 ]; do
    t0=$(now)
    if (cd "$fx" && dotnet build "$sln" -c Debug --no-restore --no-incremental -nologo -v q -clp:NoSummary \
          -p:CustomAfterMicrosoftCommonTargets="$HERE/instar.targets" -p:InstarOutDir="$gen" -p:InstarMutantControl="$DLL" \
          > "$raw/build-round$round.log" 2>&1); then
      built=$(secs $t0 $(now)); break
    fi
    local new; new=$($GEN --root "$fx" --out "$gen" --map-errors "$raw/build-round$round.log" 2> "$raw/unmapped-round$round.txt")
    echo "round $round: $(grep -c ' error ' "$raw/build-round$round.log") error lines -> drop sites: $(echo $new | tr '\n' ' ')"
    [ -s "$raw/unmapped-round$round.txt" ] && { echo "  unmapped errors:"; sed 's/^/    /' "$raw/unmapped-round$round.txt" | cut -c1-300; }
    [ -z "$new" ] && { echo "no sites to drop; giving up"; return 1; }
    echo "$new" >> "$drop"
    $GEN --root "$fx" --out "$gen" --drop "$drop" > "$raw/generate.log" 2>&1
    round=$((round + 1))
  done
  [ -z "$built" ] && { echo "still failing after $round rounds"; return 1; }
  echo "build: plain $plain s, instrumented $built s, rollback rounds $round"
  cp "$gen/manifest.json" "$gen/sites.json" "$raw/"
  local hostfail=0 # the fixture fails if any host did
  for t in "$@"; do
    dotnet "$HOST" --tests "$fx/tests/$t/bin/Debug/net10.0/$t.dll" --manifest "$gen/manifest.json" --source "$src" \
      --out "$raw" --modes "$MODES" > "$raw/$t.stdout" 2>&1
    local rc=$?
    grep -E '^(baseline|covered|warm baseline)' "$raw/$t.stdout" | sed "s/^/$t: /"
    [ $rc -eq 0 ] || { echo "HOST FAILED (exit $rc) for $t: see $raw/$t.stdout"; hostfail=1; }
  done
  for mode in ${MODES//,/ }; do
    local args=(); for f in "$raw"/*."$mode".json; do args+=(--stryker "$f"); done
    [ ${#args[@]} -gt 0 ] || { echo "$name $mode: NO REPORTS to score"; return 1; }
    local card="$OUT/scorecard-$name.md"; [ "$mode" = warm ] || card="$OUT/scorecard-$name-$mode.md"
    dotnet fsi "$HERE/../../tools/compare/compare.fsx" --source "$src" "${args[@]}" --out "$card" > /dev/null
    echo "$name $mode: $(grep -E '^\| (Correct|Equivalent|False kills|False survivors|Reported no-coverage|Sites that should|\.\.\.of which|Mutants where none|Dropped)' "$card" | sed 's/^| //; s/ | /=/; s/ |$//' | tr '\n' ';')"
  done
  return $hostfail
}

failed=0
fixture fs EdgeCases.slnx "$BENCH/EdgeCases" \
  EdgeCases.Tests.Expecto EdgeCases.Tests.XunitV3 EdgeCases.Tests.NUnit EdgeCases.Tests.MSTest EdgeCases.Tests.FsCheck || failed=1
fixture paket Inventory.slnx "$BENCH/EdgeCasesPaket" Inventory.Tests Inventory.Tests.NUnit || failed=1
echo "results: $OUT"
exit $failed
