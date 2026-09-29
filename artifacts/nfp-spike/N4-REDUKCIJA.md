# N4.d2 — DP + arc tolerancija zajedno

Razmak **5 mm** (offset 2.5 mm), tessellacija 0.05 mm, DP ε **0.05 mm**, arc **0.10 mm**.

**Baseline** je ono što aplikacija radi danas: sirovi obris → napuhivanje sa zadanom
Clipperovom arc tolerancijom. Sve se uspoređuje s njim.

`Δ` je Hausdorff **konačnog izlaza prema baselineu**, a ne zbroj pojedinačnih
tolerancija. Zbroj (0.05 + 0.10) je gornja ograda koja vrijedi samo ako se pogreške
akumuliraju u istom smjeru na istom mjestu — mjerenje pokazuje događa li se to.

## LUBANJA_VW_200x190.dxf

Sirovi obris: **720** točaka; nakon DP(0.05): **274** točaka.

| varijanta | točaka | bounds [mm] | površina [mm²] | Δ vs baseline [mm] | NFP ÷ sonda [ms] |
|---|---|---|---|---|---|
| baseline (danas) | 886 | 204.999 × 193.388 | 28169.22 | — | 773.37 |
| samo arc 0.10 | 843 | 204.999 × 193.388 | 28168.86 | 0.0989 | 566.23 |
| samo DP 0.05 | 414 | 204.999 × 193.387 | 28163.26 | 0.0496 | 97.52 |
| **DP + arc** | 323 | 204.999 × 193.387 | 28162.53 | 0.0998 | 83.79 |

## sub_93x51.dxf

Sirovi obris: **28** točaka; nakon DP(0.05): **28** točaka.

| varijanta | točaka | bounds [mm] | površina [mm²] | Δ vs baseline [mm] | NFP ÷ sonda [ms] |
|---|---|---|---|---|---|
| baseline (danas) | 100 | 97.862 × 55.916 | 5422.59 | — | 23.79 |
| samo arc 0.10 | 56 | 97.862 × 55.916 | 5422.45 | 0.0222 | 22.89 |
| samo DP 0.05 | 100 | 97.862 × 55.916 | 5422.59 | 0 | 12.36 |
| **DP + arc** | 56 | 97.862 × 55.916 | 5422.45 | 0.0222 | 2.64 |

## Teški par — `LUBANJA ÷ LUBANJA` nakon DP + arc

Puni obris (886 + 886) nije završio ni nakon **122 s**. Ovdje ide reducirani.

**Jedno mjerenje, bez zagrijavanja i bez ponavljanja** — traži se red veličine, nije
statistički benchmark.

| ulaz | NFP točaka | vrijeme |
|---|---|---|
| 323 + 323 točaka | 610 | **48.88 s** |

> Iz ovoga se NE zaključuje produkcijska politika. Utvrđuje se samo je li nesting
> geometriji dopušteno imati zasebne, mjerljive redukcijske korake prije NFP-a i
> koliki obris tada ostaje. Odluka o `NestingGeometryOptions` dolazi poslije.
