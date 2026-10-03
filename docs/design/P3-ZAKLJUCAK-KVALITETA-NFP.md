# P3 — ZAKLJUČAK: kvaliteta NFP rasporeda (mjerenje, bez promjene algoritma)

Status: **ZATVORENO — nema nove NFP teme o rupama.** Datum: 2026-10-03.
Podloga: `artifacts/nfp-spike/P3-KVALITETA-NFP.md` (test `KvalitetaP3_NfpIRow_Mjerenje`, `Kategorija=Mjerenje`),
smoke 52 DXF s preprekama (N5.12 §2 P3: „gornji dio lima rjeđi").

Algoritmi (NFP, Row) NISU mijenjani. Vremena iz mjerenja se ne tumače (proces bez Server GC-a; isti ulaz dao je
224 s i 422 s) — P3 je mjerenje geometrije.

## 1. Što je mjereno

Skupovi: sub + fi55, K (katalog 10 × 4), D (DXFPAR), LUBANJA (3 + 12 utora + 2 sub), K + fiksni blok 300 × 300
usred lima 1000 × 1000, 52 DXF-a. NFP = lijeni paralelni izvor (produkcijski put), Row = referenca. Razmak 5,
margina 10, kutovi [0°, 90°].

Tri prolaza:

1. gabarit, iskorištenje, MaxY, prazne zone na rasteru 5 mm unutar i izvan gabarita;
2. slobodno unutar gabarita podijeljeno na **otvoreno** (spojeno s prostorom izvan gabarita) i **zatvoreno**;
   za zatvorene zone: stane li najmanji komad (okvir + S);
3. **gornja granica spuštanja vrha** premještajem gornjih komada u postojeće zatvorene zone (svaka zona jedan
   komad, bez lančanja, fiksni se ne premještaju).

## 2. Nalazi

| skup | gabarit NFP prema Row | otvoreno / slobodno u gabaritu (NFP) | iskoristive zatvorene zone (NFP) | dobitak spuštanja |
|---|---|---|---|---|
| sub + fi55 | isto | 54,7 % (ukupno 48 cm²) | 0 | 0 |
| K | **−23 %** (visina 350 prema 460) | 43,0 % (sitni džepovi oko krugova) | 0 | 0 |
| D | **−28 %** (širina 1385 prema 1921) | 74,0 % | 2 (843 cm²) — Row 3 (936 cm²) | 0 — vrh drži komad visine gabarita |
| LUBANJA | −10 % | 97,8 % | 0 | 0 |
| K + blok | isto | 94,3 % | 1 | 0 — vrh je fiksni blok |
| 52 DXF-a | **−36 %** (visina 2157 prema 3362) | 88,4 % | 27 (~0,92 m²) — Row 0 | 0 — vrh drži komad 496 × 2157 |

- **NFP je kompaktniji od Row-a** — potvrđeno (gabarit −10 % do −36 % gdje ima prostora za razliku).
- **„Rjeđi vrh" je otvoreni skyline** FFD-a s kriterijem (Y, X), spojen s ostatkom lima — potvrđeno za LUBANJU,
  blok i većinu 52 DXF-a. Karakteristika heuristike, ne gubitak.
- **Zatvoren iskoristiv prostor** postoji samo kod velikog heterogenog skupa (52 DXF-a, ~0,92 m²), ali
  **izravni dobitak na visini je 0** na svim skupovima: vrh drži komad koji je sam visok koliko i gabarit (52 DXF-a,
  D) ili fiksni komad.

## 3. Odluka

Po dogovorenom kriteriju (mali/nebitan dobitak → P3 se zatvara): **P3 zatvoren, nema nove NFP teme o
popunjavanju rupa.** Algoritam nepromijenjen.

## 4. Otvoreno (zasebno, bez GO)

**Orijentacija najvišeg komada** — nalaz iz koda + mjerenja, utjecaj NIJE izmjeren:

- `NfpSheetArrangeStrategy`: pri jednakom (Y, X) kandidatu zadržava se RANIJI kut u preferenciji (0°); kriterij
  gleda položaj, ne visinu komada.
- Hipoteza: najveći komad 52 DXF-a (prvi po FFD-u, na Y = 10 gdje su 0° i 90° izjednačeni) ostaje uspravan
  (496 × 2157); okrenut bi bio visok 496. Isti uzorak kod D (339 × 467).
- Ako se potvrdi mjerenjem, visinu gabarita kod tih skupova određuje izbor orijentacije, ne rupe. Zasebna tema,
  otvara se samo uz GO.
