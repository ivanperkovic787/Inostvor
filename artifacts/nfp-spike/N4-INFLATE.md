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
| 0.50 | 12 | 55 × 25 | 1365.5 | 0.4996 | 8.61 | 19.96 |
| 0.25 | 12 | 55 × 25 | 1367.56 | 0.2465 | 0.73 | 0.59 |
| 0.10 | 16 | 55 × 25 | 1368.72 | 0.0985 | 1.44 | 5.42 |
| **default** | 56 | 55 × 25 | 1369.58 | — | 19.1 | 164.79 |

## fi55.dxf — sirovi obris 53 točaka

| arc [mm] | točaka | bounds [mm] | površina [mm²] | Δ od default [mm] | NFP ÷ sonda [ms] | NFP ÷ sebe [ms] |
|---|---|---|---|---|---|---|
| 0.50 | 106 | 59.95 × 59.97 | 2821.57 | 0 | 53.39 | 1322.82 |
| 0.25 | 106 | 59.95 × 59.97 | 2821.57 | 0 | 40.64 | 1195.01 |
| 0.10 | 106 | 59.95 × 59.97 | 2821.57 | 0 | 16.36 | 1267.59 |
| **default** | 106 | 59.95 × 59.97 | 2821.57 | — | 23.65 | 1110.52 |

## sub_93x51.dxf — sirovi obris 28 točaka

| arc [mm] | točaka | bounds [mm] | površina [mm²] | Δ od default [mm] | NFP ÷ sonda [ms] | NFP ÷ sebe [ms] |
|---|---|---|---|---|---|---|
| 0.50 | 56 | 97.86 × 55.92 | 5422.45 | 0.0222 | 2.69 | 74.81 |
| 0.25 | 56 | 97.86 × 55.92 | 5422.45 | 0.0222 | 11.85 | 67.37 |
| 0.10 | 56 | 97.86 × 55.92 | 5422.45 | 0.0222 | 1.67 | 52.28 |
| **default** | 100 | 97.86 × 55.92 | 5422.59 | — | 8 | 720.96 |

## LUBANJA_VW_200x190.dxf — sirovi obris 720 točaka

| arc [mm] | točaka | bounds [mm] | površina [mm²] | Δ od default [mm] | NFP ÷ sonda [ms] | NFP ÷ sebe [ms] |
|---|---|---|---|---|---|---|
| 0.50 | 842 | 205 × 193.39 | 28168.6 | 0.2487 | 467.55 | preskočeno |
| 0.25 | 843 | 205 × 193.39 | 28168.61 | 0.246 | 457.03 | preskočeno |
| 0.10 | 843 | 205 × 193.39 | 28168.86 | 0.0989 | 466.51 | preskočeno |
| **default** | 886 | 205 × 193.39 | 28169.22 | — | 506.17 | preskočeno |

> **Što ovo NE dokazuje.** Manji broj točaka nije sam po sebi dobar: ako grublje
> zaobljenje pomakne granicu prema van, komadi se smiju postaviti bliže nego što
> razmak dopušta. Stupac `Δ od default` je zato jednako obvezan kao stupac vremena,
> i ulazi u razmak istim jedinicama kao ε iz Douglas-Peuckera.
