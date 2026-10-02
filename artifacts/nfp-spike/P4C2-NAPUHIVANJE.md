# P4c-2 — cijena napuhivanja obrisa (mjerenje)

Generirano: 2026-10-02 06:11 — `NfpPripremaVelikiPosaoTests.P4c2_Napuhivanje` (trait `Mjerenje`). **Produkcija nije mijenjana.** 52 DXF-a, razmak 5 mm (napuhivanje 2.5 mm), uzorak 150 parova (sjeme 20261001), isti za sve postave. Debugger ne, Cam JIT optimiziran: True.

- **tess** = tolerancija tesselacije lukova sirove konture (produkcija 0,05 mm);
- **luk** = tolerancija luka pri napuhivanju (zaobljeni spojevi). Produkcija ga NE zadaje, pa Clipper koristi svoj zadani, vrlo fini korak — to je izvor velikog broja vrhova;
- **odstupanje** = d(točka napuhanog obrisa, stvarna kontura) − S/2 na vrhovima i polovištima bridova, pod 0°; min < 0 znači da obris ulazi u razmak.

**Gate metode:** reprodukcija produkcijskog obrisa (tesselacija → `InflateClosed` bez tolerancije luka) prema `FromContours`: ✓ identično za svih 104 varijanti.

| postava | Σ vrhova sirovo → napuhano | napuhano median / max | uzorak: zidno [s] | ms po paru median / srednje | µs po 1 000 (n·m) | procjena 2 652 traženih parova [min] | odstupanje min / p5 / max [mm] |
|---|---|---|---|---|---|---|---|
| produkcija: tess 0,05, luk napuhivanja = Clipperov zadani | 8,406 → 23,187 | 177 / 628 | 15.2 | 53.8 / 101.2 | 1567.6 | 4.5 | -0.0508 / -0.0457 / +0.0513 |
| tess 0,05, luk 0,005 | 8,406 → 23,187 | 177 / 628 | 14.7 | 57.9 / 97.9 | 1572.6 | 4.3 | -0.0508 / -0.0457 / +0.0513 |
| tess 0,05, luk 0,01 | 8,406 → 19,471 | 159 / 604 | 9.8 | 38.0 / 65.2 | 1472.6 | 2.9 | -0.0508 / -0.0469 / +0.0513 |
| tess 0,05, luk 0,02 | 8,406 → 17,387 | 146 / 592 | 7.3 | 29.2 / 48.6 | 1423.5 | 2.2 | -0.0508 / -0.0474 / +0.0513 |
| tess 0,05, luk 0,05 | 8,406 → 15,029 | 124 / 571 | 5.2 | 20.1 / 34.5 | 1387.0 | 1.5 | -0.0576 / -0.0500 / +0.0513 |
| tess 0,1, luk 0,05 | 6,472 → 12,183 | 102 / 417 | 3.5 | 13.3 / 23.4 | 1345.3 | 1.0 | -0.1003 / -0.0948 / +0.1003 |
| tess 0,2, luk 0,1 | 5,152 → 9,441 | 79 / 306 | 2.1 | 7.4 / 13.9 | 1323.2 | 0.6 | -0.1985 / -0.1776 / +0.2002 |

Najveće ulaženje u razmak po postavi (najgori dio, pod 0°):

| postava | dio | najmanje odstupanje [mm] |
|---|---|---|
| produkcija: tess 0,05, luk napuhivanja = Clipperov zadani | DXFPAR0101 | -0.0508 |
| tess 0,05, luk 0,005 | DXFPAR0101 | -0.0508 |
| tess 0,05, luk 0,01 | DXFPAR0101 | -0.0508 |
| tess 0,05, luk 0,02 | DXFPAR0101 | -0.0508 |
| tess 0,05, luk 0,05 | DXFPAR0113 | -0.0576 |
| tess 0,1, luk 0,05 | DXFPART2 | -0.1003 |
| tess 0,2, luk 0,1 | DXFPAR0107 | -0.1985 |

> Samo mjerenje. Za par komada ulaženje se zbraja s obje strane (najviše 2 × |min|); veza sa S1 i stvarnim razmakom je zasebna analiza. Procjena *2 652 traženih* = srednje vrijeme uzorka × 2 652 (uzorak je iz svih v² parova, ne samo traženih).
