# N4.3 — trošak NFP-a

Generirano iz `NfpBenchmarkTests`. **Mjerenje, ne test** — nema pragova.

Konfiguracija: bez debuggera, 12 jezgri, .NET 9.0.17.

> Brojke su iz **Debug** builda ako je tako pokrenuto — Release je osjetno brži.
> Relativni odnosi (prvi poziv ÷ keš, jednostavan ÷ složen oblik) su pouzdaniji od apsolutnih.

## 1. Generiranje nesting geometrije (N1)

| dio | točaka | vrijeme [ms] |
|---|---|---|
| 1.dxf | 56 | 3.82 |
| sub_93x51.dxf | 100 | 17.91 |
| fi55.dxf | 106 | 3.2 |
| LUBANJA_VW_200x190.dxf | 886 | 90.89 |

## 2. NFP po paru

| par | A+B točaka | NFP točaka | prvi [ms] | iz keša [µs] | NFP/s | Forbids [µs] |
|---|---|---|---|---|---|---|
| 1.dxf ÷ 1.dxf | 56+56 | 112 | 83.99 | 4.092 | 12 | 0.613 |
| sub_93x51.dxf ÷ fi55.dxf | 100+106 | 222 | 330.16 | 3.155 | 3 | 1.119 |
| fi55.dxf ÷ fi55.dxf | 106+106 | 248 | 925.41 | 0.231 | 1 | 0.986 |
| LUBANJA_VW_200x190.dxf ÷ sub_93x51.dxf | 886+100 | 872 | 4628.73 | 0.111 | 0 | 3.822 |

## 3. Krivulja skaliranja — trošak po broju točaka

Krugovi tesselirani na kontrolirani broj točaka, par jednake složenosti.
`MinkowskiDiff` je O(n·m), pa je ovo krivulja koja odlučuje smije li N5 računati NFP
tijekom pretrage ili obris prvo treba pojednostaviti.

| točaka po obrisu | parova/s | jedan NFP [ms] | NFP točaka |
|---|---|---|---|
| 16 | 1422 | 0.7 | 33 |
| 32 | 162 | 6.19 | 74 |
| 64 | 8 | 118.91 | 147 |
| 128 | 4 | 244.77 | 308 |
| 256 | 1 | 1364.77 | 623 |

**Mjereno i prekinuto:** `LUBANJA ÷ LUBANJA` (886 + 886 točaka) nije završio ni nakon
**122 sekunde**. Pri toleranciji 0.05 mm taj dio daje 886 točaka obrisa — dakle stvarni
dijelovi sami po sebi padaju izvan upotrebljivog područja.

Udvostručenje broja točaka poskupljuje izračun **~8×**, dakle trošak ide po približno
**(n·m)^1.5**, a ne po n·m. Ekstrapolacija s 256 na 886 točaka daje ~50 s po jednom NFP-u,
što je u skladu s prekinutim mjerenjem.

## 4. Rotacije (svaki kut = vlastiti NFP)

| kutova | NFP izračuna | ukupno [ms] |
|---|---|---|
| 2 | 2 | 212.64 |
| 4 | 4 | 364.99 |
| 8 | 8 | 773.82 |

## 5. Simulacija lima — N parova bez keša naspram s kešem

Novi dio protiv svih već postavljenih: **N-ti dio traži N−1 NFP-a**, pa cijeli lim
od N dijelova traži N(N−1)/2 izračuna ako su svi različiti. Kad se ISTI dio ponavlja,
keš po ključu svodi to na broj RAZLIČITIH parova geometrija.

| dijelova | različitih oblika | izračuna bez keša | izračuna s kešem | vrijeme [ms] |
|---|---|---|---|---|
| 10 | 3 | 45 | 9 | 1230.21 |
| 50 | 3 | 1225 | 9 | 1198.76 |
| 100 | 3 | 4950 | 9 | 1112.31 |
