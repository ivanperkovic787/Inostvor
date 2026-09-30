# N5.7 P2b — faza 4: predikat *postoji brid unutar ε* (samo sonda)

Generirano: 2026-09-30 23:19 — `NfpSearchProbeTests.P2b_PredikatEpsilonVrijeme` (trait `Mjerenje`). **Produkcija nije mijenjana.** Obje varijante sonde = trenutna produkcija (predfiltar ON, filtar bridova ON).

- **prije**: `UdaljenostDoPrstena > ε` — točan minimum preko SVIH bridova (produkcija danas);
- **poslije (P2b)**: *postoji brid unutar ε* — brid čiji okvir proširen za ε ne sadrži točku preskače se bez `DistanceTo`; prvi brid unutar ε završava provjeru. Ista odluka: min ≤ ε ⇔ postoji brid ≤ ε, a takav brid uvijek prođe prošireni okvir;
- **gate 1**: identičan raspored prema produkciji; **gate 2**: za svaki (komad, kut) isti pobjednik faze 4 i isti redni broj pobjednika (dakle iste odluke o svim kandidatima prije njega);
- produkcija zagrijana (jedan prolaz prije mjerenja); obje varijante sonde zagrijane na sub + fi55; jedno pokretanje.

| skup | gate 1 | gate 2 | produkcija zagrijana [ms] | `Arrange` sonda prije → poslije [ms] | **faza 4 prije → poslije [ms]** | `DistanceTo` prije → poslije | bridova preskočeno samo okvirom (poslije) | ubrzanje faze 4 | ubrzanje `Arrange` (sonda) |
|---|---|---|---|---|---|---|---|---|---|
| sub + fi55 | ✓ | ✓ | 346 | 447 → **503** | 25 → **7** | 85,562 → 15 | 83,042 | 3.4× | 0.9× |
| K — katalog 10 × 4 | ✓ | ✓ | 11868 | 12512 → **4210** | 9941 → **1799** | 40,733,862 → 21,920 | 39,086,538 | 5.5× | 3.0× |
| D — DXFPAR | ✓ | ✓ | 1510 | 1168 → **1195** | 20 → **6** | 74,069 → 8 | 72,669 | 3.5× | 1.0× |

**Gate 1 i gate 2: PROŠLI** u svim skupovima — predikat daje iste odluke; vremena se smiju tumačiti.

> Sonda je mjerni alat. Produkcijska promjena tek nakon zasebnog mini-GO-a s regresijskim testom.
