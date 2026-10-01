# N5.7 P3 — faza 4 na K: prostorni indeks (inventar + mjerna proba, samo sonda)

Generirano: 2026-10-01 20:22 — `NfpSearchProbeTests.P3_ProstorniIndeks` (trait `Mjerenje`). **Produkcija nije mijenjana.** Sonda = trenutna produkcija (predfiltar ON, filtar bridova ON, predikat ε ON).

Faza 4 po kandidatu (redom do prvog valjanog): IFP → za svaki NFP test okvira → `PointInPolygon` (svi vrhovi) → ako je unutra, predikat *brid unutar ε* (bridovi do odluke). Hipotetski indeksi su po NFP-u, nad njegovim bridovima, građeni lijeno (prvi PIP) i bez predmemorije među komadima:

- **stablo** — postojeći Kernel `AabbTree<T>` (`Build`, uravnoteženo); PIP = upit zrakom desno od točke, predikat = upit kvadratom ±ε;
- **trake po Y** — ⌊n/4⌋ (najmanje 1) jednakih traka preko okvira NFP-a; PIP = traka točke, predikat = trake u ±ε;
- **idealno** — broj rubova koje bi savršen upit vratio (neovisno o strukturi): za PIP rubovi čiji y-raspon sadrži t.Y i sežu desno od t; za predikat bridovi čiji okvir proširen za ε sadrži t.

Upit vraća nadskup (rezerva 1e-6), a nad vraćenim rubovima ide isti točan test kao danas — odluka je ista po konstrukciji; brojanje to provjerava po svakom upitu.

## 1. Brojanje — K — katalog 10 × 4 (jedan prolaz)

| mjera | vrijednost |
|---|---|
| kandidata obiđenih u fazi 4 | 258,619 |
| testova okvira NFP-a (kandidat u IFP-u × NFP) | 1,794,162 |
| → prošlo okvir = poziva `PointInPolygon` | 254,698 |
| → unutra = poziva predikata ε | 202,345 |
| vrhova obiđenih u PIP (Σ) | 51,706,884 |
| bridova obiđenih u predikatu do odluke (Σ) | 39,108,458 |
| `DistanceTo` | 21,920 |
| neslaganja po upitu (stablo / trake prema gruboj sili): PIP / predikat | 0 / 0 |

## 2. Kandidati (rubovi) po upitu — prije → poslije hipotetskog upita

*Prije* za PIP = svi vrhovi NFP-a; za predikat = bridova obiđeno do odluke (s ranim izlazom). *Poslije* = rubova koje vrati upit, prije točnog testa.

| upit | skup rubova | median | p95 | max | Σ |
|---|---|---|---|---|---|
| PIP | prije (svi vrhovi) | 206 | 256 | 312 | 51,706,884 |
| PIP | idealno (zraka) | 1 | 3 | 5 | 354,076 |
| PIP | stablo | 1 | 3 | 5 | 354,096 |
| PIP | trake po Y | 6 | 35 | 58 | 2,380,604 |
| predikat ε | prije (do odluke) | 200 | 252 | 312 | 39,108,458 |
| predikat ε | idealno (±ε) | 0 | 2 | 4 | 41,743 |
| predikat ε | stablo | 0 | 2 | 4 | 41,759 |
| predikat ε | trake po Y | 4 | 27 | 69 | 1,529,736 |

## 3. Vrijeme — K — katalog 10 × 4, 9 krugova (zagrijano, postave isprepletene u krugu)

p95 po najbližem rangu; uz n = 9 jednak je maksimumu. *Podfaze* = štoperica oko PIP-a i predikata (trošak štoperice je razlika *danas + podfaze* − *danas*). *Ostalo* = faza 4 − PIP − predikat − gradnja (obilazak kandidata, IFP, testovi okvira NFP-a). Gradnja indeksa je UKLJUČENA u fazu 4.

| postava | faza 4 [ms] median / p95 / max | `Arrange` [ms] median / p95 / max | PIP [ms] median | predikat [ms] median | gradnja indeksa [ms] median | ostalo faze 4 [ms] median | NFP-ova indeksirano |
|---|---|---|---|---|---|---|---|
| produkcija (neinstrumentirana) | — | 1761 / 1772 / 1772 | — | — | — | — | — |
| danas | 1242 / 1252 / 1252 | 2762 / 2776 / 2776 | — | — | 0 | — | 0 |
| danas + podfaze | 1256 / 1266 / 1266 | 2780 / 2800 / 2800 | 561 | 636 | 0 | 60 | 0 |
| stablo (AabbTree po NFP-u) | 457 / 465 / 465 | 1976 / 1997 / 1997 | 349 | 52 | 200 | -145 | 1,406 |
| trake po Y (po NFP-u) | 238 / 239 / 239 | 1746 / 1761 / 1761 | 148 | 37 | 84 | -31 | 1,406 |

**Gate: PROŠAO** — raspored identičan produkciji u svim skupovima i krugovima, isti pobjednik i redni broj kao sonda *danas*, 0 neslaganja po upitu. Brojke se smiju tumačiti.

> Mjerna proba. Indeksi postoje samo u sondi; produkcija, API i algoritam nisu mijenjani.
