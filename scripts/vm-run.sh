#!/usr/bin/env bash
# Runs acceptance repositories on an on-demand Azure VM (M2 decision D1): creates the VM, runs, copies the results
# back and deletes the VM. For each session it:
#   - checks, before creating anything, that the Azure CLI is signed in, that no earlier session's resource group is
#     left over, that the size is offered in the region, and that the region has the vCPU quota for it;
#   - says what it's about to create, for how long and at what cost, and asks (--yes skips the question);
#   - packs Instar into a local feed;
#   - creates a resource group of its own (rg-instar-longrun-<time>, tagged purpose=instar-longrun) holding the VM:
#     Linux x64, Ubuntu 24.04, Standard_D16as_v6, with a key pair made for this session only, SSH allowed only from
#     this machine's current public IP, and Azure's auto-shutdown as a backstop at the expected hours plus one;
#   - copies the packed tool, acceptance/, global.json and scripts/vm-session.sh to the VM and starts the session
#     there (vm-session.sh: installs SDK 10 and 11 and the tool, clones each repository from its public URL at its
#     pin and runs acceptance/run.fsx), then follows its log;
#   - copies the results back to --out;
#   - deletes the resource group, and with it everything the session created, whether the session passed, failed or
#     was interrupted, and checks that it's gone.
#
# Usage: scripts/vm-run.sh [--hours <h>] [--out <folder>] [--yes] [--new-mutators <name,...>]
#                          <name>[:<sdk>][/<n>[,<class>...]][+<fresh-tests>][~<stalls>][%<processes>][^<estimate>][=<budget>][@change]...
#        scripts/vm-run.sh --cleanup [--yes]
#   <name>[:<sdk>][/<n>[,<class>...]][+<fresh-tests>]  an acceptance repository, optionally with the SDK run.fsx
#                   writes into its global.json (argu:11.0.101), a per-class sample of n mutants for the cost profile
#                   (fsharplint/20, run.fsx --sample-per-class), limited to some cost classes (fsharplint/60,fresh,
#                   --sample-class), and Instar's --fresh-tests mode (argu+both: fresh runs checked against the whole
#                   suite), Instar's --stalls mode (argu~check: each stalled run recorded, and left to its time limit
#                   to see whether it would have finished), and Instar's --parallel (fsharplint/20%1: a serial run, to compare a parallel one with),
#                   and `instar estimate` (argu^first: before the run, to compare it with; fsharpx^only: without the
#                   run, which then makes no reference), and a run with a time budget (fsharplint=10m, run.fsx
#                   --budget, M2 exit criterion 5: checked, not compared);
#                   a complete run of a repository without expected verdicts is its first reference (M2 T11):
#                   checked against exit criterion 1, not compared, and its instrumented builds come back with it for
#                   the survivor audit's probes. @change runs on changed code
#                   instead (run.fsx --change repo: repo.json's "change", M2 exit criterion 3). Each run's report also
#                   gets a cost profile (tools/cost-profile)
#   --hours         the runs' expected length, for the cost shown and the auto-shutdown time (default 1)
#   --out           where the results go (default .vm-runs/<time>/ in this repository, which git ignores)
#   --yes           don't ask before creating (or, with --cleanup, before deleting)
#   --new-mutators  passed to every run's run.fsx --new-mutators (M6 D4): the mutants of these mutators beyond a
#                   reference are listed apart, not failed (Numeric,Empty,List,Format,StringMethod,OperatorValue)
#   --cleanup       delete resource groups that earlier sessions left behind (only groups this script tags)
# Exit codes: 0 every run passed and the VM is gone; 1 a comparison failed; 2 a usage error, a failed check or a
# failed step; 3 the resource group couldn't be deleted (the message says how to delete it by hand).
#
# Environment: INSTAR_VM_LOCATION (default eastus2), INSTAR_VM_SIZE (default Standard_D16as_v6),
# INSTAR_VM_PRICE (its pay-as-you-go price per hour in US dollars, for the cost shown; default 0.726, East US 2's
# retail price checked on 2026-12-12), INSTAR_VM_SDKS (default "10.0.405 11.0.101").
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
location="${INSTAR_VM_LOCATION:-eastus2}"
size="${INSTAR_VM_SIZE:-Standard_D16as_v6}"
price="${INSTAR_VM_PRICE:-0.726}"
sdks="${INSTAR_VM_SDKS:-10.0.405 11.0.101}"
image="Canonical:ubuntu-24_04-lts:server:latest"
tag="instar-longrun"
vm="instar-longrun"
user="instar"

usage() {
  echo "usage: scripts/vm-run.sh [--hours <h>] [--out <folder>] [--yes] [--new-mutators <name,...>] <name>[:<sdk>][/<n>[,<class>...]][+<fresh-tests>][~<stalls>][%<processes>][^<estimate>][=<budget>][@change]..." >&2
  echo "       scripts/vm-run.sh --cleanup [--yes]" >&2
  exit 2
}

hours=1
out=""
yes=0
cleanup=0
new_mutators=""
specs=()
while [ $# -gt 0 ]; do
  case "$1" in
    --hours | --out)
      [ $# -ge 2 ] || usage
      if [ "$1" = --hours ]; then hours="$2"; else out="$2"; fi
      shift 2
      ;;
    --new-mutators)
      [ $# -ge 2 ] || usage
      new_mutators="$2"
      shift 2
      ;;
    --yes) yes=1; shift ;;
    --cleanup) cleanup=1; shift ;;
    -*) usage ;;
    *) specs+=("$1"); shift ;;
  esac
done
case "$hours" in '' | *[!0-9]*) echo "--hours takes a whole number of hours" >&2; usage ;; esac
hours=$((10#$hours))
[ "$hours" -ge 1 ] && [ "$hours" -le 12 ] || { echo "--hours must be between 1 and 12" >&2; usage; }
# Names only: the list goes into the VM's command line.
case "$new_mutators" in *[!A-Za-z,]*) echo "--new-mutators takes mutator names, comma-separated" >&2; usage ;; esac
if [ "$cleanup" = 1 ]; then
  [ ${#specs[@]} -eq 0 ] && [ -z "$out" ] && [ -z "$new_mutators" ] || usage
else
  [ ${#specs[@]} -gt 0 ] || usage
fi

work="$(mktemp -d)"
group=""
status=2
# Bash 3.2 (macOS's) exits with the EXIT trap's status after a `set -u` error, which is 0: a run that didn't reach
# its end must not pass, so the last line sets `finished`.
finish() {
  local code=$?
  # Ignored while the group is deleted: a second Ctrl+C must not leave the VM running unannounced.
  trap '' INT TERM
  trap - EXIT
  # A failed step exits with its command's own code, often 1, which here means a failed comparison: it becomes 2.
  if [ "${finished:-}" = 1 ]; then code=$status; elif [ "$code" != 130 ]; then code=2; fi
  if [ -n "$group" ]; then
    if delete_group "$group"; then
      echo "The VM is gone: resource group $group no longer exists."
    else
      echo "ERROR: resource group $group may still exist, with the VM in it. Delete it by hand:" >&2
      echo "  az group delete --name $group --yes" >&2
      code=3
    fi
  fi
  rm -rf "$work"
  exit "$code"
}
trap finish EXIT
trap 'echo "Interrupted." >&2; exit 130' INT TERM

say() { echo "== $*"; }
fail() { echo "ERROR: $*" >&2; exit 2; }
ask() {
  if [ "$yes" = 1 ]; then return 0; fi
  [ -t 0 ] || fail "not asking without a terminal: pass --yes once the session is approved"
  local answer
  read -r -p "$1 [y/N] " answer
  case "$answer" in y | Y | yes) return 0 ;; *) return 1 ;; esac
}

# Deletes a resource group, only if this script made it (its name and tag both say so), and checks that it's gone.
delete_group() {
  local g=$1
  if [ "$(az group exists --name "$g" -o tsv)" = false ]; then return 0; fi
  case "$g" in rg-instar-longrun-*) ;; *) echo "not deleting $g: not a session group" >&2; return 1 ;; esac
  if [ "$(az group show --name "$g" --query tags.purpose -o tsv)" != "$tag" ]; then
    echo "not deleting $g: it lacks the tag purpose=$tag" >&2
    return 1
  fi
  say "deleting resource group $g (the VM, its disk, network interface, public IP and network)"
  az group delete --name "$g" --yes -o none || return 1
  [ "$(az group exists --name "$g" -o tsv)" = false ]
}

for tool in az ssh ssh-keygen curl tar dotnet awk; do
  command -v "$tool" > /dev/null || fail "$tool is not installed"
done
az account show -o none 2> /dev/null || fail "the Azure CLI isn't signed in: run az login"
subscription="$(az account show --query name -o tsv)"
leftover="$(az group list --tag "purpose=$tag" --query '[].name' -o tsv)"

if [ "$cleanup" = 1 ]; then
  if [ -z "$leftover" ]; then echo "No session groups in subscription '$subscription'."; finished=1; status=0; exit 0; fi
  status=0
  for g in $leftover; do
    if ask "Delete resource group $g and everything in it?"; then
      if delete_group "$g"; then echo "Deleted $g."; else echo "ERROR: $g wasn't deleted" >&2; status=3; fi
    fi
  done
  finished=1
  exit "$status"
fi

[ -z "$leftover" ] || fail "an earlier session's resource group is left over ($(echo "$leftover" | tr '\n' ' ')): run scripts/vm-run.sh --cleanup"

case "$sdks" in *[!0-9a-z.\ -]* | "") fail "INSTAR_VM_SDKS: expected SDK versions separated by spaces, got '$sdks'" ;; esac

# Each run: an acceptance repository, and optionally one of the SDKs the VM gets. Checked
# here, before anything is created; they also go into a remote command line, so only plain characters are allowed.
for spec in "${specs[@]}"; do
  # @change may only end the spec, =<budget>, ^<estimate> and %<processes> come just before it, and ~<stalls> before them; the rest is checked
  # without them.
  stripped="${spec%@change}"
  budget=""
  case "$stripped" in *=*)
    budget="${stripped##*=}"
    stripped="${stripped%=*}"
    case "$budget" in "" | *[!0-9hms]* | [hms]*) fail "$spec: =<budget> must be a time such as 10m" ;; esac
    case "$spec" in *@change | *[/+~^]*) fail "$spec: a budget is for a full run, without @change or a sample, check or estimate" ;; esac
    ;;
  esac
  estimate=""
  case "$stripped" in *^*)
    estimate="${stripped##*^}"
    stripped="${stripped%^*}"
    case "$estimate" in first | only) ;; *) fail "$spec: ^<estimate> must be first or only" ;; esac
    case "$spec" in *@change | *[/+~]*) fail "$spec: an estimate is of a full run, without @change or a sample or check" ;; esac
    ;;
  esac
  processes=""
  has_processes=""
  case "$stripped" in *%*) has_processes=1; processes="${stripped##*%}"; stripped="${stripped%\%*}" ;; esac
  if [ -n "$has_processes" ]; then
    case "$processes" in "" | *[!0-9]* | 0*) fail "$spec: %<processes> must be a whole number from 1" ;; esac
  fi
  stalls=""
  has_stalls=""
  case "$stripped" in *~*) has_stalls=1; stalls="${stripped##*\~}"; stripped="${stripped%\~*}" ;; esac
  if [ -n "$has_stalls" ]; then
    case "$stalls" in stop | ignore | check) ;; *) fail "$spec: ~<stalls> must be stop, ignore or check" ;; esac
  fi
  case "$stripped" in
    *[!a-zA-Z0-9.:/,+-]* | :* | /* | +* | "" | *:*:* | */*/* | */*:* | */ | *:/* | *:) bad_spec=1 ;;
    *+*+* | *+*/* | *+*:* | *+*,* | *+ | *,*/* | *,*:*) bad_spec=1 ;;
    *) bad_spec="" ;;
  esac
  [ -z "$bad_spec" ] || fail "not a run: '$spec' (expected <name>[:<sdk>][/<n>[,<class>...]][+<fresh-tests>][~<stalls>][%<processes>][^<estimate>][=<budget>][@change])"
  rest="$stripped"
  changed=""
  case "$spec" in *@change) changed=1 ;; esac
  fresh=""
  case "$rest" in *+*) fresh="${rest#*+}"; rest="${rest%%+*}" ;; esac
  per_class=""
  case "$rest" in */*) per_class="${rest#*/}"; rest="${rest%/*}" ;; esac
  classes=""
  case "$per_class" in *,*) classes="${per_class#*,}"; per_class="${per_class%%,*}" ;; esac
  case "$rest" in *,*) fail "$spec: sampled classes follow a per-class sample size (<name>/<n>,<class>)" ;; esac
  case ",$classes," in *,,*) [ -z "$classes" ] || fail "$spec: an empty class in the list" ;; esac
  if [ -n "$classes" ] && [ -z "$per_class" ]; then fail "$spec: sampled classes need a per-class sample size"; fi
  name="${rest%%:*}"
  sdk=""
  if [ "$rest" != "$name" ]; then sdk="${rest#*:}"; fi
  [ -f "$root/acceptance/$name/repo.json" ] || fail "no acceptance/$name/repo.json"
  case "$fresh" in "" | auto | selected | all | both) ;; *) fail "$spec: the fresh-tests mode must be auto, selected, all or both" ;; esac
  for class in ${classes//,/ }; do
    case "$class" in warm | warmWide | fresh) ;; *) fail "$spec: a sampled class must be warm, warmWide or fresh" ;; esac
  done
  if [ -n "$changed" ] && [ -n "$per_class" ]; then fail "$spec: a changed-code run can't also be a per-class sample"; fi
  if [ -n "$changed" ]; then
    grep -q '"change"' "$root/acceptance/$name/repo.json" || fail "$name's repo.json has no \"change\" for @change"
  elif [ -n "$per_class" ]; then
    case "$per_class" in *[!0-9]* | 0*) fail "$spec: the per-class sample must be a whole number from 1" ;; esac
  elif [ "$estimate" = only ] || [ -n "$budget" ]; then
    :
  elif [ -n "$fresh$stalls" ] && grep -Eq '"expected": *null' "$root/acceptance/$name/repo.json"; then
    fail "$spec: $name has no expected verdicts yet, and its first reference is a run without +<fresh-tests> or ~<stalls>"
  fi
  if [ -n "$sdk" ]; then
    case " $sdks " in *" $sdk "*) ;; *) fail "$spec: SDK $sdk isn't one the VM gets ($sdks; see INSTAR_VM_SDKS)" ;; esac
  fi
done

say "checking $size in $location (subscription '$subscription')"
sku="$(az vm list-skus --location "$location" --size "$size" --resource-type virtualMachines \
  --query "[?name=='$size'].[family, capabilities[?name=='vCPUs'].value | [0], length(restrictions)]" -o tsv | head -1)"
[ -n "$sku" ] || fail "$size isn't offered in $location"
read -r family vcpus restricted <<< "$sku"
[ "$restricted" = 0 ] || fail "$size is restricted for this subscription in $location"
free_vcpus() {
  az vm list-usage --location "$location" --query "[?name.value=='$1'].[currentValue, limit]" -o tsv |
    awk 'NR == 1 { print $2 - $1 }'
}
family_free="$(free_vcpus "$family")"
regional_free="$(free_vcpus cores)"
case "$vcpus$family_free$regional_free" in *[!0-9-]* | "") fail "couldn't read the size's vCPUs or the quota" ;; esac
[ -n "$vcpus" ] && [ -n "$family_free" ] && [ -n "$regional_free" ] || fail "couldn't read the size's vCPUs or the quota"
echo "   $size: $vcpus vCPUs ($family); free quota: $family_free in the family, $regional_free in the region"
[ "$family_free" -ge "$vcpus" ] || fail "not enough $family quota in $location: $family_free vCPUs free, $vcpus needed"
[ "$regional_free" -ge "$vcpus" ] || fail "not enough regional vCPU quota in $location: $regional_free free, $vcpus needed (a running VM in the region uses some)"

backstop=$((hours + 1))
cost() { awk -v h="$1" -v p="$price" 'BEGIN { printf "%.2f", h * p }'; }
stamp="$(date -u +%Y%m%d-%H%M%S)"
new_group="rg-instar-longrun-$stamp"
cat << EOF

About to create, in subscription '$subscription':
  resource group  $new_group ($location), deleted at the end of this session
  VM              $vm: $size ($vcpus vCPUs), Ubuntu 24.04 x64, 64 GiB OS disk
  runs            ${specs[*]} (SDKs installed: $sdks)${new_mutators:+
  new mutators    $new_mutators (their mutants beyond the references listed apart)}
  expected        about $hours h: about \$$(cost "$hours") at \$$price an hour, plus about \$0.02 an hour for the disk and IP
  backstop        Azure auto-shutdown $backstop h after the VM is created (at most \$$(cost "$backstop"))

EOF
ask "Create it?" || { echo "Nothing created."; finished=1; status=2; exit 2; }

if [ -z "$out" ]; then out="$root/.vm-runs/$stamp"; fi
mkdir -p "$out"
out="$(cd "$out" && pwd)"

say "packing Instar"
dotnet pack "$root/Instar.slnx" -c Release -o "$work/feed" -nologo -v q
ls "$work/feed"/Instar.[0-9]*.nupkg > /dev/null 2>&1 || fail "no Instar package in $work/feed"

ssh-keygen -t ed25519 -N "" -C "$tag" -f "$work/key" -q
my_ip="$(curl -fsS --max-time 20 https://api.ipify.org)" || fail "couldn't look up this machine's public IP"
case "$my_ip" in *[!0-9.]* | "") fail "unexpected public IP: '$my_ip'" ;; esac

say "creating resource group $new_group"
group="$new_group"
az group create --name "$group" --location "$location" --tags "purpose=$tag" "created=$stamp" -o none

say "creating VM $vm ($size)"
az vm create --resource-group "$group" --name "$vm" --location "$location" --image "$image" --size "$size" \
  --disk-controller-type NVMe --os-disk-size-gb 64 --admin-username "$user" --ssh-key-values "$work/key.pub" \
  --public-ip-sku Standard --nsg "$vm-nsg" --nsg-rule NONE --tags "purpose=$tag" --only-show-errors -o none
az network nsg rule create --resource-group "$group" --nsg-name "$vm-nsg" --name ssh-from-here --priority 1000 \
  --direction Inbound --access Allow --protocol Tcp --source-address-prefixes "$my_ip/32" \
  --destination-port-ranges 22 -o none
# Set from now, once the VM exists, so time spent at the question or packing doesn't shorten it. Azure takes a daily
# UTC time (hhmm): rounded up to the next 5 minutes.
shutdown_epoch=$(( ( $(date +%s) + backstop * 3600 + 299 ) / 300 * 300 ))
if date -u -r 0 > /dev/null 2>&1; then
  shutdown_time="$(date -u -r "$shutdown_epoch" +%H%M)"
else
  shutdown_time="$(date -u -d "@$shutdown_epoch" +%H%M)"
fi
az vm auto-shutdown --resource-group "$group" --name "$vm" --time "$shutdown_time" -o none
host="$(az vm show --show-details --resource-group "$group" --name "$vm" --query publicIps -o tsv)"
[ -n "$host" ] || fail "the VM has no public IP"
echo "   $user@$host; SSH from $my_ip only; auto-shutdown at ${shutdown_time:0:2}:${shutdown_time:2:2} UTC"

ssh_options=(-i "$work/key" -o IdentitiesOnly=yes -o BatchMode=yes -o StrictHostKeyChecking=accept-new
  -o "UserKnownHostsFile=$work/known_hosts" -o ConnectTimeout=15 -o ServerAliveInterval=30 -o LogLevel=ERROR)
# Commands are built here on purpose: the values in them (paths, sizes, run names) are checked above.
# shellcheck disable=SC2029
remote() { ssh "${ssh_options[@]}" "$user@$host" "$@"; }

say "waiting for SSH"
for attempt in $(seq 1 40); do
  if remote true 2> /dev/null; then break; fi
  [ "$attempt" -lt 40 ] || fail "no SSH after 10 minutes"
  sleep 15
done

say "copying the packed tool, acceptance/, global.json, the cost profile and the session script"
# No macOS extended attributes in the archives (GNU tar warns about them).
export COPYFILE_DISABLE=1
tar -C "$work" -czf - feed | remote 'tar -xzf - -C ~ --warning=no-unknown-keyword'
tar -C "$root" -czf - acceptance global.json tools/cost-profile scripts/vm-session.sh |
  remote 'mkdir -p ~/instar && tar -xzf - -C ~/instar --warning=no-unknown-keyword'

say "starting the session on the VM"
# Detached, so a dropped connection doesn't end a long run; its log is followed below.
remote "INSTAR_SDKS='$sdks' INSTAR_NEW_MUTATORS='$new_mutators' setsid nohup bash ~/instar/scripts/vm-session.sh ${specs[*]} > ~/session.log 2>&1 < /dev/null &"
sleep 5
remote 'pgrep -f vm-session.sh > /dev/null || test -f ~/session.done' || fail "the session didn't start on the VM"

# The log is mirrored here as it grows, and replaced by the VM's own copy with the results.
log="$out/session.log"
: > "$log"
offset=0
# Ten minutes before the VM shuts itself down: the results of the runs that have ended are still copied back.
deadline=$((shutdown_epoch - 600))
failures=0
session=""
# Copies the log's new bytes (up to <size> when given) and prints them.
follow() {
  local limit="${1:-}" chunk="$work/chunk"
  if [ -n "$limit" ]; then
    remote "tail -c +$((offset + 1)) ~/session.log | head -c $((limit - offset))" > "$chunk" || return 1
  else
    remote "tail -c +$((offset + 1)) ~/session.log" > "$chunk" || return 1
  fi
  cat "$chunk" >> "$log"
  cat "$chunk"
  offset=$((offset + $(wc -c < "$chunk")))
}
while :; do
  sleep 30
  # The log's size first, then whether the session has ended: the session writes session.done after its last line.
  if state="$(remote 'stat -c %s ~/session.log; cat ~/session.done 2> /dev/null || true')"; then
    failures=0
    log_size="$(printf '%s\n' "$state" | sed -n 1p)"
    case "$log_size" in '' | *[!0-9]*) log_size=0 ;; esac
    session="$(printf '%s\n' "$state" | sed -n 2p)"
    if [ -n "$session" ]; then
      follow || true
      echo
      break
    fi
    if [ "$log_size" -gt "$offset" ]; then follow "$log_size" || true; fi
  else
    failures=$((failures + 1))
    [ "$failures" -lt 20 ] || { echo "ERROR: lost the VM for 10 minutes" >&2; break; }
  fi
  if [ "$(date +%s)" -gt "$deadline" ]; then
    echo "ERROR: the session is about to reach the auto-shutdown time: copying the results of the runs that have ended" >&2
    break
  fi
done

say "copying the results to $out"
if remote 'tar -czf - -C ~ results session.log' | tar -xzf - -C "$out"; then
  if [ -f "$out/results/summary.tsv" ]; then
    echo
    column -t -s $'\t' < "$out/results/summary.tsv" 2> /dev/null || cat "$out/results/summary.tsv"
    for comparison in "$out"/results/*/comparison.md "$out"/results/*/reference.md; do
      [ -f "$comparison" ] || continue
      echo "$(basename "$(dirname "$comparison")"): $(grep -m1 '^- \*\*Result:\*\*' "$comparison" | sed 's/.*\*\* //')"
    done
    for estimated in "$out"/results/*/estimate.md; do
      [ -f "$estimated" ] || continue
      echo "$(basename "$(dirname "$estimated")"): the estimate was off by $(grep -m1 '^- \*\*Off by:\*\*' "$estimated" | sed 's/.*\*\* //')"
    done
    for profile in "$out"/results/*/profile.md; do
      [ -f "$profile" ] || continue
      echo "$(basename "$(dirname "$profile")"): $(grep -m1 '^Projected for every covered mutant: \*\*' "$profile")"
    done
  fi
else
  echo "ERROR: couldn't copy the results back" >&2
  copied=0
fi

case "$session" in
  0 | 1) status=$session ;;
  *) status=2 ;;
esac
# Without the results there's nothing to say the runs passed.
if [ "${copied:-1}" = 0 ]; then status=2; fi
finished=1
