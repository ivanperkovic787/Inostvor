# O1 — ZAKLJUČAK: NFP poredak preferencije kutova (mjerenje, bez promjene algoritma)

Status: **ZATVORENO — NO-GO za promjenu poretka kutova.** Datum: 2026-10-03.
Podloga: `artifacts/nfp-spike/O1-ORIJENTACIJA.md` (test `OrijentacijaO1_PoredakKutova_Mjerenje`,
`Kategorija=Mjerenje`); otvoreno pitanje iz `P3-ZAKLJUCAK-KVALITETA-NFP.md` §4.

## Rezultat

| skup | `[0, 90]` | `[90, 0]` | drugačiji kut | ΔMaxY |
|---|---|---|---|---|
| D — DXFPAR | MaxY 476,7; vrh 339 × 467, 0° | isto | 0 / 9 | 0 |
| 52 DXF-a | MaxY 2167; vrh 496 × 2157, 90° | isto | 0 / 52 | 0 |

Obrnuti `AllowedRotationsDegrees` `[90, 0]` prema `[0, 90]` nije promijenio nijednu odluku orijentacije na
skupovima D i 52 DXF-a (61 / 61 komada isto). Hipoteza da je visina NFP rasporeda posljedica tie-breaka pri
izjednačenju (Y, X) **odbačena je za ispitane skupove**: izjednačenje se nije dogodilo nijednom. Najviši komad
52 DXF-a (496 × 2157) pod 90° je i uz preferenciju 0° — izbor je bio strog, ne izjednačenje.

Vremena su samo zabilježena (proces bez Server GC-a) i ne tumače se.

## Otvoreno tehničko pitanje (bez zaključka)

`NfpSheetArrangeStrategy` bira kut usporedbom `Manji(t, …)`, gdje je `t` **translacija ishodišta crteža**.
Unutar jedne rotacije to je ekvivalentno položaju gabarita (konstantan pomak); između različitih rotacija
translacija se općenito ne može poistovjetiti s položajem gabarita (ovisi o položaju ishodišta crteža prema
geometriji i o rotaciji).

Evidentirano kao otvoreno pitanje, **bez zaključka** da je to greška ili da bi alternativni (gabaritni) kriterij
poboljšao nesting — takav kriterij bio bi novi algoritamski kriterij, ne dijagnostika.

**O2 (simulacija gabaritnog kriterija): NO-GO** — ne pokreće se bez nove konkretne hipoteze i unaprijed
definiranog kriterija uspjeha (što bi kriterij trebao značiti i kako se mjeri poboljšanje cijelog rasporeda, ne
jednog komada).

## Odluka

- O1 zatvoren; poredak kutova se ne mijenja.
- Produkcijski kod se ne mijenja.
- P3 ostaje kako je zaključen: NFP je kompaktniji od Row-a; nema izmjerenog razloga za promjenu algoritma.
