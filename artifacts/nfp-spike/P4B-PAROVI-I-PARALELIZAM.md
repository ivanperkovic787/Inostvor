# P4b — koliko NFP parova `Arrange` stvarno traži i koliko se izračun da paralelizirati

Generirano: 2026-10-01 21:50 — `NfpSearchProbeTests.P4b_TrazeniParoviIParalelizam` (trait `Mjerenje`). **Produkcija nije mijenjana.** 52 DXF-a (`TestData/ByVendor/DXF`), po jedan komad, lim 8000 × 4000, margina 10, razmak 5, kutovi [0°, 90°]. Jezgri: 12.

**Način pokretanja:** debugger priključen: **ne**; JIT optimizacija — Core: **da (Release)**, Cam: **da (Release)**, testovi: da.

## 1. Produkcijska priprema (slijedno, svih v² parova)

| mjera | vrijednost |
|---|---|
| varijanti / parova | 104 / 10,816 |
| varijante (`ResolveVariants`) [s] | 0.1 |
| **parovi (`PreparePairs`), zidno [min]** | **17.8** |
| parovi, CPU [min] → jezgri u prosjeku | 17.1 → 0.96 |
| cijela priprema, zidno [min] / CPU [min] | 17.8 / 17.1 |

## 2. Parovi koje `Arrange` stvarno traži

Produkcijski `Arrange`: Success, 52 komada, 1.4 s. Sonda (1:1, trake po Y) s bilježenjem: gate ✓ raspored identičan produkciji.

| mjera | vrijednost |
|---|---|
| zahtjeva `Get` (s ponavljanjem) | 2,652 |
| **različitih (nepomični, pomični) parova** | **2,652** |
| udio od pripremljenih 10,816 | **24.5 %** |
| analitička procjena 2 · N · (N − 1) / 2 (N = 52) | 2,652 (podudara se) |
| različitih varijanti kao nepomični / pomični | 51 / 102 (od 104) |
| parova varijante same sa sobom među traženima | 0 |

## 3. Izračun parova: slijedno i paralelno (`Parallel.For`, 12 jezgri; samo sonda)

Gate: obris svakog para bit-identičan obrisu iz produkcijskog skupa (`NfpRegion.Outline`, svaki vrh).

| skup parova | način | n | zidno [s] | CPU [s] | jezgri u prosjeku | ubrzanje prema slijednom | različitih obrisa |
|---|---|---|---|---|---|---|---|
| svi (produkcijski `PreparePairs`) | slijedno | 10,816 | 1065.6 | 1025.5 | 0.96 | 1,0× | — (referenca) |
| svi | **paralelno** | 10,816 | **902.4** | 2223.1 | 2.46 | **1.2×** | 0 |
| traženi | slijedno | 2,652 | 225.6 | 222.3 | 0.99 | 1,0× | 0 |
| traženi | **paralelno** | 2,652 | **222.5** | 542.1 | 2.44 | **1.0×** | 0 |

Sažetak: danas 17.8 min (svi, slijedno) → samo traženi parovi slijedno 3.8 min → traženi paralelno **223 s**. (Hipotetski redoslijed dobitaka; ništa od toga nije u produkciji.)

**Gate: PROŠAO** — sonda daje raspored identičan produkciji; svi ponovno izračunati obrisi bit-identični pripremljenima (slijedno i paralelno).

> Samo mjerenje. Lijeni NFP i paralelizam su zasebne odluke s GO-om; `NestingCollisionService` i produkcija nisu dirani.
