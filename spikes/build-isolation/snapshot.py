"""Snapshot or compare a whole tree, skipping .git and .instar: every folder, and every file's size and modification
time. Used to prove that Instar's steps changed nothing in the user's repository outside its own folder.

  python3 snapshot.py save <root> <file>
  python3 snapshot.py compare <root> <file>    # prints what changed; exit 1 if anything did
"""
import json, os, sys

SKIP = (".git", ".instar")


def scan(root):
    entries = {}
    for dirpath, dirnames, filenames in os.walk(root):
        dirnames[:] = [d for d in dirnames if d not in SKIP]
        rel = os.path.relpath(dirpath, root)
        for d in dirnames:
            entries[os.path.join(rel, d) + os.sep] = "dir"
        for f in filenames:
            try:
                st = os.lstat(os.path.join(dirpath, f))
            except FileNotFoundError:  # deleted while we walked: it isn't there any more
                continue
            entries[os.path.join(rel, f)] = [st.st_size, st.st_mtime_ns]
    return entries


mode, root, path = sys.argv[1:4]
if mode == "save":
    json.dump(scan(root), open(path, "w"))
    sys.exit(0)
before, after = json.load(open(path)), scan(root)
added = sorted(set(after) - set(before))
removed = sorted(set(before) - set(after))
changed = sorted(e for e in set(before) & set(after) if before[e] != after[e])
print(f"{len(before)} entries before; added {len(added)}, removed {len(removed)}, changed {len(changed)}")
for label, items in (("added", added), ("removed", removed), ("changed", changed)):
    for e in items[:5]:
        print(f"  {label}: {e}")
sys.exit(1 if added or removed or changed else 0)
