# N5.1.3 — ε za provjeru granice NFP-a

Razmak **5 mm**, svaki obris napuhan za 2.5 mm, tessellacija 0.05 mm.

**Istina nije NFP nego stvarna najmanja udaljenost dvaju SIROVIH obrisa.** Ako je
granica NFP-a ispravna, ta udaljenost na njoj iznosi točno `spacing`.

`razmak − spacing` je dakle **greška NFP granice u milimetrima**, i ona je ε.

## sub_93x51.dxf ÷ fi55.dxf

Sirovi obrisi: 28 i 53 točaka. NFP: 222 točaka, uzorkovan svaki 1.

### (a) Kandidati NA granici — vrhovi NFP-a

| uzoraka | min (razmak−spacing) | max | **|max| = ε** |
|---|---|---|---|
| 222 | -0.00905 | +0.00125 | **0.00905** |

### (b)/(c) Pomak po unutrašnjoj i vanjskoj normali brida

| pomak [mm] | unutra: razmak < spacing | van: razmak > spacing | najmanji razmak unutra |
|---|---|---|---|
| 0.001 | 220/222 | 49/222 | 4.9915 |
| 0.01 | 219/222 | 219/222 | 4.9825 |
| 0.1 | 219/222 | 219/222 | 4.8925 |
| 1 | 219/222 | 219/222 | 3.9929 |

## fi55.dxf ÷ fi55.dxf

Sirovi obrisi: 53 i 53 točaka. NFP: 248 točaka, uzorkovan svaki 1.

### (a) Kandidati NA granici — vrhovi NFP-a

| uzoraka | min (razmak−spacing) | max | **|max| = ε** |
|---|---|---|---|
| 248 | -0.00589 | -0.00114 | **0.00589** |

### (b)/(c) Pomak po unutrašnjoj i vanjskoj normali brida

| pomak [mm] | unutra: razmak < spacing | van: razmak > spacing | najmanji razmak unutra |
|---|---|---|---|
| 0.001 | 248/248 | 0/248 | 4.9932 |
| 0.01 | 248/248 | 248/248 | 4.9842 |
| 0.1 | 248/248 | 248/248 | 4.8942 |
| 1 | 248/248 | 248/248 | 3.9942 |

## LUBANJA_VW_200x190.dxf ÷ sub_93x51.dxf

Sirovi obrisi: 720 i 28 točaka. NFP: 872 točaka, uzorkovan svaki 10.

### (a) Kandidati NA granici — vrhovi NFP-a

| uzoraka | min (razmak−spacing) | max | **|max| = ε** |
|---|---|---|---|
| 88 | -0.00992 | +0.00073 | **0.00992** |

### (b)/(c) Pomak po unutrašnjoj i vanjskoj normali brida

| pomak [mm] | unutra: razmak < spacing | van: razmak > spacing | najmanji razmak unutra |
|---|---|---|---|
| 0.001 | 88/88 | 42/88 | 4.9915 |
| 0.01 | 88/88 | 88/88 | 4.9825 |
| 0.1 | 88/88 | 88/88 | 4.8926 |
| 1 | 88/88 | 88/88 | 3.9931 |

## Kako se iz ovoga bira ε

ε mora biti **veći od izmjerenog odstupanja na granici** (stupac (a)), inače pretraga
odbacuje položaje koji su stvarno valjani — a upravo su oni najbolji, jer su komadi
točno na razmaku.

ε mora biti **manji od pomaka pri kojem (b) postaje pouzdan**, inače se stvarno
preklapanje čita kao dodir.

> Pretpostavka `ε < svaka redukcijska tolerancija` NIJE potvrđena unaprijed: odstupanje
> granice dolazi iz tessellacije, napuhivanja i zaobljenja spoja zajedno, pa može biti
> i veće od pojedine tolerancije. Odlučuje stupac (a), ne pravilo.
