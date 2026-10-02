# P4d (N5.10) — NFP na zahtjev prema pripremljenom skupu

Generirano: 2026-10-02 06:53. **Produkcijski put (VM) nije mijenjan**; uspoređuje se ista pretraga (`NfpSheetArrangeStrategy`) nad pripremljenim skupom i nad `LazyNfpProvider`. Skupovi: 52 DXF-a (`TestData/ByVendor/DXF`), po jedan komad, lim 8000 × 4000. Razmak 5, margina 10, kutovi [0°, 90°]. Debugger: ne.

| skup | ishod | gate | parova pripremljeno (v²) | parova na zahtjev (izračunato) | udio | pripremljeno: priprema + pretraga [s] | na zahtjev: varijante + pretraga [s] | ubrzanje |
|---|---|---|---|---|---|---|---|---|
| 52 DXF-a | Success, 52 | ✓ | 10,816 | 2,652 (2,652) | 24.5 % | 932.5 | 227.0 | **4.1×** |

**Gate: PROŠAO** — za svaki skup isti ishod i isti položaj, kut i okvir svakog komada (bitno jednako).

> Mjerenje dizajna N5.10. Migracija VM-a i revizija N5.4 su zasebni koraci s GO-om.
