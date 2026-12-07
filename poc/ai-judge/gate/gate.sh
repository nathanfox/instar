#!/usr/bin/env bash
# PoC 4, part 3: CI-style gate over declared mutants. Builds the PoC 2 schemata for a copy of the F# benchmark, runs
# only the mutants declared in declared.txt through the PoC 1 warm host. Exit 1: a declared mutant survived;
# exit 2: the gate itself couldn't run (build, generation or host failure).
set -uo pipefail
shopt -s nullglob
HERE="$(cd "$(dirname "$0")" && pwd)"
POC="$HERE/../.."
FX="$HERE/fixture"; GEN="$HERE/out"; OUT="${1:-$HERE/../results/gate-$(date +%Y%m%d-%H%M%S)}"
mkdir -p "$OUT"
for p in "$POC/typed-schemata/Generator" "$POC/warm-host/Host"; do
  dotnet build "$p" -c Release -nologo -v q > /dev/null || { echo "build failed: $p"; exit 2; }
done
dotnet build "$POC/warm-host/MutantControl" -c Release -o "$HERE/control" -nologo -v q > /dev/null || { echo "build failed: MutantControl"; exit 2; }
# Reports from an earlier run in the same folder would be read as this run's.
rm -f "$OUT"/*.warm.json "$OUT"/*.coverage.txt
GENERATOR="dotnet $POC/typed-schemata/Generator/bin/Release/net10.0/Generator.dll"

rm -rf "$FX" "$GEN" && mkdir -p "$FX"
rsync -a --exclude bin --exclude obj --exclude TestResults "$POC/../bench/EdgeCases/" "$FX/"
(cd "$FX" && dotnet build EdgeCases.slnx -c Debug -nologo -v q > /dev/null) || { echo "plain build failed"; exit 2; }
$GENERATOR --root "$FX" --out "$GEN" > "$OUT/generate.log" 2>&1 || { echo "generate failed"; exit 2; }
: > "$GEN.drop"
for round in 0 1 2 3; do
  (cd "$FX" && dotnet build EdgeCases.slnx -c Debug --no-restore --no-incremental -nologo -v q -clp:NoSummary \
     -p:CustomAfterMicrosoftCommonTargets="$POC/typed-schemata/instar.targets" -p:InstarOutDir="$GEN" \
     -p:InstarMutantControl="$HERE/control/Instar.MutantControl.dll" > "$OUT/build-$round.log" 2>&1) && break
  [ $round = 3 ] && { echo "instrumented build still failing"; exit 2; }
  $GENERATOR --root "$FX" --out "$GEN" --map-errors "$OUT/build-$round.log" >> "$GEN.drop" 2>/dev/null
  $GENERATOR --root "$FX" --out "$GEN" --drop "$GEN.drop" > "$OUT/generate.log" 2>&1
done

dotnet fsi "$HERE/gate.fsx" select "$HERE/declared.txt" "$GEN/manifest.json" "$OUT/declared-mutants.json" || { echo "select failed"; exit 2; }
for t in "$FX"/tests/*/; do
  t=$(basename "$t")
  dotnet "$POC/warm-host/Host/bin/Release/net10.0/Host.dll" --tests "$FX/tests/$t/bin/Debug/net10.0/$t.dll" \
    --manifest "$OUT/declared-mutants.json" --source "$FX" --out "$OUT" --modes warm > "$OUT/$t.stdout" 2>&1 \
    || { echo "host failed for $t (see $OUT/$t.stdout)"; exit 2; }  # a broken setup must not look like a test gap
done
dotnet fsi "$HERE/gate.fsx" check "$HERE/declared.txt" "$OUT/declared-mutants.json" "$OUT"/*.warm.json
