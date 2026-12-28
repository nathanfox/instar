#!/usr/bin/env bash
# Packs Instar to a local feed, installs the tool from it into a temporary folder, and checks that it runs.
# Works on Linux, macOS and Windows (Git Bash). Usage: scripts/test-install.sh
# With INSTAR_TOOLS set, the tool is installed into that folder and kept there (scripts/benchmark.sh uses it).
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
work="$(mktemp -d)"
# Bash 3.2 (macOS's) exits with the EXIT trap's status after a `set -u` error, which is 0: a run that didn't reach
# its end must not pass, so the last line sets `finished`.
finish() {
  local status=$?
  rm -rf "$work"
  if [ "${finished:-}" != 1 ] && [ "$status" = 0 ]; then status=1; fi
  exit "$status"
}
trap finish EXIT
feed="$work/feed"
tools="${INSTAR_TOOLS:-$work/tools}"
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

# shellcheck source=scripts/dotnet-root.sh
. "$root/scripts/dotnet-root.sh"

instar="$tools/instar"

empty="$work/empty"
mkdir -p "$empty"

# check <expected exit code> <expected start of output> <arguments...>
check() {
  local want_code=$1 want=$2
  shift 2
  local out code=0
  # In an empty folder: `instar run` in the repository would run on Instar's own solution.
  out="$(cd "$empty" && "$instar" "$@" 2>&1)" || code=$?
  [ "$code" = "$want_code" ] || fail "instar $*: exit code $code, expected $want_code. Output: $out"
  case "$out" in
    "$want"*) ;;
    *) fail "instar $*: output doesn't start with '$want'. Output: $out" ;;
  esac
  echo "ok: instar $* -> exit $code: $(echo "$out" | head -1)"
}

check 0 "instar $version" --version
check 0 "USAGE: instar" --help
check 4 "ERROR: no solution file" run
check 4 "ERROR: no solution file" estimate
check 2 "ERROR: unrecognized argument: 'bogus'" bogus

# M4 T4: consent on the installed tool, with the fake claude CLI (tests/Instar.FakeClaude, built here: the pack
# builds only the tool) first on PATH and HOME in the work folder: without a terminal, nothing starts the fake unless
# --consent is given. On Windows, instar finds the fake's claude.exe.
fake="$work/fake"
mkdir -p "$work/home/AppData/Roaming"
# Consent is kept under HOME, and on Windows under APPDATA: both point into the work folder.
appdata="$work/home/AppData/Roaming"
if command -v cygpath >/dev/null 2>&1; then appdata="$(cygpath -w "$appdata")"; fi
dotnet build "$root/tests/Instar.FakeClaude" -c Release -nologo -v q -o "$fake" > "$work/build-fake.txt" 2>&1 ||
  { cat "$work/build-fake.txt" >&2; fail "the fake claude CLI didn't build"; }
cp "$root/tests/Instar.Cli.Tests/fixtures/tiny-report.json" "$empty/report.json"
# rank <expected exit code> <arguments...>
rank() {
  local want_code=$1 code=0
  shift
  (cd "$empty" && HOME="$work/home" APPDATA="$appdata" PATH="$fake:$PATH" "$instar" rank report.json "$@" < /dev/null > "$work/rank.txt" 2>&1) || code=$?
  [ "$code" = "$want_code" ] || fail "instar rank $*: exit code $code, expected $want_code. Output: $(cat "$work/rank.txt")"
}
rank 4
rank 0 --dry-run
[ ! -e "$fake/calls" ] && [ ! -e "$fake/versions" ] || fail "instar rank started the fake claude without consent"
echo "ok: instar rank without consent, and with --dry-run, doesn't start the claude CLI"
rank 0 --consent
[ "$(ls "$fake/calls" | wc -l | tr -d ' ')" = 2 ] || fail "instar rank --consent didn't ask the fake claude about the 2 survivors"
echo "ok: instar rank --consent asks the claude CLI about each survivor"
rank 0
[ "$(ls "$fake/calls" | wc -l | tr -d ' ')" = 2 ] && [ "$(ls "$fake/versions" | wc -l | tr -d ' ')" = 1 ] \
  || fail "instar rank with every verdict cached started the fake claude"
grep -q "Ranked 2 of 2 (2 from the cache)" "$work/rank.txt" || fail "instar rank didn't rank from the cache: $(cat "$work/rank.txt")"
echo "ok: instar rank with every verdict cached starts nothing and needs no consent"

# The runtime switch ships inside the tool (M1 decision D3), and is no longer a package of its own.
switch="$(find "$tools/.store" -name Instar.MutantControl.dll | head -1)"
[ -n "$switch" ] || fail "Instar.MutantControl.dll isn't in the installed tool"
echo "ok: the tool carries $(basename "$switch")"
if ls "$feed"/Instar.MutantControl.*.nupkg > /dev/null 2>&1; then fail "Instar.MutantControl was packed separately"; fi

# The package's metadata (M5 D5): nuget.org's page links to the public repository and shows the README, whose
# links must be absolute there, to the package's own commit. The tool's store holds the package unpacked, its nuspec
# included.
nuspec="$(find "$tools/.store" -iname instar.nuspec | head -1)"
[ -n "$nuspec" ] || fail "the installed tool has no instar.nuspec"
for want in '<projectUrl>https://github.com/nathanfox/instar</projectUrl>' \
  '<repository type="git" url="https://github.com/nathanfox/instar.git"' '<readme>README.md</readme>'; do
  grep -qF "$want" "$nuspec" || fail "instar.nuspec lacks $want: $(cat "$nuspec")"
done
commit="$(grep -oE '<repository [^>]* commit="[0-9a-f]{40}"' "$nuspec" | sed -E 's/.*commit="([0-9a-f]{40})"/\1/' || true)"
[ -n "$commit" ] || fail "instar.nuspec's repository has no commit: $(cat "$nuspec")"
readme="$(dirname "$nuspec")/README.md"
[ -f "$readme" ] || fail "the package has no README.md"
relative="$(grep -oE '\]\([^)]*\)' "$readme" | grep -vE '^\]\((https?://|#)' || true)"
[ -z "$relative" ] || fail "README.md has relative links, which nuget.org can't follow: $relative"
grep -qF "https://github.com/nathanfox/instar/blob/$commit/" "$readme" \
  || fail "README.md's links don't point at the package's commit, $commit"
echo "ok: the package names the public repository and carries the README, its links to commit ${commit:0:7}"

echo "PASS: Instar $version installs from a local feed and runs."
finished=1
