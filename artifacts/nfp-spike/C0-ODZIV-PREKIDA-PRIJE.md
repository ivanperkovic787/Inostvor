# C0 — odziv prekida PRIJE implementacije C (mjerenje, produkcija nepromijenjena)

Generirano: 2026-10-03 21:19:47. Stanje: **završeno**. Server GC: ne, dretvi: 12. Vremena od početka rada; elapsed_after_cancel = cancel_observed_at − cancel_requested_at. Tvrdi limit čekanja: veliki lim 5 min, izvorni grunf 60 s. Bez kriterija prihvaćanja.

Veliki lim: 59 dijelova / 3 zaključana, 8000 × 4000, [0°, 90°], s A (produkcija), svaki put hladan izvor. Izvorni grunf: A isključen (t = 0), jedan par kroz produkcijski lijeni izvor; nedovršeni par nakon timeouta računa dalje u pozadini (zato ide zadnji).

| scenarij | cancel_at [s] | cancel_requested_at [s] | cancel_observed_at [s] | elapsed_after_cancel [s] | ishod | stanje pri prekidu |
|---|---|---|---|---|---|---|
| 59 / 3 s A (raspored) | 10 | 10.01 | 10.07 | **0.06** | prekinuto (OperationCanceledException) | smješteno 7 / 56; poziv izvora u tijeku 0.9 s: pomični DXFPAR0118 0°, nepomičnih 10 |
| 59 / 3 s A (raspored) | 30 | 30.01 | 54.44 | **24.43** | prekinuto (OperationCanceledException) | smješteno 9 / 56; poziv izvora u tijeku 23.4 s: pomični grunf_hajduk_800x1000_greske_popravljeno_2 0°, nepomičnih 12 |
| 59 / 3 s A (raspored) | 60 | 60.02 | 61.78 | **1.76** | prekinuto (OperationCanceledException) | smješteno 9 / 56; poziv izvora u tijeku 48.4 s: pomični grunf_hajduk_800x1000_greske_popravljeno_2 0°, nepomičnih 12 |
| izvorni grunf × DXFPART5 (par) | 1 | 1.01 | — | **—** | **timeout — prekid nije opažen u 60 s** | jedan par (pomični grunf 22 778 vrhova, nepomični DXFPART5) |
| izvorni grunf × DXFPART5 (par) | 5 | 5.01 | — | **—** | **timeout — prekid nije opažen u 60 s** | jedan par (pomični grunf 22 778 vrhova, nepomični DXFPART5) |
