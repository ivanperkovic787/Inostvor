# P4e — hladni preslagivanje: paralelni izvor NFP-ova prema slijednom

Generirano: 2026-10-02 20:30. Server GC: **DA**, dretvi: 12, debugger: ne. Razmak 5, margina 10, kutovi [0°, 90°].

| skup | ishod | gate | parova slijedno | parova paralelno | slijedno [s] | paralelno [s] | omjer |
|---|---|---|---|---|---|---|---|
| sub + fi55 | Success, 16 | ✓ | 6 | 6 | 0.8 | 0.5 | **1.7×** |
| K — katalog 10 × 4 | Success, 40 | ✓ | 130 | 130 | 3.4 | 1.6 | **2.1×** |
| D — DXFPAR | Success, 9 | ✓ | 28 | 28 | 13.7 | 10.5 | **1.3×** |
| 52 DXF-a | Success, 52 | ✓ | 2,652 | 2,652 | 359.4 | 80.2 | **4.5×** |

**Gate: PROŠAO** — za svaki skup isti ishod, položaj, kut i okvir svakog komada, isti broj parova.
