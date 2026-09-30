# N5.7 P1b — izmjerena vremenska korist filtra (a) u fazi 2c (samo sonda)

Generirano: 2026-09-30 22:54 — `NfpSearchProbeTests.P1b_Filtar2cVrijeme` (trait `Mjerenje`). **Produkcija nije mijenjana.** Predfiltar ON u obje varijante sonde.

- **filtar (a)**: za par NFP-ova u 2c testiraju se samo bridovi čiji okvir siječe preklapanje okvira para (margina 1e-3); bez nove strukture podataka;
- **gate 1**: identičan raspored prema produkciji (kut + položaj na 1e-4 za svaki `Placement.Id`); **gate 2**: identičan skup kandidata nakon dedupa po (komad, kut), točka po točka, istim redom, prema sondi bez filtra;
- vremena: produkcija zagrijana (jedan prolaz prije mjerenja); obje varijante sonde zagrijane na sub + fi55 prije mjerenja; **vrijeme filtra izdvojeno iz vremena 2c**; jedno pokretanje.

| skup | gate 1 | gate 2 | produkcija zagrijana [ms] | sonda bez filtra [ms] | **sonda s filtrom (a) [ms]** | 2c bez filtra [ms] | **2c s filtrom [ms]** | filtar [ms] | 4 bez / s filtrom [ms] | testova bridova bez → s filtrom | ubrzanje 2c (+ filtar) | ubrzanje `Arrange` (sonda) |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| sub + fi55 | ✓ | ✓ | 1118 | 1034 | **264** | 973 | **198** | 5 | 17 / 17 | 13,225,005 → 2,618,947 | 4.8× | 3.9× |
| K — katalog 10 × 4 | ✓ | ✓ | 22115 | 21015 | **8790** | 13543 | **1269** | 75 | 7218 / 7211 | 182,230,404 → 16,870,976 | 10.1× | 2.4× |
| D — DXFPAR | ✓ | ✓ | 4649 | 4277 | **763** | 4219 | **700** | 5 | 15 / 15 | 55,894,637 → 9,369,647 | 6.0× | 5.6× |

**Gate 1 i gate 2: PROŠLI** u svim skupovima — filtar (a) ne mijenja ni kandidate ni raspored; vremena se smiju tumačiti.

> Sonda je mjerni alat. Produkcijska promjena tek nakon zasebnog mini-GO-a s regresijskim testom.
