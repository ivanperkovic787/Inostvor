# N4.3 — trošak NFP-a

Generirano iz `NfpBenchmarkTests`. **Mjerenje, ne test** — nema pragova.

Konfiguracija: bez debuggera, 12 jezgri, .NET 9.0.17.

> Brojke su iz **Debug** builda ako je tako pokrenuto — Release je osjetno brži.
> Relativni odnosi (prvi poziv ÷ keš, jednostavan ÷ složen oblik) su pouzdaniji od apsolutnih.

## 1. Generiranje nesting geometrije (N1)

| dio | točaka | vrijeme [ms] |
|---|---|---|
| 1.dxf | 56 | 3.91 |
| sub_93x51.dxf | 100 | 20.17 |
| fi55.dxf | 106 | 3.16 |
| LUBANJA_VW_200x190.dxf | 886 | 68.83 |

## 2. NFP po paru

| par | A+B točaka | NFP točaka | prvi [ms] | iz keša [µs] | NFP/s | Forbids [µs] |
|---|---|---|---|---|---|---|
| 1.dxf ÷ 1.dxf | 56+56 | 112 | 120.1 | 0.978 | 8 | 1.48 |
| sub_93x51.dxf ÷ fi55.dxf | 100+106 | 222 | 387.05 | 0.476 | 3 | 0.727 |
| fi55.dxf ÷ fi55.dxf | 106+106 | 248 | 798.56 | 0.253 | 1 | 1.69 |
| LUBANJA_VW_200x190.dxf ÷ sub_93x51.dxf | 886+100 | 872 | 4890.25 | 0.123 | 0 | 4.679 |

## 3. Krivulja skaliranja — trošak po broju točaka

Krugovi tesselirani na kontrolirani broj točaka, par jednake složenosti.
`MinkowskiDiff` je O(n·m), pa je ovo krivulja koja odlučuje smije li N5 računati NFP
tijekom pretrage ili obris prvo treba pojednostaviti.

| točaka po obrisu | parova/s | jedan NFP [ms] | NFP točaka |
|---|---|---|---|
| 16 | 1262 | 0.79 | 33 |
| 32 | 203 | 4.93 | 74 |
| 64 | 39 | 25.61 | 147 |
| 128 | 5 | 196.78 | 308 |
| 256 | 1 | 1271.38 | 623 |

**Mjereno i prekinuto:** `LUBANJA ÷ LUBANJA` (886 + 886 točaka) nije završio ni nakon
**122 sekunde**. Pri toleranciji 0.05 mm taj dio daje 886 točaka obrisa — dakle stvarni
dijelovi sami po sebi padaju izvan upotrebljivog područja.

Udvostručenje broja točaka poskupljuje izračun **~8×**, dakle trošak ide po približno
**(n·m)^1.5**, a ne po n·m. Ekstrapolacija s 256 na 886 točaka daje ~50 s po jednom NFP-u,
što je u skladu s prekinutim mjerenjem.

## 4. Rotacije (svaki kut = vlastiti NFP)

| kutova | NFP izračuna | ukupno [ms] |
|---|---|---|
| 2 | 2 | 232.87 |
| 4 | 4 | 380.47 |
| 8 | 8 | 836.23 |

## 5. Simulacija lima — N parova bez keša naspram s kešem

Novi dio protiv svih već postavljenih: **N-ti dio traži N−1 NFP-a**, pa cijeli lim
od N dijelova traži N(N−1)/2 izračuna ako su svi različiti. Kad se ISTI dio ponavlja,
keš po ključu svodi to na broj RAZLIČITIH parova geometrija.

| dijelova | različitih oblika | izračuna bez keša | izračuna s kešem | vrijeme [ms] |
|---|---|---|---|---|
| 10 | 3 | 45 | 9 | 1178.09 |
| 50 | 3 | 1225 | 9 | 1153.63 |
| 100 | 3 | 4950 | 9 | 1150.9 |
