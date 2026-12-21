#!/usr/bin/env bash
# Runs on the long-run VM (M2 decision D1), started there by scripts/vm-run.sh, which first copies the packed tool to
# ~/feed and acceptance/, global.json and this script to ~/instar. Installs the SDKs and the tool, then runs
# acceptance/run.fsx for each run given, one after another, and keeps in ~/results:
#   - machine.txt: the VM's processor, memory, disk, OS and SDKs;
#   - <run>/: run.fsx's comparison.md (with new-mutants.tsv and instrumented/, given INSTAR_NEW_MUTATORS; reference.md and
#     instrumented/ for a first reference, run.md for a sampled run) and console.txt, Instar's run folder (report, HTML, log), and profile.md, the report's cost profile
#     (tools/cost-profile);
#   - summary.tsv: each run's run.fsx exit code and minutes.
# Ends by writing its exit code to ~/session.done, which vm-run.sh polls for: 0 when every run passed, 1 when a
# comparison failed, 2 when a step failed.
#
# Usage (on the VM): INSTAR_SDKS="10.0.405 11.0.101" bash ~/instar/scripts/vm-session.sh \
#                      <name>[:<sdk>][/<n>[,<class>...]][+<fresh-tests>][~<stalls>][%<processes>][^<estimate>][=<budget>][@change]...
#   <name>    an acceptance repository (acceptance/<name>/repo.json)
#   <sdk>     passed to run.fsx --sdk (written into the clone's global.json); by default the repository's own choice
#   <n>       passed to run.fsx --sample-per-class (seed 1): a profiling run, not compared
#   <class>   passed to run.fsx --sample-class: only these cost classes are sampled
#   <fresh-tests>  passed to run.fsx --fresh-tests (both: fresh runs checked against the whole suite)
#   <stalls>  passed to run.fsx --stalls (check: each stalled run recorded, and left to its time limit)
#   <processes>  passed to run.fsx --parallel (%1: a serial run, to compare a parallel one with)
#   <estimate>  passed to run.fsx --estimate (first: `instar estimate` before the run; only: without it)
#   <budget>  passed to run.fsx --budget: a run with a time budget, such as 10m
#   @change   passed as run.fsx --change repo: a changed-code run on repo.json's "change" (M2 exit criterion 3)
# INSTAR_NEW_MUTATORS, if set, is passed to every run's run.fsx --new-mutators (M6 D4).
set -euo pipefail

results="$HOME/results"
done_file="$HOME/session.done"
rm -f "$done_file"
overall=0
# Written however the session ends, so vm-run.sh never waits for a session that's gone. Bash 3.2's `set -u` trap
# masking doesn't apply here (the VM's bash is 5), but a run that didn't reach its end still mustn't pass.
finish() {
  local status
  if [ "${finished:-}" != 1 ]; then status=2; else status=$overall; fi
  echo "== session ended with $status"
  echo "$status" > "$done_file"
}
trap finish EXIT

[ $# -gt 0 ] || { echo "usage: vm-session.sh <name>[:<sdk>][/<n>[,<class>...]][+<fresh-tests>][~<stalls>][%<processes>][^<estimate>][=<budget>][@change]..." >&2; exit 2; }
[ -n "${INSTAR_SDKS:-}" ] || { echo "INSTAR_SDKS is not set" >&2; exit 2; }

mkdir -p "$results"
echo "== waiting for cloud-init"
cloud-init status --wait > /dev/null || true

echo "== installing ICU (the .NET runtime's globalization dependency)"
export DEBIAN_FRONTEND=noninteractive
sudo -E apt-get -o DPkg::Lock::Timeout=600 update -q
sudo -E apt-get -o DPkg::Lock::Timeout=600 install -y -q libicu74 git curl > /dev/null

echo "== installing SDKs: $INSTAR_SDKS"
curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$HOME/dotnet-install.sh"
for version in $INSTAR_SDKS; do
  bash "$HOME/dotnet-install.sh" --version "$version" --install-dir "$HOME/.dotnet" --no-path
done
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$HOME/.dotnet:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

{
  echo "# $(hostname), $(date -u +%Y-%m-%dT%H:%M:%SZ)"
  grep PRETTY_NAME /etc/os-release
  uname -srm
  echo "vCPUs: $(nproc)"
  lscpu | grep -E '^(Model name|Thread\(s\) per core|Core\(s\) per socket|Socket\(s\))'
  free -g | head -2
  df -h "$HOME" | tail -1
  echo "SDKs:"
  dotnet --list-sdks
} > "$results/machine.txt"
cat "$results/machine.txt"

# ~/instar holds Instar's global.json, so the tool installs and run.fsx runs with SDK 10, as on the laptop.
cd "$HOME/instar"
package="$(cd "$HOME/feed" && ls Instar.[0-9]*.nupkg)"
version="${package#Instar.}"
version="${version%.nupkg}"
echo "== installing Instar $version"
dotnet tool install Instar --version "$version" --add-source "$HOME/feed" --tool-path "$HOME/tools"
"$HOME/tools/instar" --version

printf 'run\texit\tminutes\n' > "$results/summary.tsv"
for spec in "$@"; do
  rest="$spec"
  changed=""
  case "$rest" in *@change) changed=1; rest="${rest%@change}" ;; esac
  budget=""
  case "$rest" in *=*) budget="${rest##*=}"; rest="${rest%=*}" ;; esac
  estimate=""
  case "$rest" in *^*) estimate="${rest##*^}"; rest="${rest%^*}" ;; esac
  processes=""
  case "$rest" in *%*) processes="${rest##*%}"; rest="${rest%\%*}" ;; esac
  stalls=""
  case "$rest" in *~*) stalls="${rest##*\~}"; rest="${rest%\~*}" ;; esac
  fresh=""
  case "$rest" in *+*) fresh="${rest#*+}"; rest="${rest%%+*}" ;; esac
  per_class=""
  case "$rest" in */*) per_class="${rest#*/}"; rest="${rest%/*}" ;; esac
  classes=""
  case "$per_class" in *,*) classes="${per_class#*,}"; per_class="${per_class%%,*}" ;; esac
  name="${rest%%:*}"
  sdk=""
  if [ "$rest" != "$name" ]; then sdk="${rest#*:}"; fi
  label="$name${sdk:+-sdk$sdk}${per_class:+-per-class$per_class}${classes:+-${classes//,/-}}${fresh:+-fresh-$fresh}${stalls:+-stalls-$stalls}${processes:+-parallel$processes}${estimate:+-estimate-$estimate}${budget:+-budget-$budget}${changed:+-change}"
  work="$HOME/work/$label"
  args=(acceptance/run.fsx "$name" --instar "$HOME/tools/instar" --work "$work")
  if [ -n "$sdk" ]; then args+=(--sdk "$sdk"); fi
  if [ -n "$per_class" ]; then args+=(--sample-per-class "$per_class" --seed 1); fi
  if [ -n "$classes" ]; then args+=(--sample-class "$classes"); fi
  if [ -n "$fresh" ]; then args+=(--fresh-tests "$fresh"); fi
  if [ -n "$stalls" ]; then args+=(--stalls "$stalls"); fi
  if [ -n "$changed" ]; then args+=(--change repo); fi
  if [ -n "$processes" ]; then args+=(--parallel "$processes"); fi
  if [ -n "$budget" ]; then args+=(--budget "$budget"); fi
  if [ -n "$estimate" ]; then args+=(--estimate "$estimate"); fi
  if [ -n "${INSTAR_NEW_MUTATORS:-}" ]; then args+=(--new-mutators "$INSTAR_NEW_MUTATORS"); fi

  echo "== run $label: dotnet fsi ${args[*]}"
  start=$(date +%s)
  code=0
  dotnet fsi "${args[@]}" || code=$?
  minutes=$(awk -v s="$(( $(date +%s) - start ))" 'BEGIN { printf "%.1f", s / 60 }')
  echo "== run $label: exit $code after $minutes min"

  # run.fsx makes one folder under --work per run: <name>-<time>/ with console.txt, comparison.md and the clone.
  out="$results/$label"
  mkdir -p "$out"
  # shellcheck disable=SC2012 # the folder names are run.fsx's: <name>-<yyyyMMdd-HHmmss>
  # None when run.fsx stopped before making it (a usage error or a refused repository): that run's row still goes in.
  run="$(ls -dt "$work/$name"-*/ 2> /dev/null | head -1 || true)"
  if [ -n "$run" ]; then
    for f in console.txt comparison.md new-mutants.tsv reference.md run.md estimate.txt estimate.md; do
      if [ -f "$run$f" ]; then cp "$run$f" "$out/"; fi
    done
    # The instrumented builds of a first reference or a run with new mutators, for the survivor audit's probes.
    if [ -d "${run}instrumented" ]; then cp -R "${run}instrumented" "$out/"; fi
    if [ -d "${run}repo/.instar/runs" ]; then cp -R "${run}repo/.instar/runs" "$out/"; fi
  fi
  # The cost profile of the run's report (one run folder per run.fsx run).
  # shellcheck disable=SC2012 # Instar's run folders are named <yyyyMMdd-HHmmss>
  report="$(ls -t "$out"/runs/*/mutation-report.json 2> /dev/null | head -1 || true)"
  if [ -n "$report" ]; then
    dotnet fsi tools/cost-profile/profile.fsx "$report" --name "$label" --out "$out/profile.md" > /dev/null ||
      echo "== run $label: the cost profile failed"
  fi
  printf '%s\t%s\t%s\n' "$label" "$code" "$minutes" >> "$results/summary.tsv"
  case "$code" in
    0) ;;
    1) if [ "$overall" = 0 ]; then overall=1; fi ;;
    *) overall=2 ;;
  esac
done

finished=1
