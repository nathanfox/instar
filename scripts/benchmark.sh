#!/usr/bin/env bash
# M1's benchmark with the installed tool (exit criteria 1, 2 and 5). Packs and installs Instar
# (scripts/test-install.sh), then for each suite, bench/EdgeCases and bench/EdgeCasesPaket:
#   - copies it into a git repository and builds it as a developer would (bin/ and obj/ in the tree);
#   - runs `instar doctor`, which must find nothing wrong and write nothing (M5 exit criterion 3);
#   - runs `instar run` and checks the console summary and the reports;
#   - scores the JSON report with tools/compare/compare.fsx against the suite's verdict markers and checks criterion 1:
#     at least PoC 2's share of the sites that should get a mutant get one (149 of 162, 91.98%, which the criterion
#     rounds to 92%), no false kills, no false survivors, and every `none` and `dropped` marker met;
#   - checks criterion 5: no file outside .instar changed (bin/ and obj/ included), git status unchanged, and a plain
#     `dotnet test` still passes.
# Then it runs `instar estimate`, and (not on Windows) interrupts a run as Ctrl+C in a terminal does (M2 T7): exit 130 with a valid partial report,
# and no test process left.
# Works on Linux, macOS and Windows (Git Bash).
#
# Usage: scripts/benchmark.sh [--sdk <version>] [--out <folder>]
#   --sdk  the SDK the suites build with, written to their global.json (criterion 2's SDK 11 leg passes 11.0.100);
#          by default the repository's global.json, so the suites build with Instar's own SDK
#   --out  a folder to keep each suite's console output, scorecard, reports and log in (CI uploads it)
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
sdk=""
out=""
while [ $# -gt 0 ]; do
  case "$1" in
    --sdk | --out)
      [ $# -ge 2 ] || { echo "usage: scripts/benchmark.sh [--sdk <version>] [--out <folder>]" >&2; exit 2; }
      if [ "$1" = --sdk ]; then sdk="$2"; else out="$2"; fi
      shift 2
      ;;
    *) echo "usage: scripts/benchmark.sh [--sdk <version>] [--out <folder>]" >&2; exit 2 ;;
  esac
done
# Its physical path: on macOS, mktemp's folder is under /var, a link to /private/var, and SDK 11's restore then takes
# each project under both paths for two, which leaves the test projects' deps.json without their project references
# (a plain `dotnet test` then fails to load them) or fails the restore ("... already exists") (M5 T4).
# Not on Windows (Git Bash), where this doesn't arise and a junction can resolve to a volume path git and dotnet don't
# take, as acceptance/run.fsx does. Two steps, so that a failing mktemp stops the script (set -e) before the trap below
# would remove $work.
work="$(mktemp -d)"
case "$(uname -s)" in MINGW* | MSYS* | CYGWIN*) ;; *) work="$(cd "$work" && pwd -P)" ;; esac
# Bash 3.2 (macOS's) exits with the EXIT trap's status after a `set -u` error, which is 0: a run that didn't reach
# its end must not pass, so the last line sets `finished`.
finish() {
  local status=$?
  rm -rf "$work"
  if [ "${finished:-}" != 1 ] && [ "$status" = 0 ]; then status=1; fi
  exit "$status"
}
trap finish EXIT
fail() { echo "FAIL: $*" >&2; exit 1; }
if [ -n "$out" ]; then mkdir -p "$out"; out="$(cd "$out" && pwd)"; fi

INSTAR_TOOLS="$work/tools" "$root/scripts/test-install.sh"
# shellcheck source=scripts/dotnet-root.sh
. "$root/scripts/dotnet-root.sh"
instar="$work/tools/instar"

hash() { if command -v sha256sum > /dev/null 2>&1; then sha256sum "$@"; else shasum -a 256 "$@"; fi; }
snapshot() {
  find . -path ./.git -prune -o -path ./.instar -prune -o -type f -print | LC_ALL=C sort |
    while read -r f; do hash "$f"; done
}
# A file without terminal color codes.
plain() { sed $'s/\e\\[[0-9;]*m//g' "$1"; }
# The count in a scorecard's summary row: | <label> | <count> |
row() { tr -d '\r' < "$1" | awk -F' [|] ' -v label="$2" '$1 == "| " label { gsub(/ [|]$/, "", $2); print $2; exit }'; }

sdkName="${sdk:-10, as global.json selects}"
summary="$work/summary.md"
{
  echo "## Benchmark with the installed tool (SDK: $sdkName)"
  echo
  echo "| Suite | Sites that should get a mutant | ...got one | Mutants | Correct | False kills | False survivors | Marker rules broken | Score | Time |"
  echo "|---|---|---|---|---|---|---|---|---|---|"
} > "$summary"

# bench <suite> <solution> <marked sites> <sites that should get a mutant> <mutants> <mutants on unmarked lines>
#       <libraries that list several frameworks>
# The counts are PoC 2's for the suite, so a change in what the generator finds fails here until it's explained and
# the expectation updated.
bench() {
  local suite=$1 solution=$2 expectMarked=$3 expectShould=$4 expectMutants=$5 expectUnmarked=$6 expectNoted=$7
  local copy="$work/$suite"
  echo
  echo "=== $suite"
  mkdir -p "$copy"
  # As a fresh clone has it: no build output, no earlier results, none of Paket's restored files.
  (cd "$root/bench/$suite" &&
    tar --exclude bin --exclude obj --exclude TestResults --exclude .instar --exclude paket-files -cf - .) |
    (cd "$copy" && tar -xf -)
  if [ -n "$sdk" ]; then
    printf '{\n  "sdk": { "version": "%s", "rollForward": "latestFeature" },\n  "test": { "runner": "Microsoft.Testing.Platform" }\n}\n' \
      "$sdk" > "$copy/global.json"
  else
    # The repository's SDK; its global.json also selects Microsoft.Testing.Platform, as the suites' own do.
    cp "$root/global.json" "$copy/global.json"
  fi
  cd "$copy"
  echo "SDK: $(dotnet --version)"
  git init -q
  git add -A
  git -c user.name=benchmark -c user.email=benchmark@example.invalid commit -qm "the suite"

  echo "Building it as a developer would"
  if [ -f .config/dotnet-tools.json ] || [ -f dotnet-tools.json ]; then dotnet tool restore > /dev/null; fi
  dotnet build "$solution" -nologo -v q > "$work/$suite.build.txt" 2>&1 ||
    { cat "$work/$suite.build.txt"; fail "$suite: the plain build failed"; }
  snapshot > "$work/$suite.before.txt"
  git status --porcelain > "$work/$suite.status-before.txt"
  grep -q "/bin/" "$work/$suite.before.txt" || fail "$suite: the snapshot has no bin/ files"

  echo "Running instar doctor"
  local examined=0
  "$instar" doctor > "$work/$suite.doctor.txt" 2>&1 || examined=$?
  cat "$work/$suite.doctor.txt"
  [ -n "$out" ] && cp "$work/$suite.doctor.txt" "$out/$suite.doctor.txt"
  [ "$examined" = 0 ] || fail "$suite: instar doctor exited with $examined"
  grep -q '^Nothing found that would stop `instar run`\.' "$work/$suite.doctor.txt" ||
    fail "$suite: instar doctor found something wrong"
  [ ! -e .instar ] || fail "$suite: instar doctor wrote .instar"
  snapshot | diff "$work/$suite.before.txt" - || fail "$suite: instar doctor changed files"

  echo "Running instar run"
  local code=0 started=$SECONDS
  # --full: the benchmark measures every mutant, not the code changed since a base branch (M2 decision D5).
  "$instar" run --full > "$work/$suite.run.txt" 2>&1 || code=$?
  local seconds=$((SECONDS - started))
  cat "$work/$suite.run.txt"
  [ -n "$out" ] && cp "$work/$suite.run.txt" "$out/$suite.console.txt"
  [ "$code" = 0 ] || fail "$suite: instar run exited with $code"
  grep -q "^Mutation score: " "$work/$suite.run.txt" || fail "$suite: no score in the console summary"
  # The run says which framework a library that lists several is analyzed for, and nothing about the others.
  local noted
  noted="$(grep -c "^Note: .* analyzed for " "$work/$suite.run.txt" || true)"
  [ "$noted" = "$expectNoted" ] || fail "$suite: $noted libraries noted as listing several frameworks, expected $expectNoted"
  # The suites' analysis has no type errors, which could hide mutants.
  if grep "the compiler service reported" "$work/$suite.run.txt"; then fail "$suite: the analysis had type errors"; fi
  local runs=(.instar/runs/*)
  [ "${#runs[@]}" = 1 ] || fail "$suite: expected one run folder, found ${#runs[@]}"
  local run="${runs[0]}"
  for f in mutation-report.json mutation-report.html instar.log; do
    [ -s "$run/$f" ] || fail "$suite: missing $run/$f"
  done
  if [ -n "$out" ]; then
    mkdir -p "$out/$suite"
    cp "$run/mutation-report.json" "$run/mutation-report.html" "$run/instar.log" "$out/$suite/"
  fi

  echo "Scoring with compare.fsx"
  local scorecard="$work/$suite.scorecard.md"
  (cd "$root" && dotnet fsi tools/compare/compare.fsx --source "$copy" --exclude .instar \
    --stryker "$copy/$run/mutation-report.json" --out "$scorecard") > "$work/$suite.compare.txt" 2>&1 ||
    { cat "$work/$suite.compare.txt"; fail "$suite: compare.fsx failed"; }
  [ -n "$out" ] && cp "$scorecard" "$out/$suite.scorecard.md"
  tr -d '\r' < "$scorecard" | sed -n '/^## Summary/,/^## By file/p'

  local marked should missed got mutants correct falseKills falseSurvivors unmarked broken=0
  marked="$(row "$scorecard" "Marked sites")"
  should="$(row "$scorecard" "Sites that should get a mutant")"
  missed="$(row "$scorecard" "...of which got none (missed sites)")"
  mutants="$(row "$scorecard" "Mutants reported")"
  correct="$(row "$scorecard" "Correct verdicts")"
  falseKills="$(row "$scorecard" "False kills")"
  falseSurvivors="$(row "$scorecard" "False survivors")"
  unmarked="$(row "$scorecard" "Mutants on unmarked lines")"
  for value in "$marked" "$should" "$missed" "$mutants" "$correct" "$falseKills" "$falseSurvivors" "$unmarked"; do
    [ -n "$value" ] || fail "$suite: the scorecard couldn't be read"
  done
  got=$((should - missed))
  for label in "Killed where no-coverage or a drop was expected" "Other wrong verdicts" \
    "Reported no-coverage, but tests run it" "Other unexpected no-coverage" "Mutants where none were expected" \
    "Dropped (compile error) where a run was expected" "Mutants in .fsi files"; do
    local n
    n="$(row "$scorecard" "$label")"
    [ -n "$n" ] || fail "$suite: no \"$label\" row in the scorecard"
    if [ "$n" != 0 ]; then echo "  broken: $label: $n"; broken=$((broken + n)); fi
  done
  # Only listed when some narrow marker key (`*=killed` and the like) matched no mutant: the mutant it's for never ran.
  local narrow
  narrow="$(row "$scorecard" "Narrow marker keys no mutant matched")"
  if [ -n "$narrow" ] && [ "$narrow" != 0 ]; then echo "  broken: narrow marker keys no mutant matched: $narrow"; broken=$((broken + narrow)); fi
  local score
  score="$(sed -n 's/^Mutation score: \([^ ]*\).*/\1/p' "$work/$suite.run.txt")"
  echo "| $suite | $should | $got | $mutants | $correct | $falseKills | $falseSurvivors | $broken | $score | ${seconds} s |" >> "$summary"

  # The suite as PoC 2 scored it, so no regression hides behind the criteria below.
  [ "$marked" = "$expectMarked" ] || fail "$suite: $marked marked sites, expected $expectMarked"
  [ "$should" = "$expectShould" ] || fail "$suite: $should sites should get a mutant, expected $expectShould"
  [ "$mutants" = "$expectMutants" ] || fail "$suite: $mutants mutants, expected $expectMutants"
  [ "$unmarked" = "$expectUnmarked" ] || fail "$suite: $unmarked mutants on unmarked lines, expected $expectUnmarked"
  local jsonMutants
  jsonMutants="$(grep -c '"mutatorName"' "$copy/$run/mutation-report.json")"
  [ "$jsonMutants" = "$expectMutants" ] || fail "$suite: the JSON report has $jsonMutants mutants, expected $expectMutants"

  # Criterion 1. PoC 2's share, 149 of 162, compared exactly: got / should >= 149 / 162.
  [ $((got * 162)) -ge $((149 * should)) ] || fail "$suite: $got of $should sites got a mutant, below PoC 2's 149 of 162"
  [ "$falseKills" = 0 ] || fail "$suite: $falseKills false kills"
  [ "$falseSurvivors" = 0 ] || fail "$suite: $falseSurvivors false survivors"
  [ "$broken" = 0 ] || fail "$suite: $broken mutants break the markers' rules"
  echo "ok: criterion 1: $got of $should sites got a mutant, no false kills or survivors, every marker rule met"

  # Criterion 5.
  snapshot > "$work/$suite.after.txt"
  diff "$work/$suite.before.txt" "$work/$suite.after.txt" || fail "$suite: files outside .instar changed"
  git status --porcelain > "$work/$suite.status-after.txt"
  diff "$work/$suite.status-before.txt" "$work/$suite.status-after.txt" || fail "$suite: git status changed"
  dotnet test --solution "$solution" > "$work/$suite.test.txt" 2>&1 ||
    { cat "$work/$suite.test.txt"; fail "$suite: the tests fail after the run"; }
  # CI's output has color codes around the numbers.
  plain "$work/$suite.test.txt" > "$work/$suite.test-plain.txt"
  grep -q "failed: 0" "$work/$suite.test-plain.txt" || { cat "$work/$suite.test.txt"; fail "$suite: the tests fail after the run"; }
  local tests
  # Only for the message: never a reason to fail.
  tests="$(grep -o 'total: *[0-9]*' "$work/$suite.test-plain.txt" | head -1 | grep -o '[0-9]*$' || true)"
  echo "ok: criterion 5: $(wc -l < "$work/$suite.before.txt" | tr -d ' ') files outside .instar unchanged (bin/ and obj/ included), git status unchanged, dotnet test passes ($tests tests)"
  cd "$root"
}

# interrupted <suite>: its copy, built by bench. Windows has no signal to send to a process group from here: there,
# StoppedRunTests stop runs in process.
interrupted() {
  local copy="$work/$1" log="$work/$1.interrupted.txt" code=0 pid
  echo
  echo "=== $1, interrupted"
  cd "$copy"
  rm -rf .instar/runs
  # With job control, a background job is a process group of its own, as in a terminal: the test processes get the
  # signal too.
  set -m
  "$instar" run --full --verbose > "$log" 2>&1 &
  pid=$!
  set +m
  # Until some mutants have a verdict.
  while kill -0 "$pid" 2> /dev/null && [ "$(grep -c "ms (Warm)" "$log" || true)" -lt 10 ]; do sleep 0.1; done
  kill -INT -- "-$pid" || { cat "$log"; fail "$1: the run ended before it could be interrupted"; }
  wait "$pid" || code=$?
  [ "$code" = 130 ] || { cat "$log"; fail "$1: an interrupted run exited with $code, expected 130"; }
  local report
  report="$(echo .instar/runs/*/mutation-report.json)"
  [ -s "$report" ] || { cat "$log"; fail "$1: an interrupted run wrote no report"; }
  grep -q '"partial": true' "$report" || fail "$1: the interrupted run's report isn't marked partial"
  grep -q '"status": "Killed"' "$report" || fail "$1: the interrupted run's report has no verdicts"
  grep -q 'not run: interrupted' "$report" || fail "$1: the interrupted run's report lists no mutant as not run"
  grep -q "^Mutation score: .*partial" "$log" || { cat "$log"; fail "$1: the console doesn't say the score is partial"; }
  sleep 2
  local left
  left="$(ps -axo pid,command | grep -F "$(basename "$work")/$1/.instar/build" | grep -v grep || true)"
  [ -z "$left" ] || fail "$1: test processes left after an interrupt: $left"
  echo "ok: interrupted: exit 130, $(grep -c '"status": "Pending"' "$report") mutants reported as not run, no test process left"
  cd "$root"
}

# estimated <suite>: `instar estimate` on its copy, after bench. The suite is too small to say how accurate it is (its
# mutants are all run by the time it can tell): that's for the acceptance repositories (M2 exit criterion 4).
estimated() {
  local copy="$work/$1" log="$work/$1.estimate.txt" code=0
  echo
  echo "=== $1, estimated"
  cd "$copy"
  "$instar" estimate > "$log" 2>&1 || code=$?
  [ "$code" = 0 ] || { cat "$log"; fail "$1: instar estimate exited with $code"; }
  grep -Eq "^  --full +[0-9.]+ (s|min)" "$log" || { cat "$log"; fail "$1: no estimate for --full"; }
  sed -n '/^Estimate/,$p' "$log"
  cd "$root"
}

# EdgeCases' counts with M6's Numeric, Empty, List and Format mutators and the markers written for them (M6 T2 to T5).
bench EdgeCases EdgeCases.slnx 187 177 297 6 1
bench EdgeCasesPaket Inventory.slnx 3 3 5 1 0
estimated EdgeCases
case "$(uname -s)" in Linux | Darwin) interrupted EdgeCases ;; esac

echo
cat "$summary"
if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then cat "$summary" >> "$GITHUB_STEP_SUMMARY"; fi
echo "PASS: the installed tool meets the benchmark criteria on both suites (SDK: $sdkName)."
finished=1
