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
| 0.50 | 12 | 55 × 25 | 1365.5 | 0.4996 | 16.27 | 16.28 |
| 0.25 | 12 | 55 × 25 | 1367.56 | 0.2465 | 0.99 | 17.29 |
| 0.10 | 16 | 55 × 25 | 1368.72 | 0.0985 | 1.43 | 1.8 |
| **default** | 56 | 55 × 25 | 1369.58 | — | 53.45 | 347.04 |

## fi55.dxf — sirovi obris 53 točaka

| arc [mm] | točaka | bounds [mm] | površina [mm²] | Δ od default [mm] | NFP ÷ sonda [ms] | NFP ÷ sebe [ms] |
|---|---|---|---|---|---|---|
| 0.50 | 106 | 59.95 × 59.97 | 2821.57 | 0 | 68.24 | 2028.49 |
| 0.25 | 106 | 59.95 × 59.97 | 2821.57 | 0 | 42.93 | 1874.82 |
| 0.10 | 106 | 59.95 × 59.97 | 2821.57 | 0 | 45.34 | 1716.91 |
| **default** | 106 | 59.95 × 59.97 | 2821.57 | — | 27.18 | 1779.14 |

## sub_93x51.dxf — sirovi obris 28 točaka

| arc [mm] | točaka | bounds [mm] | površina [mm²] | Δ od default [mm] | NFP ÷ sonda [ms] | NFP ÷ sebe [ms] |
|---|---|---|---|---|---|---|
| 0.50 | 56 | 97.86 × 55.92 | 5422.45 | 0.0222 | 11.27 | 87.56 |
| 0.25 | 56 | 97.86 × 55.92 | 5422.45 | 0.0222 | 7.44 | 56.58 |
| 0.10 | 56 | 97.86 × 55.92 | 5422.45 | 0.0222 | 3.07 | 73.88 |
| **default** | 100 | 97.86 × 55.92 | 5422.59 | — | 13.6 | 668.12 |

## LUBANJA_VW_200x190.dxf — sirovi obris 720 točaka

| arc [mm] | točaka | bounds [mm] | površina [mm²] | Δ od default [mm] | NFP ÷ sonda [ms] | NFP ÷ sebe [ms] |
|---|---|---|---|---|---|---|
| 0.50 | 842 | 205 × 193.39 | 28168.6 | 0.2487 | 893.88 | preskočeno |
| 0.25 | 843 | 205 × 193.39 | 28168.61 | 0.246 | 723.5 | preskočeno |
| 0.10 | 843 | 205 × 193.39 | 28168.86 | 0.0989 | 906.03 | preskočeno |
| **default** | 886 | 205 × 193.39 | 28169.22 | — | 899.98 | preskočeno |

> **Što ovo NE dokazuje.** Manji broj točaka nije sam po sebi dobar: ako grublje
> zaobljenje pomakne granicu prema van, komadi se smiju postaviti bliže nego što
> razmak dopušta. Stupac `Δ od default` je zato jednako obvezan kao stupac vremena,
> i ulazi u razmak istim jedinicama kao ε iz Douglas-Peuckera.
