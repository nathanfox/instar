#!/usr/bin/env bash
# Runs an audit probe with no mutant and with each given mutant id active, and reports which scenarios differ.
#   ./run-probe.sh <probe.fsx> <id>...
set -uo pipefail
probe=$1; shift
out=$(mktemp -d)
strip() { sed -n '/^== /,$p'; }   # drop compiler warnings before the first scenario
dotnet fsi "$probe" 2>&1 | strip > "$out/base.txt"
for id in "$@"; do
  INSTAR_ACTIVE=$id dotnet fsi "$probe" 2>&1 | strip > "$out/$id.txt"
  if cmp -s "$out/base.txt" "$out/$id.txt"; then echo "#$id: no difference"
  else
    echo "#$id: DIFFERS in: $(diff <(awk '/^== /{s=$0} {print s"\t"$0}' "$out/base.txt") <(awk '/^== /{s=$0} {print s"\t"$0}' "$out/$id.txt") | grep '^[<>]' | cut -f1 | sed 's/^[<>] == //' | sort -u | tr '\n' ';')"
    diff "$out/base.txt" "$out/$id.txt" | grep '^[<>]' | head -4 | cut -c1-160 | sed 's/^/    /'
  fi
done
