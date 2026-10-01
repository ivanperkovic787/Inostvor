# N5.7 P3b — indeks bridova po Y u produkciji: prije → poslije

Generirano: 2026-10-01 20:24 — `NfpSearchProbeTests.P3b_ProdukcijaPrijePoslije` (trait `Mjerenje`). *Prije* = sonda *danas* (stari algoritam bez indeksa, 1:1 prijepis; jedini dodatak su brojači), *poslije* = produkcija `Arrange` s indeksom bridova. 9 isprepletenih krugova po skupu, zagrijano, jedno pokretanje. p95 po najbližem rangu (uz n = 9 = maksimum).

| skup | gate | prije [ms] median / p95 / max | poslije [ms] median / p95 / max | omjer medijana |
|---|---|---|---|---|
| sub + fi55 | ✓ | 247 / 251 / 251 | **252 / 258 / 258** | 1.0× |
| K — katalog 10 × 4 | ✓ | 2789 / 2833 / 2833 | **1718 / 1739 / 1739** | 1.6× |
| D — DXFPAR | ✓ | 752 / 762 / 762 | **741 / 753 / 753** | 1.0× |

**Gate: PROŠAO** — u svakom krugu raspored produkcije s indeksom identičan je starom algoritmu (sonda), na sva tri skupa.
