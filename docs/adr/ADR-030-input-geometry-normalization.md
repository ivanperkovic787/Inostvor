# ADR-030 — Normalizacija ulazne geometrije (drop sub-tolerancijskih segmenata)

**Status:** PRIHVAĆENO (odluka vlasnika, 2026-08-09)
**Datum:** 2026-08-09

**Kontekst:** Traceirani/izvezeni DXF-ovi (npr. `grunf_hajduk_800x1000`, ~96k segmenata) sadrže
segmente duljine ispod praktičnog minimuma za rezanje (npr. 0.0007 mm) — čisti artefakti crteža.
Prije su generirali 40+ neakcijskih `ZERO_LENGTH_SEGMENT` upozorenja, a takvi segmenti nemaju smisla
ni u geometriji ni u putanji. Odluka: očistiti ih na MJESTU GDJE NASTAJU (gradnja konture), a ne
skrivati simptom kroz validaciju.

## Odluka

- Segmenti kraći od **`ContourBuildSettings.MinimumSegmentLength = 0.01 mm`** odbacuju se tijekom
  izgradnje/normalizacije konture (u `ContourBuilder`, iz sastavljenog lanca prije `Polyline2`).
- To je **normalizacija ulazne geometrije, NE validation warning.** Ostatak geometrijskog pipelinea
  (klasifikacija, HoleContainment, kerf-offset, lead, toolpath) dobiva **već normalizirane** konture.
- **Čisto uklanjanje:** nema dodatnog healinga, spajanja niti promjene susjednih segmenata — samo se
  segment izostavi. Preostalu majušnu rupu (< praga) upija `JoinTolerance` u `Polyline2`. Deterministički.
- Tolerancija je **centralizirana** u `ContourBuildSettings` (imenovana, ne hardkodirani broj).
- **`ZeroLengthSegmentRule` uklonjen** — više nije potreban za sub-tolerancijske artefakte (pravilo +
  DI registracija + testovi).
- **Kriterij je ISKLJUČIVO duljina POJEDINOG segmenta.** Gusti DXF-ovi (grunf, ~96k segmenata) NE
  smiju se pojednostavljivati samo zato što su segmenti kratki — normalno kratki segmenti IZNAD praga
  ostaju netaknuti. (Ovo je i razlog zašto NE uvodimo detekciju „gustih snopova": kod traceirane
  grafike bila bi sveprisutna buka.)

### Što se NE radi (namjerno izvan opsega)

- Nema spajanja kolinearnih segmenata, nema „peglanja" geometrije, nema novog sustava tolerancija.
- Lokalni defekti tipa preklapajućih/degeneriranih snopova (koji mogu dati artefakte u kerf-offsetu)
  NISU predmet ovog ADR-a — oni se rješavaju u CAD-u (ili budućim editorom); ovdje čistimo samo
  jednoznačan kriterij: duljina < praga.

## Test-first (dokazano)

`ContourBuilderTests`: segment 0.0007 mm i 0.009 mm → odbačeni; 0.011 mm i 0.1 mm → ostaju (granica
`< prag` odbacuje, `>= prag` zadržava); nakon čišćenja nijedan segment nije ispod praga; odbacivanje
NE stvara lažni `AUTO_JOINED_GAP`; kvadrat sa sitnim segmentom ostaje zatvoren i klasificira se kao
Outer (rezultat nepromijenjen osim uklonjenog artefakta).

## Posljedice

- Manje šuma u validaciji; svi downstream algoritmi rade nad čistom geometrijom.
- Aditivno i determinističko; ponašanje na normalnoj geometriji nepromijenjeno.
- Prag je jedna imenovana postavka — lako podesiv ako se pokaže potreba, bez novog podsustava.
