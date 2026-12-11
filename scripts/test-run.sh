#!/usr/bin/env bash
# Installs Instar from a local pack (scripts/test-install.sh) and runs it on a copy of bench/EdgeCases, as a developer
# would: after a plain build, in a git repository. Checks that the run writes its reports, and M1's exit criterion 5:
# nothing outside .instar changes (git status, and every file, bin/ and obj/ included), and the tests still pass
# afterwards. Works on Linux, macOS and Windows (Git Bash). Usage: scripts/test-run.sh
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
fail() { echo "FAIL: $*" >&2; exit 1; }

INSTAR_TOOLS="$work/tools" "$root/scripts/test-install.sh"
# shellcheck source=scripts/dotnet-root.sh
. "$root/scripts/dotnet-root.sh"
instar="$work/tools/instar"

suite="$work/EdgeCases"
echo "Copying bench/EdgeCases to $suite"
mkdir -p "$suite"
(cd "$root/bench/EdgeCases" && tar --exclude bin --exclude obj --exclude TestResults --exclude .instar -cf - .) |
  (cd "$suite" && tar -xf -)
# The repository's SDK, as CI uses; its global.json also selects Microsoft.Testing.Platform, as the suite's own does.
cp "$root/global.json" "$suite/global.json"
cd "$suite"
git init -q
git add -A
git -c user.name=test -c user.email=test@example.invalid commit -qm "the suite"

echo "Building it as a developer would (bin/ and obj/ in the tree)"
dotnet build EdgeCases.slnx -nologo -v q > "$work/build.txt" 2>&1 || { cat "$work/build.txt"; fail "the plain build failed"; }

hash() { if command -v sha256sum > /dev/null 2>&1; then sha256sum "$@"; else shasum -a 256 "$@"; fi; }
snapshot() { find . -path ./.git -prune -o -path ./.instar -prune -o -type f -print | LC_ALL=C sort | while read -r f; do hash "$f"; done; }
snapshot > "$work/before.txt"
git status --porcelain > "$work/status-before.txt"
[ -s "$work/before.txt" ] || fail "empty snapshot"
grep -q "/bin/" "$work/before.txt" || fail "the snapshot has no bin/ files"

echo "Running instar run"
code=0
"$instar" run > "$work/run.txt" 2>&1 || code=$?
cat "$work/run.txt"
[ "$code" = 0 ] || fail "instar run: exit code $code"

grep -q "^Mutation score: " "$work/run.txt" || fail "no score in the console summary"
grep -q "^Analysis: 231 mutants" "$work/run.txt" || fail "expected 231 mutants"
runs=(.instar/runs/*)
[ "${#runs[@]}" = 1 ] || fail "expected one run folder, found ${#runs[@]}"
for f in mutation-report.json mutation-report.html instar.log; do
  [ -s "${runs[0]}/$f" ] || fail "missing ${runs[0]}/$f"
done
mutants="$(grep -c '"mutatorName"' "${runs[0]}/mutation-report.json")"
[ "$mutants" = 231 ] || fail "the JSON report has $mutants mutants, expected 231"
echo "ok: the console summary, ${runs[0]}/mutation-report.json (231 mutants), mutation-report.html and instar.log"

snapshot > "$work/after.txt"
diff "$work/before.txt" "$work/after.txt" || fail "files outside .instar changed"
git status --porcelain > "$work/status-after.txt"
diff "$work/status-before.txt" "$work/status-after.txt" || fail "git status changed"
echo "ok: nothing outside .instar changed ($(wc -l < "$work/before.txt" | tr -d ' ') files, bin/ and obj/ included); git status unchanged"

dotnet test --solution EdgeCases.slnx > "$work/test.txt" 2>&1 || { cat "$work/test.txt"; fail "the tests fail after the run"; }
grep -q "failed: 0" "$work/test.txt" || { cat "$work/test.txt"; fail "the tests fail after the run"; }
echo "ok: a plain dotnet test still passes: $(grep -m1 'total:' "$work/test.txt" | tr -d ' ')"

echo "PASS: the installed tool runs on EdgeCases, writes its reports, and changes nothing outside .instar."
