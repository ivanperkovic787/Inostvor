#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
R3 P-B (docs/design/R3-DWG-PLAN.md par. 12.14b): strukturna usporedba dvaju periodic-refs.json.
Sva polja iz STAROG JSON-a moraju postojati u NOVOM s ISTOM vrijednoscu (dubinski, tocna jednakost brojeva);
novo polje `samples.<uzorak>.knotPoints` i `parameters.knotDeltaRelative` su dopusteni dodaci. Izlaz 0 = 0 razlika.

Uporaba:
  git show 7f7f9a5:tests/TestData/References/R3/periodic-refs.json > stari.json
  python3 tools/r3-reference/compare_refs.py stari.json tests/TestData/References/R3/periodic-refs.json
"""
import json
import sys

ALLOWED_NEW = {("parameters", "knotDeltaRelative")}


def walk(old, new, path, diffs):
    if isinstance(old, dict):
        if not isinstance(new, dict):
            diffs.append(f"{'/'.join(path)}: tip se razlikuje")
            return
        for k, v in old.items():
            if k not in new:
                diffs.append(f"{'/'.join(path + [k])}: nedostaje u novom")
            else:
                walk(v, new[k], path + [k], diffs)
        for k in new:
            if k not in old:
                allowed = (len(path) == 2 and path[0] == "samples" and k == "knotPoints") or (tuple(path + [k]) in ALLOWED_NEW)
                if not allowed:
                    diffs.append(f"{'/'.join(path + [k])}: neocekivano novo polje")
    elif isinstance(old, list):
        if not isinstance(new, list) or len(old) != len(new):
            diffs.append(f"{'/'.join(path)}: duljina ili tip liste se razlikuje")
            return
        for i, (a, b) in enumerate(zip(old, new)):
            walk(a, b, path + [str(i)], diffs)
    else:
        if type(old) is not type(new) or old != new:
            diffs.append(f"{'/'.join(path)}: {old!r} != {new!r}")


def main(old_path, new_path):
    with open(old_path, encoding="utf-8-sig") as f:
        old = json.load(f)
    with open(new_path, encoding="utf-8-sig") as f:
        new = json.load(f)
    diffs = []
    walk(old, new, [], diffs)
    for d in diffs[:50]:
        print("RAZLIKA", d)
    added = sum(len(s.get("knotPoints", [])) for s in new.get("samples", {}).values())
    print(f"razlika u postojecim poljima: {len(diffs)}; dodano knotPoints tocaka: {added}")
    return 0 if not diffs else 1


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("Uporaba: compare_refs.py <stari.json> <novi.json>")
    raise SystemExit(main(sys.argv[1], sys.argv[2]))
