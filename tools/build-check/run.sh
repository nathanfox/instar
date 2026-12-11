#!/usr/bin/env bash
# M1 T6: runs Instar's build pipeline (tools/build-check) on a target, and checks that it changed nothing in the
# repository outside .instar (spikes/build-isolation/snapshot.py: every folder, and every file's size and modification
# time) and left `git status` as it was. Removes .instar afterwards unless KEEP=1.
#
# Usage: tools/build-check/run.sh <target> [work dir]
#   target: edgecases, edgecasespaket, or an acceptance repository (argu, fstoolkit, fsharpx, fsharplint), cloned under
#   $CHECKOUT (default ~/checkout) at its pinned commit with its local.patch applied and its "prepare" commands run.
set -o pipefail # not -u: bash 3.2 (macOS) treats empty arrays as unset

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(cd "$here/../.." && pwd)"
name=$1
work="${2:-$(mktemp -d)}"
checkout="${CHECKOUT:-$HOME/checkout}"
mkdir -p "$work"
fail() { echo "[$name] FAIL: $*"; exit 1; }

args=()
case $name in
  edgecases | edgecasespaket)
    [ "$name" = edgecases ] && repo="$root/bench/EdgeCases" || repo="$root/bench/EdgeCasesPaket"
    cd "$repo" || exit 2
    for p in tests/*/*.fsproj; do args+=(--build "$p"); done
    for p in src/*/*.fsproj; do args+=(--project "$p"); done
    ;;
  *)
    manifest="$root/acceptance/$name/repo.json"
    [ -f "$manifest" ] || { echo "unknown target: $name" >&2; exit 2; }
    field() { python3 -c 'import json,sys; v=json.load(open(sys.argv[1]))[sys.argv[2]]; print("\n".join(v) if isinstance(v,list) else (v or ""))' "$manifest" "$1"; }
    url="$(field repository)" || exit 2
    repo="$checkout/${url#https://github.com/}"
    while IFS= read -r l; do [ -n "$l" ] && args+=(--build "$l"); done < <(field build)
    while IFS= read -r l; do [ -n "$l" ] && args+=(--project "$l"); done < <(field mutate)
    tfm="$(field analysisTargetFramework)"
    [ -n "$tfm" ] && args+=(--tfm "$tfm")
    ;;
esac
cd "$repo" || exit 2

dotnet build "$here" -c Release -o "$work/tool" -nologo -v q > "$work/tool-build.log" 2>&1 || fail "tool build: $work/tool-build.log"
rm -rf "$repo/.instar"
python3 "$root/spikes/build-isolation/snapshot.py" save "$repo" "$work/$name.snapshot.json"
git -C "$repo" status --porcelain --untracked-files=all -- . > "$work/$name.git-before.txt"

dotnet "$work/tool/BuildCheck.dll" --root "$repo" "${args[@]}" | tee "$work/$name.log"
status=${PIPESTATUS[0]}

python3 "$root/spikes/build-isolation/snapshot.py" compare "$repo" "$work/$name.snapshot.json" > "$work/$name.changes.txt"
isolated=$?
git -C "$repo" status --porcelain --untracked-files=all -- . > "$work/$name.git-after.txt"
diff -q "$work/$name.git-before.txt" "$work/$name.git-after.txt" > /dev/null
gitsame=$?
[ "${KEEP:-0}" = 1 ] || rm -rf "$repo/.instar"

echo "[$name] pipeline exit $status; outside .instar: $([ $isolated = 0 ] && echo unchanged || echo "CHANGED (see $work/$name.changes.txt)"); git status: $([ $gitsame = 0 ] && echo unchanged || echo CHANGED)"
[ $status = 0 ] && [ $isolated = 0 ] && [ $gitsame = 0 ]
