#!/usr/bin/env bash
# M1 decision D1: Instar's generator is a port of PoC 2's, so on the same input it must find the same sites. This runs
# both on the benchmark's two suites and the four acceptance repositories, and compares the sites (kind, enclosing
# binding, generic flag, and every mutant's span, mutator, replacement and original text), in order. Only reads the
# target repositories.
#
# Usage: tools/poc-parity/run.sh [work dir] [target...]
# The acceptance repositories must be cloned under $CHECKOUT (default ~/checkout) at their pinned commits, with their
# acceptance/<name>/local.patch applied and their "prepare" commands run. PAUSE (default 60) is the number of seconds
# to wait between targets, to let the machine cool.
set -eo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(cd "$here/../.." && pwd)"
work="${1:-$(mktemp -d)}"
shift || true
checkout="${CHECKOUT:-$HOME/checkout}"
pause="${PAUSE:-60}"
mkdir -p "$work"

# PoC 2's generator as built against FCS 43.14.102 (the T1 spike), and the port.
dotnet build "$root/spikes/fcs-43.14" -c Release -o "$work/poc" -nologo -v q > "$work/build-poc.log"
dotnet build "$here" -c Release -o "$work/port" -nologo -v q > "$work/build-port.log"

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
first=1
printf '| Target | Sites, PoC | Sites, port | Mutants, PoC | Mutants, port | Same sites, in order |\n|---|---|---|---|---|---|\n'
for t in "${targets[@]}"; do
  IFS='|' read -r name target args <<<"$t"
  if [ $# -gt 0 ] && [[ " $* " != *" $name "* ]]; then continue; fi
  if [ $first -eq 0 ]; then sleep "$pause"; fi
  first=0
  rm -rf "$work/poc-out-$name"
  # shellcheck disable=SC2086 # $args is a list of arguments
  dotnet "$work/poc/Generator.dll" --root "$target" $args --out "$work/poc-out-$name" > "$work/poc-$name.log" 2>&1 \
    || { echo "PoC generator failed on $name: see $work/poc-$name.log" >&2; failed=1; continue; }
  python3 "$here/poc-sites.py" "$work/poc-out-$name" "$work/poc-$name.tsv"
  # shellcheck disable=SC2086
  dotnet "$work/port/PocParity.dll" --root "$target" $args --out "$work/port-$name.tsv" > "$work/port-$name.log" 2>&1 \
    || { echo "port failed on $name: see $work/port-$name.log" >&2; failed=1; continue; }
  count() { wc -l < "$1" | tr -d ' '; }
  mutants() { awk -F' \\| ' '{n += NF} END {print n + 0}' "$1"; }
  if diff "$work/poc-$name.tsv" "$work/port-$name.tsv" > "$work/diff-$name.txt"; then same="yes"; else same="NO"; failed=1; fi
  printf '| %s | %s | %s | %s | %s | %s |\n' "$name" "$(count "$work/poc-$name.tsv")" "$(count "$work/port-$name.tsv")" \
    "$(mutants "$work/poc-$name.tsv")" "$(mutants "$work/port-$name.tsv")" "$same"
done
exit $failed
