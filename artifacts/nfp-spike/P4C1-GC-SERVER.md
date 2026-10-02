# P4c-1 — paralelizam i GC (SERVER)

Generirano: 2026-10-02 06:10 — `NfpPripremaVelikiPosaoTests.P4c1_GcIParalelizam` (trait `Mjerenje`). **Produkcija nije mijenjana.** 52 DXF-a, 104 varijanti, uzorak 300 parova (sjeme 20261001), izračun para = `ClipperAdapter.MinkowskiDiffBlocks` (produkcijski). Jezgri: 12.

**GC:** server = **True**, latencija = Interactive. **Pokretanje:** debugger ne, Cam JIT optimiziran: True.

| stupanj | zidno [s] | CPU [s] | jezgri u prosjeku | ubrzanje | alocirano [GB] | alocirano po paru [MB] | GC gen0 / gen1 / gen2 | pauza GC [s] | pauza GC / zidno |
|---|---|---|---|---|---|---|---|---|---|
| 1 | 21.9 | 30.4 | 1.39 | 1.00× | 31.97 | 106.6 | 554 / 70 / 23 | 1.4 | 6 % |
| 2 | 12.5 | 33.1 | 2.66 | 1.76× | 31.97 | 106.6 | 566 / 61 / 28 | 1.4 | 11 % |
| 4 | 9.7 | 45.4 | 4.66 | 2.25× | 31.97 | 106.6 | 553 / 38 / 17 | 1.6 | 16 % |
| 12 | 6.7 | 64.8 | 9.62 | 3.25× | 31.97 | 106.6 | 247 / 31 / 11 | 1.8 | 27 % |

> Samo mjerenje. Pauza GC = `GC.GetTotalPauseDuration` (zaustavljanje svih niti). Zaključak o uzroku tek nakon usporedbe WORKSTATION i SERVER izvještaja.
