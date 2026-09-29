# N5.4 spike — Inner Fit i kandidatske pozicije

Lim 2000 × 1000 mm, margina 10 mm po strani, razmak 5 mm, ε = 0.02 mm.

`NFP` je vrijeme samog Minkowskog i odvojeno je namjerno — taj trošak već znamo
iz N4 i nije predmet ovog mjerenja.

| par | NFP vrhovi | IFP vrhovi | presjeci | sirovi kandidati | jedinstveni | prihvatljivi | NFP [ms] | generiranje [ms] | validacija [ms] |
|---|---|---|---|---|---|---|---|---|---|
| LUBANJA ÷ LUBANJA (DP 0.05 + arc 0.10) | 610 | 4 | 2 | 616 | 616 | 75 | 60266.63 | 1.08 | 7.2 |
| sub_93x51 ÷ fi55 | 222 | 4 | 2 | 228 | 226 | 41 | 131.52 | 0.19 | 1.47 |

## OGRANIČENJE SPIKEA

Stacionarni komad u ovom eksperimentu **nije bio postavljen u korisnu plohu lima** —
ostao je na sirovim DXF koordinatama. Zbog toga broj presjeka NFP–IFP i broj
prihvatljivih kandidata ovise o proizvoljnom položaju te **nisu valjani** kao mjera
kandidacijske gustoće. Ta će se metrika mjeriti tek u višekomadnom spikeu s konkretnim
rasporedom na limu.

**Nije pogođeno:** broj vrhova NFP-a, broj jedinstvenih kandidata i sva tri vremena.

Mjeren je i samo **jedan par**: presjeka NFP × NFP, koji su u stvarnoj pretrazi glavni
izvor kandidata, ovdje nema.

## Rasipanje NFP vremena

Ista konfiguracija (`DP 0.05 + arc 0.10`, 323 točke) izmjerena je u `N4-REDUKCIJA.md`
kao **28,35 s**, a ovdje kao **55,7 s** — dvostruko. Ovaj spike je zadnji u nizu od šest
mjerenja, pa nasljeđuje GC i JIT stanje. Zaključak: trošak NFP-a ima **~2× rasipanje**
između pokretanja; red veličine (desetci sekundi) stoji, točnija brojka nije upotrebljiva.

## Klasifikacija kandidata

`NfpRegion.Forbids` NIJE korišten: gradi se na `MathUtil.PointInPolygon`, koji za
točke NA RUBU izrijekom kaže da je ponašanje nedefinirano — a kandidati su po
definiciji na rubu. Umjesto toga:

- udaljenost do granice NFP-a **> ε** i točka unutar → **zabranjeno** (preklap);
- udaljenost **≤ ε** → **dodir**, dopušteno (to je najbolji položaj koji postoji);
- izvan NFP-a → dopušteno;
- uz to mora biti unutar IFP-a, uz istu ε toleranciju na rubu.
