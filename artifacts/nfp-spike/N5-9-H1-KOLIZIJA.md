# H1 — trošak kolizije po stvarnom metalu (mjerenje prije H2)

Generirano: 2026-10-01 06:22 — `NestingCollisionH1Tests` (trait `Mjerenje`). **Produkcija nije mijenjana.** Jedno pokretanje.

- **gabaritni put** = 1:1 prijepis kolizijskog dijela `RebuildPlacements` (gabarit iz kontura za svaki komad + `Aabb.Intersects` za svaki par); ostatak `RebuildPlacements` nije pogođen i ne mjeri se;
- **metalni put** = mjerna jezgra (ne budući H2): samo za parove čiji se okviri sijeku — presjek granica (`SegmentIntersection`, okvir segmenta kao prefiltar; dodir se računa) → inače sadržavanje (even-odd, kao `HitsMetal`); vrijeme metala je DODATAK na gabaritni put;
- **povlačenje**: svaki komad 20 koraka po 5 mm udesno, svaki korak puna obnova (kao `RebuildPlacements` pri svakom pomaku miša); plus 5 obnova mirnog rasporeda;
- **provjera jezgre** (izvan štoperica): Clipper površina presjeka nenapuhanih vanjskih obrisa; *promašaj* = površina > 1e-6 mm², a jezgra kaže *nema kolizije* (mora biti 0); *dodir* = granice se sijeku, površina ≤ 1e-6 mm².

## K — katalog 10 × 4, lim 800 × 800 — 40 komada

**Miran raspored (UX):** crveno danas (gabarit) **20** / 40 → po metalu **0** / 40; parova s preklopljenim okvirima 18, od toga granice se sijeku 0, sadržavanje 0.

| obnove | n | gabaritni put [ms] median / p95 / max | metal (dodatak) [ms] median / p95 / max | ukupno [ms] median / p95 / max | kandidata (okviri se sijeku) median / max |
|---|---|---|---|---|---|
| mirno | 5 | 0.162 / 0.237 / 0.237 | 0.221 / 0.274 / 0.274 | 0.379 / 0.511 / 0.511 | 18 / 18 |
| povlačenje | 800 | 0.172 / 0.204 / 0.943 | 0.217 / 0.263 / 0.589 | 0.388 / 0.463 / 1.437 | 19 / 21 |

Povlačenje, zbirno: parova s preklopljenim okvirima 15,062; granice se sijeku 1,149; sadržavanje 24; testova segmenata 24,688.

Provjera jezgre (mirno + povlačenje, 15,080 parova): **promašaja 0** ✓; dodira (granice se sijeku, površina ≤ 1e-6) 23; preklapanja s površinom 1126; sadržavanja 24.

## LUBANJA — 3 + 12 utora + 2 sub, lim 1500 × 500 — 17 komada

**Miran raspored (UX):** crveno danas (gabarit) **0** / 17 → po metalu **0** / 17; parova s preklopljenim okvirima 0, od toga granice se sijeku 0, sadržavanje 0.

| obnove | n | gabaritni put [ms] median / p95 / max | metal (dodatak) [ms] median / p95 / max | ukupno [ms] median / p95 / max | kandidata (okviri se sijeku) median / max |
|---|---|---|---|---|---|
| mirno | 5 | 2.495 / 2.515 / 2.515 | 0.002 / 0.002 / 0.002 | 2.497 / 2.518 / 2.518 | 0 / 0 |
| povlačenje | 340 | 2.414 / 2.731 / 3.376 | 0.025 / 1.844 / 9.351 | 2.463 / 4.503 / 12.148 | 1 / 3 |

Povlačenje, zbirno: parova s preklopljenim okvirima 373; granice se sijeku 370; sadržavanje 0; testova segmenata 826.

Provjera jezgre (mirno + povlačenje, 373 parova): **promašaja 0** ✓; dodira (granice se sijeku, površina ≤ 1e-6) 2; preklapanja s površinom 368; sadržavanja 0.

> Samo mjerenje. Numerička tolerancija dodira i odluka o H2 su zasebni koraci.
