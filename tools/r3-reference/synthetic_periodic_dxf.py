#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
R3 P-C (docs/design/R3-DWG-PLAN.md par. 12.16b): SINTETSKI DXF-ovi U0-U5 izvedeni TEKSTUALNOM izmjenom
S2_rational.dxf (AutoCAD LT 2013, AC1027). Nisu crtezi iz CAD-a; sluze samo za testove povezivanja/odbijanja.
Izlaz: tests/Inostvor.Import.Common.Tests/Synthetic/R3/ (izvan tests/TestData, pa izvan R0 manifesta).

  U0  samo otvoreni spline O (sloj Layer1, stupanj 3, neracionalan, 70=8)          -> referenca za U1-U5
  U1  periodicni P (1BE, sloj 0) + O                                                -> oba uvezena
  U2  P BEZ koda 5 + O                                                              -> P odbijen (P6' + P7'b), O uvezen
  U3  P BEZ koda 5 + O2 (isti stupanj 3 i sloj 0 kao P, vlastiti handle)            -> P odbijen, O2 uvezen (povezan, P2)
  U4  P s 70 bez bita 1 (periodican bez zatvoren) + O                               -> P odbijen (V-DXF), O uvezen
  U5  P dvaput s istim handleom 1BE (druga kopija na Layer1) + O                     -> obje kopije P odbijene, O uvezen

Uporaba: python3 tools/r3-reference/synthetic_periodic_dxf.py "tests/TestData/ByVendor/dwg dopuna/S2_rational.dxf" tests/Inostvor.Import.Common.Tests/Synthetic/R3
"""
import hashlib
import sys
from pathlib import Path


def pairs_of(lines, start, end):
    return [(lines[i], lines[i + 1]) for i in range(start, end, 2)]


def main(src: Path, out: Path):
    lines = src.read_text(encoding="latin-1").split("\n")
    lines = [l.rstrip("\r") for l in lines]
    s = next(i for i in range(0, len(lines) - 1, 2) if lines[i].strip() == "0" and lines[i + 1].strip() == "SPLINE")
    e = s + 2
    while lines[e].strip() != "0":
        e += 2
    periodic = pairs_of(lines, s, e)

    def with_code(entity, code, value):
        return [(c, value if c.strip() == code else v) for c, v in entity]

    def without(entity, code):
        return [(c, v) for c, v in entity if c.strip() != code]

    # Otvoreni neracionalni spline iz istih tocaka/cvorova: 70=8 (planaran), bez tezina, drugi handle.
    def open_spline(handle, layer):
        o = with_code(periodic, "70", "     8")
        o = without(o, "41")
        o = with_code(o, "5", handle)
        return with_code(o, "8", layer)

    P = periodic
    O = open_spline("1CB", "Layer1")
    O2 = open_spline("1CC", "0")
    P_nohandle = without(P, "5")
    P_notclosed = with_code(P, "70", str(int(next(v for c, v in P if c.strip() == "70").strip()) & ~1).rjust(6))
    P_dup = with_code(P, "8", "Layer1")

    variants = {
        "U0_open_only": [O],
        "U1_periodic_and_open": [P, O],
        "U2_periodic_no_handle_and_open": [P_nohandle, O],
        "U3_periodic_no_handle_and_open_same_layer_degree": [P_nohandle, O2],
        "U4_periodic_not_closed_and_open": [P_notclosed, O],
        "U5_duplicate_handle_and_open": [P, P_dup, O],
    }
    out.mkdir(parents=True, exist_ok=True)
    hseed = next(i for i in range(len(lines)) if lines[i].strip() == "$HANDSEED")
    for name, entities in variants.items():
        body = [x for ent in entities for pair in ent for x in pair]
        new = lines[:s] + body + lines[e:]
        new[hseed + 2] = "1D0"
        text = "\r\n".join(new)
        path = out / f"{name}.dxf"
        path.write_bytes(text.encode("latin-1"))
        print(f"{path.name}  {hashlib.sha256(path.read_bytes()).hexdigest().upper()}")
    print("izvor:", src.name, hashlib.sha256(src.read_bytes()).hexdigest().upper())


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("Uporaba: synthetic_periodic_dxf.py <S2_rational.dxf> <izlazna mapa>")
    main(Path(sys.argv[1]), Path(sys.argv[2]))
