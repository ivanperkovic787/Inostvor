# N5.7 P1 — hipoteza o fazi 2c (samo brojanje, algoritam nepromijenjen)

Generirano: 2026-09-30 22:47 — `NfpSearchProbeTests.P1_Faza2c` (trait `Mjerenje`). Produkcija nije mijenjana; sonda s predfiltrom ON, gate prema produkciji kao u M2.

- **testova bridova (danas)** = Σ |bridovi A| · |bridovi B| po paru koji prođe AABB — ono što 2c stvarno radi;
- **(a) u preklapanju** = isti umnožak, ali samo za bridove čiji okvir siječe preklapanje okvira para (margina 1e-3). Točka presjeka mora ležati na oba brida, dakle i u tom preklapanju — skup kandidata bio bi isti;
- **(b) parovi bridova s okvirima koji se sijeku** = nužan uvjet presjeka → donja granica potrebnih testova;
- brojanje (a)/(b) ide u zasebnoj petlji, izvan štoperice 2c; **vrijeme 2c je ono današnjeg algoritma**.

| skup | gate | produkcija `Arrange` [ms] | sonda [ms] | 2c [ms] | udio 2c u sondi | NFP × NFP parova | kroz AABB | testova bridova (danas) | (a) u preklapanju | (b) okviri bridova se sijeku | točaka 2c | (a) / danas | (b) / danas |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| sub + fi55 | ✓ | 990 | 1013 | **940** | 92.86 % | 1,120 | 267 | 13,225,005 | 2,618,947 | 1,632 | 678 | 19.8 % | 0.01 % |
| K — katalog 10 × 4 | ✓ | 20425 | 20318 | **12853** | 63.26 % | 19,760 | 4,737 | 182,230,404 | 16,870,976 | 21,652 | 9,402 | 9.26 % | 0.01 % |
| D — DXFPAR | ✓ | 4069 | 4044 | **3977** | 98.35 % | 168 | 72 | 55,894,637 | 9,369,647 | 790 | 156 | 16.76 % | 0 % |

**Gate: PROŠAO** — sonda daje identičan raspored kao produkcija u svim skupovima; brojke se smiju tumačiti.

> Mjerenje, ne optimizacija. (a) i (b) su brojevi testova koje bi drukčiji 2c mogao preskočiti uz isti skup kandidata — koliko bi to UŠTEDJELO VREMENA nije izmjereno (hipoteza).
