# S1 — povreda razmaka: mjerenje prije odluke

Generirano: 2026-10-02 23:15 — `NestingSpacingS1Tests` (trait `Mjerenje`). **Produkcija nije mijenjana.** S = 5 mm, margina 10 mm, kutovi [0°, 90°]. Jedno pokretanje.

- **d** = najmanja udaljenost svih zatvorenih obrisa (vanjskih i rupa) dvaju komada; parovi u koliziji (H3 `Overlaps`) se ne mjere (kolizija ima prednost);
- **susjed** = d_točno < S + 0.5 mm (NFP susjedi bi idealno bili točno na S); **nesusjed** = ostali (okviri udaljeni ≥ S + 5 mm se ne mjere — d je sigurno veći);
- **točno** = analitička udaljenost segment–segment (referenca); **t = …** = tesselirani lukovi pa pravac–pravac;
- **oznaka** pri τ: d_metoda < S − τ;
- **kontrola**: |d_t − d_točno| ≤ 2t za svaki izmjereni par i svaki t (inače brojke ne vrijede).

## K — katalog 10 × 4, NFP, lim 800 × 800 — 40 komada

Parova: kolizija (H3) 0; daleko (okviri ≥ S + 5) 702; izmjereno 78 → susjeda 71, nesusjeda 7.

**d − S [mm]** (min / p5 / median):

| skupina | točno | t = 0,05 | t = 0,01 | t = 0,001 |
|---|---|---|---|---|
| susjedi (n = 71) | -0.0829 / -0.0751 / -0.0228 | -0.0150 / -0.0052 / -0.0008 | -0.0734 / -0.0662 / -0.0226 | -0.0819 / -0.0751 / -0.0224 |
| nesusjedi (n = 7) | +2.4003 / +2.4003 / +4.1573 | +2.4293 / +2.4293 / +4.1698 | +2.4101 / +2.4101 / +4.1598 | +2.4012 / +2.4012 / +4.1576 |

**Označeno na mirnom rasporedu** — parova / komada (lažne uzbune ako je raspored ispravan):

| metoda | τ = 0 | τ = 0.02 | τ = 0.05 | τ = 0.1 | τ = 0.15 |
|---|---|---|---|---|---|
| točno | 54 / 38 | 37 / 33 | 18 / 24 | 0 / 0 | 0 / 0 |
| t = 0.05 | 49 / 37 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| t = 0.01 | 52 / 38 | 36 / 33 | 8 / 12 | 0 / 0 | 0 / 0 |
| t = 0.001 | 54 / 38 | 37 / 33 | 16 / 20 | 0 / 0 | 0 / 0 |

**Namjerno približeni susjedi** — komad j pomaknut za Δ prema najbližoj točki komada i (smjer točne najbliže dužine). Prava povreda = S − d_točno nakon pomaka. Otkriveno = d_metoda < S − τ:

| Δ [mm] | n (kolizija preskočena) | S − d_točno median | τ = 0: točno / t 0,05 / t 0,01 | τ = 0.02: točno / t 0,05 / t 0,01 | τ = 0.05: točno / t 0,05 / t 0,01 | τ = 0.1: točno / t 0,05 / t 0,01 | τ = 0.15: točno / t 0,05 / t 0,01 |
|---|---|---|---|---|---|---|---|
| 0.05 | 71 (0) | 0.0728 | 70 / 70 / 70 | 70 / 70 / 70 | 59 / 54 / 57 | 16 / 0 / 8 | 0 / 0 / 0 |
| 0.1 | 71 (0) | 0.1228 | 71 / 71 / 71 | 70 / 70 / 70 | 70 / 70 / 70 | 66 / 61 / 64 | 16 / 0 / 8 |
| 0.2 | 71 (0) | 0.2228 | 71 / 71 / 71 | 71 / 71 / 71 | 71 / 71 / 71 | 71 / 71 / 71 | 70 / 70 / 70 |
| 0.5 | 71 (0) | 0.5228 | 71 / 71 / 71 | 71 / 71 / 71 | 71 / 71 / 71 | 71 / 71 / 71 | 71 / 71 / 71 |
| 1 | 71 (0) | 1.0228 | 71 / 71 / 71 | 71 / 71 / 71 | 71 / 71 / 71 | 71 / 71 / 71 | 71 / 71 / 71 |
| 2 | 71 (0) | 2.0228 | 71 / 71 / 71 | 71 / 71 / 71 | 71 / 71 / 71 | 71 / 71 / 71 | 71 / 71 / 71 |

**Vrijeme provjere razmaka po obnovi** (samo dodatak: odluka d < S − 0.1 za parove čiji su okviri bliži od S i nisu u koliziji; transformacija kontura i H3 `Overlaps` su IZVAN štoperice jer ih produkcija već ima; tesselacija svih komada je UNUTAR štoperice):

| obnove | n | točno [ms] median / p95 / max | tesselirano t = 0,05 [ms] median / p95 / max | parova-kandidata median / max |
|---|---|---|---|---|
| mirno | 5 | 0.107 / 0.116 / 0.116 | 0.467 / 2.1 / 2.1 | 75 / 75 |
| povlačenje | 800 | 0.05 / 0.12 / 0.383 | 0.191 / 0.543 / 1.533 | 73 / 77 |

Povlačenje (20 × 5 mm udesno po komadu): obnova s barem jednom povredom razmaka (točno, τ = 0.1): 300 / 800.

## LUBANJA — 3 + 12 utora + 2 sub, NFP, lim 1500 × 500 — 17 komada

Parova: kolizija (H3) 0; daleko (okviri ≥ S + 5) 119; izmjereno 17 → susjeda 17, nesusjeda 0.

**d − S [mm]** (min / p5 / median):

| skupina | točno | t = 0,05 | t = 0,01 | t = 0,001 |
|---|---|---|---|---|
| susjedi (n = 17) | -0.0821 / -0.0821 / -0.0036 | -0.0036 / -0.0036 / -0.0036 | -0.0660 / -0.0660 / -0.0036 | -0.0803 / -0.0803 / -0.0036 |
| nesusjedi | — | — | — | — |

**Označeno na mirnom rasporedu** — parova / komada (lažne uzbune ako je raspored ispravan):

| metoda | τ = 0 | τ = 0.02 | τ = 0.05 | τ = 0.1 | τ = 0.15 |
|---|---|---|---|---|---|
| točno | 11 / 11 | 2 / 3 | 2 / 3 | 0 / 0 | 0 / 0 |
| t = 0.05 | 11 / 11 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| t = 0.01 | 11 / 11 | 2 / 3 | 2 / 3 | 0 / 0 | 0 / 0 |
| t = 0.001 | 11 / 11 | 2 / 3 | 2 / 3 | 0 / 0 | 0 / 0 |

**Namjerno približeni susjedi** — komad j pomaknut za Δ prema najbližoj točki komada i (smjer točne najbliže dužine). Prava povreda = S − d_točno nakon pomaka. Otkriveno = d_metoda < S − τ:

| Δ [mm] | n (kolizija preskočena) | S − d_točno median | τ = 0: točno / t 0,05 / t 0,01 | τ = 0.02: točno / t 0,05 / t 0,01 | τ = 0.05: točno / t 0,05 / t 0,01 | τ = 0.1: točno / t 0,05 / t 0,01 | τ = 0.15: točno / t 0,05 / t 0,01 |
|---|---|---|---|---|---|---|---|
| 0.05 | 17 (0) | 0.0536 | 17 / 17 / 17 | 17 / 17 / 17 | 11 / 11 / 11 | 2 / 0 / 2 | 0 / 0 / 0 |
| 0.1 | 17 (0) | 0.1036 | 17 / 17 / 17 | 17 / 17 / 17 | 17 / 17 / 17 | 11 / 11 / 11 | 2 / 0 / 2 |
| 0.2 | 17 (0) | 0.2036 | 17 / 17 / 17 | 17 / 17 / 17 | 17 / 17 / 17 | 17 / 17 / 17 | 17 / 17 / 17 |
| 0.5 | 17 (0) | 0.5036 | 17 / 17 / 17 | 17 / 17 / 17 | 17 / 17 / 17 | 17 / 17 / 17 | 17 / 17 / 17 |
| 1 | 17 (0) | 1.0036 | 17 / 17 / 17 | 17 / 17 / 17 | 17 / 17 / 17 | 17 / 17 / 17 | 17 / 17 / 17 |
| 2 | 17 (0) | 2.0036 | 17 / 17 / 17 | 17 / 17 / 17 | 17 / 17 / 17 | 17 / 17 / 17 | 17 / 17 / 17 |

**Vrijeme provjere razmaka po obnovi** (samo dodatak: odluka d < S − 0.1 za parove čiji su okviri bliži od S i nisu u koliziji; transformacija kontura i H3 `Overlaps` su IZVAN štoperice jer ih produkcija već ima; tesselacija svih komada je UNUTAR štoperice):

| obnove | n | točno [ms] median / p95 / max | tesselirano t = 0,05 [ms] median / p95 / max | parova-kandidata median / max |
|---|---|---|---|---|
| mirno | 5 | 0.062 / 0.065 / 0.065 | 0.346 / 0.866 / 0.866 | 15 / 15 |
| povlačenje | 340 | 0.056 / 0.066 / 0.256 | 0.313 / 1.273 / 23.494 | 13 / 16 |

Povlačenje (20 × 5 mm udesno po komadu): obnova s barem jednom povredom razmaka (točno, τ = 0.1): 38 / 340.

## D — DXFPAR, NFP, lim 2000 × 500 — 9 komada

Parova: kolizija (H3) 0; daleko (okviri ≥ S + 5) 25; izmjereno 11 → susjeda 7, nesusjeda 4.

**d − S [mm]** (min / p5 / median):

| skupina | točno | t = 0,05 | t = 0,01 | t = 0,001 |
|---|---|---|---|---|
| susjedi (n = 7) | -0.0791 / -0.0791 / -0.0340 | -0.0016 / -0.0016 / -+0.0000 | -0.0742 / -0.0742 / -0.0327 | -0.0783 / -0.0783 / -0.0337 |
| nesusjedi (n = 4) | +15.0000 / +15.0000 / +15.0000 | +15.0000 / +15.0000 / +15.0000 | +15.0000 / +15.0000 / +15.0000 | +15.0000 / +15.0000 / +15.0000 |

**Označeno na mirnom rasporedu** — parova / komada (lažne uzbune ako je raspored ispravan):

| metoda | τ = 0 | τ = 0.02 | τ = 0.05 | τ = 0.1 | τ = 0.15 |
|---|---|---|---|---|---|
| točno | 7 / 8 | 6 / 8 | 3 / 5 | 0 / 0 | 0 / 0 |
| t = 0.05 | 4 / 6 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| t = 0.01 | 7 / 8 | 5 / 7 | 2 / 3 | 0 / 0 | 0 / 0 |
| t = 0.001 | 7 / 8 | 5 / 7 | 3 / 5 | 0 / 0 | 0 / 0 |

**Namjerno približeni susjedi** — komad j pomaknut za Δ prema najbližoj točki komada i (smjer točne najbliže dužine). Prava povreda = S − d_točno nakon pomaka. Otkriveno = d_metoda < S − τ:

| Δ [mm] | n (kolizija preskočena) | S − d_točno median | τ = 0: točno / t 0,05 / t 0,01 | τ = 0.02: točno / t 0,05 / t 0,01 | τ = 0.05: točno / t 0,05 / t 0,01 | τ = 0.1: točno / t 0,05 / t 0,01 | τ = 0.15: točno / t 0,05 / t 0,01 |
|---|---|---|---|---|---|---|---|
| 0.05 | 7 (0) | 0.0840 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 4 / 7 | 3 / 0 / 2 | 0 / 0 / 0 |
| 0.1 | 7 (0) | 0.1340 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 3 / 7 | 3 / 0 / 2 |
| 0.2 | 7 (0) | 0.2340 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 7 / 7 |
| 0.5 | 7 (0) | 0.5340 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 7 / 7 |
| 1 | 7 (0) | 1.0340 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 7 / 7 |
| 2 | 7 (0) | 2.0340 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 7 / 7 | 7 / 7 / 7 |

**Vrijeme provjere razmaka po obnovi** (samo dodatak: odluka d < S − 0.1 za parove čiji su okviri bliži od S i nisu u koliziji; transformacija kontura i H3 `Overlaps` su IZVAN štoperice jer ih produkcija već ima; tesselacija svih komada je UNUTAR štoperice):

| obnove | n | točno [ms] median / p95 / max | tesselirano t = 0,05 [ms] median / p95 / max | parova-kandidata median / max |
|---|---|---|---|---|
| mirno | 5 | 0.036 / 0.05 / 0.05 | 0.261 / 0.595 / 0.595 | 11 / 11 |
| povlačenje | 180 | 0.027 / 0.036 / 0.041 | 0.229 / 0.491 / 0.623 | 9 / 11 |

Povlačenje (20 × 5 mm udesno po komadu): obnova s barem jednom povredom razmaka (točno, τ = 0.1): 8 / 180.

## sub + fi55, NFP, lim 2000 × 1000 — 16 komada

Parova: kolizija (H3) 0; daleko (okviri ≥ S + 5) 105; izmjereno 15 → susjeda 15, nesusjeda 0.

**d − S [mm]** (min / p5 / median):

| skupina | točno | t = 0,05 | t = 0,01 | t = 0,001 |
|---|---|---|---|---|
| susjedi (n = 15) | -0.0520 / -0.0520 / -0.0476 | -0.0037 / -0.0037 / +0.0007 | -0.0421 / -0.0421 / -0.0377 | -0.0510 / -0.0510 / -0.0466 |
| nesusjedi | — | — | — | — |

**Označeno na mirnom rasporedu** — parova / komada (lažne uzbune ako je raspored ispravan):

| metoda | τ = 0 | τ = 0.02 | τ = 0.05 | τ = 0.1 | τ = 0.15 |
|---|---|---|---|---|---|
| točno | 8 / 9 | 8 / 9 | 7 / 8 | 0 / 0 | 0 / 0 |
| t = 0.05 | 7 / 8 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| t = 0.01 | 8 / 9 | 8 / 9 | 0 / 0 | 0 / 0 | 0 / 0 |
| t = 0.001 | 8 / 9 | 8 / 9 | 7 / 8 | 0 / 0 | 0 / 0 |

**Namjerno približeni susjedi** — komad j pomaknut za Δ prema najbližoj točki komada i (smjer točne najbliže dužine). Prava povreda = S − d_točno nakon pomaka. Otkriveno = d_metoda < S − τ:

| Δ [mm] | n (kolizija preskočena) | S − d_točno median | τ = 0: točno / t 0,05 / t 0,01 | τ = 0.02: točno / t 0,05 / t 0,01 | τ = 0.05: točno / t 0,05 / t 0,01 | τ = 0.1: točno / t 0,05 / t 0,01 | τ = 0.15: točno / t 0,05 / t 0,01 |
|---|---|---|---|---|---|---|---|
| 0.05 | 15 (0) | 0.0976 | 15 / 15 / 15 | 15 / 15 / 15 | 8 / 7 / 8 | 7 / 0 / 0 | 0 / 0 / 0 |
| 0.1 | 15 (0) | 0.1476 | 15 / 15 / 15 | 15 / 15 / 15 | 15 / 15 / 15 | 8 / 7 / 8 | 7 / 0 / 0 |
| 0.2 | 15 (0) | 0.2476 | 15 / 15 / 15 | 15 / 15 / 15 | 15 / 15 / 15 | 15 / 15 / 15 | 15 / 15 / 15 |
| 0.5 | 15 (0) | 0.5476 | 15 / 15 / 15 | 15 / 15 / 15 | 15 / 15 / 15 | 15 / 15 / 15 | 15 / 15 / 15 |
| 1 | 15 (0) | 1.0476 | 15 / 15 / 15 | 15 / 15 / 15 | 15 / 15 / 15 | 15 / 15 / 15 | 15 / 15 / 15 |
| 2 | 15 (0) | 2.0476 | 15 / 15 / 15 | 15 / 15 / 15 | 15 / 15 / 15 | 15 / 15 / 15 | 15 / 15 / 15 |

**Vrijeme provjere razmaka po obnovi** (samo dodatak: odluka d < S − 0.1 za parove čiji su okviri bliži od S i nisu u koliziji; transformacija kontura i H3 `Overlaps` su IZVAN štoperice jer ih produkcija već ima; tesselacija svih komada je UNUTAR štoperice):

| obnove | n | točno [ms] median / p95 / max | tesselirano t = 0,05 [ms] median / p95 / max | parova-kandidata median / max |
|---|---|---|---|---|
| mirno | 5 | 0.006 / 0.007 / 0.007 | 0.24 / 0.781 / 0.781 | 8 / 8 |
| povlačenje | 320 | 0.006 / 0.013 / 0.087 | 0.213 / 1.093 / 9.591 | 7 / 9 |

Povlačenje (20 × 5 mm udesno po komadu): obnova s barem jednom povredom razmaka (točno, τ = 0.1): 20 / 320.

## K — katalog 10 × 4, Row (gabaritni), lim 1500 × 1500 — 40 komada

Parova: kolizija (H3) 0; daleko (okviri ≥ S + 5) 724; izmjereno 56 → susjeda 45, nesusjeda 11.

**d − S [mm]** (min / p5 / median):

| skupina | točno | t = 0,05 | t = 0,01 | t = 0,001 |
|---|---|---|---|---|
| susjedi (n = 45) | +0.0000 / +0.0000 / +0.0000 | +0.0000 / +0.0000 / +0.0000 | +0.0000 / +0.0000 / +0.0000 | +0.0000 / +0.0000 / +0.0000 |
| nesusjedi (n = 11) | +2.8825 / +2.8825 / +7.6498 | +2.9250 / +2.9250 / +7.7403 | +2.8924 / +2.8924 / +7.6627 | +2.8834 / +2.8834 / +7.6506 |

**Označeno na mirnom rasporedu** — parova / komada (lažne uzbune ako je raspored ispravan):

| metoda | τ = 0 | τ = 0.02 | τ = 0.05 | τ = 0.1 | τ = 0.15 |
|---|---|---|---|---|---|
| točno | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| t = 0.05 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| t = 0.01 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| t = 0.001 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |

**Namjerno približeni susjedi** — komad j pomaknut za Δ prema najbližoj točki komada i (smjer točne najbliže dužine). Prava povreda = S − d_točno nakon pomaka. Otkriveno = d_metoda < S − τ:

| Δ [mm] | n (kolizija preskočena) | S − d_točno median | τ = 0: točno / t 0,05 / t 0,01 | τ = 0.02: točno / t 0,05 / t 0,01 | τ = 0.05: točno / t 0,05 / t 0,01 | τ = 0.1: točno / t 0,05 / t 0,01 | τ = 0.15: točno / t 0,05 / t 0,01 |
|---|---|---|---|---|---|---|---|
| 0.05 | 45 (0) | 0.0500 | 44 / 44 / 44 | 44 / 38 / 44 | 12 / 11 / 11 | 0 / 0 / 0 | 0 / 0 / 0 |
| 0.1 | 45 (0) | 0.1000 | 44 / 44 / 44 | 44 / 44 / 44 | 44 / 44 / 44 | 20 / 17 / 17 | 0 / 0 / 0 |
| 0.2 | 45 (0) | 0.2000 | 44 / 44 / 44 | 44 / 44 / 44 | 44 / 44 / 44 | 44 / 44 / 44 | 44 / 44 / 44 |
| 0.5 | 45 (0) | 0.5000 | 45 / 45 / 45 | 45 / 45 / 45 | 45 / 45 / 45 | 45 / 45 / 45 | 45 / 45 / 45 |
| 1 | 45 (0) | 1.0000 | 45 / 45 / 45 | 45 / 45 / 45 | 45 / 45 / 45 | 45 / 45 / 45 | 45 / 45 / 45 |
| 2 | 45 (0) | 2.0000 | 45 / 45 / 45 | 45 / 45 / 45 | 45 / 45 / 45 | 45 / 45 / 45 | 45 / 45 / 45 |

**Vrijeme provjere razmaka po obnovi** (samo dodatak: odluka d < S − 0.1 za parove čiji su okviri bliži od S i nisu u koliziji; transformacija kontura i H3 `Overlaps` su IZVAN štoperice jer ih produkcija već ima; tesselacija svih komada je UNUTAR štoperice):

| obnove | n | točno [ms] median / p95 / max | tesselirano t = 0,05 [ms] median / p95 / max | parova-kandidata median / max |
|---|---|---|---|---|
| mirno | 5 | 0.006 / 0.01 / 0.01 | 0.094 / 0.097 / 0.097 | 56 / 56 |
| povlačenje | 800 | 0.004 / 0.008 / 0.015 | 0.09 / 0.117 / 0.493 | 54 / 57 |

Povlačenje (20 × 5 mm udesno po komadu): obnova s barem jednom povredom razmaka (točno, τ = 0.1): 21 / 800.

## Krug Ø50 u rupi prstena Ø100/Ø60 (rupa + koncentrični lukovi; točno: d = 5 − pomak)

| pomak središta [mm] | očekivano d | točno | t = 0,05 | t = 0,01 | t = 0,001 | kolizija |
|---|---|---|---|---|---|---|
| 0.0 | 5.000 | 5.0000 (luk–luk) | 4.9511 | 4.9901 | 4.9990 | ne |
| 0.1 | 4.900 | 4.9000 (luk–luk) | 4.8655 | 4.8934 | 4.8993 | ne |
| 0.5 | 4.500 | 4.5000 (luk–luk) | 4.4845 | 4.4971 | 4.4997 | ne |
| 2.0 | 3.000 | 3.0000 (luk–luk) | 2.9951 | 2.9990 | 2.9999 | ne |

## Greška tesselacije d_t − d_točno po vrsti najbliže dužine i polumjeru (svi izmjereni parovi)

Pozitivno = tesselacija vidi VEĆU udaljenost (propušta približavanje); negativno = manju (lažna uzbuna). Hausdorffova granica je ±2t.

| najbliža dužina | polumjer [mm] | t [mm] | n | min | median | max |
|---|---|---|---|---|---|---|
| luk–luk | 10 ≤ R < 30 | 0.05 | 141 | -0.04893 | +0.04830 | +0.09381 |
| luk–luk | 10 ≤ R < 30 | 0.01 | 141 | -0.00995 | +0.00949 | +0.01816 |
| luk–luk | 10 ≤ R < 30 | 0.001 | 141 | -0.00100 | +0.00093 | +0.00150 |
| luk–luk | 30 ≤ R < 60 | 0.05 | 71 | +0.03443 | +0.04972 | +0.06313 |
| luk–luk | 30 ≤ R < 60 | 0.01 | 71 | +0.00000 | +0.00993 | +0.01958 |
| luk–luk | 30 ≤ R < 60 | 0.001 | 71 | +0.00048 | +0.00100 | +0.00144 |
| luk–luk | R < 10 | 0.05 | 226 | +0.00000 | +0.03437 | +0.08327 |
| luk–luk | R < 10 | 0.01 | 226 | +0.00000 | +0.00400 | +0.01629 |
| luk–luk | R < 10 | 0.001 | 226 | +0.00000 | +0.00039 | +0.00188 |
| pravac–luk | 10 ≤ R < 30 | 0.05 | 155 | +0.00000 | +0.00000 | +0.04933 |
| pravac–luk | 10 ≤ R < 30 | 0.01 | 155 | +0.00000 | +0.00000 | +0.00991 |
| pravac–luk | 10 ≤ R < 30 | 0.001 | 155 | +0.00000 | +0.00000 | +0.00100 |
| pravac–luk | 30 ≤ R < 60 | 0.05 | 152 | -+0.00000 | +0.01243 | +0.04972 |
| pravac–luk | 30 ≤ R < 60 | 0.01 | 152 | -+0.00000 | +0.00248 | +0.00993 |
| pravac–luk | 30 ≤ R < 60 | 0.001 | 152 | +0.00000 | +0.00025 | +0.00100 |
| pravac–luk | R < 10 | 0.05 | 148 | +0.00000 | +0.00000 | +0.00010 |
| pravac–luk | R < 10 | 0.01 | 148 | +0.00000 | +0.00000 | +0.00906 |
| pravac–luk | R < 10 | 0.001 | 148 | +0.00000 | +0.00000 | +0.00043 |
| pravac–pravac | — (bez luka) | 0.05 | 210 | +0.00000 | +0.00000 | +0.00000 |
| pravac–pravac | — (bez luka) | 0.01 | 210 | +0.00000 | +0.00000 | +0.00000 |
| pravac–pravac | — (bez luka) | 0.001 | 210 | +0.00000 | +0.00000 | +0.00000 |
| — | — (bez luka) | 0.05 | 8 | +0.00000 | +0.00000 | +0.00000 |
| — | — (bez luka) | 0.01 | 8 | +0.00000 | +0.00000 | +0.00000 |
| — | — (bez luka) | 0.001 | 8 | +0.00000 | +0.00000 | +0.00000 |

**Kontrola: PROŠLA** — |d_t − d_točno| ≤ 2t za sve izmjerene parove i sve t. Brojke se smiju tumačiti.

> Samo mjerenje. Prag τ, metoda (točno / tesselirano) i prikaz u UI-ju su zasebne odluke.
