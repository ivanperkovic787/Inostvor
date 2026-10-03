# V2 — složenost nesting obrisa: konzervativno pojednostavljenje (mjerenje, produkcija nepromijenjena)

Generirano: 2026-10-03 17:17:25. Stanje: ****izvorni par nije završio u 5 min — proces testa se gasi****. Razmak 5, kut 0°, produkcijski `FromContours`. Server GC: ne.

Postupak (samo u testu): Douglas–Peucker uz t (svaka izvorna točka unutar t od pojednostavljenog prstena) → napuhavanje za t + 0,01 mm (zaobljeno, arc tolerance 0,01; tetive leže unutar luka do 0,01) → nadskup izvornog obrisa. t = 0,1 je mjerna točka (vrijednost iz S1), **ne odluka**.

**Nadskup: potvrđen** za sve obrise i tolerancije (površina izvornog izvan rezultata ≤ 0,01 mm², granica cjelobrojne rešetke Clippera).

## A) Pojednostavljenje obrisa

| obris | t [mm] | vrhova izvorno | vrhova nakon DP | vrhova nakon DP + napuhavanja | udio | max odstupanje DP [mm] | max vanjski pomak rezultata [mm] | izvorno izvan rezultata [mm²] | prirast površine | [ms] |
|---|---|---|---|---|---|---|---|---|---|---|
| grunf | 0.1 | 22,778 | 1,237 | 2,090 | 9.2 % | 0.1 | 0.132 | 0 | 0.15 % | 16 |
| grunf | 0.5 | 22,778 | 528 | 1,035 | 4.5 % | 0.496 | 0.631 | 0 | 0.67 % | 22 |
| grunf | 1.0 | 22,778 | 353 | 906 | 4.0 % | 0.996 | 1.394 | 0 | 1.30 % | 2 |
| LUBANJA_VW_200x190 | 0.1 | 886 | 143 | 277 | 31.3 % | 0.1 | 0.11 | -0 | 0.26 % | 0 |
| LUBANJA_VW_200x190 | 0.5 | 886 | 74 | 162 | 18.3 % | 0.498 | 0.51 | -0 | 1.10 % | 2 |
| LUBANJA_VW_200x190 | 1.0 | 886 | 56 | 150 | 16.9 % | 0.954 | 1.01 | -0 | 2.14 % | 0 |
| DXFPAR0101 | 0.1 | 628 | 338 | 558 | 88.9 % | 0.096 | 0.114 | -0 | 0.60 % | 1 |
| DXFPAR0101 | 0.5 | 628 | 140 | 244 | 38.9 % | 0.485 | 0.573 | -0 | 2.39 % | 0 |
| DXFPAR0101 | 1.0 | 628 | 111 | 252 | 40.1 % | 0.922 | 1.163 | -0 | 4.89 % | 0 |
| DXFPAR0103 | 0.1 | 622 | 192 | 357 | 57.4 % | 0.098 | 0.112 | 0 | 0.48 % | 0 |
| DXFPAR0103 | 0.5 | 622 | 104 | 236 | 37.9 % | 0.484 | 0.547 | 0 | 1.99 % | 0 |
| DXFPAR0103 | 1.0 | 622 | 82 | 247 | 39.7 % | 0.997 | 1.15 | 0 | 4.05 % | 0 |
| DXFSHEA1 | 0.1 | 318 | 126 | 224 | 70.4 % | 0.085 | 0.113 | -0 | 0.10 % | 0 |
| DXFSHEA1 | 0.5 | 318 | 77 | 180 | 56.6 % | 0.484 | 0.563 | -0 | 0.47 % | 0 |
| DXFSHEA1 | 1.0 | 318 | 56 | 187 | 58.8 % | 0.726 | 1.398 | -0 | 0.94 % | 0 |
| hajduk_210x210_plasma | 0.1 | 206 | 103 | 204 | 99.0 % | 0.005 | 0.111 | 0 | 0.20 % | 0 |
| hajduk_210x210_plasma | 0.5 | 206 | 39 | 78 | 37.9 % | 0.412 | 0.51 | 0 | 0.53 % | 0 |
| hajduk_210x210_plasma | 1.0 | 206 | 32 | 64 | 31.1 % | 0.795 | 1.009 | 0 | 1.26 % | 0 |

## B) Jedan NFP par (nepomični partner, pomični grunf; svježi servis, bez keša; jedna dretva)

| nepomični (vrhova) | pomični (vrhova) | vrijeme [s] | vrhova NFP-a | alocirano [GB] | radna memorija prije → vrh [GB] |
|---|---|---|---|---|---|
| DXFPART5 (195) | grunf t = 0.1 (2,090) | 2.76 | 1,150 | 0.83 | 0.14 → 0.20 |
| DXFPART5 (195) | grunf t = 0.5 (1,035) | 0.92 | 815 | 0.42 | 0.17 → 0.18 |
| DXFPART5 (195) | grunf t = 1.0 (906) | 0.75 | 791 | 0.35 | 0.15 → 0.15 |
| DXFPAR0111 (375) | grunf t = 0.1 (2,090) | 4.58 | 1,747 | 1.60 | 0.13 → 0.27 |
| DXFPAR0111 (375) | grunf t = 0.5 (1,035) | 1.85 | 1,419 | 0.81 | 0.24 → 0.25 |
| DXFPAR0111 (375) | grunf t = 1.0 (906) | 1.62 | 1,348 | 0.70 | 0.16 → 0.17 |
| DXFSHEA1 (318) | grunf t = 0.1 (2,090) | 2.85 | 1,222 | 1.41 | 0.14 → 0.25 |
| DXFSHEA1 (318) | grunf t = 0.5 (1,035) | 1.35 | 745 | 0.71 | 0.23 → 0.24 |
| DXFSHEA1 (318) | grunf t = 1.0 (906) | 1.19 | 680 | 0.60 | 0.17 → 0.17 |
| LUBANJA_VW_200x190 (886) | grunf t = 0.1 (2,090) | 8.12 | 3,074 | 4.26 | 0.15 → 0.61 |
| LUBANJA_VW_200x190 (886) | grunf t = 0.5 (1,035) | 4.10 | 2,362 | 2.19 | 0.59 → 0.59 |
| LUBANJA_VW_200x190 (886) | grunf t = 1.0 (906) | 3.61 | 2,243 | 1.86 | 0.34 → 0.34 |
| DXFPART5 (195) | grunf izvorni (22,778) | **> 300 (prekinuto)** | — | 5.28 | 0.29 → 1.46 |
