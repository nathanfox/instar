#!/usr/bin/env bash
# Copies the F# and C# benchmark solutions into fixtures/ (git-ignored) unchanged and builds them in Debug.
# Also builds the switch helper from PoC 1.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
RESEARCH="${RESEARCH:-$HERE/../../../fsharp-mutate-research}"
dotnet build "$HERE/../warm-host/MutantControl" -c Release -o "$HERE/fixtures/MutantControl" -nologo -v q > /dev/null
make() { # name, source dir, solution file
  local dest="$HERE/fixtures/$1"
  rm -rf "$dest" && mkdir -p "$dest"
  rsync -a --exclude bin --exclude obj --exclude TestResults --exclude StrykerOutput "$2/" "$dest/"
  (cd "$dest" && dotnet build "$3" -c Debug -nologo -v q 2>&1 | grep -E ' error |Build succeeded' | sort -u)
}
make fs "$RESEARCH/samples/EdgeCases" EdgeCases.slnx
make cs "$HERE/../../bench/EdgeCasesCSharp" EdgeCasesCSharp.slnx
