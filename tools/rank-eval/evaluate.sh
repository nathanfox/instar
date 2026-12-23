#!/usr/bin/env bash
# M4 T8 (D10, option A): the evaluation. Runs `instar rank` over each of the three sets with each model, then
# score.fsx scores the rankings.
#   - the F# benchmark (23 survivors) and the C# benchmark (21, Stryker.NET 5.2.0's seven reports combined), with
#     INSTAR_RANK_BENCHMARK=1: comments stripped and PoC 4's leak check run (D4's internal option);
#   - the 100 audited acceptance survivors, comments kept, from copies of their six reports that keep only those
#     survivors, ranked in two groups (M2's two reports, M6's four), since reports of one repository from different
#     runs can't be combined;
#   - Haiku 5.5 and Sonnet 5.5 three runs each, Opus 5.5 one, at medium effort.
# Each run has a folder of its own (an instar.json, its output, so a cache of its own) and starts in a scratch folder
# outside any repository, so files are named from the reports' roots. Every run is first planned with --dry-run; its
# cost cap (--max-cost-usd) is 1.25 times the plan's expected cost (Haiku's 1.75), at least $0.10, and nothing is sent unless the caps
# together are within --max-total. A run already complete is skipped; one with survivors not ranked is run again in
# its folder, where its cached verdicts cost nothing.
#
# Usage: tools/rank-eval/evaluate.sh [--dry-run] [--max-total <usd>] [--out <folder>]
#   --dry-run    plan every run and print the caps; send nothing
#   --max-total  the most all the runs' caps may come to (default 45, the owner's approval)
#   --out        the evaluation's folder (default tools/rank-eval/out/eval/<time>); give an earlier one to resume
# Then: dotnet fsi tools/rank-eval/score.fsx <folder>
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
HERE="$ROOT/tools/rank-eval"

usage() {
  echo "usage: tools/rank-eval/evaluate.sh [--dry-run] [--max-total <usd>] [--out <folder>]" >&2
  exit 2
}

dry=0 max_total=45 out=""
while [ $# -gt 0 ]; do
  case "$1" in
    --dry-run) dry=1; shift ;;
    --max-total | --out)
      [ $# -ge 2 ] || usage
      if [ "$1" = --max-total ]; then max_total="$2"; else out="$2"; fi
      shift 2
      ;;
    *) usage ;;
  esac
done
[[ "$max_total" =~ ^[0-9]+(\.[0-9]+)?$ ]] || usage

fail() { echo "FAIL: $*" >&2; exit 1; }

out="${out:-$HERE/out/eval/$(date +%Y%m%d-%H%M%S)}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"
scratch="$(mktemp -d)"
trap 'rm -rf "$scratch"' EXIT

echo "Evaluation folder: $out"

# ------------------------------------------------------------------------------------------------ Instar

echo "Building Instar"
dotnet build "$ROOT/src/Instar.Cli" -c Release -nologo -v q -o "$out/instar" > "$scratch/build.txt" 2>&1 ||
  { cat "$scratch/build.txt" >&2; fail "Instar didn't build"; }
instar=(dotnet "$out/instar/Instar.Cli.dll")

# ------------------------------------------------------------------------------------------------ the inputs

# The reports as the sets name them, checked by SHA-256, copied with their roots pointed at this machine's sources.
inputs="$out/inputs"
if [ ! -f "$inputs/done" ]; then
  rm -rf "$inputs"
  mkdir -p "$inputs/fsharp-bench" "$inputs/acceptance-m2" "$inputs/acceptance-m6"

  check_sha() {
    local file="$1" want="$2" got
    got="$(shasum -a 256 "$ROOT/$file" | cut -d' ' -f1)"
    [ "$got" = "$want" ] || fail "$file: SHA-256 $got, but the set names $want: not the report the set was made from"
  }

  # The F# benchmark's two reports (T1's run), their root pointed at the suites here.
  for suite in EdgeCases EdgeCasesPaket; do
    jq --arg r "$ROOT/bench/$suite" '.projectRoot = $r' "$HERE/reports/$suite.json" > "$inputs/fsharp-bench/$suite.json"
  done

  # The acceptance reports: each audited survivor's report, keeping only the audited survivors.
  jq -r '[.[] | .reports[] as $r | {path: $r.path, sha256: $r.sha256, repository, run: (.id | capture("-(?<run>m[0-9])#").run)}]
         | unique_by(.path) | .[] | "\(.path) \(.sha256) \(.repository) \(.run)"' "$HERE/acceptance.json" |
    while read -r path sha repo run; do
      check_sha "$path" "$sha"
      [ -d "$HERE/out/sources/$repo" ] || fail "no source tree for $repo under $HERE/out/sources: run prompts.fsx first"
      keep="$(jq -c --arg p "$path" '[.[] | .reports[] | select(.path == $p) | .mutant]' "$HERE/acceptance.json")"
      jq --arg r "$HERE/out/sources/$repo" --argjson keep "$keep" '
        .projectRoot = $r
        | .files |= map_values(.mutants |= map(select(.status != "Survived" or (.id as $i | $keep | index($i)))))' \
        "$ROOT/$path" > "$inputs/acceptance-$run/$repo.json"
    done

  kept="$(cat "$inputs"/acceptance-*/*.json | jq -s '[.[] | .files[].mutants[] | select(.status == "Survived")] | length')"
  [ "$kept" = 100 ] || fail "the acceptance copies keep $kept survivors, not the 100 audited"
  touch "$inputs/done"
fi

# The groups (fsharp-bench, csharp-bench, acceptance-m2, acceptance-m6): their reports, and whether each is the
# benchmark.
reports_of() {
  case "$1" in
    csharp-bench) ls "$ROOT"/tests/Instar.Report.Tests/fixtures/stryker/5.2.0/*.json ;;
    *) ls "$inputs/$1"/*.json ;;
  esac
}
benchmark_of() { case "$1" in *-bench) echo 1 ;; *) echo 0 ;; esac; }

# Option A's runs, in the order they are made: the benchmarks first, then the acceptance survivors by model.
runs=()
for group in fsharp-bench csharp-bench; do
  for model in haiku sonnet; do for n in 1 2 3; do runs+=("$group $model $n"); done; done
  runs+=("$group opus 1")
done
for model in haiku sonnet opus; do
  last=3; [ "$model" = opus ] && last=1
  for n in $(seq 1 "$last"); do
    for group in acceptance-m2 acceptance-m6; do runs+=("$group $model $n"); done
  done
done

# ------------------------------------------------------------------------------------------------ one run

# rank <group> <model> <n> <extra args...>: in a scratch folder of its own, outside any repository.
rank() {
  local group="$1" model="$2" n="$3"
  shift 3
  local folder="$out/runs/$group-$model-$n" work="$scratch/$group-$model-$n"
  mkdir -p "$folder" "$work"
  cp "$ROOT/global.json" "$work/"
  printf '{ "ai": { "model": "claude-%s-5-5", "effort": "medium", "maxCalls": 200 } }\n' "$model" > "$folder/instar.json"
  local reports=() line
  while IFS= read -r line; do reports+=("$line"); done < <(reports_of "$group")
  local code=0
  (cd "$work" && INSTAR_RANK_BENCHMARK="$(benchmark_of "$group")" "${instar[@]}" rank "${reports[@]}" \
    --config "$folder/instar.json" --output "$folder/$1" "${@:2}" < /dev/null) || code=$?
  return "$code"
}

# The ranking.json of a run's last ranking, if any.
last_ranking() { { ls -d "$1"/out/rank/*/ 2> /dev/null || true; } | tail -1 | sed 's|/$|/ranking.json|'; }

# What every run's rankings have spent so far: as the CLI reported it, plus what calls killed at their time limit or
# interrupted may have spent (their ceilings, unreportedUpToUsd). The worst case on purpose, as D7 counts it in the
# product: the owner's approval is a ceiling, so a killed call's ceiling counts as spent, even if that stops the
# evaluation early.
spent_so_far() {
  { ls "$out"/runs/*/out/rank/*/ranking.json 2> /dev/null || true; } |
    while read -r f; do jq '.costUsd + .unreportedUpToUsd' "$f"; done | awk '{ s += $1 } END { printf "%.4f", s }'
}

# ------------------------------------------------------------------------------------------------ the plans and caps

echo "Planning every run (dry runs, nothing sent)"
total=0
: > "$out/caps.tsv"
for r in "${runs[@]}"; do
  read -r group model n <<< "$r"
  mkdir -p "$out/runs/$group-$model-$n"
  rank "$group" "$model" "$n" plan --dry-run > "$out/runs/$group-$model-$n/plan.txt" 2>&1 ||
    { cat "$out/runs/$group-$model-$n/plan.txt" >&2; fail "$group, $model, run $n: the dry run failed"; }
  plan="$out/runs/$group-$model-$n/plan.txt"
  survivors="$(sed -n 's/^  Survivors: \([0-9]*\) .*/\1/p' "$plan")"
  calls="$(sed -n 's/^  Calls: *\([0-9]*\),.*/\1/p' "$plan")"
  expected="$(sed -n 's/^  Cost: *about \$\([0-9.]*\) expected.*/\1/p' "$plan")"
  [ -n "$calls" ] && [ -n "$expected" ] || { cat "$plan" >&2; fail "$group, $model, run $n: no calls or cost in the plan"; }
  [ "$calls" = "$survivors" ] || fail "$group, $model, run $n: $survivors survivors but $calls calls planned"
  # Haiku's runs cost more than the plan says: the CLI's own Haiku bills under the same name (the pilot: about 1.6
  # times Rates.fs's estimate). The rest are within 5% of it.
  factor=1.25; [ "$model" = haiku ] && factor=1.75
  cap="$(awk -v e="$expected" -v f="$factor" 'BEGIN { c = e * f; c = int(c * 100 + 0.999) / 100; if (c < 0.10) c = 0.10; printf "%.2f", c }')"
  total="$(awk -v t="$total" -v c="$cap" 'BEGIN { printf "%.2f", t + c }')"
  printf '%s\t%s\t%s\t%s\t%s\t%s\n' "$group" "$model" "$n" "$calls" "$expected" "$cap" >> "$out/caps.tsv"
done
column -t "$out/caps.tsv" | sed 's/^/  /'
calls_all="$(awk -F'\t' '{ s += $4 } END { print s }' "$out/caps.tsv")"
expected_all="$(awk -F'\t' '{ s += $5 } END { printf "%.2f", s }' "$out/caps.tsv")"
echo "In all: $calls_all calls, about \$$expected_all expected; caps \$$total (the most: \$$max_total)"
awk -v t="$total" -v m="$max_total" 'BEGIN { exit !(t <= m) }' ||
  fail "the caps come to \$$total, over \$$max_total: nothing sent"

if [ "$dry" = 1 ]; then
  echo "Dry run: nothing sent."
  exit 0
fi

# ------------------------------------------------------------------------------------------------ the calls

while IFS=$'\t' read -r group model n calls expected cap; do
  folder="$out/runs/$group-$model-$n"
  ranking="$(last_ranking "$folder")"
  if [ -n "$ranking" ] && [ -f "$ranking" ] && [ "$(jq '.notRanked | length' "$ranking")" = 0 ]; then
    echo "$group, $model, run $n: done before, $(jq .ranked "$ranking") ranked"
    continue
  fi
  spent="$(spent_so_far)"
  awk -v s="$spent" -v c="$cap" -v m="$max_total" 'BEGIN { exit !(s + c <= m) }' ||
    fail "$group, $model, run $n: \$$spent spent, and its cap of \$$cap would pass \$$max_total: stopped"
  echo "$group, $model, run $n: $calls calls, cap \$$cap (\$$spent spent so far)"
  code=0
  before="$(last_ranking "$folder")"
  rank "$group" "$model" "$n" out --consent --max-cost-usd "$cap" --max-calls 200 > "$folder/rank.txt" 2>&1 || code=$?
  ranking="$(last_ranking "$folder")"
  # A ranking that failed before it planned writes no folder: an earlier attempt's ranking.json isn't this one's.
  [ -n "$ranking" ] && [ -f "$ranking" ] && [ "$ranking" != "$before" ] ||
    { tail -20 "$folder/rank.txt" >&2; fail "$group, $model, run $n: instar rank exited $code with no new ranking.json"; }
  jq -r --arg c "$code" '"  exit \($c): \(.ranked) ranked, \(.notRanked | length) not ranked, $\(.costUsd) in \(.calls) calls"' "$ranking"
  case "$code" in
    0 | 4) ;;
    *) fail "$group, $model, run $n: instar rank exited $code (its output: $folder/rank.txt)" ;;
  esac
done < "$out/caps.tsv"

spent="$(spent_so_far)"
echo "Spent \$$spent: as the CLI reported it, and the ceilings of any calls stopped before they said."
echo "Score with: dotnet fsi tools/rank-eval/score.fsx $out"
