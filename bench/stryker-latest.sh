#!/usr/bin/env bash
# M4 D9 (T7): checks that Instar reads, combines and ranks the C# benchmark's reports from the latest Stryker.NET
# release. CI's nightly job runs it (ci.yml, `stryker-latest`), and it runs the same way on a laptop:
#   1. finds the newest stable, listed release of dotnet-stryker on nuget.org (or takes --version);
#   2. runs it over the benchmark's seven (test project, library) pairs with bench/stryker-fixtures.sh, which installs
#      it under a temporary tool path and rewrites the reports' machine root to /work/instar;
#   3. ranks the seven reports with `instar rank --consent`, the fake claude CLI (tests/Instar.FakeClaude) first on
#      PATH: no model is called, and HOME is a temporary folder, so no consent or cache is kept;
#   4. checks ranking.json: every survivor ranked or listed as not ranked with a reason, the survivors the combined
#      Survived, the untested the combined NoCoverage, one call to the fake per call recorded;
#   5. compares the combined counts with the pinned 5.2.0's (267: 211 detected, 21 survived, 21 ignored, 13 compile
#      errors, 1 without coverage) and reports each difference. A difference doesn't fail the check: a new release
#      may mutate differently. Not reading, not combining, or a survivor missing from the ranking does.
# Writes check.txt (the release, the counts, the differences and the result) in the output folder, and in GitHub
# Actions the job's summary too.
#
# Usage: bench/stryker-latest.sh [--version <release>] [--out <folder>]
#        bench/stryker-latest.sh --latest
#   --version  check this release instead of the latest
#   --out      keep the reports, the ranking and check.txt there (default: a temporary folder, deleted at the end)
#   --latest   print the latest release as `version=`, `published=` and `new=` lines (new: published in the last 49
#              hours, so the nightly runs at least twice for each release) and stop; CI's job reads them
# Exit codes: 0 the release reads, combines and ranks (count differences reported, not failed); 1 it doesn't, or the
# release can't be found, installed or run; 2 usage.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# The fake claude CLI is a framework-dependent program: its launcher needs DOTNET_ROOT for an install elsewhere.
# shellcheck source=scripts/dotnet-root.sh
. "$ROOT/scripts/dotnet-root.sh"
REGISTRATION=https://api.nuget.org/v3/registration5-gz-semver2/dotnet-stryker/index.json

usage() {
  echo "usage: bench/stryker-latest.sh [--version <release>] [--out <folder>] | --latest" >&2
  exit 2
}

version="" out="" latest_only=0
while [ $# -gt 0 ]; do
  case "$1" in
    --latest) latest_only=1; shift ;;
    --version | --out)
      [ $# -ge 2 ] || usage
      if [ "$1" = --version ]; then version="$2"; else out="$2"; fi
      shift 2
      ;;
    *) usage ;;
  esac
done
if [ "$latest_only" = 1 ] && { [ -n "$version" ] || [ -n "$out" ]; }; then usage; fi
if [ -n "$version" ] && ! [[ "$version" =~ ^[0-9]+(\.[0-9]+)+(-[0-9A-Za-z.-]+)?$ ]]; then
  echo "not a release: $version" >&2
  usage
fi

work="$(mktemp -d)"
# Bash 3.2 (macOS's) exits with the EXIT trap's status after a `set -u` error, which is 0: a check that didn't reach
# its end must not pass, so the last line sets `finished`.
finish() {
  local status=$?
  rm -rf "$work"
  if [ "${finished:-}" != 1 ] && [ "$status" = 0 ]; then status=1; fi
  exit "$status"
}
trap finish EXIT

fail() {
  echo "FAIL: $*" >&2
  [ -n "${GITHUB_ACTIONS:-}" ] && echo "::error title=Stryker.NET ${version:-latest}::$*"
  exit 1
}

# The newest stable, listed release in nuget.org's registration index, as `version published` (published in UTC).
# Prereleases aren't checked: the README's range names releases. A page of the index not given inline is fetched.
latest() {
  local index pages page
  index="$(curl -fsS --compressed --retry 3 "$REGISTRATION")" || return 1
  pages="$(jq -c '.items[] | select(.items != null)' <<< "$index")"
  for page in $(jq -r '.items[] | select(.items == null) | ."@id"' <<< "$index"); do
    pages="$pages"$'\n'"$(curl -fsS --compressed --retry 3 "$page")" || return 1
  done
  jq -r '.items[].catalogEntry | select(.listed != false) | select(.version | contains("-") | not)
         | "\(.version) \(.published)"' <<< "$pages" |
    sort -t. -k1,1n -k2,2n -k3,3n | tail -1
}

if [ -z "$version" ]; then
  found="$(latest)" && [ -n "$found" ] || fail "can't read nuget.org's index of dotnet-stryker releases ($REGISTRATION)"
  read -r version published <<< "$found"
  if [ "$latest_only" = 1 ]; then
    # nuget.org gives times as 2026-11-29T12:34:56.789+00:00.
    new="$(jq -rn --arg p "$published" \
      '($p | sub("\\.[0-9]+"; "") | sub("\\+00:00$"; "Z") | fromdateiso8601) as $t | (now - $t) < 49 * 3600')"
    printf 'version=%s\npublished=%s\nnew=%s\n' "$version" "$published" "$new"
    finished=1
    exit 0
  fi
  echo "Stryker.NET $version, the latest release on nuget.org (published $published)"
else
  published=""
  echo "Stryker.NET $version, as asked"
fi

out="${out:-$work/out}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"
rm -rf "$out/reports" "$out/rank" "$out/rank.txt" "$out/check.txt"

echo "Building Instar"
dotnet build "$ROOT/src/Instar.Cli" -c Release -nologo -v q -o "$work/instar" > "$work/build.txt" 2>&1 ||
  { cat "$work/build.txt" >&2; fail "Instar didn't build"; }

echo "Running Stryker.NET $version over the C# benchmark"
"$ROOT/bench/stryker-fixtures.sh" --version "$version" --out "$out/reports" ||
  fail "Stryker.NET $version: bench/stryker-fixtures.sh failed (exit $?): the release couldn't be installed or didn't run on the C# benchmark, or left a machine path in its reports (its output is above). Instar's reader wasn't reached."

echo "Ranking the reports with the fake claude CLI"
mkdir -p "$work/home" "$work/rank"
dotnet build "$ROOT/tests/Instar.FakeClaude" -c Release -nologo -v q -o "$work/fake" > "$work/build-fake.txt" 2>&1 ||
  { cat "$work/build-fake.txt" >&2; fail "the fake claude CLI didn't build"; }
# Outside the repository: its global.json selects the SDK, as in the tests.
cp "$ROOT/global.json" "$work/rank/"
code=0
(cd "$work/rank" && HOME="$work/home" PATH="$work/fake:$PATH" dotnet "$work/instar/Instar.Cli.dll" rank \
  "$out"/reports/*.json --consent --output "$out/rank" < /dev/null > "$out/rank.txt" 2>&1) || code=$?
# Reading and combining come before the ranking's folder is made, and their errors name a report. Rank's other exit 4s
# (a call without a verdict, the provider not found, files that can't be written) take the general message below.
if [ "$code" = 4 ] && ! ls "$out"/rank/rank/*/ranking.json > /dev/null 2>&1 &&
  grep '^ERROR:' "$out/rank.txt" | grep -qF "$out/reports/"; then
  fail "Instar can't read or combine Stryker.NET $version's reports: $(grep -m 1 '^ERROR:' "$out/rank.txt" | sed 's/^ERROR: //'). Instar reads schema 1 and 2 (M4 D9): the reader needs changing before the README's range can include $version."
fi
[ "$code" = 0 ] || { cat "$out/rank.txt" >&2; fail "Stryker.NET $version: instar rank exited $code (its output is above)"; }

ranking="$(ls "$out"/rank/rank/*/ranking.json 2> /dev/null)" ||
  fail "Stryker.NET $version: instar rank wrote no ranking.json (its output is in $out/rank.txt)"
calls=0
if [ -d "$work/fake/calls" ]; then calls="$(ls "$work/fake/calls" | wc -l | tr -d ' ')"; fi

# The checks that fail: each prints what didn't hold.
broken="$(jq -r --argjson made "$calls" '
  [ (if .survivors != .ranked + (.notRanked | length) then "\(.survivors) survivors, but \(.ranked) ranked and \(.notRanked | length) not ranked" else empty end),
    (if (.order | length) != .ranked then "\(.ranked) ranked, but \(.order | length) in the order" else empty end),
    (.notRanked[] | select((.reason // "") == "") | "\(.file):\(.location.start.line) not ranked, with no reason"),
    (if .survivors != .statuses.Survived then "\(.survivors) survivors ranked, but \(.statuses.Survived) Survived combined" else empty end),
    (if (.untested | length) != .statuses.NoCoverage then "\(.untested | length) untested listed, but \(.statuses.NoCoverage) NoCoverage combined" else empty end),
    (if .mutants != ([.statuses[]] | add) then "\(.mutants) mutants, but the statuses sum to \([.statuses[]] | add)" else empty end),
    (if .calls != $made then "\(.calls) calls recorded, but the fake claude was asked \($made) times" else empty end)
  ] | .[]' "$ranking")"
[ -z "$broken" ] || fail "Stryker.NET $version's reports didn't rank as they should: $(echo "$broken" | paste -sd ';' - | sed 's/;/; /g')"

# The combined counts beside the pinned 5.2.0's.
counts="$(jq -r '"\(.mutants) \(.statuses.Killed + .statuses.Timeout + .statuses.RuntimeError) \(.statuses.Survived) \(.statuses.Ignored) \(.statuses.CompileError) \(.statuses.NoCoverage) \(.statuses.Pending) \(.ranked) \(.notRanked | length)"' "$ranking")"
read -r mutants detected survived ignored compile nocoverage pending ranked notranked <<< "$counts"
differences=""
compare() {
  if [ "$2" != "$3" ]; then differences="$differences$1: $2 (5.2.0: $3)"$'\n'; fi
}
compare mutants "$mutants" 267
compare detected "$detected" 211
compare survived "$survived" 21
compare ignored "$ignored" 21
compare "compile errors" "$compile" 13
compare "without coverage" "$nocoverage" 1
compare pending "$pending" 0

{
  echo "Stryker.NET $version${published:+, published $published}; checked $(date -u +%Y-%m-%dT%H:%M:%SZ)"
  sed -n 2p "$out/reports/runs.txt"
  echo "Reports: $(ls "$out"/reports/*.json | wc -l | tr -d ' '), schema $(jq -r -s '[.[].schemaVersion] | unique | join(", ")' "$out"/reports/*.json)"
  echo "Combined: $mutants mutants: $detected detected, $survived survived, $ignored ignored, $compile compile errors, $nocoverage without coverage, $pending pending"
  echo "Ranked with the fake claude CLI: $ranked of $survived survivors; $notranked not ranked, each with its reason"
  if [ -z "$differences" ]; then
    echo "As 5.2.0's: the same counts"
  else
    echo "Differs from 5.2.0's (reported, not failed):"
    printf '%s' "$differences" | sed 's/^/  /'
  fi
  echo "PASS: Instar reads, combines and ranks Stryker.NET $version's reports"
} > "$out/check.txt"
cat "$out/check.txt"

if [ -n "${GITHUB_ACTIONS:-}" ]; then
  printf '%s' "$differences" | while IFS= read -r d; do
    echo "::warning title=Stryker.NET $version differs from 5.2.0::$d"
  done
  if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    { echo '### The latest Stryker.NET release'; echo; echo '```'; cat "$out/check.txt"; echo '```'; } >> "$GITHUB_STEP_SUMMARY"
  fi
fi
finished=1
