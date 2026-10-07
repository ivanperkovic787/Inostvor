# INOSTVOR — faze do javnog predstavljanja (NACRT, 2026-10-04)

Status: **nacrt za doradu** (Ivan: „ovo se može još doraditi"). Zamjenjuje raniji presjek „stabilizirati → polish → demo",
koji je bio preoptimističan jer je izostavio 2D CAD.

## Slika proizvoda

INOSTVOR nije „DXF viewer + CAM". Korisnik otvara projekt, crta/popravlja geometriju, radi tehnologiju i odmah šalje
u rezanje — bez izvoza DXF-a i ponovnog uvoza.

```
2D CAD ──┐
DXF ─────┤
         ▼
   GEOMETRY / PART → TECHNOLOGY → TOOLPATH → NESTING | SINGLE PART → SHEET PROGRAM → POST → G-CODE
```

## Tvrda granica (zaključano)

- **CAD je editor geometrije, ne novi CAM engine.** CAD stvara i mijenja geometriju.
- CAM odlučuje KAKO se geometrija proizvodi; Nesting GDJE su komadi na limu; Post KAKO se proces izražava za stroj.
- CAD proizvodi istu `Geometry`/`Part` koju koristi ostatak sustava (ADR-039 I1). Nema izvoza/uvoza između modula.
- CAD ne smije postati zaseban projekt unutar projekta.

## Faze

**A — postojeća jezgra** 🟢 uglavnom napravljeno: Project, Parts, DXF, Technology, Rules, Toolpath, Simulation,
Machine, Post, G-code, Undo/Redo, persistence.

**B — Nesting** 🟡 završavamo: N5, N6, multi-sheet, zaliha, količine, Popuni, ručno postavljanje, sheet program,
UI polish, brisanje zalihe / uklanjanje lima (gotovo, gate 2549), N6.2 dijalog prioriteta, §14 bug (broj u listiću).

**C — 2D CAD** 🔴 veliki posao. „Besramna kopija AutoCAD 2000/2002 LT" — uzeti dobro i razumljivo, izbaciti 80 %
što plazmi ne treba. Polazni skup (nije zamrznut, ADR-039 §3.1):
LINE · POLYLINE · CIRCLE · ARC · RECTANGLE · MOVE · COPY · ROTATE · MIRROR · OFFSET · TRIM · EXTEND · FILLET ·
CHAMFER · ERASE · UNDO/REDO · JOIN/EXPLODE · osnovni snapping · ORTHO · polar/kutna pomoć · osnovne dimenzije ·
zoom/pan · selection window/crossing · properties · (ARRAY kasnije) · (layeri samo ako stvarno trebaju).

**D — Product/demo hardening** 🟡 nakon C: end-to-end tok, UI polish, onboarding, greške i prazna stanja,
regresija, stvarni CNC testovi, primjeri projekata, demo scenarij, installer/release, dokumentacija.

## Otvoreno za doradu

- Mjesto uvoza R12/DWG (B, C ili D).
- G-kod iz nestanog lima — provjeriti stanje (inventar) prije svrstavanja.
- Redoslijed rezanja na limu.
- Podjela C na inkremente (CAD-1/2/3) nakon inventara canvasa, modela geometrije i provenance (ADR-039).
