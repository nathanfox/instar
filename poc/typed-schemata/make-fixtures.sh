#!/usr/bin/env bash
# Copies the F# benchmark solutions into fixtures/ (git-ignored) unchanged, restores them and does a timed plain
# build, the baseline for the "instrumented compile <= 2x plain" criterion. Also builds the switch helper from PoC 1.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
# The F# benchmarks are Instar's copies (bench/), fixed after PoC 3; the research repo keeps the originals.
BENCH="$HERE/../../bench"
dotnet build "$HERE/../warm-host/MutantControl" -c Release -o "$HERE/fixtures/MutantControl" -nologo -v q > /dev/null

make() { # name, source dir, solution file
  local dest="$HERE/fixtures/$1"
  rm -rf "$dest" && mkdir -p "$dest"
  rsync -a --exclude bin --exclude obj --exclude TestResults "$2/" "$dest/"
  if [ -f "$dest/paket.dependencies" ]; then (cd "$dest" && dotnet tool restore > /dev/null && dotnet paket restore > /dev/null); fi
  (cd "$dest" && dotnet restore "$3" -v q > /dev/null)
  local t0=$(date +%s.%N)
  (cd "$dest" && dotnet build "$3" -c Debug --no-restore --no-incremental -nologo -v q 2>&1 | grep -E ' error |Build succeeded' | sort -u)
  echo "$1 plain build: $(echo "$(date +%s.%N) - $t0" | bc) s"
}

make fs    "$BENCH/EdgeCases"      EdgeCases.slnx
make paket "$BENCH/EdgeCasesPaket" Inventory.slnx
