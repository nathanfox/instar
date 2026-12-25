#!/usr/bin/env bash
# Scans what going public would publish (M5 T1): every file in a revision's tree, and every commit's identities,
# message, diff and file names in a range, for machine paths, secrets and tokens, cloud account details, addresses and
# hosts, emails and handles, and private wording. It finds candidates; a person classifies them. It also lists, to read
# through, the commits' time zones and every absolute path's root, URL host and GitHub repository named. For each check
# it prints:
#   - the tree's matches, as "tree <file>:<line>";
#   - the commits that carry matches, as "<commit> <file>: <n> lines", whether or not the tree still has the text (a fix
#     in a new commit leaves the old commits as they are), the file "(message)" being the commit's message;
#   - the history's matching lines whose text isn't in the tree, each distinct text once.
# Usage: scripts/history-scan.sh [--terms <file>] [--out <dir>] [<range>]
#   <range>   commits to scan, as git log takes it (default main); the tree scanned is the range's tip, so a range
#             like <scanned-tip>..main scans only the commits since a previous scan, and the tree in full
#   --terms   a file of extra case-insensitive extended regexes, one per line (names, places, anything private);
#             kept outside the repository, so the terms themselves are never committed. Case is ignored for A to Z
#             only: give other letters in both cases, as (ü|Ü)
#   --out     where to keep the annotated log and the per-check results (default: a temporary folder, printed)
# Exit 0 when the scan ran, whatever it found; 2 on a usage error, a pattern grep can't read included.
set -euo pipefail
# Bytes, not characters: under a UTF-8 locale grep skips lines that aren't valid UTF-8, and sed stops on them.
export LC_ALL=C

terms=""
out=""
range="main"
while [ $# -gt 0 ]; do
  case "$1" in
    --terms) terms=${2:?--terms needs a file}; shift 2 ;;
    --out) out=${2:?--out needs a folder}; shift 2 ;;
    -h|--help) sed -n '2,18p' "$0"; exit 0 ;;
    -*) echo "unknown option: $1" >&2; exit 2 ;;
    *) range=$1; shift ;;
  esac
done
if [ -n "$terms" ] && [ ! -r "$terms" ]; then
  echo "cannot read terms file: $terms" >&2
  exit 2
fi
tip=${range##*..}
git rev-parse --verify --quiet "$tip^{commit}" >/dev/null || { echo "not a commit: $tip" >&2; exit 2; }
out=${out:-$(mktemp -d)}
mkdir -p "$out"
# From the repository's top folder, as git grep and git ls-tree see only the folder they're run in. The terms file and
# the output folder are made absolute first.
out=$(cd "$out" && pwd)
if [ -n "$terms" ]; then terms=$(cd "$(dirname "$terms")" && pwd)/$(basename "$terms"); fi
cd "$(git rev-parse --show-toplevel)"

# Both passes write "<where>\t<where>\t<text>". The history: "<short commit>\t<file>\t<text>", one line per added diff
# line or message line, and the author's and committer's names and emails as the file "(identity)". Removed and context
# lines aren't kept: each was added by an earlier commit, in the range or before it (and then in the tree, or scanned
# by an earlier run). A diff's header runs from "diff --git" to its first hunk; the file is its "+++ b/" line's. The
# options keep the user's git configuration (prefixes, textconv, quoting, the root commit's diff) out of it.
git -c log.showRoot=true -c core.quotePath=false log -p --no-color --no-ext-diff --no-textconv \
  --src-prefix=a/ --dst-prefix=b/ \
  --format='@@history-scan commit %h%n@@history-scan identity author %an <%ae>, committer %cn <%ce>%n%B@@history-scan end' \
  "$range" | awk '
  /^@@history-scan commit / { commit = $3; next }
  /^@@history-scan identity / { print commit "\t(identity)\t" substr($0, 25); inmsg = 1; next }
  inmsg && $0 == "@@history-scan end" { inmsg = 0; next }
  inmsg { print commit "\t(message)\t" $0; next }
  /^diff --git / { inhdr = 1; file = "?"; next }
  inhdr && /^\+\+\+ b\// { file = substr($0, 7); sub(/\t$/, "", file); next }
  inhdr && /^@@ / { inhdr = 0; next }
  inhdr { next }
  /^\+/ { print commit "\t" file "\t" substr($0, 2) }
' >"$out/history.tsv"
# Every path a commit touched, as the file "(path)", so the checks read file names too.
git -c log.showRoot=true -c core.quotePath=false log --name-only --no-renames --format='@@history-scan commit %h' "$range" |
  awk '/^@@history-scan commit / { commit = $3; next } NF { print commit "\t(path)\t" $0 }' >>"$out/history.tsv"
# The tree: "tree\t<file>:<line>\t<text>", and "tree\t(path)\t<file>" for each file.
git -c color.grep=false -c core.quotePath=false grep --no-color -nI -e '' "$tip" | awk -v n=$((${#tip} + 1)) '{
  s = substr($0, n + 1); i = index(s, ":"); j = index(substr(s, i + 1), ":")
  print "tree\t" substr(s, 1, i + j - 1) "\t" substr(s, i + j + 1)
}' >"$out/tree.tsv"
git -c core.quotePath=false ls-tree -r --name-only "$tip" | awk '{ print "tree\t(path)\t" $0 }' >>"$out/tree.tsv"

commits=$(git rev-list --count "$range")
files=$(git ls-tree -r --name-only "$tip" | wc -l | tr -d ' ')
echo "Scanned $commits commits ($range) and $files files in $tip's tree; results in $out"
if [ "$(git rev-list --merges --count "$range")" -gt 0 ]; then
  echo "Note: the range has merge commits, whose own changes (conflict resolutions) aren't scanned."
fi

# Binary files aren't read by either pass: listed, to check by hand.
git -c log.showRoot=true -c core.quotePath=false log --numstat --no-renames --no-textconv --no-ext-diff --format='%h' "$range" |
  awk -F'\t' 'NF == 1 { c = $1 } $1 == "-" && $2 == "-" { print c " " $3 }' >"$out/binary"
echo
echo "== binary files, not scanned: $(wc -l <"$out/binary" | tr -d ' ')"
head -n 60 "$out/binary"

# Each commit's author and committer times are published with their time zones.
echo
echo "== the commits' time zones (author and committer)"
git log --format='%ad%n%cd' --date=format:'%z' "$range" | sort | uniq -c

# matching <grep flags> <regex> <file>: the numbers of the lines whose text matches. grep's status 2 (a pattern it
# can't read) stops the scan, so it can't pass for "nothing found".
matching() {
  local rc=0
  cut -f3- "$3" | grep -a -n $1 -e "$2" | cut -d: -f1 || rc=$?
  [ "$rc" -le 1 ] || { echo "grep can't read the pattern: $2" >&2; exit 2; }
}
# lines <numbers file> <file>: those lines of the file. (FILENAME, not NR == FNR, tells the files apart, as the first
# may be empty.)
lines() { awk 'FILENAME == ARGV[1] { keep[$1] = 1; next } FNR in keep' "$1" "$2"; }

# check <name> <grep flags> <regex> [<generic>]: as the header says. <generic>, an extended regex, names matches known
# to be generic: a line is dropped only if, with those taken out of its text, the regex no longer matches it.
check() {
  local name=$1 flags=$2 regex=$3 generic=${4:-}
  local base f
  base=$out/$(tr -c 'A-Za-z0-9\n' '-' <<<"$name")
  for f in tree history; do
    matching "$flags" "$regex" "$out/$f.tsv" >"$base.$f.n"
    lines "$base.$f.n" "$out/$f.tsv" >"$base.$f"
    if [ -n "$generic" ]; then
      sed -E "s"$'\002'"$generic"$'\002'$'\002'"g" "$base.$f" >"$base.$f.stripped"
      matching "$flags" "$regex" "$base.$f.stripped" >"$base.$f.n"
      lines "$base.$f.n" "$base.$f" >"$base.$f.kept"
      mv "$base.$f.kept" "$base.$f"
      rm -f "$base.$f.stripped"
    fi
    rm -f "$base.$f.n"
  done
  # The commits carrying matches, and the history's distinct texts that the tree doesn't have.
  awk -F'\t' '{ n[$1 " " $2]++ } END { for (k in n) print k ": " n[k] " lines" }' "$base.history" | sort >"$base.commits"
  cut -f3- "$base.tree" | sort -u >"$base.tree-text"
  awk 'FILENAME == ARGV[1] { seen[$0] = 1; next }
       { i = index($0, "\t"); r = substr($0, i + 1); j = index(r, "\t"); t = substr(r, j + 1) }
       !(t in seen) && !(t in shown) { shown[t] = 1; print substr($0, 1, i - 1) " " substr(r, 1, j - 1) "\t" t }' \
    "$base.tree-text" "$base.history" >"$base.history-only"
  local nt nc nh
  nt=$(wc -l <"$base.tree" | tr -d ' ')
  nc=$(wc -l <"$base.commits" | tr -d ' ')
  nh=$(wc -l <"$base.history-only" | tr -d ' ')
  echo
  echo "== $name: $nt in the tree; in the history, $nc commit and file pairs, $nh distinct texts not in the tree"
  head -n 60 "$base.tree" | awk '{ sub(/\t/, " "); print }'
  [ "$nt" -le 60 ] || echo "   ... $((nt - 60)) more in $base.tree"
  head -n 60 "$base.commits"
  [ "$nc" -le 60 ] || echo "   ... $((nc - 60)) more in $base.commits"
  head -n 60 "$base.history-only"
  [ "$nh" -le 60 ] || echo "   ... $((nh - 60)) more in $base.history-only"
  return 0
}

# Machine paths. Home folders and temp folders anywhere, and Windows user folders. The generic homes of CI runners and
# VMs (runner, azureuser, vsts, instar) and of tests and examples (u, user) count as generic.
# Also as JSON escapes them (\/), URL-encoded (%2F) and in the dashed form tools make of a path (-Users-<name>-).
check "home folders" -E '(/|\\/|%2[Ff])(Users|home)(/|\\/|%2[Ff])[A-Za-z0-9._-]+|-(Users|home)-[A-Za-z0-9._]+-' \
  '(/|\\/|%2[Ff])(Users|home)(/|\\/|%2[Ff])(runner|azureuser|vsts|instar|u|user)([^A-Za-z0-9._-]|$)|-(Users|home)-(runner|azureuser|vsts|instar|u|user)-'
check "macOS temp folders" -E '/var/folders|/private/(var|tmp)'
check "Windows user folders" -iE '(^|[^A-Za-z])[a-z]:[\\/]+(Users|Documents and Settings)[\\/]'
check "home shorthand" -E '~/[A-Za-z0-9._-]+'
check "Claude Code session files" -E '\.claude/(projects|todos|shell-snapshots)|claude-[0-9]{3,}/'

# Secrets and tokens.
check "GitHub tokens" -E '(gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})'
check "NuGet API keys" -E 'oy2[a-z0-9]{40,}'
check "Anthropic, OpenAI and cloud keys" -E '(sk-ant-[A-Za-z0-9_-]{10,}|sk-[A-Za-z0-9]{32,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{35}|[A-Za-z0-9_~.-]{3}[0-9]Q~[A-Za-z0-9_~.-]{31,34}|xox[abprs]-[A-Za-z0-9-]{10,})'
check "private keys and SSH keys" -E '(-----BEGIN [A-Z ]*PRIVATE KEY|ssh-(rsa|ed25519|dss) AAAA|ecdsa-sha2-[a-z0-9]+ AAAA)'
check "JWTs and bearer tokens" -E '(eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}|[Bb]earer +[A-Za-z0-9._~+/-]{16,})'
check "assigned secrets" -iE '(password|passwd|pwd|secret|api[_-]?key|access[_-]?key|token|credential)[A-Za-z_]*["'"'"']?[[:space:]]*[:=][[:space:]]*["'"'"']?[^[:space:]"'"'"']{8,}'
# Keys in one case, which the opaque tokens below leave out: hex of 32, 40 or 64 digits in either case (40 is also a
# full commit hash, listed for reading through) and base32 of 52 (Azure DevOps' tokens).
check "hex and base32 keys" -E '(^|[^A-Za-z0-9])([a-z2-7]{52}|[0-9a-fA-F]{32}|[0-9a-fA-F]{40}|[0-9a-fA-F]{64})([^A-Za-z0-9]|$)'
check "connection strings and SAS" -iE '(AccountKey=|SharedAccessSignature|DefaultEndpointsProtocol=|[?&]sig=[A-Za-z0-9%]{10,}|(Server|Data Source)=[^;]+;|mongodb(\+srv)?://|postgres(ql)?://[^ ]*@)'

# Long opaque tokens, as a key or token is: 40 or more characters of the base64 or URL-safe alphabet (and ~), with
# upper case, lower case and digits all in it and no more than one / in 16 characters, so commit hashes, GUIDs, paths,
# words joined by - or _ and names ending in a number don't count. One line per distinct token, where it's first seen: the tree
# first, then the history. JSON's \u00XX escapes glued to a word are skipped, and so is the vendored report bundle
# (minified code).
awk '
  { i = index($0, "\t"); r = substr($0, i + 1); j = index(r, "\t")
    where = substr($0, 1, i - 1) " " substr(r, 1, j - 1); text = substr(r, j + 1) }
  where ~ /^[^ ]+ src\/Instar\.Report\/vendor\// { next }
  {
    gsub(/[^A-Za-z0-9+\/_=~-]/, " ", text)
    n = split(text, words, " ")
    for (k = 1; k <= n; k++) {
      w = words[k]
      if (length(w) < 40 || (w in seen)) continue
      if (w !~ /[0-9]/ || w !~ /[A-Z]/ || w !~ /[a-z]/) continue
      if (w ~ /^u00[0-9A-F][0-9A-F]/ || w ~ /^[A-Za-z]+[0-9]*$/) continue
      c = w
      if (gsub(/\//, "", c) * 16 > length(w)) continue
      seen[w] = 1
      print where "\t" substr(w, 1, 120)
    }
  }
' "$out/tree.tsv" "$out/history.tsv" >"$out/opaque-tokens"
echo
echo "== long opaque tokens: $(wc -l <"$out/opaque-tokens" | tr -d ' ') distinct"
head -n 60 "$out/opaque-tokens"

# summary <name> <extended regex> <generic> <sed script>: each distinct match, made shorter by the sed script, with its
# count, most frequent first, leaving out those matching <generic>. For reading through: unlike the checks, these name
# what's there, not what's suspected.
summary() {
  local name=$1 regex=$2 generic=$3 shorten=$4
  local base
  base=$out/$(tr -c 'A-Za-z0-9\n' '-' <<<"$name")
  cut -f3- "$out/tree.tsv" "$out/history.tsv" | { grep -aoE -e "$regex" || true; } | sed -E "$shorten" |
    { grep -avE -e "$generic" || true; } | sort | uniq -c | sort -rn >"$base"
  echo
  echo "== $name: $(wc -l <"$base" | tr -d ' ') distinct (the tree and the history)"
  head -n 100 "$base"
  [ "$(wc -l <"$base")" -le 100 ] || echo "   ... more in $base"
  return 0
}

# Every absolute path's first two parts, but for the neutral roots and the system's own folders.
# A root after slashes counts too (file:///Volumes/..., //server/share), and after a colon (host:/path, PATH lists),
# but not a URL's host after "://".
summary "absolute path roots" '((^|[^A-Za-z0-9._/:-]|file:)/+|:/)[A-Za-z0-9._-]+/[A-Za-z0-9._-]+' \
  '^/(work|bench|tmp|usr|dev|etc|bin|proc|opt/homebrew|home/runner|Users/runner)/' 's#^[^/]*/+#/#'
# Every URL's host, and every GitHub repository named.
summary "URL hosts" 'https?://[A-Za-z0-9.-]+(:[0-9]+)?' '^$' 's#^https?://##'
summary "GitHub repositories" 'github\.com/[A-Za-z0-9._-]+/[A-Za-z0-9._-]+' '^$' 's#^github\.com/##; s#\.git$##'

# Cloud account details.
check "GUIDs" -iE '[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}'
check "Azure subscriptions, tenants and resources" -iE '(/subscriptions/|tenant[ _-]?id|subscription[ _-]?id|--subscription|\.azurecr\.io|\.blob\.core\.windows\.net|\.vault\.azure\.net|\.cloudapp\.azure\.com|\.azurewebsites\.net)'
check "Azure resource names" -iE '(az (group|vm|aks|acr|storage|keyvault)[a-z ]* (create|show|delete|start)[^#]*(-n|--name|-g|--resource-group) +[A-Za-z0-9_-]+)'

# Addresses, hosts, emails and handles.
check "IPv4 addresses" -E '(^|[^0-9.])([0-9]{1,3}\.){3}[0-9]{1,3}([^0-9.]|\.([^0-9]|$)|$)'
check "IPv6 addresses" -iE '(^|[^0-9a-f:])(([0-9a-f]{1,4}:){4,7}[0-9a-f]{1,4}|([0-9a-f]{1,4}:){1,6}:[0-9a-f]{1,4}|::[0-9a-f]{1,4}:[0-9a-f]{1,4})'
check "host names" -iE '([A-Za-z0-9-]+\.(local|lan|internal|corp|home|intranet)([^A-Za-z0-9]|$)|macbook|mac-?mini|imac|-mbp([^A-Za-z]|$)|[A-Za-z0-9._-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*:)'
check "email addresses" -E '[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}'
check "handles" -E '(^|[[:space:](])@[A-Za-z0-9][A-Za-z0-9-]{1,38}([^A-Za-z0-9./-]|\.([^A-Za-z0-9]|$)|$)'

# Private wording.
check "private wording" -iE '(my company|my team|(^|[^A-Za-z])at work|work laptop|(^|[^A-Za-z])corporate|confidential|proprietary|internal only|do not share|(^|[^A-Za-z])NDA([^A-Za-z]|$)|intellectual property|non-?compete)'

if [ -n "$terms" ]; then
  while IFS= read -r term || [ -n "$term" ]; do
    # Without a CRLF file's \r or the spaces around it, so a term can't quietly match nothing.
    term=${term%$'\r'}
    term=${term#"${term%%[![:space:]]*}"}
    term=${term%"${term##*[![:space:]]}"}
    [ -z "$term" ] && continue
    case "$term" in \#*) continue ;; esac
    check "term: $term" -iE "$term"
  done <"$terms"
fi
