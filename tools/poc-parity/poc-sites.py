"""Writes PoC 2's sites (from its manifest.json and sites.json) in PocParity's form, one line per site, in id order:
id, marker, project, file, kind, enclosing binding, generic flag, and the mutants.

Usage: python3 poc-sites.py <PoC output dir> <out.tsv>
"""
import json
import sys
from collections import defaultdict

out_dir, out = sys.argv[1], sys.argv[2]
manifest = json.load(open(f"{out_dir}/manifest.json"))
sites = json.load(open(f"{out_dir}/sites.json"))
by_site = defaultdict(list)
for m in manifest:
    by_site[m["site"]].append(m)

# PoC 2 named the union-case sites by type; Instar has one kind for both.
kinds = {"option": "union", "result": "union"}
lines = []
for s in sorted(sites, key=lambda s: s["site"]):
    mutants = " | ".join(
        f'{m["line"]}:{m["column"]}-{m["endLine"]}:{m["endColumn"]} {m["mutator"]} {m["replacement"]} <- {m["original"]}'
        for m in sorted(by_site[s["site"]], key=lambda m: m["id"]))
    generic = "True" if s["generic"] else "False"
    lines.append(f'{s["site"]}\t{s["marker"]}\t{s["project"]}\t{s["file"]}\t{kinds.get(s["kind"], s["kind"])}\t{s["enclosing"]}\t{generic}\t{mutants}')
open(out, "w").write("".join(line + "\n" for line in lines))
