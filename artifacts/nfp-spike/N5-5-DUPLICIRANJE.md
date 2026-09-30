# N5.5 — Dupliciranje s ispravljenim kriterijem (poravnanje po težištu)

Generirano: 2026-09-30 20:35 — `NfpPreparationCostTests.IzmjeriDupliciranje` (trait `Mjerenje`).

Zamjenjuje tablice (2) u `N5-5-TROSAK-PRIPREME.md`, koje su koristile poravnanje po min okviru i zato su **podcijenjene** (`N5-5-KRUG50.md`). Geometrijska ekvivalentnost: Hausdorff ≤ 0.10 mm nakon poravnanja težišta; egzaktna: isti vrhovi unutar 1e-9 mm. Ostalo kao u mjerenju.

## K — katalog (10 oblika)

| razina | ukupno varijanti → efektivno različitih | spojeno: isti dio, drugi kut | spojeno: različit `PartId` | parova V² | različitih po translaciji | + zajednička rotacija |
|---|---|---|---|---|---|---|
| geometrijska (≤ 0,10 mm, težište) | **20 → 16** | 4 | 0 | 400 | 256 | 136 |
| egzaktna (vrhovi) | **20 → 19** | 1 | 0 | 400 | 361 | 190 |

| varijanta | klasa geom. | klasa egz. | orbita geom. (0°, 90°, 180°, 270°) |
|---|---|---|---|
| krug50@0 | G0 | E0 | G0, G0, G0, G0 |
| krug50@90 | G0 | E1 | G0, G0, G0, G0 |
| krug80@0 | G1 | E2 | G1, G1, G1, G1 |
| krug80@90 | G1 | E3 | G1, G1, G1, G1 |
| prsten100@0 | G2 | E4 | G2, G2, G2, G2 |
| prsten100@90 | G2 | E5 | G2, G2, G2, G2 |
| hex60@0 | G3 | E6 | G3, G4, G3, G4 |
| hex60@90 | G4 | E7 | G4, G3, G4, G3 |
| prav120x60@0 | G5 | E8 | G5, G6, G5, G6 |
| prav120x60@90 | G6 | E9 | G6, G5, G6, G5 |
| prav80x40r5@0 | G7 | E10 | G7, G8, G7, G8 |
| prav80x40r5@90 | G8 | E11 | G8, G7, G8, G7 |
| kvad60@0 | G9 | E12 | G9, G9, G9, G9 |
| kvad60@90 | G9 | E12 | G9, G9, G9, G9 |
| utor100x20@0 | G10 | E13 | G10, G11, G10, G11 |
| utor100x20@90 | G11 | E14 | G11, G10, G11, G10 |
| utor60x15@0 | G12 | E15 | G12, G13, G12, G13 |
| utor60x15@90 | G13 | E16 | G13, G12, G13, G12 |
| ploca150x100@0 | G14 | E17 | G14, G15, G14, G15 |
| ploca150x100@90 | G15 | E18 | G15, G14, G15, G14 |

Vrijeme koje otpada na duplikate (iz izmjerenih vremena, 400 parova, ukupno 27.6 s): po translaciji **11.1 s (40 %)**; uz zajedničku rotaciju **17.7 s (63.9 %)**.

## D — DXFPAR0101–0105 (sve varijante, svih 100 parova — samo brojanje)

| razina | ukupno varijanti → efektivno različitih | spojeno: isti dio, drugi kut | spojeno: različit `PartId` | parova V² | različitih po translaciji | + zajednička rotacija |
|---|---|---|---|---|---|---|
| geometrijska (≤ 0,10 mm, težište) | **10 → 9** | 1 | 0 | 100 | 81 | 57 |
| egzaktna (vrhovi) | **10 → 10** | 0 | 0 | 100 | 100 | 99 |

| varijanta | klasa geom. | klasa egz. | orbita geom. (0°, 90°, 180°, 270°) |
|---|---|---|---|
| DXFPAR0101@0 | G0 | E0 | G0, G1, G9, G10 |
| DXFPAR0101@90 | G1 | E1 | G1, G9, G10, G0 |
| DXFPAR0102@0 | G2 | E2 | G2, G3, G11, G12 |
| DXFPAR0102@90 | G3 | E3 | G3, G11, G12, G2 |
| DXFPAR0103@0 | G4 | E4 | G4, G5, G13, G14 |
| DXFPAR0103@90 | G5 | E5 | G5, G13, G14, G4 |
| DXFPAR0104@0 | G6 | E6 | G6, G6, G6, G6 |
| DXFPAR0104@90 | G6 | E7 | G6, G6, G6, G6 |
| DXFPAR0105@0 | G7 | E8 | G7, G8, G15, G16 |
| DXFPAR0105@90 | G8 | E9 | G8, G15, G16, G7 |

