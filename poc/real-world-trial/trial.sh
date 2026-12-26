#!/usr/bin/env bash
# Real-world trial: PoC 2 (typed-schemata generator) + PoC 1 (warm MTP host) chained for one repository.
#
#   ./trial.sh <name>        reads repos/<name>.env
#
# Steps: apply the recorded local patch (repos/<name>.patch, if any) -> restore -> timed plain build -> generate ->
# instrumented build with rollback rounds -> every test project through the warm host -> merged Stryker-schema
# report and summary (summarize.fsx). Output: results/<name>/<run>/ (summary committed, raw/ not).
#
# The repository is built in place, as PoC 2 did. Its own files are changed only by the recorded patch.
set -uo pipefail
shopt -s nullglob
HERE="$(cd "$(dirname "$0")" && pwd)"
NAME="${1:?usage: trial.sh <name>}"
CONF="$HERE/repos/$NAME.env"
[ -f "$CONF" ] || { echo "no $CONF"; exit 2; }

# Defaults, overridden by the .env file.
REPO="" ; PREP="" ; MODES="${MODES:-warm}" ; BUILD=() ; MUTATE=() ; TESTS=() ; PROPS=() ; MAX_ROUNDS=8 ; HOST_ARGS=() ; GEN_ARGS=()
# shellcheck source=/dev/null
source "$CONF"
# Extra host arguments for one run, e.g. EXTRA_HOST_ARGS=--select-tests
[ -n "${EXTRA_HOST_ARGS:-}" ] && HOST_ARGS+=($EXTRA_HOST_ARGS)
# Run only the test projects whose path contains TEST_FILTER (one project per run, for long suites)
if [ -n "${TEST_FILTER:-}" ]; then kept=(); for t in "${TESTS[@]}"; do [[ "$t" == *"$TEST_FILTER"* ]] && kept+=("$t"); done; TESTS=("${kept[@]}"); fi

RUN="$(date +%Y%m%d-%H%M%S)"
OUT="$HERE/results/$NAME/$RUN"
RAW="$OUT/raw"
GENOUT="$HERE/out/$NAME"          # generator output (instrumented files, ops, glue); outside the repo
DROP="$HERE/out/$NAME.drop"
TOOLS="$HERE/out/tools"
mkdir -p "$RAW" "$TOOLS"
LOG="$OUT/trial.log"
say() { echo "$@" | tee -a "$LOG"; }
now() { python3 -c 'import time; print(time.time())'; }
secs() { python3 -c "print(f'{$2 - $1:.1f}')"; }
fail() { say "FAILED: $*"; exit 1; }

say "== $NAME  run $RUN  repo $REPO @ $(git -C "$REPO" rev-parse --short HEAD)"

# ---- tools (built once per run, Release)
dotnet build "$HERE/../typed-schemata/Generator" -c Release -o "$TOOLS/gen" -nologo -v q > "$RAW/tools-build.log" 2>&1 || fail "generator build"
dotnet build "$HERE/../warm-host/Host" -c Release -o "$TOOLS/host" -nologo -v q >> "$RAW/tools-build.log" 2>&1 || fail "host build"
dotnet build "$HERE/../warm-host/MutantControl" -c Release -o "$TOOLS/mc" -nologo -v q >> "$RAW/tools-build.log" 2>&1 || fail "MutantControl build"
GEN=(dotnet "$TOOLS/gen/Generator.dll" --root "$REPO")
for p in "${MUTATE[@]}"; do GEN+=(--project "$p"); done
GEN+=(${GEN_ARGS[@]+"${GEN_ARGS[@]}"})
TARGETS="$HERE/../typed-schemata/instar.targets"
DLL="$TOOLS/mc/Instar.MutantControl.dll"

# ---- local patch (switch to MTP etc.), recorded in repos/<name>.patch
if [ -f "$HERE/repos/$NAME.patch" ]; then
  if git -C "$REPO" apply --reverse --check "$HERE/repos/$NAME.patch" 2> /dev/null; then say "patch: already applied"
  else git -C "$REPO" apply "$HERE/repos/$NAME.patch" || fail "patch does not apply"; say "patch: applied"; fi
fi
git -C "$REPO" diff --stat | tee -a "$LOG"

# ---- restore
if [ -n "$PREP" ]; then (cd "$REPO" && eval "$PREP") > "$RAW/prep.log" 2>&1 || fail "prep: see $RAW/prep.log"; fi
for b in "${BUILD[@]}"; do (cd "$REPO" && dotnet restore "$b" -p:Configuration=Debug -nologo -v q) >> "$RAW/restore.log" 2>&1 || fail "restore $b"; done

# One build invocation over all test projects, through a solution outside the repo, so shared libraries build once
# and the repo's own Directory.Solution.targets (FsToolkit runs `dotnet tool restore` there) doesn't apply.
SLN="$HERE/out/$NAME.slnx"
{ echo "<Solution>"; for b in "${BUILD[@]}"; do echo "  <Project Path=\"$REPO/$b\" />"; done; echo "</Solution>"; } > "$SLN"
build() { # log file, extra args...
  local log=$1; shift
  (cd "$REPO" && dotnet build "$SLN" -c Debug --no-restore --no-incremental -nologo -v q -clp:NoSummary ${PROPS[@]+"${PROPS[@]}"} "$@") > "$log" 2>&1
}

# ---- plain build (timed), the baseline
t0=$(now); build "$RAW/build-plain.log" || fail "plain build: see $RAW/build-plain.log"
PLAIN=$(secs "$t0" "$(now)")
say "plain build: $PLAIN s"

# ---- generate
rm -rf "$GENOUT"; : > "$DROP"
t0=$(now); "${GEN[@]}" --out "$GENOUT" > "$RAW/generate-0.log" 2>&1 || { cat "$RAW/generate-0.log"; fail "generate"; }
GENSECS=$(secs "$t0" "$(now)")
say "generate: $GENSECS s; $(grep '^generated' "$RAW/generate-0.log")"
grep -E '^(loaded|checked)' "$RAW/generate-0.log" | tee -a "$LOG"

# ---- instrumented build with rollback rounds
round=0; BUILT=""; ROUNDSECS=()
while [ $round -le "$MAX_ROUNDS" ]; do
  t0=$(now)
  if build "$RAW/build-round$round.log" -p:CustomAfterMicrosoftCommonTargets="$TARGETS" -p:InstarOutDir="$GENOUT" -p:InstarMutantControl="$DLL"; then
    BUILT=$(secs "$t0" "$(now)"); break
  fi
  ROUNDSECS+=("$(secs "$t0" "$(now)")")
  new=$("${GEN[@]}" --out "$GENOUT" --map-errors "$RAW/build-round$round.log" 2> "$RAW/unmapped-round$round.txt")
  say "round $round ($(secs "$t0" "$(now)") s): $(grep -c ': error ' "$RAW/build-round$round.log") error lines -> drop sites: $(echo $new | tr '\n' ' ')"
  [ -s "$RAW/unmapped-round$round.txt" ] && { say "  unmapped errors: $(sort -u "$RAW/unmapped-round$round.txt" | wc -l | tr -d ' ')"; sort -u "$RAW/unmapped-round$round.txt" | head -5 | cut -c1-300 | sed 's/^/    /' | tee -a "$LOG"; }
  [ -z "$new" ] && fail "no sites to drop after round $round"
  echo "$new" >> "$DROP"
  "${GEN[@]}" --out "$GENOUT" --drop "$DROP" > "$RAW/generate-$((round + 1)).log" 2>&1 || fail "regenerate"
  round=$((round + 1))
done
[ -z "$BUILT" ] && fail "instrumented build still failing after $round rounds"
say "instrumented build: $BUILT s (final round), rollback rounds $round, failed rounds: ${ROUNDSECS[*]:-none}"
cp "$GENOUT/manifest.json" "$GENOUT/sites.json" "$DROP" "$RAW/"

# ---- every test project through the warm host
hostfail=0
for t in "${TESTS[@]}"; do
  tn=$(basename "$t" .dll)
  t0=$(now)
  dotnet "$TOOLS/host/Host.dll" --tests "$REPO/$t" --manifest "$GENOUT/manifest.json" --source "$REPO" \
    --out "$RAW" --modes "$MODES" ${HOST_ARGS[@]+"${HOST_ARGS[@]}"} > "$RAW/$tn.stdout" 2>&1
  rc=$?
  say "$tn: host $(secs "$t0" "$(now)") s, exit $rc; $(grep -E '^(baseline|covered|warm baseline)' "$RAW/$tn.stdout" | tr '\n' ';' | cut -c1-400)"
  [ $rc -eq 0 ] || { say "HOST FAILED for $tn: see $RAW/$tn.stdout"; hostfail=1; }
done

# ---- warm against cold, when both ran (MODES=warm,cold): the verdicts must agree
if [[ "$MODES" == *cold* ]]; then dotnet fsi "$HERE/warm-vs-cold.fsx" "$RAW" 2>&1 | tee -a "$LOG"; fi

# ---- merged report and summary
dotnet fsi "$HERE/summarize.fsx" --name "$NAME" --raw "$RAW" --out "$OUT" --source "$REPO" \
  --plain "$PLAIN" --instrumented "$BUILT" --generate "$GENSECS" --rounds "$round" 2>&1 | tee -a "$LOG"
say "results: $OUT"
exit $hostfail
