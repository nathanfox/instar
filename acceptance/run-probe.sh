#!/usr/bin/env bash
# Runs a survivor audit's probe (M2 exit criterion 1) on an instrumented build, with no mutant active and then with each
# mutant given, and says which of the probe's scenarios come out differently. A difference shows that a test could kill
# the mutant: a real gap. No difference shows nothing by itself.
#
#   acceptance/run-probe.sh <folder of instrumented assemblies> <probe.fsx> <mutant id>...
#
#   <folder>   a test project's instrumented output: in a first reference's results, instrumented/<test project>/debug
#              (run.fsx). Ids are those of the run the build comes from.
#   <probe>    an F# script that references the assemblies by name (#r "FSharpLint.Core.dll": the folder is on the
#              compiler's search path) and prints a line "== <scenario>" before each scenario's output. It must print the
#              same every time when no mutant is active. It's compiled and run as a program of its own, not in `dotnet
#              fsi`, whose own FSharp.Compiler.Service would take the place of the one a tool was built with.
#
# For each mutant: whether the probe reaches its site at all (one it doesn't reach can't show anything), then the
# scenarios that differ, with the first lines of the difference. Exit code 0 when every mutant was reached and differs, 1
# when one wasn't or doesn't, 2 for a usage error or a probe that fails or isn't repeatable without a mutant. A probe is
# stopped after INSTAR_PROBE_SECONDS (default 120), which its output shows as exit code 142.
set -euo pipefail

usage() { echo "usage: acceptance/run-probe.sh <folder of instrumented assemblies> <probe.fsx> <mutant id>..." >&2; exit 2; }
fail() { echo "ERROR: $*" >&2; exit 2; }
[ $# -ge 3 ] || usage
[ -f "$1/Instar.MutantControl.dll" ] || fail "no instrumented build in $1 (no Instar.MutantControl.dll)"
[ -f "$2" ] || fail "no probe $2"
assemblies="$(cd "$1" && pwd)"
probe=$2
shift 2
for id in "$@"; do case "$id" in '' | *[!0-9]*) usage ;; esac; done

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

# The probe and links to the instrumented assemblies in one folder, where the program finds them.
mkdir "$work/app" "$work/compiled"
find "$assemblies" -mindepth 1 -maxdepth 1 -exec ln -s {} "$work/app/" \;
# The test project's own: a project it builds against can have one too, for another .NET version.
runtime="$assemblies/$(basename "$(dirname "$assemblies")").runtimeconfig.json"
[ -f "$runtime" ] || fail "no $(basename "$runtime") in $assemblies: the folder isn't <test project>/debug"
sdk="$(dotnet --info | sed -n 's/^ *Base Path: *//p' | head -1)"
[ -f "$sdk/FSharp/fsc.dll" ] || fail "no F# compiler in the SDK folder '$sdk'"
dotnet "$sdk/FSharp/fsc.dll" --nologo --targetprofile:netcore "--lib:$assemblies" "-r:$assemblies/FSharp.Core.dll" \
  --target:exe "--out:$work/compiled/InstarProbe.dll" "$probe" > "$work/compiled.txt" 2>&1 ||
  { cat "$work/compiled.txt" >&2; fail "the probe doesn't compile"; }
# Only the probe: the compiler puts its FSharp.Core beside it, and must not write through the links.
mv "$work/compiled/InstarProbe.dll" "$work/app/"

# Runs a command for at most $1 seconds, in a process group of its own, so stopping a probe that hangs (a mutant can do
# that), or Ctrl+C, also ends the processes it started. Exit code 142 for a hang.
# shellcheck disable=SC2016 # the script is Perl's: its variables aren't the shell's
limited='
  my $limit = shift @ARGV;
  my $child = fork;
  if (!$child) { setpgrp(0, 0); exec @ARGV or exit 127 }
  my $stop = sub { my $code = shift; kill "KILL", -$child; waitpid $child, 0; exit $code };
  $SIG{ALRM} = sub { $stop->(142) };
  $SIG{INT} = $SIG{TERM} = sub { $stop->(130) };
  alarm $limit;
  waitpid $child, 0;
  exit($? & 127 ? 128 + ($? & 127) : $? >> 8);
'

# The probe's output from its first scenario on. A mutant may make the probe crash or
# hang, which is a difference too, so the exit code goes into the output.
run_probe() {
  local out=$1 code=0
  shift
  env "$@" perl -e "$limited" "${INSTAR_PROBE_SECONDS:-120}" dotnet exec --runtimeconfig "$runtime" "$work/app/InstarProbe.dll" > "$work/raw.txt" 2>&1 || code=$?
  [ "$code" != 130 ] || exit 130
  { sed -n '/^== /,$p' "$work/raw.txt"; echo "== exit code"; echo "$code"; } > "$out"
  return 0
}

run_probe "$work/base.txt" "INSTAR_COVERAGE_FILE=$work/hits.txt"
[ "$(tail -1 "$work/base.txt")" = 0 ] || { cat "$work/raw.txt" >&2; fail "the probe fails with no mutant active"; }
run_probe "$work/again.txt" INSTAR_ACTIVE=
cmp -s "$work/base.txt" "$work/again.txt" || { diff "$work/base.txt" "$work/again.txt" | head -20 >&2 || true; fail "the probe isn't repeatable with no mutant active"; }

# Each line with its scenario before it, so a difference can name the scenario.
by_scenario() { awk '/^== /{ s = substr($0, 4) } { print s "\t" $0 }' "$1"; }

status=0
for id in "$@"; do
  if ! grep -qx "hit $id" "$work/hits.txt" 2> /dev/null; then
    echo "#$id: NOT REACHED by the probe"
    status=1
    continue
  fi
  run_probe "$work/$id.txt" "INSTAR_ACTIVE=$id"
  if cmp -s "$work/base.txt" "$work/$id.txt"; then
    echo "#$id: reached, no difference"
    status=1
    continue
  fi
  by_scenario "$work/base.txt" > "$work/a.txt"
  by_scenario "$work/$id.txt" > "$work/b.txt"
  differing="$(diff "$work/a.txt" "$work/b.txt" | grep '^[<>]' | cut -f1 | sed 's/^[<>] //' | sort -u | paste -s -d ';' - || true)"
  echo "#$id: DIFFERS in: $differing"
  { diff "$work/base.txt" "$work/$id.txt" || true; } | grep '^[<>]' | head -8 | cut -c1-200 | sed 's/^/    /' || true
done
exit "$status"
