#!/usr/bin/env bash
# M6 T1: counts where the new mutators would apply in the four acceptance repositories and the benchmark, prints what
# the typed tree records at the probe sites, and runs the instrumented shapes with no mutant and with each mutant
# active. Only reads the repositories.
#
# Usage: spikes/new-mutators/run.sh
# The acceptance repositories must be cloned under $CHECKOUT (default ~/checkout) at their pinned commits:
# fsprojects/Argu, fsprojects/FSharpx.Collections, fsprojects/FSharpLint and demystifyfp/FsToolkit.ErrorHandling.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(cd "$here/../.." && pwd)"
checkout="${CHECKOUT:-$HOME/checkout}"
f="$checkout/fsprojects"
t="$checkout/demystifyfp/FsToolkit.ErrorHandling/src"

dotnet build "$here/Count" -nologo -v q > /dev/null
dotnet run --project "$here/Count" --no-build -- count \
  "Argu=$f/Argu/src/Argu" \
  "FsToolkit=$t/FsToolkit.ErrorHandling,$t/FsToolkit.ErrorHandling.AsyncSeq,$t/FsToolkit.ErrorHandling.IcedTasks" \
  "FSharpx.Collections=$f/FSharpx.Collections/src/FSharpx.Collections,$f/FSharpx.Collections/src/FSharpx.Collections.Experimental" \
  "FSharpLint=$f/FSharpLint/src/FSharpLint.Core,$f/FSharpLint/src/FSharpLint.Console" \
  "EdgeCases=$root/bench/EdgeCases/src"
dotnet run --project "$here/Count" --no-build -- typed "$here/probe.fsx"
dotnet build "$here/Shapes/Run" -nologo -v q > /dev/null
dotnet run --project "$here/Shapes/Run" --no-build
