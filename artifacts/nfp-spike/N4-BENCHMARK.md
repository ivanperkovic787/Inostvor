# N4.3 — trošak NFP-a

Generirano iz `NfpBenchmarkTests`. **Mjerenje, ne test** — nema pragova.

Konfiguracija: bez debuggera, 12 jezgri, .NET 9.0.17.

> Brojke su iz **Debug** builda ako je tako pokrenuto — Release je osjetno brži.
> Relativni odnosi (prvi poziv ÷ keš, jednostavan ÷ složen oblik) su pouzdaniji od apsolutnih.

## 1. Generiranje nesting geometrije (N1)

| dio | točaka | vrijeme [ms] |
|---|---|---|
| 1.dxf | 56 | 3.18 |
| sub_93x51.dxf | 100 | 20.2 |
| fi55.dxf | 106 | 3.09 |
| LUBANJA_VW_200x190.dxf | 886 | 97.97 |

## 2. NFP po paru

| par | A+B točaka | NFP točaka | prvi [ms] | iz keša [µs] | NFP/s | Forbids [µs] |
|---|---|---|---|---|---|---|
| 1.dxf ÷ 1.dxf | 56+56 | 112 | 147.53 | 0.818 | 7 | 0.572 |
| sub_93x51.dxf ÷ fi55.dxf | 100+106 | 222 | 472.77 | 0.439 | 2 | 2.212 |
| fi55.dxf ÷ fi55.dxf | 106+106 | 248 | 841.01 | 0.219 | 1 | 1.671 |
| LUBANJA_VW_200x190.dxf ÷ sub_93x51.dxf | 886+100 | 872 | 4795.41 | 0.114 | 0 | 4.224 |

## 3. Krivulja skaliranja — trošak po broju točaka

Krugovi tesselirani na kontrolirani broj točaka, par jednake složenosti.
`MinkowskiDiff` je O(n·m), pa je ovo krivulja koja odlučuje smije li N5 računati NFP
tijekom pretrage ili obris prvo treba pojednostaviti.

| točaka po obrisu | parova/s | jedan NFP [ms] | NFP točaka |
|---|---|---|---|
| 16 | 1417 | 0.71 | 33 |
| 32 | 84 | 11.92 | 74 |
| 64 | 40 | 25.27 | 147 |
| 128 | 5 | 182.35 | 308 |
| 256 | 1 | 1349.48 | 623 |

**Mjereno i prekinuto:** `LUBANJA ÷ LUBANJA` (886 + 886 točaka) nije završio ni nakon
**122 sekunde**. Pri toleranciji 0.05 mm taj dio daje 886 točaka obrisa — dakle stvarni
dijelovi sami po sebi padaju izvan upotrebljivog područja.

Udvostručenje broja točaka poskupljuje izračun **~8×**, dakle trošak ide po približno
**(n·m)^1.5**, a ne po n·m. Ekstrapolacija s 256 na 886 točaka daje ~50 s po jednom NFP-u,
što je u skladu s prekinutim mjerenjem.

## 4. Rotacije (svaki kut = vlastiti NFP)

| kutova | NFP izračuna | ukupno [ms] |
|---|---|---|
| 2 | 2 | 214.38 |
| 4 | 4 | 345.35 |
| 8 | 8 | 836.46 |

## 5. Simulacija lima — N parova bez keša naspram s kešem

Novi dio protiv svih već postavljenih: **N-ti dio traži N−1 NFP-a**, pa cijeli lim
od N dijelova traži N(N−1)/2 izračuna ako su svi različiti. Kad se ISTI dio ponavlja,
keš po ključu svodi to na broj RAZLIČITIH parova geometrija.

| dijelova | različitih oblika | izračuna bez keša | izračuna s kešem | vrijeme [ms] |
|---|---|---|---|---|
| 10 | 3 | 45 | 9 | 1177.26 |
| 50 | 3 | 1225 | 9 | 1163.47 |
| 100 | 3 | 4950 | 9 | 1138.02 |
