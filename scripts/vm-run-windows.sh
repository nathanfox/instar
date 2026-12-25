#!/usr/bin/env bash
# Runs Instar on an on-demand Windows VM in Azure (M5 D2), as scripts/vm-run.sh does on Linux: creates the VM, runs,
# copies the results back and deletes the VM. For each session it:
#   - checks, before creating anything, that the Azure CLI is signed in, that no earlier session's resource group is
#     left over, that the size and image are offered in the region, and that the region has the vCPU quota;
#   - says what it's about to create, for how long, at what cost and under which licence, and asks (--yes skips the
#     question; --plan stops there, having created nothing);
#   - packs Instar into a local feed, and archives the repository's tracked files as they are in the working tree;
#   - creates a resource group of its own (rg-instar-windows-<time>, tagged purpose=instar-windows) holding the VM:
#     Windows 11 Enterprise (or, with --windows-server, Windows Server 2025 Datacenter), Standard_D16as_v6, Trusted
#     Launch, a random administrator password and a key pair made for this session only, SSH (and with --interactive
#     RDP) allowed only from this machine's current public IP, and Azure's auto-shutdown at the expected hours plus one;
#   - turns on OpenSSH Server through Azure's run-command (with the session's key, PowerShell as its shell, and long
#     paths enabled), then copies the tool, the files and the settings over and starts scripts/vm-session-windows.ps1
#     there, detached, and follows its log;
#   - copies the results back to --out;
#   - deletes the resource group, and with it everything the session created, whether the session passed, failed or
#     was interrupted, and checks that it's gone.
#
# Usage: scripts/vm-run-windows.sh [--hours <h>] [--out <folder>] [--yes] [--plan] [--windows-server] <run>...
#        scripts/vm-run-windows.sh --interactive [--hours <h>] [--out <folder>] [--yes] [--plan] [--windows-server]
#        scripts/vm-run-windows.sh --cleanup [--yes]
#   <run>             tests (the full `dotnet test`), benchmark (scripts/benchmark.sh), or an acceptance repository,
#                     <name>[:<sdk>][/<n>[,<class>...]][%<processes>] as scripts/vm-run.sh takes it: an SDK for run.fsx
#                     --sdk, a per-class sample (--sample-per-class, --sample-class), --parallel
#   --hours           the session's expected length, for the cost shown and the auto-shutdown time (default 1)
#   --out             where the results go (default .vm-runs/windows-<time>/ in this repository, which git ignores)
#   --yes             don't ask before creating (or, with --cleanup, before deleting)
#   --plan            check and show what would be created, and create nothing
#   --windows-server  Windows Server 2025 Datacenter, its licence in the price, in place of Windows 11 Enterprise.
#                     Windows 11 runs under a Visual Studio subscription's dev/test benefit: Microsoft allows Windows
#                     client images in Azure for development and testing to active Visual Studio subscribers, on the
#                     Visual Studio and Dev/Test offers ("Windows client in Azure for dev/test scenarios"). The plan
#                     checks the subscription's quota: a Visual Studio subscriber's credit offer (MSDN_*) or
#                     Pay-As-You-Go Dev/Test (MSDNDevTest_*); others, Enterprise Dev/Test among them, need
#                     --windows-server. Not --license-type Windows_Client, which claims
#                     Multitenant Hosting Rights (Windows E3/E5 or VDA licences, for production).
#   --interactive     no runs: install the tools, open RDP and SSH from this machine, print how to connect, and wait
#                     until Enter or the expected hours are up; then delete everything
#   --cleanup         delete resource groups that earlier sessions left behind (only groups this script tags)
# Exit codes: 0 every run passed and the VM is gone; 1 a comparison or the tests failed; 2 a usage error, a failed
# check or a failed step; 3 the resource group couldn't be deleted (the message says how to delete it by hand).
#
# Environment: INSTAR_VM_LOCATION (default eastus2), INSTAR_VM_SIZE (default Standard_D16as_v6), INSTAR_VM_PRICE
# (the size's pay-as-you-go price per hour in US dollars, for the cost shown; default East US 2's retail price checked
# on 2026-12-24: 0.726, the Linux rate, for Windows 11, and 1.462 for Windows Server with its licence; a dev/test
# offer may bill Windows Server at the Linux rate too), INSTAR_VM_SDKS (default "10.0.405 11.0.101").
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
location="${INSTAR_VM_LOCATION:-eastus2}"
size="${INSTAR_VM_SIZE:-Standard_D16as_v6}"
sdks="${INSTAR_VM_SDKS:-10.0.405 11.0.101}"
tag="instar-windows"
vm="instar-win"
user="instar"

usage() {
  echo "usage: scripts/vm-run-windows.sh [--hours <h>] [--out <folder>] [--yes] [--plan] [--windows-server] <run>..." >&2
  echo "       scripts/vm-run-windows.sh --interactive [--hours <h>] [--out <folder>] [--yes] [--plan] [--windows-server]" >&2
  echo "       scripts/vm-run-windows.sh --cleanup [--yes]" >&2
  exit 2
}

hours=1
out=""
yes=0
plan=0
server=0
interactive=0
cleanup=0
specs=()
while [ $# -gt 0 ]; do
  case "$1" in
    --hours | --out)
      [ $# -ge 2 ] || usage
      if [ "$1" = --hours ]; then hours="$2"; else out="$2"; fi
      shift 2
      ;;
    --yes) yes=1; shift ;;
    --plan) plan=1; shift ;;
    --windows-server) server=1; shift ;;
    --interactive) interactive=1; shift ;;
    --cleanup) cleanup=1; shift ;;
    -*) usage ;;
    *) specs+=("$1"); shift ;;
  esac
done
case "$hours" in '' | *[!0-9]*) echo "--hours takes a whole number of hours" >&2; usage ;; esac
hours=$((10#$hours))
[ "$hours" -ge 1 ] && [ "$hours" -le 12 ] || { echo "--hours must be between 1 and 12" >&2; usage; }
if [ "$cleanup" = 1 ]; then
  [ ${#specs[@]} -eq 0 ] && [ -z "$out" ] && [ "$plan$server$interactive" = 000 ] || usage
elif [ "$interactive" = 1 ]; then
  [ ${#specs[@]} -eq 0 ] || { echo "--interactive takes no runs" >&2; usage; }
else
  [ ${#specs[@]} -gt 0 ] || usage
fi

if [ "$server" = 1 ]; then
  image_publisher=MicrosoftWindowsServer image_offer=WindowsServer image_sku=2025-datacenter-g2
  os_name="Windows Server 2025 Datacenter"
  licence="the Windows Server licence, included in the price"
  price="${INSTAR_VM_PRICE:-1.462}"
else
  image_publisher=MicrosoftWindowsDesktop image_offer=windows-11 image_sku=win11-25h2-ent
  os_name="Windows 11 Enterprise 25H2"
  licence="a Visual Studio subscription's dev/test benefit: for development and testing only, by an active subscriber"
  price="${INSTAR_VM_PRICE:-0.726}"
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
  # A failed step exits with its command's own code, often 1, which here means a failed run: it becomes 2.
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
  # The interactive session's copies of the key and password: of no use once the VM is gone.
  if [ -n "$out" ]; then rm -f "$out/ssh-key" "$out/rdp-password.txt"; fi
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
  case "$g" in rg-instar-windows-*) ;; *) echo "not deleting $g: not a session group" >&2; return 1 ;; esac
  if [ "$(az group show --name "$g" --query tags.purpose -o tsv)" != "$tag" ]; then
    echo "not deleting $g: it lacks the tag purpose=$tag" >&2
    return 1
  fi
  say "deleting resource group $g (the VM, its disk, network interface, public IP and network)"
  az group delete --name "$g" --yes -o none || return 1
  [ "$(az group exists --name "$g" -o tsv)" = false ]
}

for tool in az ssh scp ssh-keygen curl tar dotnet git awk openssl; do
  command -v "$tool" > /dev/null || fail "$tool is not installed"
done
# The packing needs the SDK global.json selects: found before anything is asked or created. Not for --cleanup, which
# must always be able to delete a session left behind.
[ "$cleanup" = 1 ] || (cd "$root" && dotnet --version > /dev/null 2>&1) ||
  fail "dotnet ($(command -v dotnet)) can't find the SDK $root/global.json selects: $(cd "$root" && dotnet --version 2>&1 | grep -m1 'Requested SDK' || true)"
az account show -o none 2> /dev/null || fail "the Azure CLI isn't signed in: run az login"
subscription="$(az account show --query name -o tsv)"
leftover="$(az group list --tag "purpose=$tag" --query '[].name' -o tsv)"
# Windows 11 only where the dev/test benefit applies: a Visual Studio subscriber's credit offer (quota MSDN_*) or
# Pay-As-You-Go Dev/Test (MSDNDevTest_*). Other offers, Enterprise Dev/Test among them, aren't recognised here.
quota_id=""
if [ "$cleanup" = 0 ] && [ "$server" = 0 ]; then
  quota_id="$(az rest --method get --url "https://management.azure.com/subscriptions/$(az account show --query id -o tsv)?api-version=2022-12-01" \
    --query subscriptionPolicies.quotaId -o tsv)"
  case "$quota_id" in
    MSDN_* | MSDNDevTest_*) licence="$licence (subscription quota $quota_id)" ;;
    *) fail "subscription '$subscription' (quota ${quota_id:-unknown}) isn't a Visual Studio dev/test offer, which Windows 11 needs here: pass --windows-server" ;;
  esac
fi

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

[ -z "$leftover" ] || fail "an earlier session's resource group is left over ($(echo "$leftover" | tr '\n' ' ')): run scripts/vm-run-windows.sh --cleanup"

case "$sdks" in *[!0-9a-z.\ -]* | "") fail "INSTAR_VM_SDKS: expected SDK versions separated by spaces, got '$sdks'" ;; esac

# Each run, checked before anything is created. They go into the VM's settings file, so only plain characters.
for spec in ${specs[@]+"${specs[@]}"}; do
  case "$spec" in tests | benchmark) continue ;; esac
  case "$spec" in
    *[!a-zA-Z0-9.:/,%-]* | :* | /* | %* | *:*:* | */*/* | *%*%* | */*:* | *%*/* | *%*:* | *: | */ | *% | *,*/* | *,*:*)
      fail "not a run: '$spec' (expected tests, benchmark or <name>[:<sdk>][/<n>[,<class>...]][%<processes>])" ;;
  esac
  rest="${spec%%\%*}"
  processes=""
  case "$spec" in *%*) processes="${spec##*%}" ;; esac
  case "$processes" in "" ) ;; *[!0-9]* | 0*) fail "$spec: %<processes> must be a whole number from 1" ;; esac
  per_class=""
  case "$rest" in */*) per_class="${rest#*/}"; rest="${rest%/*}" ;; esac
  classes=""
  case "$per_class" in *,*) classes="${per_class#*,}"; per_class="${per_class%%,*}" ;; esac
  case "$rest" in *,*) fail "$spec: sampled classes follow a per-class sample size (<name>/<n>,<class>)" ;; esac
  case ",$classes," in *,,*) [ -z "$classes" ] || fail "$spec: an empty class in the list" ;; esac
  if [ -n "$classes" ] && [ -z "$per_class" ]; then fail "$spec: sampled classes need a per-class sample size"; fi
  if [ -n "$per_class" ]; then
    case "$per_class" in *[!0-9]* | 0*) fail "$spec: the per-class sample must be a whole number from 1" ;; esac
  fi
  for class in ${classes//,/ }; do
    case "$class" in warm | warmWide | fresh) ;; *) fail "$spec: a sampled class must be warm, warmWide or fresh" ;; esac
  done
  name="${rest%%:*}"
  sdk=""
  if [ "$rest" != "$name" ]; then sdk="${rest#*:}"; fi
  [ -f "$root/acceptance/$name/repo.json" ] || fail "no acceptance/$name/repo.json"
  if [ -n "$sdk" ]; then
    case " $sdks " in *" $sdk "*) ;; *) fail "$spec: SDK $sdk isn't one the VM gets ($sdks; see INSTAR_VM_SDKS)" ;; esac
  fi
done

say "checking $size and $os_name in $location (subscription '$subscription')"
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
# The newest version of exactly this image (`az vm image list --sku` matches by prefix: win11-25h2-ent would also take
# win11-25h2-entn, the N edition), so the plan names what will run.
version="$(az vm image show --location "$location" --urn "$image_publisher:$image_offer:$image_sku:latest" \
  --query name -o tsv 2> /dev/null)" || version=""
[ -n "$version" ] || fail "no $image_publisher:$image_offer:$image_sku image in $location"
image="$image_publisher:$image_offer:$image_sku:$version"
# The v6 sizes take NVMe disks only: the image must support them, or the VM fails after its group exists.
controllers="$(az vm image show --location "$location" --urn "$image" \
  --query "features[?name=='DiskControllerTypes'].value | [0]" -o tsv)"
case "$controllers" in *NVMe*) ;; *) fail "$image doesn't support NVMe disks (it gives: ${controllers:-none}), which $size needs" ;; esac
echo "   image: $image"

backstop=$((hours + 1))
cost() { awk -v h="$1" -v p="$price" 'BEGIN { printf "%.2f", h * p }'; }
stamp="$(date -u +%Y%m%d-%H%M%S)"
new_group="rg-instar-windows-$stamp"
if [ "$interactive" = 1 ]; then
  what="interactive: the tools installed, then RDP and SSH from this machine until Enter or $hours h"
else
  what="${specs[*]} (SDKs installed: $sdks)"
fi
cat << EOF

About to create, in subscription '$subscription':
  resource group  $new_group ($location), deleted at the end of this session
  VM              $vm: $size ($vcpus vCPUs), $os_name, Trusted Launch, 127 GiB OS disk
  licence         $licence
  session         $what
  expected        about $hours h: about \$$(cost "$hours") at \$$price an hour, plus about \$0.03 an hour for the disk and IP
  backstop        Azure auto-shutdown $backstop h after the VM is created (at most \$$(cost "$backstop"))

EOF
if [ "$plan" = 1 ]; then echo "Plan only: nothing created."; finished=1; status=0; exit 0; fi
ask "Create it?" || { echo "Nothing created."; finished=1; status=2; exit 2; }

if [ -z "$out" ]; then out="$root/.vm-runs/windows-$stamp"; fi
mkdir -p "$out"
out="$(cd "$out" && pwd)"

say "packing Instar, and archiving the repository's tracked files"
dotnet pack "$root/Instar.slnx" -c Release -o "$work/feed" -nologo -v q
ls "$work/feed"/Instar.[0-9]*.nupkg > /dev/null 2>&1 || fail "no Instar package in $work/feed"
export COPYFILE_DISABLE=1
tar -C "$work" -czf "$work/feed.tgz" feed
# As they are in the working tree, so a change not yet committed is tested too; nothing untracked or ignored.
(cd "$root" && git ls-files -z | tar --null -T - -czf "$work/src.tgz")

{
  echo "sdks=$sdks"
  if [ "$interactive" = 1 ]; then echo "setup-only"; fi
  for spec in ${specs[@]+"${specs[@]}"}; do echo "run=$spec"; done
} > "$work/session.txt"

ssh-keygen -t ed25519 -N "" -C "$tag" -f "$work/key" -q
# Azure's rules: 12 to 123 characters, three of lower case, upper case, digits and symbols. From openssl, not a
# pipe that `head` cuts short: under pipefail, the writer's SIGPIPE would end the script here.
password="$(openssl rand -base64 48)"
password="${password//[!A-Za-z0-9]/}"
password="${password:0:24}-Aa1"
[ ${#password} -eq 28 ] || fail "couldn't make the administrator's password"
# Given to az from a file (its @<file> form), so it isn't on a command line other processes can read.
(umask 077 && printf '%s' "$password" > "$work/password")
my_ip="$(curl -fsS --max-time 20 https://api.ipify.org)" || fail "couldn't look up this machine's public IP"
case "$my_ip" in *[!0-9.]* | "") fail "unexpected public IP: '$my_ip'" ;; esac

say "creating resource group $new_group"
group="$new_group"
az group create --name "$group" --location "$location" --tags "purpose=$tag" "created=$stamp" -o none

say "creating VM $vm ($size, $os_name)"
az vm create --resource-group "$group" --name "$vm" --location "$location" --image "$image" --size "$size" \
  --security-type TrustedLaunch --enable-secure-boot true --enable-vtpm true --disk-controller-type NVMe \
  --admin-username "$user" --admin-password @"$work/password" \
  --public-ip-sku Standard --nsg "$vm-nsg" --nsg-rule NONE --tags "purpose=$tag" --only-show-errors -o none
az network nsg rule create --resource-group "$group" --nsg-name "$vm-nsg" --name ssh-from-here --priority 1000 \
  --direction Inbound --access Allow --protocol Tcp --source-address-prefixes "$my_ip/32" \
  --destination-port-ranges 22 -o none
if [ "$interactive" = 1 ]; then
  az network nsg rule create --resource-group "$group" --nsg-name "$vm-nsg" --name rdp-from-here --priority 1010 \
    --direction Inbound --access Allow --protocol Tcp --source-address-prefixes "$my_ip/32" \
    --destination-port-ranges 3389 -o none
fi
# Set from now, once the VM exists. Azure takes a daily UTC time (hhmm): rounded up to the next 5 minutes.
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

say "turning on OpenSSH Server, with this session's key (run-command; Windows 11 adds the feature first)"
cat > "$work/setup.ps1" << EOF
\$ErrorActionPreference = 'Stop'
\$ProgressPreference = 'SilentlyContinue'
# Long paths, for the clones and Instar's work folders below them (new processes take it).
Set-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\FileSystem' -Name LongPathsEnabled -Value 1 -Type DWord
if (-not (Get-Service sshd -ErrorAction SilentlyContinue)) {
  Add-WindowsCapability -Online -Name 'OpenSSH.Server~~~~0.0.1.0' | Out-Null
}
Set-Service sshd -StartupType Automatic
Start-Service sshd
New-Item -Path 'HKLM:\SOFTWARE\OpenSSH' -Force | Out-Null
New-ItemProperty -Path 'HKLM:\SOFTWARE\OpenSSH' -Name DefaultShell -PropertyType String -Force \`
  -Value 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe' | Out-Null
# The administrator's keys: only Administrators and SYSTEM may read the file, or sshd ignores it.
\$keys = 'C:\ProgramData\ssh\administrators_authorized_keys'
Set-Content -Path \$keys -Value '$(cat "$work/key.pub")' -Encoding ASCII
icacls \$keys /inheritance:r /grant '*S-1-5-32-544:F' /grant '*S-1-5-18:F' | Out-Null
# Port 22 from this machine's IP only, on every network profile: the rule Windows 11 makes with the feature can be
# Private only, or limited to the local subnet, and an Azure VM's network is Public. So it's made afresh. The same
# limit as Azure's network rule, as a second layer: Azure passes the client's address through to the VM.
Get-NetFirewallRule -Name 'OpenSSH-Server-In-TCP' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
New-NetFirewallRule -Name 'OpenSSH-Server-In-TCP' -DisplayName 'OpenSSH Server (sshd)' -Enabled True \`
  -Profile Any -Direction Inbound -Protocol TCP -LocalPort 22 -RemoteAddress '$my_ip' -Action Allow | Out-Null
# Remote Desktop's own rules (the group by its resource name, the same in every language), for --interactive: this
# machine's IP only, too.
Get-NetFirewallRule -Group '@FirewallAPI.dll,-28752' -ErrorAction SilentlyContinue | Set-NetFirewallRule -RemoteAddress '$my_ip'
Restart-Service sshd
New-Item -ItemType Directory -Force -Path 'C:\instar\src' | Out-Null
'instar-setup-ok'
EOF
setup_out="$(az vm run-command invoke --resource-group "$group" --name "$vm" --command-id RunPowerShellScript \
  --scripts @"$work/setup.ps1" --query 'value[].message' -o tsv)" || fail "the setup run-command failed"
case "$setup_out" in *instar-setup-ok*) ;; *) echo "$setup_out" >&2; fail "OpenSSH Server wasn't set up" ;; esac

ssh_options=(-i "$work/key" -o IdentitiesOnly=yes -o BatchMode=yes -o StrictHostKeyChecking=accept-new
  -o "UserKnownHostsFile=$work/known_hosts" -o ConnectTimeout=15 -o ServerAliveInterval=30 -o LogLevel=ERROR)
# PowerShell commands, as the VM's sshd runs them: built here on purpose, from values checked above.
# shellcheck disable=SC2029
remote() { ssh "${ssh_options[@]}" "$user@$host" "$@" | tr -d '\r'; }
to_vm() { scp -q "${ssh_options[@]}" "$1" "$user@$host:$2"; }
from_vm() { scp -q "${ssh_options[@]}" "$user@$host:$1" "$2"; }

say "waiting for SSH"
for attempt in $(seq 1 40); do
  if remote 'exit 0' 2> "$work/ssh-error.txt"; then break; fi
  if [ "$attempt" -eq 40 ]; then
    echo "   the last attempt: $(tr '\n' ' ' < "$work/ssh-error.txt")" >&2
    # What the VM itself says, through run-command, before the group is deleted.
    cat > "$work/diagnose.ps1" << 'DIAGNOSE'
Get-Service sshd | Format-List Name, Status, StartType
Get-NetConnectionProfile | Format-List Name, NetworkCategory
Get-NetFirewallRule -Name 'OpenSSH*' -ErrorAction SilentlyContinue | Format-List Name, Enabled, Profile, Action, Direction
Get-NetTCPConnection -LocalPort 22 -State Listen -ErrorAction SilentlyContinue | Format-List LocalAddress, LocalPort
Get-Content 'C:\ProgramData\ssh\administrators_authorized_keys' -ErrorAction SilentlyContinue | ForEach-Object { $_.Substring(0, [Math]::Min(40, $_.Length)) + '...' }
icacls 'C:\ProgramData\ssh\administrators_authorized_keys'
Get-WinEvent -LogName 'OpenSSH/Operational' -MaxEvents 10 -ErrorAction SilentlyContinue | Format-List TimeCreated, Message
DIAGNOSE
    echo "   the VM's view (run-command):" >&2
    az vm run-command invoke --resource-group "$group" --name "$vm" --command-id RunPowerShellScript \
      --scripts @"$work/diagnose.ps1" --query 'value[].message' -o tsv 2>&1 | sed 's/^/     /' >&2 || true
    fail "no SSH after 10 minutes"
  fi
  sleep 15
done

say "copying the packed tool, the repository's files, the settings and the session script"
# Drive paths as Windows' sftp-server takes them, /C:/...: scp runs over SFTP by default.
to_vm "$work/feed.tgz" /C:/instar/feed.tgz
to_vm "$work/src.tgz" /C:/instar/src.tgz
to_vm "$work/session.txt" /C:/instar/session.txt
remote 'tar -xzf C:\instar\feed.tgz -C C:\instar; if ($LASTEXITCODE) { exit 1 }; tar -xzf C:\instar\src.tgz -C C:\instar\src; if ($LASTEXITCODE) { exit 1 }' ||
  fail "couldn't unpack the files on the VM"

say "starting the session on the VM"
# Through WMI, so the session isn't in sshd's job and outlives the connection; its log is followed below.
cat > "$work/start.ps1" << 'EOF'
$r = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{
  CommandLine = 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\instar\src\scripts\vm-session-windows.ps1'
  CurrentDirectory = 'C:\instar'
}
if ($r.ReturnValue -ne 0) { throw "Win32_Process.Create returned $($r.ReturnValue)" }
EOF
to_vm "$work/start.ps1" /C:/instar/start.ps1
remote 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\instar\start.ps1' || fail "the session didn't start on the VM"

# The log is copied back as it grows, and replaced by the VM's own copy with the results.
log="$out/session.log"
: > "$log"
offset=0
# Ten minutes before the VM shuts itself down: the results of the runs that have ended are still copied back.
deadline=$((shutdown_epoch - 600))
failures=0
session=""
while :; do
  sleep 30
  if from_vm /C:/instar/session.log "$work/remote.log" 2> /dev/null; then
    failures=0
    size_now="$(wc -c < "$work/remote.log" | tr -d ' ')"
    if [ "$size_now" -gt "$offset" ]; then
      tail -c +$((offset + 1)) "$work/remote.log" | tee -a "$log"
      offset="$size_now"
    fi
    session="$(remote 'if (Test-Path C:\instar\session.done) { Get-Content C:\instar\session.done }' 2> /dev/null || true)"
    session="${session//[!0-9]/}"
    if [ -n "$session" ]; then echo; break; fi
  else
    # Before its first line the log doesn't exist yet; after that, a failure means the VM can't be reached.
    failures=$((failures + 1))
    [ "$failures" -lt 20 ] || { echo "ERROR: no log from the VM for 10 minutes" >&2; break; }
  fi
  if [ "$(date +%s)" -gt "$deadline" ]; then
    echo "ERROR: the session is about to reach the auto-shutdown time: copying the results of the runs that have ended" >&2
    break
  fi
done

if [ "$interactive" = 1 ]; then
  if [ "$session" != 0 ]; then fail "setting up the tools failed (the log is in $log)"; fi
  install -m 600 "$work/key" "$out/ssh-key"
  (umask 077 && printf '%s\n' "$password" > "$out/rdp-password.txt")
  cat << EOF

The VM is ready: SDKs ($sdks), Git for Windows and Instar installed; the repository's files in C:\\instar\\src.
  SSH  ssh -i $out/ssh-key -o IdentitiesOnly=yes -o UserKnownHostsFile=$work/known_hosts $user@$host
  RDP  $host:3389, user $user, password in $out/rdp-password.txt
Both from this machine's IP only. The key and password are deleted with the VM.

EOF
  wait_for=$((deadline - $(date +%s)))
  if [ "$wait_for" -gt 0 ]; then
    read -r -t "$wait_for" -p "Press Enter to delete the VM (it's deleted at $(date -r "$deadline" +%H:%M 2> /dev/null || date -d "@$deadline" +%H:%M) otherwise) " _ || echo
  fi
  status=0
  finished=1
  exit 0
fi

say "copying the results to $out"
if remote 'tar -czf C:\instar\results.tgz -C C:\instar results session.log; if ($LASTEXITCODE) { exit 1 }' &&
  from_vm /C:/instar/results.tgz "$work/results.tgz" && tar -xzf "$work/results.tgz" -C "$out"; then
  if [ -f "$out/results/summary.tsv" ]; then
    echo
    column -t -s $'\t' < "$out/results/summary.tsv" 2> /dev/null || cat "$out/results/summary.tsv"
    for comparison in "$out"/results/*/comparison.md "$out"/results/*/reference.md; do
      [ -f "$comparison" ] || continue
      echo "$(basename "$(dirname "$comparison")"): $(grep -m1 '^- \*\*Result:\*\*' "$comparison" | sed 's/.*\*\* //')"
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
