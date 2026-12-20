#!/usr/bin/env bash
# Estimates this month's billed GitHub Actions minutes for this repository from its jobs' durations, as GitHub bills
# a private repository: each job rounded up to the minute, Windows counted twice and macOS ten times. An estimate: the
# exact figure is in the account's billing settings (or `gh api /users/<user>/settings/billing/usage` with the token's
# `user` scope). Read-only.
#
# Usage: scripts/ci-minutes.sh [included minutes, default 2000]
set -euo pipefail

included="${1:-2000}"
since="$(date -u +%Y-%m-01)"

gh run list --limit 500 --created ">=$since" --json databaseId,event -q '.[] | "\(.databaseId) \(.event)"' |
  while read -r id event; do
    gh run view "$id" --json jobs -q '.jobs[] | "\(.name)\t\(.startedAt)\t\(.completedAt)"' |
      sed "s/^/$event\t/"
  done |
  python3 -c '
import math, sys, datetime as dt
from collections import defaultdict

included = int(sys.argv[1])
by_event = defaultdict(float)
runs = defaultdict(int)
for line in sys.stdin:
    event, name, start, end = (line.rstrip("\n").split("\t") + ["", "", ""])[:4]
    if not start.startswith("20") or not end.startswith("20"):
        continue
    seconds = (dt.datetime.fromisoformat(end.replace("Z", "+00:00")) - dt.datetime.fromisoformat(start.replace("Z", "+00:00"))).total_seconds()
    minutes = math.ceil(seconds / 60)
    rate = 10 if "macos" in name else 2 if "windows" in name else 1
    by_event[event] += minutes * rate
total = sum(by_event.values())
for event, minutes in sorted(by_event.items(), key=lambda kv: -kv[1]):
    print(f"{event:20} ~{minutes:6.0f} min")
label = "total"
print(f"{label:20} ~{total:6.0f} min of {included} ({100 * total / included:.0f}%), about {included - total:.0f} left")
' "$included"
