#!/usr/bin/env bash
# M1 T1: builds the PoC 2 generator twice, as recorded (FCS 43.13.404) and as this spike (FCS 43.14.102), runs both on
# the six targets with the trial's arguments, and compares their output with each output folder's own path
# normalized (the generated .targets files embed it). Only reads the target repositories.
#
# Usage: spikes/fcs-43.14/run.sh [work dir]
# The acceptance repositories must be cloned under $CHECKOUT (default ~/checkout) at their pinned commits, with their
# acceptance/<name>/local.patch applied and their "prepare" commands run.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(cd "$here/../.." && pwd)"
work="${1:-$(mktemp -d)}"
checkout="${CHECKOUT:-$HOME/checkout}"
mkdir -p "$work"

dotnet build "$root/poc/typed-schemata/Generator" -c Release -o "$work/gen-old" -nologo -v q > "$work/build-old.log"
dotnet build "$here" -c Release -o "$work/gen-new" -nologo -v q > "$work/build-new.log"

# target name, root, generator arguments (as in poc/real-world-trial/repos/*.env)
targets=(
  "edgecases|$root/bench/EdgeCases|"
  "edgecasespaket|$root/bench/EdgeCasesPaket|"
  "argu|$checkout/fsprojects/Argu|--project src/Argu/Argu.fsproj"
  "fstoolkit|$checkout/demystifyfp/FsToolkit.ErrorHandling|--project src/FsToolkit.ErrorHandling/FsToolkit.ErrorHandling.fsproj --project src/FsToolkit.ErrorHandling.AsyncSeq/FsToolkit.ErrorHandling.AsyncSeq.fsproj --project src/FsToolkit.ErrorHandling.IcedTasks/FsToolkit.ErrorHandling.IcedTasks.fsproj --tfm net10.0"
  "fsharpx|$checkout/fsprojects/FSharpx.Collections|--project src/FSharpx.Collections/FSharpx.Collections.fsproj --project src/FSharpx.Collections.Experimental/FSharpx.Collections.Experimental.fsproj"
  "fsharplint|$checkout/fsprojects/FSharpLint|--project src/FSharpLint.Core/FSharpLint.Core.fsproj --project src/FSharpLint.Console/FSharpLint.Console.fsproj --tfm net9.0"
)

failed=0
printf '| Target | Projects type-checked (errors) | Mutants, old | Mutants, new | Output |\n|---|---|---|---|---|\n'
for t in "${targets[@]}"; do
  IFS='|' read -r name target args <<<"$t"
  for g in old new; do
    rm -rf "$work/out-$name-$g"
    # shellcheck disable=SC2086 # $args is a list of arguments
    dotnet "$work/gen-$g/Generator.dll" --root "$target" $args --out "$work/out-$name-$g" > "$work/log-$name-$g.txt" 2>&1 \
      || { echo "generator ($g) failed on $name: see $work/log-$name-$g.txt" >&2; failed=1; continue 2; }
    rm -rf "$work/norm-$name-$g"
    cp -R "$work/out-$name-$g" "$work/norm-$name-$g"
    grep -rl "out-$name-$g" "$work/norm-$name-$g" | while read -r f; do
      sed "s|out-$name-$g|OUT|g" "$f" > "$f.tmp" && mv "$f.tmp" "$f"
    done
  done
  mutants() { grep -oE '^generated [0-9]+ mutants' "$work/log-$name-$1.txt" | grep -oE '[0-9]+'; }
  checked="$(grep -c '^checked' "$work/log-$name-new.txt") ($(grep -E '^checked' "$work/log-$name-new.txt" | grep -oE '[0-9]+ errors' | awk '{s+=$1} END {print s}'))"
  if diff -r "$work/norm-$name-old" "$work/norm-$name-new" > "$work/diff-$name.txt"; then same="identical"; else same="DIFFERS"; failed=1; fi
  printf '| %s | %s | %s | %s | %s |\n' "$name" "$checked" "$(mutants old)" "$(mutants new)" "$same"
done
exit $failed
