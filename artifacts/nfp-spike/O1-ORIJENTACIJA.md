# O1 — NFP: poredak preferencije kutova [0, 90] prema [90, 0] (mjerenje, algoritam nepromijenjen)

Generirano: 2026-10-03 09:46. Razmak 5, margina 10. Mijenja se SAMO poredak `AllowedRotationsDegrees` (pri izjednačenom (Y, X) pobjeđuje raniji kut). Svaka varijanta s hladnim izvorom. Vremena se samo bilježe (Server GC: ne). Okviri = okvir metala (vanjski obrisi).

| skup | poredak | ishod | smješteno | vrijeme [s] | MaxY | gabarit [mm] | vrh drži (okvir, kut) | komada pod 90° | drugačiji kut nego [0, 90] | ΔMaxY [mm] | Δ visine gabarita |
|---|---|---|---|---|---|---|---|---|---|---|---|
| D — DXFPAR | [0, 90] | Success | 9 / 9 | 9.1 | 476.7 | 1385 × 467 | 339 × 467, 0° | 1 / 9 | — | — | — |
| D — DXFPAR | [90, 0] | Success | 9 / 9 | 7.9 | 476.7 | 1385 × 467 | 339 × 467, 0° | 1 / 9 | 0 | 0 | 0.0 % |
| 52 DXF-a | [0, 90] | Success | 52 / 52 | 224.9 | 2167 | 7980 × 2157 | 496 × 2157, 90° | 33 / 52 | — | — | — |
| 52 DXF-a | [90, 0] | Success | 52 / 52 | 231.5 | 2167 | 7980 × 2157 | 496 × 2157, 90° | 33 / 52 | 0 | 0 | 0.0 % |

# P3 metrike po varijanti

Generirano: 2026-10-03 09:46. Razmak 5, margina 10, kutovi [0°, 90°]. NFP = lijeni paralelni izvor (produkcijski put), Row = referenca. Debugger: ne, Server GC: ne.

**Definicije.**

- *Gabarit rasporeda* = unija okvira metala SVIH postavljenih komada (kandidati + fiksni), u koordinatama lima.
- *Metal* = površina vanjskih obrisa minus rupe (lukovi tesselirani 0,05 mm). *Iskorištenje gabarita* = metal svih postavljenih / površina gabarita.
- *Raster* 5 mm preko korisne plohe; ćelija je ZAUZETA ako joj je središte unutar vanjskog obrisa nekog komada ili najviše S/2 = 2.5 mm od njega (svaki komad posjeduje pola obveznog razmaka, pa razmak nije rupa). Rupe UNUTAR komada broje se kao zauzete.
- *Unutar gabarita* = slobodne ćelije sa središtem u gabaritu; *izvan* = ostatak korisne plohe. Zone = 4-povezane komponente slobodnih ćelija, svaka unutar svog područja (zona ne prelazi granicu gabarita).
- *Najveći prazni kvadrat* = stranica najvećeg kvadrata slobodnih ćelija u području (donja granica na rasteru).
- *Otvoreno / zatvoreno* (drugi prolaz): slobodne ćelije povezuju se 4-susjedstvom preko CIJELE korisne plohe (granica gabarita ih ne dijeli). Komponenta s barem jednom ćelijom izvan gabarita je OTVORENA (spojena s ostatkom lima; broji se samo njezin dio unutar gabarita); komponenta potpuno unutar gabarita je ZATVORENA (omeđena komadima i/ili rubom plohe).
- *Najmanji komad skupa* = kandidat s najmanjim okvirom pod 0°. *Stane* = u zatvorenoj zoni postoji pun pravokutnik ćelija veličine (okvir + S) u jednoj od orijentacija 0°/90° (gabaritno, na rasteru ±1 ćelija; stvarni oblik komada se ne provjerava).

## Osnovno

| skup | strategija | ishod | smješteno | vrijeme [s] | metal kand. [cm²] | gabarit [mm] | iskorištenje gabarita | najviši MaxY | najveći MaxX |
|---|---|---|---|---|---|---|---|---|---|
| D — DXFPAR | NFP [0, 90] | Success | 9 / 9 | 9.1 | 1,702 | 1385 × 467 | 26.3 % | 476.6 | 1395 |
| D — DXFPAR | NFP [90, 0] | Success | 9 / 9 | 7.9 | 1,702 | 1385 × 467 | 26.3 % | 476.6 | 1395 |
| 52 DXF-a | NFP [0, 90] | Success | 52 / 52 | 224.9 | 76,256 | 7980 × 2157 | 44.3 % | 2167 | 7990 |
| 52 DXF-a | NFP [90, 0] | Success | 52 / 52 | 231.5 | 76,256 | 7980 × 2157 | 44.3 % | 2167 | 7990 |

## Prazne zone (raster 5 mm)

| skup | strategija | područje | površina područja [cm²] | slobodno [cm²] | slobodno udio | zona | 3 najveće zone [cm² (š × v mm)] | najveći prazni kvadrat [mm] |
|---|---|---|---|---|---|---|---|---|
| D — DXFPAR | NFP [0, 90] | unutar gabarita | 6,440 | 4,320 | 67.1 % | 22 | 2,671 (985 × 435); 482 (240 × 265); 403 (325 × 200) | 285 |
| D — DXFPAR | NFP [0, 90] | izvan gabarita | 3,064 | 3,062 | 100.0 % | 1 | 3,062 (1980 × 480) | 480 |
| D — DXFPAR | NFP [90, 0] | unutar gabarita | 6,440 | 4,320 | 67.1 % | 22 | 2,671 (985 × 435); 482 (240 × 265); 403 (325 × 200) | 285 |
| D — DXFPAR | NFP [90, 0] | izvan gabarita | 3,064 | 3,062 | 100.0 % | 1 | 3,062 (1980 × 480) | 480 |
| 52 DXF-a | NFP [0, 90] | unutar gabarita | 171,969 | 90,256 | 52.5 % | 106 | 79,758 (7480 × 2085); 941 (330 × 690); 805 (245 × 720) | 1025 |
| 52 DXF-a | NFP [0, 90] | izvan gabarita | 145,635 | 145,614 | 100.0 % | 1 | 145,614 (7980 × 1825) | 1825 |
| 52 DXF-a | NFP [90, 0] | unutar gabarita | 171,969 | 90,256 | 52.5 % | 106 | 79,758 (7480 × 2085); 941 (330 × 690); 805 (245 × 720) | 1025 |
| 52 DXF-a | NFP [90, 0] | izvan gabarita | 145,635 | 145,614 | 100.0 % | 1 | 145,614 (7980 × 1825) | 1825 |

## Otvoreno i zatvoreno unutar gabarita (drugi prolaz)

| skup | strategija | najmanji komad (okvir) [mm] | slobodno unutar gabarita [cm²] | otvoreno [cm²] | zatvoreno [cm²] | zatvorenih zona | zatvorenih gdje stane najmanji: broj / cm² |
|---|---|---|---|---|---|---|---|
| D — DXFPAR | NFP [0, 90] | 64.8 × 64.8 | 4,320 | 3,198 (74.0 %) | 1,122 (26.0 %) | 18 | 2 / 843.0 |
| D — DXFPAR | NFP [90, 0] | 64.8 × 64.8 | 4,320 | 3,198 (74.0 %) | 1,122 (26.0 %) | 18 | 2 / 843.0 |
| 52 DXF-a | NFP [0, 90] | 64.8 × 64.8 | 90,256 | 79,768 (88.4 %) | 10,488 (11.6 %) | 103 | 27 / 9,244.2 |
| 52 DXF-a | NFP [90, 0] | 64.8 × 64.8 | 90,256 | 79,768 (88.4 %) | 10,488 (11.6 %) | 103 | 27 / 9,244.2 |

## Zatvorene zone — 5 najvećih po rasporedu

| skup | strategija | # | površina [cm²] | okvir š × v [mm] | najveća dimenzija [mm] | najveći prazni kvadrat [mm] | stane najmanji |
|---|---|---|---|---|---|---|---|
| D — DXFPAR | NFP [0, 90] | 1 | 482.5 | 240 × 265 | 265 | 150 | da |
| D — DXFPAR | NFP [0, 90] | 2 | 360.5 | 355 × 265 | 355 | 95 | da |
| D — DXFPAR | NFP [0, 90] | 3 | 101.2 | 125 × 160 | 160 | 55 | ne |
| D — DXFPAR | NFP [0, 90] | 4 | 76.2 | 175 × 100 | 175 | 55 | ne |
| D — DXFPAR | NFP [0, 90] | 5 | 67.2 | 165 × 60 | 165 | 55 | ne |
| D — DXFPAR | NFP [90, 0] | 1 | 482.5 | 240 × 265 | 265 | 150 | da |
| D — DXFPAR | NFP [90, 0] | 2 | 360.5 | 355 × 265 | 355 | 95 | da |
| D — DXFPAR | NFP [90, 0] | 3 | 101.2 | 125 × 160 | 160 | 55 | ne |
| D — DXFPAR | NFP [90, 0] | 4 | 76.2 | 175 × 100 | 175 | 55 | ne |
| D — DXFPAR | NFP [90, 0] | 5 | 67.2 | 165 × 60 | 165 | 55 | ne |
| 52 DXF-a | NFP [0, 90] | 1 | 941.2 | 330 × 690 | 690 | 120 | da |
| 52 DXF-a | NFP [0, 90] | 2 | 804.8 | 245 × 720 | 720 | 170 | da |
| 52 DXF-a | NFP [0, 90] | 3 | 694.8 | 195 × 460 | 460 | 155 | da |
| 52 DXF-a | NFP [0, 90] | 4 | 564.0 | 520 × 260 | 520 | 135 | da |
| 52 DXF-a | NFP [0, 90] | 5 | 502.0 | 1495 × 220 | 1495 | 70 | da |
| 52 DXF-a | NFP [90, 0] | 1 | 941.2 | 330 × 690 | 690 | 120 | da |
| 52 DXF-a | NFP [90, 0] | 2 | 804.8 | 245 × 720 | 720 | 170 | da |
| 52 DXF-a | NFP [90, 0] | 3 | 694.8 | 195 × 460 | 460 | 155 | da |
| 52 DXF-a | NFP [90, 0] | 4 | 564.0 | 520 × 260 | 520 | 135 | da |
| 52 DXF-a | NFP [90, 0] | 5 | 502.0 | 1495 × 220 | 1495 | 70 | da |

## Spuštanje vrha u postojeće zatvorene zone (treći prolaz, gornja granica bez lančanja)

Za k = 1, 2, … gornjih komada (po MaxY) traži se raspodjela na RAZLIČITE postojeće zatvorene zone u koje stane najmanji komad (svaka zona najviše jedan komad; zona se ne mijenja premještajem; ispražnjeni prostor se ne koristi). Premješteni komad mora u zoni imati gornji rub ≤ MaxY najvišeg preostalog komada (okvir + S, 0° ili 90°, raster ±1 ćelija). Fiksni se ne premještaju. *Novi MaxY* = najniži tako dokazivi; *blokira* = najviši komad koji u toj granici ostaje.

| skup | strategija | iskoristivih zatvorenih zona | stari MaxY | najbolji novi MaxY | premješteno komada | smanjenje [mm] | visina gabarita [mm] | smanjenje visine | blokira |
|---|---|---|---|---|---|---|---|---|---|
| D — DXFPAR | NFP [0, 90] | 2 | 476.6 | 476.6 | 0 | 0 | 467 → 467 | 0.0 % | 1. odozgo: 339 × 467, MaxY 476.6 |
| D — DXFPAR | NFP [90, 0] | 2 | 476.6 | 476.6 | 0 | 0 | 467 → 467 | 0.0 % | 1. odozgo: 339 × 467, MaxY 476.6 |
| 52 DXF-a | NFP [0, 90] | 27 | 2167 | 2167 | 0 | 0 | 2157 → 2157 | 0.0 % | 1. odozgo: 496 × 2157, MaxY 2167 |
| 52 DXF-a | NFP [90, 0] | 27 | 2167 | 2167 | 0 | 0 | 2157 → 2157 | 0.0 % | 1. odozgo: 496 × 2157, MaxY 2167 |
