# N5.7 P2 — faza 4 (valjanost kandidata): samo brojanje

Generirano: 2026-09-30 23:10 — `NfpSearchProbeTests.P2_Faza4Brojanje` (trait `Mjerenje`). **Produkcija nije mijenjana** (stanje nakon filtra bridova). Sonda = trenutna produkcija (predfiltar ON, filtar bridova ON), gate prema produkciji.

Faza 4 obilazi kandidate po (Y, X) do prvog valjanog. Za kandidata unutar IFP-a: za svaki NFP čiji okvir sadrži točku → `PointInPolygon`; ako je točka unutra → udaljenost do prstena (SVI bridovi); udaljenost > ε odbacuje kandidata, ≤ ε je dopušten kontakt.

- **ušlo u fazu 4** = obiđenih kandidata; **redni pobjednika** = na kojem je mjestu u obilasku pronađen izabrani kandidat (izabrani kut);
- **udaljenosti: odbacile / kontakt** — prve su odlučile (kandidat odbačen), druge nisu promijenile odluku (kandidat ostaje);
- **bridova blizu** = bridovi čiji okvir proširen za ε sadrži točku — samo za njih udaljenost uopće može biti ≤ ε; ostali sigurno daju > ε;
- **redni odbacujućeg NFP-a** = prosječno koji po redu (među NFP-ovima koji prođu okvir) je NFP koji je odbacio kandidata;
- vrijeme faze 4 iz zasebnog prolaza bez P2 brojača.

| skup | gate | faza 4 [ms] | `Arrange` sonda [ms] | udio faze 4 | ušlo u fazu 4 | redni pobjednika (Σ / prosjek po komadu) | odbačeno: IFP / NFP | `PointInPolygon` | → unutra (udaljenosti) | udaljenosti: odbacile / kontakt | bridova u udaljenostima | od toga blizu (≤ ε moguće) | prosj. redni odbacujućeg NFP-a | PIP po odbačenom (NFP) kandidatu |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| sub + fi55 | ✓ | **23** | 427 | 5.49 % | 26,804 | 13,402 / 838 | 26,399 / 373 | 628 | 388 | 373 / 15 | 85,562 | 15 (0.02 %) | 1.6 | 1.7 |
| K — katalog 10 × 4 | ✓ | **9483** | 11993 | 79.07 % | 258,619 | 124,613 / 3115 | 76,696 / 181,843 | 254,698 | 202,345 | 181,843 / 20,502 | 40,733,862 | 41,743 (0.1 %) | 1.4 | 1.4 |
| D — DXFPAR | ✓ | **20** | 1186 | 1.68 % | 21,900 | 10,660 / 1184 | 21,813 / 69 | 144 | 77 | 69 / 8 | 74,069 | 8 (0.01 %) | 1.8 | 2.1 |

**Gate: PROŠAO** — obje varijante sonde daju identičan raspored kao produkcija; brojke se smiju tumačiti.

> Samo brojanje. Iz ovoga se ne izvodi optimizacija bez zasebne odluke (P2b).
