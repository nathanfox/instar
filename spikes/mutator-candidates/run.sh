#!/usr/bin/env bash
# Counts where candidate mutators would apply in the four acceptance repositories and the benchmark
# (docs/mutator-candidates.md), after checking the counter on Sample/Sample.fs. Only reads the repositories.
#
# Usage: spikes/mutator-candidates/run.sh
# The acceptance repositories must be cloned under $CHECKOUT (default ~/checkout) at their pinned commits:
# fsprojects/Argu, fsprojects/FSharpx.Collections, fsprojects/FSharpLint and demystifyfp/FsToolkit.ErrorHandling.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(cd "$here/../.." && pwd)"
checkout="${CHECKOUT:-$HOME/checkout}"
f="$checkout/fsprojects"
t="$checkout/demystifyfp/FsToolkit.ErrorHandling/src"

dotnet build "$here/Count" -nologo -v q > /dev/null
echo "## Sample (each line's comment says what it should count)"
echo
dotnet run --project "$here/Count" --no-build -- "Sample=$here/Sample"
echo
echo "## The acceptance repositories and the benchmark"
echo
dotnet run --project "$here/Count" --no-build -- \
  "Argu=$f/Argu/src/Argu" \
  "FsToolkit=$t/FsToolkit.ErrorHandling,$t/FsToolkit.ErrorHandling.AsyncSeq,$t/FsToolkit.ErrorHandling.IcedTasks" \
  "FSharpx=$f/FSharpx.Collections/src/FSharpx.Collections,$f/FSharpx.Collections/src/FSharpx.Collections.Experimental" \
  "FSharpLint=$f/FSharpLint/src/FSharpLint.Core,$f/FSharpLint/src/FSharpLint.Console" \
  "EdgeCases=$root/bench/EdgeCases/src"
