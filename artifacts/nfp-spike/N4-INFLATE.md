# N4.d — arc tolerancija zaobljenog spoja u `spacing/2` offsetu

Razmak **5 mm**, dakle offset **2.5 mm**, `JoinType.Round`, tessellacija 0.05 mm.

`arc = default` je Clipperova zadana vrijednost — ono što aplikacija radi danas.
Ostali redovi postavljaju odstupanje zaobljenja eksplicitno.

Razlika se mjeri **obostrano** (Hausdorff): najveća udaljenost točke jednog prstena
do granice drugog, u oba smjera. Jednosmjerna mjera bi propustila slučaj u kojem
grublji prsten preskoči detalj.

## 1.dxf — sirovi obris 4 točaka

| arc [mm] | točaka | bounds [mm] | površina [mm²] | Δ od default [mm] | NFP ÷ sonda [ms] | NFP ÷ sebe [ms] |
|---|---|---|---|---|---|---|
| 0.50 | 12 | 55 × 25 | 1365.5 | 0.4996 | 2.36 | 13.28 |
| 0.25 | 12 | 55 × 25 | 1367.56 | 0.2465 | 3.01 | 6.48 |
| 0.10 | 16 | 55 × 25 | 1368.72 | 0.0985 | 2.8 | 1.79 |
| **default** | 56 | 55 × 25 | 1369.58 | — | 21.79 | 170 |

## fi55.dxf — sirovi obris 53 točaka

| arc [mm] | točaka | bounds [mm] | površina [mm²] | Δ od default [mm] | NFP ÷ sonda [ms] | NFP ÷ sebe [ms] |
|---|---|---|---|---|---|---|
| 0.50 | 106 | 59.95 × 59.97 | 2821.57 | 0 | 191.13 | 1507.99 |
| 0.25 | 106 | 59.95 × 59.97 | 2821.57 | 0 | 47.33 | 941.06 |
| 0.10 | 106 | 59.95 × 59.97 | 2821.57 | 0 | 43.47 | 839.96 |
| **default** | 106 | 59.95 × 59.97 | 2821.57 | — | 35.98 | 765.44 |

## sub_93x51.dxf — sirovi obris 28 točaka

| arc [mm] | točaka | bounds [mm] | površina [mm²] | Δ od default [mm] | NFP ÷ sonda [ms] | NFP ÷ sebe [ms] |
|---|---|---|---|---|---|---|
| 0.50 | 56 | 97.86 × 55.92 | 5422.45 | 0.0222 | 12.73 | 57.96 |
| 0.25 | 56 | 97.86 × 55.92 | 5422.45 | 0.0222 | 2.92 | 57.72 |
| 0.10 | 56 | 97.86 × 55.92 | 5422.45 | 0.0222 | 10.93 | 34.82 |
| **default** | 100 | 97.86 × 55.92 | 5422.59 | — | 28.27 | 409.76 |

## LUBANJA_VW_200x190.dxf — sirovi obris 720 točaka

| arc [mm] | točaka | bounds [mm] | površina [mm²] | Δ od default [mm] | NFP ÷ sonda [ms] | NFP ÷ sebe [ms] |
|---|---|---|---|---|---|---|
| 0.50 | 842 | 205 × 193.39 | 28168.6 | 0.2487 | 437.37 | preskočeno |
| 0.25 | 843 | 205 × 193.39 | 28168.61 | 0.246 | 458.99 | preskočeno |
| 0.10 | 843 | 205 × 193.39 | 28168.86 | 0.0989 | 455.13 | preskočeno |
| **default** | 886 | 205 × 193.39 | 28169.22 | — | 410.78 | preskočeno |

> **Što ovo NE dokazuje.** Manji broj točaka nije sam po sebi dobar: ako grublje
> zaobljenje pomakne granicu prema van, komadi se smiju postaviti bliže nego što
> razmak dopušta. Stupac `Δ od default` je zato jednako obvezan kao stupac vremena,
> i ulazi u razmak istim jedinicama kao ε iz Douglas-Peuckera.
