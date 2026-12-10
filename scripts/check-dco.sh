#!/usr/bin/env bash
# Developer Certificate of Origin check: every non-merge commit in <base>..<head> must carry a Signed-off-by trailer
# with its author's email. Used by the DCO workflow on pull requests; runs locally too.
# Usage: scripts/check-dco.sh <base> <head>     e.g. scripts/check-dco.sh origin/main HEAD
set -euo pipefail

if [ $# -ne 2 ]; then
  echo "usage: $0 <base> <head>" >&2
  exit 2
fi
base=$1
head=$2

checked=0
missing=0
for commit in $(git rev-list --no-merges --reverse "$base..$head"); do
  checked=$((checked + 1))
  email="$(git log -1 --format=%ae "$commit")"
  subject="$(git log -1 --format='%h %s' "$commit")"
  signoffs="$(git log -1 --format='%(trailers:key=Signed-off-by,valueonly)' "$commit")"
  if grep -qiF "<$email>" <<<"$signoffs"; then
    echo "ok       $subject"
  else
    echo "MISSING  $subject (no Signed-off-by for <$email>)"
    missing=$((missing + 1))
  fi
done

if [ "$missing" -gt 0 ]; then
  echo
  echo "$missing of $checked commits lack a sign-off. Sign off with 'git commit -s'; to fix existing commits, run"
  echo "'git rebase --signoff $base' and force-push. See CONTRIBUTING.md."
  exit 1
fi
echo "All $checked commits are signed off."
