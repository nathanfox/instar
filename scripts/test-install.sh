#!/usr/bin/env bash
# Packs Instar to a local feed, installs the tool from it into a temporary folder, and checks that it runs.
# Works on Linux, macOS and Windows (Git Bash). Usage: scripts/test-install.sh
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
feed="$work/feed"
tools="$work/tools"
# A private package cache: NuGet caches by version, and the version only changes per commit, so a shared cache
# could hand back a stale package after an uncommitted change.
# Git Bash converts POSIX paths in a Windows program's arguments, but not in environment variables: convert this one.
packages="$work/packages"
if command -v cygpath >/dev/null 2>&1; then packages="$(cygpath -w "$packages")"; fi
export NUGET_PACKAGES="$packages"

fail() { echo "FAIL: $*" >&2; exit 1; }

echo "Packing to $feed"
dotnet pack "$root/Instar.slnx" -c Release -o "$feed" -nologo -v q

package="$(cd "$feed" && ls Instar.[0-9]*.nupkg)"
version="${package#Instar.}"
version="${version%.nupkg}"
echo "Installing Instar $version into $tools"
dotnet tool install Instar --version "$version" --add-source "$feed" --tool-path "$tools"

# The tool's launcher looks for the .NET runtime in the default install location unless DOTNET_ROOT says otherwise.
# Point it at the dotnet in use, for installs elsewhere (e.g. ~/.dotnet). Windows installs are in the default place.
case "$(uname -s)" in
  MINGW* | MSYS* | CYGWIN*) ;;
  *)
    if [ -z "${DOTNET_ROOT:-}" ]; then
      # Ask the SDK where its runtimes are: `dotnet` itself may be a symlink or a version manager's shim script.
      shared="$(dotnet --list-runtimes | sed -n 's/^Microsoft\.NETCore\.App [^ ]* \[\(.*\)\]$/\1/p' | head -1)"
      if [ -n "$shared" ]; then
        DOTNET_ROOT="$(dirname "$(dirname "$shared")")"
        export DOTNET_ROOT
      fi
    fi
    ;;
esac

instar="$tools/instar"

# check <expected exit code> <expected start of output> <arguments...>
check() {
  local want_code=$1 want=$2
  shift 2
  local out code=0
  out="$("$instar" "$@" 2>&1)" || code=$?
  [ "$code" = "$want_code" ] || fail "instar $*: exit code $code, expected $want_code. Output: $out"
  case "$out" in
    "$want"*) ;;
    *) fail "instar $*: output doesn't start with '$want'. Output: $out" ;;
  esac
  echo "ok: instar $* -> exit $code: $(echo "$out" | head -1)"
}

check 0 "instar $version" --version
check 0 "USAGE: instar" --help
check 3 "instar run: not implemented yet" run
check 2 "ERROR: unrecognized argument: 'bogus'" bogus

# The runtime switch ships inside the tool (M1 decision D3), and is no longer a package of its own.
switch="$(find "$tools/.store" -name Instar.MutantControl.dll | head -1)"
[ -n "$switch" ] || fail "Instar.MutantControl.dll isn't in the installed tool"
echo "ok: the tool carries $(basename "$switch")"
if ls "$feed"/Instar.MutantControl.*.nupkg > /dev/null 2>&1; then fail "Instar.MutantControl was packed separately"; fi

echo "PASS: Instar $version installs from a local feed and runs."
