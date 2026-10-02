# P4c-1 — paralelizam i GC (WORKSTATION)

Generirano: 2026-10-02 06:08 — `NfpPripremaVelikiPosaoTests.P4c1_GcIParalelizam` (trait `Mjerenje`). **Produkcija nije mijenjana.** 52 DXF-a, 104 varijanti, uzorak 300 parova (sjeme 20261001), izračun para = `ClipperAdapter.MinkowskiDiffBlocks` (produkcijski). Jezgri: 12.

**GC:** server = **False**, latencija = Interactive. **Pokretanje:** debugger ne, Cam JIT optimiziran: True.

| stupanj | zidno [s] | CPU [s] | jezgri u prosjeku | ubrzanje | alocirano [GB] | alocirano po paru [MB] | GC gen0 / gen1 / gen2 | pauza GC [s] | pauza GC / zidno |
|---|---|---|---|---|---|---|---|---|---|
| 1 | 26.9 | 25.7 | 0.95 | 1.00× | 31.97 | 106.6 | 5301 / 849 / 208 | 4.7 | 18 % |
| 2 | 18.5 | 27.0 | 1.46 | 1.45× | 31.97 | 106.6 | 5358 / 974 / 184 | 5.9 | 32 % |
| 4 | 17.4 | 35.7 | 2.05 | 1.55× | 31.97 | 106.6 | 5383 / 1330 / 143 | 8.3 | 48 % |
| 12 | 22.1 | 56.3 | 2.54 | 1.22× | 31.97 | 106.6 | 5402 / 2215 / 92 | 15.1 | 68 % |

> Samo mjerenje. Pauza GC = `GC.GetTotalPauseDuration` (zaustavljanje svih niti). Zaključak o uzroku tek nakon usporedbe WORKSTATION i SERVER izvještaja.
