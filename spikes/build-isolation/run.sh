#!/usr/bin/env bash
# M1 T2 (decision D2): can the instrumented build write all its output to <repo>/.instar/build instead of the user's
# bin/ and obj/? For one target: restore, load and generate, build instrumented with rollback rounds, and find the
# test assemblies through MSBuild. Instar's steps must change nothing in the repository outside .instar/ (every folder
# and file, ignored ones included) and leave git status unchanged. Then each test assembly, which must be the
# instrumented one under .instar/build, runs once with no mutant active. Anything the test suites change themselves
# is reported separately: plain `dotnet test` would do the same.
#
# Usage: spikes/build-isolation/run.sh <target> [work dir]
#   target: edgecases | edgecasespaket | argu | fstoolkit | fsharpx | fsharplint
# Acceptance repositories must be cloned under $CHECKOUT (default ~/checkout) at their pinned commits, with
# local.patch applied and "prepare" run (see acceptance/README.md). The benchmark suites must have been restored once.
set -o pipefail # not -u: bash 3.2 (macOS) treats empty arrays as unset

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(cd "$here/../.." && pwd)"
name=$1
work="${2:-$(mktemp -d)}"
checkout="${CHECKOUT:-$HOME/checkout}"
mkdir -p "$work"
say() { echo "[$name] $*"; }
fail() { say "FAIL: $*"; exit 1; }
now() { python3 -c 'import time; print(time.time())'; }
secs() { python3 -c "print(f'{$2 - $1:.0f}')"; }

# ---- the target: repository, projects to build (tests), projects to mutate, analysis framework
bench=0
case $name in
  edgecases) repo="$root/bench/EdgeCases"; bench=1; mutate=(); tfm="" ;;
  edgecasespaket) repo="$root/bench/EdgeCasesPaket"; bench=1; mutate=(); tfm="" ;;
  *)
    manifest="$root/acceptance/$name/repo.json"
    [ -f "$manifest" ] || { echo "unknown target: $name" >&2; exit 2; }
    # Prints a manifest field, one list item per line; fails loudly if the field is missing.
    read_manifest() {
      python3 - "$manifest" "$1" <<'PY'
import json, sys
value = json.load(open(sys.argv[1]))[sys.argv[2]]
print("\n".join(value) if isinstance(value, list) else (value or ""))
PY
    }
    url="$(read_manifest repository)" || exit 2
    repo="$checkout/${url#https://github.com/}"
    build=(); while IFS= read -r l; do [ -n "$l" ] && build+=("$l"); done < <(read_manifest build || echo "!error")
    mutate=(); while IFS= read -r l; do [ -n "$l" ] && mutate+=("$l"); done < <(read_manifest mutate || echo "!error")
    tfm="$(read_manifest analysisTargetFramework)" || exit 2
    case " ${build[*]} ${mutate[*]} " in *"!error"*) echo "bad manifest: $manifest" >&2; exit 2 ;; esac
    ;;
esac
cd "$repo" || exit 2
[ $bench = 1 ] && build=(tests/*/*.fsproj) # every test project in the suite
artifacts="$repo/.instar/build"
say "repo $repo; ${#build[@]} test projects; artifacts in .instar/build"

# ---- tools, rebuilt each run (incrementally): the T1 spike generator (FCS 43.14.102), the product MutantControl
dotnet build "$root/spikes/fcs-43.14" -c Release -o "$work/gen" -nologo -v q > "$work/tools.log" 2>&1 \
  || { echo "generator build failed: $work/tools.log" >&2; exit 2; }
dotnet build "$root/src/Instar.MutantControl" -c Release -o "$work/mc" -nologo -v q >> "$work/tools.log" 2>&1 \
  || { echo "MutantControl build failed: $work/tools.log" >&2; exit 2; }
targets="$root/poc/typed-schemata/instar.targets"
dll="$work/mc/Instar.MutantControl.dll"

# ---- before
rm -rf "$repo/.instar"
python3 "$here/snapshot.py" save "$repo" "$work/$name.snapshot.json"
git -C "$repo" status --porcelain --untracked-files=all -- . > "$work/$name.git-before.txt"
props=(-p:ArtifactsPath="$artifacts" -p:Configuration=Debug)

# ---- restore into the artifacts folder (the generator's design-time build reads project.assets.json from there)
t0=$(now)
mkdir -p "$repo/.instar" && echo '*' > "$repo/.instar/.gitignore"
for p in "${build[@]}"; do
  dotnet restore "$p" "${props[@]}" -nologo -v q > "$work/$name.restore.log" 2>&1 \
    || { tail -5 "$work/$name.restore.log"; fail "restore $p"; }
done
say "restore: $(secs "$t0" "$(now)") s"

# ---- generate (ArtifactsPath through the environment: the linked PoC code takes no global properties)
gen=(env ArtifactsPath="$artifacts" dotnet "$work/gen/Generator.dll" --root "$repo")
for p in "${mutate[@]}"; do gen+=(--project "$p"); done
[ -n "$tfm" ] && gen+=(--tfm "$tfm")
genout="$work/$name.gen"
drop="$work/$name.drop"
rm -rf "$genout"
: > "$drop"
"${gen[@]}" --out "$genout" > "$work/$name.generate.log" 2>&1 || { tail -5 "$work/$name.generate.log"; fail "generate"; }
say "$(grep '^generated' "$work/$name.generate.log")"

# ---- instrumented build with rollback rounds, all output under .instar/build
round=0
built=""
while [ $round -le 3 ]; do
  t0=$(now)
  ok=1
  : > "$work/$name.build$round.log"
  for p in "${build[@]}"; do
    dotnet build "$p" "${props[@]}" --no-restore -nologo -v q -clp:NoSummary \
      -p:CustomAfterMicrosoftCommonTargets="$targets" -p:InstarOutDir="$genout" -p:InstarMutantControl="$dll" \
      >> "$work/$name.build$round.log" 2>&1 || ok=0
  done
  if [ $ok = 1 ]; then
    built=$(secs "$t0" "$(now)")
    break
  fi
  new=$("${gen[@]}" --out "$genout" --map-errors "$work/$name.build$round.log" 2> "$work/$name.unmapped$round.txt")
  say "round $round: $(grep -c ': error ' "$work/$name.build$round.log") error lines -> drop sites: $(echo $new | tr '\n' ' ')"
  if [ -s "$work/$name.unmapped$round.txt" ]; then
    say "  unmapped errors:"
    sort -u "$work/$name.unmapped$round.txt" | head -5 | cut -c1-300 | sed 's/^/    /'
  fi
  if [ -z "$new" ]; then
    grep ': error ' "$work/$name.build$round.log" | sort -u | head -5
    fail "instrumented build, nothing to roll back"
  fi
  echo "$new" >> "$drop"
  "${gen[@]}" --out "$genout" --drop "$drop" > "$work/$name.generate-round$((round + 1)).log" 2>&1 \
    || { tail -5 "$work/$name.generate-round$((round + 1)).log"; fail "regenerate after round $round"; }
  round=$((round + 1))
done
[ -n "$built" ] || fail "instrumented build still failing after $round rounds"
say "instrumented build: $built s after $round rollback rounds"

# ---- test assemblies from MSBuild: each must be the instrumented one, under .instar/build
# A project with <TargetFrameworks> (even listing one framework) has no TargetPath in its outer evaluation: ask per
# framework.
query() { # project, extra arguments...: prints the property's value, or fails
  local p=$1
  shift
  dotnet msbuild "$p" "${props[@]}" "$@" 2> "$work/$name.query.log"
}
: > "$work/$name.assemblies.txt"
for p in "${build[@]}"; do
  tp=$(query "$p" -getProperty:TargetPath) || fail "evaluating $p: $(head -3 "$work/$name.query.log")"
  if [ -n "$tp" ]; then
    echo "$tp" >> "$work/$name.assemblies.txt"
  else
    tfms=$(query "$p" -getProperty:TargetFrameworks) || fail "evaluating $p"
    found=0
    for t in $(echo "$tfms" | tr ';' ' '); do
      tp=$(query "$p" -p:TargetFramework="$t" -getProperty:TargetPath) || fail "evaluating $p for $t"
      [ -n "$tp" ] && { echo "$tp" >> "$work/$name.assemblies.txt"; found=1; }
    done
    [ $found = 1 ] || fail "no test assembly found for $p"
  fi
done
while IFS= read -r tp; do
  case "$tp" in "$artifacts"/*) ;; *) fail "test assembly outside .instar/build: $tp" ;; esac
  [ -f "$tp" ] || fail "test assembly missing: $tp"
  [ -f "$(dirname "$tp")/Instar.MutantControl.dll" ] || fail "no Instar.MutantControl.dll beside $tp"
done < "$work/$name.assemblies.txt"
say "test assemblies: $(wc -l < "$work/$name.assemblies.txt" | tr -d ' '), all under .instar/build with MutantControl"

# ---- Instar's steps are done: nothing in the repository outside .instar/ may have changed
python3 "$here/snapshot.py" compare "$repo" "$work/$name.snapshot.json" > "$work/$name.snapshot-build.txt"
untouched=$?
git -C "$repo" status --porcelain --untracked-files=all -- . > "$work/$name.git-after.txt"
diff -q "$work/$name.git-before.txt" "$work/$name.git-after.txt" > /dev/null
git_same=$?
say "after Instar's steps, the repository outside .instar/: $(head -1 "$work/$name.snapshot-build.txt")"
[ $untouched = 0 ] || sed -n '2,6p' "$work/$name.snapshot-build.txt"
say "after Instar's steps, git status unchanged: $([ $git_same = 0 ] && echo yes || echo NO)"
python3 "$here/snapshot.py" save "$repo" "$work/$name.snapshot-tests.json"

# ---- one run of each test assembly with no mutant active
tests_ok=1
while IFS= read -r tp; do
  project_dir=""
  for p in "${build[@]}"; do
    [ "$(basename "$p" .fsproj)" = "$(basename "$tp" .dll)" ] && project_dir="$(dirname "$p")"
  done
  label="$(basename "$tp" .dll) ($(basename "$(dirname "$tp")"))"
  log="$work/$name.test-$(basename "$tp" .dll)-$(basename "$(dirname "$tp")").log"
  t0=$(now)
  (cd "${project_dir:-.}" && perl -e 'alarm shift; exec @ARGV' 900 dotnet "$tp") > "$log" 2>&1
  code=$?
  summary=$(grep -E "Passed!|Failed!|[Tt]otal:? *[0-9]+" "$log" | tail -1 | tr -s ' ')
  say "  $label: exit $code in $(secs "$t0" "$(now)") s; ${summary:-no summary}"
  [ $code = 0 ] || tests_ok=0
done < "$work/$name.assemblies.txt"

# ---- what the test suites changed themselves (reported, not failed)
python3 "$here/snapshot.py" compare "$repo" "$work/$name.snapshot-tests.json" > "$work/$name.snapshot-tests.txt" || {
  say "the test suites themselves changed: $(head -1 "$work/$name.snapshot-tests.txt")"
  sed -n '2,6p' "$work/$name.snapshot-tests.txt"
}

[ $untouched = 0 ] || fail "Instar's steps changed the repository outside .instar/"
[ $git_same = 0 ] || fail "Instar's steps changed git status"
[ $tests_ok = 1 ] || fail "a test assembly failed"
say "PASS"
