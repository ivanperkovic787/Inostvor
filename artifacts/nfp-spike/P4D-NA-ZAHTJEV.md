# P4d (N5.10) — NFP na zahtjev prema pripremljenom skupu

Generirano: 2026-10-02 20:38. **Produkcijski put (VM) nije mijenjan**; uspoređuje se ista pretraga (`NfpSheetArrangeStrategy`) nad pripremljenim skupom i nad `LazyNfpProvider`. Skupovi: sub + fi55, K, D. Razmak 5, margina 10, kutovi [0°, 90°]. Debugger: ne.

| skup | ishod | gate | parova pripremljeno (v²) | parova na zahtjev (izračunato) | udio | pripremljeno: priprema + pretraga [s] | na zahtjev: varijante + pretraga [s] | ubrzanje |
|---|---|---|---|---|---|---|---|---|
| sub + fi55 | Success, 16 | ✓ | 16 | 6 (6) | 37.5 % | 0.3 | 0.2 | **2.2×** |
| K — katalog 10 × 4 | Success, 40 | ✓ | 400 | 130 (130) | 32.5 % | 5.4 | 2.5 | **2.2×** |
| D — DXFPAR | Success, 9 | ✓ | 100 | 28 (28) | 28.0 % | 49.7 | 13.3 | **3.7×** |

**Gate: PROŠAO** — za svaki skup isti ishod i isti položaj, kut i okvir svakog komada (bitno jednako).

> Mjerenje dizajna N5.10. Migracija VM-a i revizija N5.4 su zasebni koraci s GO-om.
