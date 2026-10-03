# V3 — A semantika: DP prije napuhavanja, t = 0,1, uvijek (mjerenje, produkcija nepromijenjena)

Generirano: 2026-10-03 18:29:37. Stanje: **završeno**. Obris A = Normalize(Inflate(DP(Tessellate(Orient(Outer)), 0.1), S/2 + 0.1)), Round spoj; razmak 5, margina 10, [0°, 90°], lim 8000 × 4000. Server GC: ne. t = 0,1 je mjerna točka, NE proizvodna odluka.

Protokol (isti za sve): kompaktni GC prije rasporeda; izvor i rezultat žive samo unutar mjerenja; limit 10 min ili porast radne memorije > 4 GB od početka tog rasporeda; 3 min čekanja na prekid. Redoslijed: 59 / 3 A → 52 DXF baseline → 52 DXF A.

**Nadskup: potvrđen** — za svaki dio (0°) površina produkcijskog obrisa izvan A obrisa ≤ 0,05 mm².

## Rasporedi

Kolizija i razmak: NEOVISNA provjera stvarnom geometrijom (H3 `Overlaps`; S1 d < S − 0,1). Promjene: po komadu prema baselineu (okvir metala). Parova = različiti traženi parovi; poziva = skupni pozivi izvora.

| skup | varijanta | vrijeme [s] | radna memorija start → vrh (+porast) [GB] | vrh GC heapa [GB] | parova / poziva | najskuplji poziv [s] | ishod | MaxY | gabarit [mm] | kolizija | povreda razmaka | promjene prema baselineu |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 59 / 3 zaključana | baseline (produkcija) | — | — | — | — | — | **V1: zastoj na grunfu (10. komad)** | — | — | — | — | — |
| 59 / 3 zaključana | A (t = 0.1) | 387.2 | 0.13 → 4.27 (+4.14) | 4.11 | 3,416 / 112 | 25.14 | Success, 56 / 56 | 1644.4 | 7980 × 1634 | 0 | 0 | — |
| 52 DXF | baseline (produkcija) | 233.5 | 0.37 → 4.09 (+3.72) | 3.84 | 2,652 / 104 | 16.58 | Success, 52 / 52 | 2167 | 7980 × 2157 | 0 | 0 | — |
| 52 DXF | A (t = 0.1) | 219.5 | 0.69 → 2.50 (+1.81) | 2.26 | 2,652 / 104 | 13.84 | Success, 52 / 52 | 2167 | 7980 × 2157 | 0 | 0 | kut 0, položaj 51 / 52; MaxY 2167 → 2167 (0); visina 0.0 % |

## Vrhovi obrisa (0°), produkcija prema A — silazno po produkcijskom

| dio | produkcija | DP (prije napuhavanja) | A (nakon napuhavanja) | udio | produkcijskog izvan A [mm²] |
|---|---|---|---|---|---|
| grunf_hajduk_800x1000_greske_popravljeno_2 | 22,778 | 1,371 | 2,652 | 11.6 % | 0 |
| LUBANJA_VW_200x190 | 886 | 208 | 351 | 39.6 % | -0 |
| DXFPAR0101 | 628 | 342 | 616 | 98.1 % | -0 |
| DXFPAR0103 | 622 | 253 | 600 | 96.5 % | 0 |
| DXFPAR0102 | 558 | 215 | 543 | 97.3 % | -0 |
| DXFPAR0113 | 487 | 185 | 462 | 94.9 % | -0 |
| DXFPAR0106 | 480 | 48 | 480 | 100.0 % | -0 |
| DXFPAR0123 | 432 | 248 | 432 | 100.0 % | 0 |
| DXFPAR0111 | 375 | 209 | 374 | 99.7 % | -0 |
| DXFPAR0100 | 351 | 189 | 351 | 100.0 % | -0 |
| DXFPART4 | 323 | 96 | 323 | 100.0 % | 0 |
| DXFPART7 | 322 | 109 | 322 | 100.0 % | 0 |
| DXFSHEA1 | 318 | 58 | 318 | 100.0 % | -0 |
| DXFPUNC0 | 316 | 42 | 316 | 100.0 % | -0 |
| DXFPART3 | 311 | 140 | 311 | 100.0 % | 0 |
| DXFPAR0117 | 292 | 122 | 292 | 100.0 % | 0 |
| DXFPUNC1 | 264 | 48 | 264 | 100.0 % | -0 |
| DXFPART1 | 254 | 129 | 254 | 100.0 % | 0 |
| DXFPUNC4 | 228 | 42 | 220 | 96.5 % | -0 |
| DXFPAR0105 | 226 | 106 | 224 | 99.1 % | 0 |
| DXFPAR0124 | 223 | 77 | 223 | 100.0 % | 0 |
| DXFPAR0107 | 222 | 111 | 219 | 98.6 % | -0 |
| DXFPAR0112 | 219 | 90 | 216 | 98.6 % | 0 |
| DXFPART8 | 210 | 92 | 210 | 100.0 % | 0 |
| hajduk_210x210_plasma | 206 | 103 | 206 | 100.0 % | 0 |
| DXFPAR0118 | 202 | 72 | 202 | 100.0 % | 0 |
| DXFPART2 | 202 | 105 | 201 | 99.5 % | 0 |
| DXFPART5 | 195 | 54 | 195 | 100.0 % | -0 |
| DXFPAR0109 | 194 | 107 | 194 | 100.0 % | 0 |
| DXFPAR0108 | 177 | 79 | 170 | 96.0 % | -0 |
| DXFPAR0120 | 176 | 89 | 176 | 100.0 % | 0 |
| DXFSHEA2 | 176 | 20 | 176 | 100.0 % | -0 |
| DXFSHEA3 | 176 | 20 | 176 | 100.0 % | 0 |
| DXFSHEA4 | 176 | 20 | 176 | 100.0 % | 0 |
| DXFPAR0110 | 171 | 69 | 171 | 100.0 % | 0 |
| DXFPAR0119 | 159 | 105 | 156 | 98.1 % | -0 |
| DXFPAR0116 | 157 | 22 | 157 | 100.0 % | -0 |
| DXFPAR0122 | 156 | 74 | 153 | 98.1 % | -0 |
| DXFPART9 | 152 | 46 | 153 | 100.7 % | -0 |
| DXFPART6 | 141 | 60 | 140 | 99.3 % | 0 |
| DXFPAR0115 | 131 | 46 | 131 | 100.0 % | -0 |
| DXFPUNC3 | 120 | 16 | 120 | 100.0 % | 0 |
| DXFPUNC2 | 116 | 12 | 116 | 100.0 % | 0 |
| F-757-LB | 116 | 12 | 116 | 100.0 % | -0 |
| DXFPAR0104 | 114 | 57 | 114 | 100.0 % | 0 |
| DXFPAR0114 | 110 | 10 | 110 | 100.0 % | 0 |
| fi55 | 106 | 53 | 106 | 100.0 % | 0 |
| sub_93x51 | 100 | 28 | 100 | 100.0 % | 0 |
| DXFPART0 | 95 | 26 | 95 | 100.0 % | 0 |
| DXFPAR0121 | 83 | 17 | 83 | 100.0 % | 0 |
| DXFPAR11 | 79 | 15 | 79 | 100.0 % | -0 |
| DXFPUNC6 | 72 | 7 | 72 | 100.0 % | 0 |
| DXFPAR10 | 64 | 8 | 64 | 100.0 % | 0 |
| DXFPUNC5 | 56 | 4 | 56 | 100.0 % | 0 |
| DXFSHEA5 | 56 | 4 | 56 | 100.0 % | 0 |
| DXFSHEA6 | 56 | 4 | 56 | 100.0 % | 0 |
| DXFSHEA7 | 56 | 4 | 56 | 100.0 % | -0 |
| 1 | 56 | 4 | 56 | 100.0 % | 0 |
| 100x100_20xHF | 56 | 4 | 56 | 100.0 % | 0 |

Ukupno vrhova (0°, svi dijelovi): produkcija 35,783, A 15,017.
