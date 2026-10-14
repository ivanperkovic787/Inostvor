#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
R3 P-B0 (docs/design/R3-DWG-PLAN.md par. 12.5): NEOVISNE referentne vrijednosti za periodicne SPLINE uzorke.

Samo za generiranje fiksnog JSON-a; NIJE runtime ni build ovisnost INOSTVOR-a. .NET testovi citaju samo izlazni JSON.

Ulaz: sirovi DXF (ne netDxf). Evaluator: ezdxf.math.BSpline (neovisna implementacija, racionalna preko tezina).
Za svaki uzorak:
  - sirovi podaci (stupanj, cvorovi, kontrolne tocke, tezine, kod 70) + provjera da ih ezdxf cita jednako kao
    izravno citanje DXF teksta (kodovi 71/72/73/40/41/10/20/30);
  - domena [K_p, K_m];
  - C(u) na N_POINTS jednoliko rasporedjenih u (ukljucujuci krajeve);
  - prva derivacija i jedinicna tangenta na pocetku i kraju domene (sav), bez pretpostavke o glatkoci;
  - povrsina (Green: 1/2 * integral (x y' - y x') du) i duljina (integral |C'| du): Gauss-Legendre GL_ORDER tocaka,
    GL_SUBDIV podintervala po svakom rasponu cvorova;
  - gabarit iz BBOX_SAMPLES jednoliko rasporedjenih u;
  - kontrola racionalnosti: max |C_racionalno(u) - C_bez_tezina(u)| na istoj mrezi;
  - AutoCAD LIST reference (rucno, vlasnik) i relativne razlike prema izracunu.

Uporaba (iz korijena repozitorija):
  python3 tools/r3-reference/periodic_refs.py "tests/TestData/ByVendor/dwg dopuna" tests/TestData/References/R3/periodic-refs.json
"""
import hashlib
import json
import math
import platform
import sys
from pathlib import Path

import ezdxf
import numpy as np
from ezdxf.math import BSpline

N_POINTS = 257
GL_ORDER = 20
GL_SUBDIV = 50
BBOX_SAMPLES = 262145
KNOT_DELTA_REL = 1e-6  # P-B (par. 12.14b): tocke t_k - d, t_k, t_k + d, d = KNOT_DELTA_REL * T

SAMPLES = ["S1_Closed", "S2_rational", "S3_periodic_deg2"]

# AutoCAD LT 2013 LIST (vlasnik, 2026-10-14) - na DWG crtezu istog uzorka.
LIST_REFERENCES = {
    "S1_Closed": {"area": 1837048.3859, "circumference": 4933.7743, "order": 4, "controlPoints": 6,
                  "properties": "Planar, Non-Rational, Periodic", "rangeStart": 0.0, "rangeEnd": 4711.4019},
    "S2_rational": {"area": 331.8825, "circumference": 68.2368, "order": 4, "controlPoints": 9,
                    "properties": "Planar, Rational, Periodic", "rangeStart": 0.0, "rangeEnd": 64.7136},
    "S3_periodic_deg2": {"area": 2803606.1516, "circumference": 6156.3287, "order": 3, "controlPoints": 7,
                         "properties": "Planar, Non-Rational, Periodic", "rangeStart": 0.0, "rangeEnd": 7.0},
}


def sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest().upper()


def raw_spline_text(path: Path):
    """Izravno citanje SPLINE kodova iz DXF teksta (neovisno o ezdxf-u) - za provjeru sirovih podataka."""
    lines = path.read_text(encoding="latin-1").splitlines()
    result = []
    i = 0
    while i + 1 < len(lines):
        if lines[i].strip() == "0" and lines[i + 1].strip() == "SPLINE":
            rec = {"handle": None, "flags": 0, "degree": 0, "knots": [], "weights": [], "coords": []}
            j = i + 2
            while j + 1 < len(lines) and lines[j].strip() != "0":
                code, val = lines[j].strip(), lines[j + 1].strip()
                if code == "5" and rec["handle"] is None:
                    rec["handle"] = val
                elif code == "70":
                    rec["flags"] = int(val)
                elif code == "71":
                    rec["degree"] = int(val)
                elif code == "40":
                    rec["knots"].append(float(val))
                elif code == "41":
                    rec["weights"].append(float(val))
                elif code in ("10", "20", "30"):
                    rec["coords"].append(float(val))
                j += 2
            pts = [rec["coords"][k:k + 3] for k in range(0, len(rec["coords"]), 3)]
            rec["points"] = pts
            del rec["coords"]
            result.append(rec)
            i = j
        else:
            i += 2
    return result


def gauss_integral(f, knots):
    xg, wg = np.polynomial.legendre.leggauss(GL_ORDER)
    spans = sorted(set(knots))
    total = 0.0
    for a, b in zip(spans[:-1], spans[1:]):
        for k in range(GL_SUBDIV):
            a2 = a + (b - a) * k / GL_SUBDIV
            b2 = a + (b - a) * (k + 1) / GL_SUBDIV
            half = (b2 - a2) / 2
            mid = (a2 + b2) / 2
            for x, w in zip(xg, wg):
                total += w * half * f(mid + half * x)
    return total


def main(folder: Path, out: Path) -> None:
    data = {
        "generator": "tools/r3-reference/periodic_refs.py",
        "python": platform.python_version(),
        "ezdxf": ezdxf.__version__,
        "numpy": np.__version__,
        "parameters": {"points": N_POINTS, "gaussOrder": GL_ORDER, "gaussSubdivisionsPerSpan": GL_SUBDIV,
                       "bboxSamples": BBOX_SAMPLES, "knotDeltaRelative": KNOT_DELTA_REL},
        "formulas": {
            "area": "1/2 * integral (x*y' - y*x') du over [K_p, K_m]; Gauss-Legendre per knot span",
            "length": "integral |C'(u)| du over [K_p, K_m]; Gauss-Legendre per knot span",
            "bbox": "min/max over uniform u grid",
            "tangent": "C'(u)/|C'(u)| at u = K_p and u = K_m (independent, no smoothness assumed)",
        },
        "samples": {},
    }
    for name in SAMPLES:
        dxf_path = folder / f"{name}.dxf"
        dwg_path = folder / f"{name}.dwg"
        doc = ezdxf.readfile(str(dxf_path))
        splines = list(doc.modelspace().query("SPLINE"))
        if len(splines) != 1:
            raise SystemExit(f"{name}: ocekivan tocno jedan SPLINE, nadjeno {len(splines)}")
        s = splines[0]
        degree = s.dxf.degree
        knots = [float(k) for k in s.knots]
        points = [[float(c) for c in p] for p in s.control_points]
        weights = [float(w) for w in s.weights]

        raw = raw_spline_text(dxf_path)
        if len(raw) != 1:
            raise SystemExit(f"{name}: izravno citanje nasao {len(raw)} SPLINE-ova")
        r = raw[0]
        raw_equal = (r["degree"] == degree and r["knots"] == knots and r["weights"] == weights
                     and r["points"] == points and r["flags"] == s.dxf.flags and r["handle"].upper() == s.dxf.handle.upper())
        if not raw_equal:
            raise SystemExit(f"{name}: ezdxf podaci se razlikuju od izravnog citanja DXF teksta - STOP")

        n = len(points)
        if len(knots) != n + degree + 1:
            raise SystemExit(f"{name}: DXF nije standardni zapis (cvorova {len(knots)} != n+p+1 {n + degree + 1})")
        u0, u1 = knots[degree], knots[n]
        curve = BSpline(points, order=degree + 1, knots=knots, weights=weights or None)
        plain = BSpline(points, order=degree + 1, knots=knots)

        us = [u0 + (u1 - u0) * k / (N_POINTS - 1) for k in range(N_POINTS)]
        pts = [curve.point(u) for u in us]
        rational_effect = max((curve.point(u) - plain.point(u)).magnitude for u in us)

        def d1(u):
            return curve.derivative(u, 1)[1]

        area = 0.5 * gauss_integral(lambda u: (curve.point(u).x * d1(u).y - curve.point(u).y * d1(u).x), knots)
        length = gauss_integral(lambda u: d1(u).magnitude, knots)

        bb = [curve.point(u0 + (u1 - u0) * k / (BBOX_SAMPLES - 1)) for k in range(BBOX_SAMPLES)]
        xs = [p.x for p in bb]
        ys = [p.y for p in bb]
        zs = [p.z for p in bb]
        diag = math.sqrt((max(xs) - min(xs)) ** 2 + (max(ys) - min(ys)) ** 2 + (max(zs) - min(zs)) ** 2)

        t0 = d1(u0)
        t1 = d1(u1)
        seam_gap = (curve.point(u0) - curve.point(u1)).magnitude
        seam_angle = t0.normalize().angle_between(t1.normalize()) if t0.magnitude > 0 and t1.magnitude > 0 else None

        lst = LIST_REFERENCES[name]
        data["samples"][name] = {
            "dxf": dxf_path.name,
            "dxfSha256": sha256(dxf_path),
            "dwg": dwg_path.name,
            "dwgSha256": sha256(dwg_path) if dwg_path.exists() else None,
            "insunits": doc.header.get("$INSUNITS"),
            "raw": {"flags": s.dxf.flags, "handle": s.dxf.handle, "degree": degree, "knots": knots,
                    "controlPoints": points, "weights": weights, "verifiedAgainstDxfText": True},
            "domain": [u0, u1],
            "u": us,
            "points": [[p.x, p.y, p.z] for p in pts],
            "start": {"point": list(curve.point(u0)), "derivative": list(t0), "unitTangent": list(t0.normalize())},
            "end": {"point": list(curve.point(u1)), "derivative": list(t1), "unitTangent": list(t1.normalize())},
            "seamGap": seam_gap,
            "seamTangentAngleRad": seam_angle,
            "areaSigned": area,
            "area": abs(area),
            "length": length,
            "bbox": {"min": [min(xs), min(ys), min(zs)], "max": [max(xs), max(ys), max(zs)], "diagonal": diag},
            "rationalEffectMax": rational_effect,
            "autocadList": lst,
            "listRelativeDifference": {"area": abs(abs(area) - lst["area"]) / lst["area"],
                                       "length": abs(length - lst["circumference"]) / lst["circumference"]},
        }
        # P-B (par. 12.14b): reference oko svakog razlicitog cvora u domeni i na krajevima. Novo polje; postojeca polja
        # ostaju bajt-jednaka (provjera: compare_refs.py prema 7f7f9a5).
        delta = KNOT_DELTA_REL * (u1 - u0)
        kus = set()
        for t in sorted(set(knots)):
            if u0 <= t <= u1:
                for c in (t - delta, t, t + delta):
                    kus.add(min(max(c, u0), u1))
        kus.update((u0, u1))
        data["samples"][name]["knotPoints"] = [{"u": u, "point": list(curve.point(u))} for u in sorted(kus)]
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(data, indent=1, ensure_ascii=True) + "\n", encoding="utf-8", newline="\n")
    for name, smp in data["samples"].items():
        print(f"{name}: domena {smp['domain']}, povrsina {smp['area']:.6f}, duljina {smp['length']:.6f}, "
              f"dijagonala {smp['bbox']['diagonal']:.6f}, sav {smp['seamGap']:.3e}, kut tangenti {smp['seamTangentAngleRad']}, "
              f"LIST rel. povrsina {smp['listRelativeDifference']['area']:.2e} duljina {smp['listRelativeDifference']['length']:.2e}, "
              f"ucinak tezina {smp['rationalEffectMax']:.3e}")
    print(f"ezdxf {ezdxf.__version__}, numpy {np.__version__}, python {platform.python_version()} -> {out}")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("Uporaba: periodic_refs.py <mapa uzoraka> <izlazni json>")
    main(Path(sys.argv[1]), Path(sys.argv[2]))
