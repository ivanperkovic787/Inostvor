# N5.6 — Rotacijska deduplikacija: mjerenje prije odluke (nakon C1)

Generirano: 2026-09-30 22:10 — `NfpRotationDedupMeasurementTests` (trait `Mjerenje`). Produkcija nije mijenjana; NFP parovi se računaju C1 (`MinkowskiDiffBlocks`).

Razmak 5 mm, margina 10 mm, kutovi [0°, 90°], tessellacija 0.05 mm. Jedno pokretanje (N4: ~2× rasipanje vremena NFP-a između pokretanja).

- **klasa para** = (otisak nepomičnog, otisak pomičnog, Δ), Δ = kut pomičnog − kut nepomičnog u [0°, 360°); određuje se iz produkcijskog `NestingGeometryKey`, bez geometrijske usporedbe;
- **`PotentialSavedPairTime`** = suma IZMJERENIH vremena parova čija je klasa već viđena ranije u redoslijedu producenta. **Mjerna procjena, ne ostvarena optimizacija**: pretpostavlja besplatnu rotaciju već izračunatog NFP-a i ne provjerava njezinu geometrijsku valjanost;
- **ukupno bez duplikata (gornja granica dobitka)** = ukupno − `PotentialSavedPairTime`.

| skup | komada | varijanti | parova V² | klasa (fpS, fpM, Δ) | duplikata | `ResolveVariants` [ms] | `PreparePairs` [ms] | Σ izmjerenih parova [ms] | **`PotentialSavedPairTime`** [ms] (udio pripreme) | `Arrange` [ms] | **ukupno** [ms] | udio priprema / pretraga | ukupno bez duplikata [ms] | ishod |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| sub + fi55 (baseline) | 16 | 4 | 16 | 12 | 4 | 57 | 989 | 273 | **61** (6.1 %) | 1761 | **2807** | 37.2 % / 62.8 % | 2746 (97.8 % od ukupnog) | Success, 16/16 |
| K — katalog, 10 oblika × 4 | 40 | 20 | 400 | 300 | 100 | 1 | 5206 | 4949 | **1189** (22.8 %) | 25296 | **30503** | 17.1 % / 82.9 % | 29314 (96.1 % od ukupnog) | Success, 40/40 |
| D — DXFPAR0101 × 1, 0102–0105 × 2 | 9 | 10 | 100 | 75 | 25 | 3 | 41249 | 40577 | **10405** (25.2 %) | 5195 | **46447** | 88.8 % / 11.2 % | 36042 (77.6 % od ukupnog) | Success, 9/9 |

> Mjerenje, ne odluka. `PotentialSavedPairTime` je gornja granica pod pretpostavkom besplatne i valjane rotacije NFP-a; stvarni dobitak može biti samo manji.
