# P3 — kvaliteta NFP rasporeda (opisno, bez praga; algoritmi nepromijenjeni)

Generirano: 2026-10-03 08:46. Razmak 5, margina 10, kutovi [0°, 90°]. NFP = lijeni paralelni izvor (produkcijski put), Row = referenca. Debugger: ne, Server GC: ne.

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
| sub + fi55 | NFP | Success | 16 / 16 | 0.9 | 533 | 1257 × 55 | 77.1 % | 65 | 1267.5 |
| sub + fi55 | Row | Success | 16 / 16 | 0.0 | 533 | 1258 × 55 | 77.1 % | 65 | 1267.9 |
| K — katalog 10 × 4 | NFP | Success | 40 / 40 | 3.8 | 1,850 | 780 × 350 | 67.7 % | 360.4 | 790 |
| K — katalog 10 × 4 | Row | Success | 40 / 40 | 0.0 | 1,850 | 775 × 460 | 51.9 % | 470 | 785 |
| D — DXFPAR | NFP | Success | 9 / 9 | 12.1 | 1,702 | 1385 × 467 | 26.3 % | 476.6 | 1395 |
| D — DXFPAR | Row | Success | 9 / 9 | 0.0 | 1,702 | 1921 × 467 | 19.0 % | 476.6 | 1930.8 |
| LUBANJA — 3 + 12 utora + 2 sub | NFP | Success | 17 / 17 | 5.1 | 584 | 1475 × 188 | 21.0 % | 198.4 | 1485.4 |
| LUBANJA — 3 + 12 utora + 2 sub | Row | Success | 17 / 17 | 0.0 | 584 | 1476 × 208 | 19.0 % | 218.4 | 1485.7 |
| K + fiksni blok 300 × 300 usred lima | NFP | Success | 40 / 40 (+1 fiksni) | 3.0 | 1,850 | 980 × 640 | 43.8 % | 650 | 990 |
| K + fiksni blok 300 × 300 usred lima | Row | Success | 40 / 40 (+1 fiksni) | 0.0 | 1,850 | 980 × 640 | 43.8 % | 650 | 990 |
| 52 DXF-a | NFP | Success | 52 / 52 | 529.4 | 76,256 | 7980 × 2157 | 44.3 % | 2167 | 7990 |
| 52 DXF-a | Row | Success | 52 / 52 | 0.0 | 76,256 | 7962 × 3362 | 28.5 % | 3372.4 | 7972 |

## Prazne zone (raster 5 mm)

| skup | strategija | područje | površina područja [cm²] | slobodno [cm²] | slobodno udio | zona | 3 najveće zone [cm² (š × v mm)] | najveći prazni kvadrat [mm] |
|---|---|---|---|---|---|---|---|---|
| sub + fi55 | NFP | unutar gabarita | 690 | 48 | 7.0 % | 26 | 3 (30 × 15); 3 (30 × 15); 3 (30 × 15) | 10 |
| sub + fi55 | NFP | izvan gabarita | 18,714 | 18,712 | 100.0 % | 1 | 18,712 (1980 × 980) | 925 |
| sub + fi55 | Row | unutar gabarita | 693 | 48 | 6.9 % | 26 | 3 (30 × 15); 3 (30 × 15); 3 (30 × 15) | 10 |
| sub + fi55 | Row | izvan gabarita | 18,711 | 18,711 | 100.0 % | 1 | 18,711 (1980 × 980) | 925 |
| K — katalog 10 × 4 | NFP | unutar gabarita | 2,730 | 500 | 18.3 % | 53 | 110 (305 × 60); 105 (345 × 80); 34 (135 × 135) | 45 |
| K — katalog 10 × 4 | NFP | izvan gabarita | 3,354 | 3,351 | 99.9 % | 1 | 3,351 (780 × 430) | 425 |
| K — katalog 10 × 4 | Row | unutar gabarita | 3,565 | 1,306 | 36.6 % | 9 | 1,273 (775 × 460); 24 (65 × 115); 4 (30 × 30) | 90 |
| K — katalog 10 × 4 | Row | izvan gabarita | 2,519 | 2,507 | 99.5 % | 1 | 2,507 (780 × 780) | 320 |
| D — DXFPAR | NFP | unutar gabarita | 6,440 | 4,320 | 67.1 % | 22 | 2,671 (985 × 435); 482 (240 × 265); 403 (325 × 200) | 285 |
| D — DXFPAR | NFP | izvan gabarita | 3,064 | 3,062 | 100.0 % | 1 | 3,062 (1980 × 480) | 480 |
| D — DXFPAR | Row | unutar gabarita | 8,928 | 6,802 | 76.2 % | 13 | 5,277 (1515 × 465); 644 (355 × 265); 404 (325 × 200) | 285 |
| D — DXFPAR | Row | izvan gabarita | 576 | 574 | 99.6 % | 1 | 574 (1980 × 480) | 60 |
| LUBANJA — 3 + 12 utora + 2 sub | NFP | unutar gabarita | 2,802 | 1,715 | 61.2 % | 23 | 1,439 (935 × 180); 96 (145 × 145); 96 (145 × 140) | 170 |
| LUBANJA — 3 + 12 utora + 2 sub | NFP | izvan gabarita | 4,302 | 4,299 | 99.9 % | 2 | 4,299 (1480 × 425); 0 (5 × 5) | 290 |
| LUBANJA — 3 + 12 utora + 2 sub | Row | unutar gabarita | 3,098 | 2,012 | 65.0 % | 16 | 1,982 (1475 × 210); 8 (115 × 15); 8 (115 × 15) | 190 |
| LUBANJA — 3 + 12 utora + 2 sub | Row | izvan gabarita | 4,006 | 4,004 | 99.9 % | 2 | 4,004 (1480 × 425); 0 (5 × 5) | 270 |
| K + fiksni blok 300 × 300 usred lima | NFP | unutar gabarita | 6,272 | 3,096 | 49.4 % | 48 | 2,919 (980 × 540); 22 (70 × 75); 21 (90 × 50) | 335 |
| K + fiksni blok 300 × 300 usred lima | NFP | izvan gabarita | 3,332 | 3,317 | 99.5 % | 1 | 3,317 (980 × 340) | 340 |
| K + fiksni blok 300 × 300 usred lima | Row | unutar gabarita | 6,272 | 3,081 | 49.1 % | 23 | 2,976 (980 × 550); 38 (55 × 140); 22 (65 × 105) | 335 |
| K + fiksni blok 300 × 300 usred lima | Row | izvan gabarita | 3,332 | 3,317 | 99.5 % | 1 | 3,317 (980 × 340) | 340 |
| 52 DXF-a | NFP | unutar gabarita | 171,969 | 90,256 | 52.5 % | 106 | 79,758 (7480 × 2085); 941 (330 × 690); 805 (245 × 720) | 1025 |
| 52 DXF-a | NFP | izvan gabarita | 145,635 | 145,614 | 100.0 % | 1 | 145,614 (7980 × 1825) | 1825 |
| 52 DXF-a | Row | unutar gabarita | 267,456 | 185,830 | 69.5 % | 16 | 185,224 (7960 × 3305); 350 (260 × 250); 112 (125 × 90) | 1110 |
| 52 DXF-a | Row | izvan gabarita | 50,148 | 50,130 | 100.0 % | 1 | 50,130 (7980 × 3980) | 620 |

## Otvoreno i zatvoreno unutar gabarita (drugi prolaz)

| skup | strategija | najmanji komad (okvir) [mm] | slobodno unutar gabarita [cm²] | otvoreno [cm²] | zatvoreno [cm²] | zatvorenih zona | zatvorenih gdje stane najmanji: broj / cm² |
|---|---|---|---|---|---|---|---|
| sub + fi55 | NFP | 55 × 55 | 48 | 26 (54.7 %) | 22 (45.3 %) | 9 | 0 / 0.0 |
| sub + fi55 | Row | 55 × 55 | 48 | 26 (55.8 %) | 21 (44.2 %) | 9 | 0 / 0.0 |
| K — katalog 10 × 4 | NFP | 60 × 15 | 500 | 215 (43.0 %) | 285 (57.0 %) | 51 | 0 / 0.0 |
| K — katalog 10 × 4 | Row | 60 × 15 | 1,306 | 1,273 (97.5 %) | 33 (2.5 %) | 8 | 0 / 0.0 |
| D — DXFPAR | NFP | 64.8 × 64.8 | 4,320 | 3,198 (74.0 %) | 1,122 (26.0 %) | 18 | 2 / 843.0 |
| D — DXFPAR | Row | 64.8 × 64.8 | 6,802 | 5,730 (84.2 %) | 1,073 (15.8 %) | 9 | 3 / 936.2 |
| LUBANJA — 3 + 12 utora + 2 sub | NFP | 60 × 15 | 1,715 | 1,677 (97.8 %) | 38 (2.2 %) | 19 | 0 / 0.0 |
| LUBANJA — 3 + 12 utora + 2 sub | Row | 60 × 15 | 2,012 | 1,982 (98.5 %) | 30 (1.5 %) | 15 | 0 / 0.0 |
| K + fiksni blok 300 × 300 usred lima | NFP | 60 × 15 | 3,096 | 2,919 (94.3 %) | 177 (5.7 %) | 47 | 1 / 21.8 |
| K + fiksni blok 300 × 300 usred lima | Row | 60 × 15 | 3,081 | 2,976 (96.6 %) | 105 (3.4 %) | 22 | 1 / 38.5 |
| 52 DXF-a | NFP | 64.8 × 64.8 | 90,256 | 79,768 (88.4 %) | 10,488 (11.6 %) | 103 | 27 / 9,244.2 |
| 52 DXF-a | Row | 64.8 × 64.8 | 185,830 | 185,691 (99.9 %) | 140 (0.1 %) | 12 | 0 / 0.0 |

## Zatvorene zone — 5 najvećih po rasporedu

| skup | strategija | # | površina [cm²] | okvir š × v [mm] | najveća dimenzija [mm] | najveći prazni kvadrat [mm] | stane najmanji |
|---|---|---|---|---|---|---|---|
| sub + fi55 | NFP | 1 | 3.0 | 30 × 15 | 30 | 10 | ne |
| sub + fi55 | NFP | 2 | 3.0 | 30 × 15 | 30 | 10 | ne |
| sub + fi55 | NFP | 3 | 3.0 | 30 × 15 | 30 | 10 | ne |
| sub + fi55 | NFP | 4 | 2.8 | 30 × 15 | 30 | 10 | ne |
| sub + fi55 | NFP | 5 | 2.8 | 30 × 15 | 30 | 10 | ne |
| sub + fi55 | Row | 1 | 2.8 | 30 × 15 | 30 | 10 | ne |
| sub + fi55 | Row | 2 | 2.8 | 30 × 15 | 30 | 10 | ne |
| sub + fi55 | Row | 3 | 2.8 | 30 × 15 | 30 | 10 | ne |
| sub + fi55 | Row | 4 | 2.8 | 30 × 15 | 30 | 10 | ne |
| sub + fi55 | Row | 5 | 2.8 | 30 × 15 | 30 | 10 | ne |
| K — katalog 10 × 4 | NFP | 1 | 34.5 | 135 × 135 | 135 | 25 | ne |
| K — katalog 10 × 4 | NFP | 2 | 27.8 | 60 × 65 | 65 | 45 | ne |
| K — katalog 10 × 4 | NFP | 3 | 23.2 | 45 × 75 | 75 | 35 | ne |
| K — katalog 10 × 4 | NFP | 4 | 20.5 | 50 × 90 | 90 | 20 | ne |
| K — katalog 10 × 4 | NFP | 5 | 15.5 | 45 × 95 | 95 | 20 | ne |
| K — katalog 10 × 4 | Row | 1 | 23.8 | 65 × 115 | 115 | 20 | ne |
| K — katalog 10 × 4 | Row | 2 | 4.2 | 30 × 30 | 30 | 15 | ne |
| K — katalog 10 × 4 | Row | 3 | 2.5 | 20 × 20 | 20 | 10 | ne |
| K — katalog 10 × 4 | Row | 4 | 0.5 | 5 × 10 | 10 | 5 | ne |
| K — katalog 10 × 4 | Row | 5 | 0.5 | 5 × 10 | 10 | 5 | ne |
| D — DXFPAR | NFP | 1 | 482.5 | 240 × 265 | 265 | 150 | da |
| D — DXFPAR | NFP | 2 | 360.5 | 355 × 265 | 355 | 95 | da |
| D — DXFPAR | NFP | 3 | 101.2 | 125 × 160 | 160 | 55 | ne |
| D — DXFPAR | NFP | 4 | 76.2 | 175 × 100 | 175 | 55 | ne |
| D — DXFPAR | NFP | 5 | 67.2 | 165 × 60 | 165 | 55 | ne |
| D — DXFPAR | Row | 1 | 643.5 | 355 × 265 | 355 | 175 | da |
| D — DXFPAR | Row | 2 | 153.8 | 155 × 160 | 160 | 70 | da |
| D — DXFPAR | Row | 3 | 139.0 | 125 × 160 | 160 | 100 | da |
| D — DXFPAR | Row | 4 | 78.0 | 130 × 125 | 130 | 55 | ne |
| D — DXFPAR | Row | 5 | 52.5 | 140 × 100 | 140 | 40 | ne |
| LUBANJA — 3 + 12 utora + 2 sub | NFP | 1 | 8.2 | 115 × 15 | 115 | 10 | ne |
| LUBANJA — 3 + 12 utora + 2 sub | NFP | 2 | 8.2 | 115 × 15 | 115 | 10 | ne |
| LUBANJA — 3 + 12 utora + 2 sub | NFP | 3 | 8.2 | 115 × 15 | 115 | 10 | ne |
| LUBANJA — 3 + 12 utora + 2 sub | NFP | 4 | 4.0 | 25 × 40 | 40 | 15 | ne |
| LUBANJA — 3 + 12 utora + 2 sub | NFP | 5 | 4.0 | 25 × 40 | 40 | 15 | ne |
| LUBANJA — 3 + 12 utora + 2 sub | Row | 1 | 8.2 | 115 × 15 | 115 | 10 | ne |
| LUBANJA — 3 + 12 utora + 2 sub | Row | 2 | 8.2 | 115 × 15 | 115 | 10 | ne |
| LUBANJA — 3 + 12 utora + 2 sub | Row | 3 | 8.2 | 115 × 15 | 115 | 10 | ne |
| LUBANJA — 3 + 12 utora + 2 sub | Row | 4 | 1.2 | 10 × 20 | 20 | 5 | ne |
| LUBANJA — 3 + 12 utora + 2 sub | Row | 5 | 1.2 | 15 × 15 | 15 | 5 | ne |
| K + fiksni blok 300 × 300 usred lima | NFP | 1 | 21.8 | 70 × 75 | 75 | 25 | da |
| K + fiksni blok 300 × 300 usred lima | NFP | 2 | 21.0 | 90 × 50 | 90 | 30 | ne |
| K + fiksni blok 300 × 300 usred lima | NFP | 3 | 14.8 | 50 × 55 | 55 | 25 | ne |
| K + fiksni blok 300 × 300 usred lima | NFP | 4 | 14.2 | 50 × 70 | 70 | 20 | ne |
| K + fiksni blok 300 × 300 usred lima | NFP | 5 | 12.2 | 30 × 45 | 45 | 30 | ne |
| K + fiksni blok 300 × 300 usred lima | Row | 1 | 38.5 | 55 × 140 | 140 | 25 | da |
| K + fiksni blok 300 × 300 usred lima | Row | 2 | 22.2 | 65 × 105 | 105 | 20 | ne |
| K + fiksni blok 300 × 300 usred lima | Row | 3 | 6.8 | 30 × 55 | 55 | 15 | ne |
| K + fiksni blok 300 × 300 usred lima | Row | 4 | 6.8 | 40 × 45 | 45 | 15 | ne |
| K + fiksni blok 300 × 300 usred lima | Row | 5 | 6.5 | 45 × 25 | 45 | 15 | ne |
| 52 DXF-a | NFP | 1 | 941.2 | 330 × 690 | 690 | 120 | da |
| 52 DXF-a | NFP | 2 | 804.8 | 245 × 720 | 720 | 170 | da |
| 52 DXF-a | NFP | 3 | 694.8 | 195 × 460 | 460 | 155 | da |
| 52 DXF-a | NFP | 4 | 564.0 | 520 × 260 | 520 | 135 | da |
| 52 DXF-a | NFP | 5 | 502.0 | 1495 × 220 | 1495 | 70 | da |
| 52 DXF-a | Row | 1 | 51.8 | 345 × 15 | 345 | 15 | ne |
| 52 DXF-a | Row | 2 | 29.2 | 195 × 15 | 195 | 15 | ne |
| 52 DXF-a | Row | 3 | 14.2 | 95 × 15 | 95 | 15 | ne |
| 52 DXF-a | Row | 4 | 10.2 | 35 × 35 | 35 | 25 | ne |
| 52 DXF-a | Row | 5 | 8.2 | 35 × 30 | 35 | 25 | ne |

## Spuštanje vrha u postojeće zatvorene zone (treći prolaz, gornja granica bez lančanja)

Za k = 1, 2, … gornjih komada (po MaxY) traži se raspodjela na RAZLIČITE postojeće zatvorene zone u koje stane najmanji komad (svaka zona najviše jedan komad; zona se ne mijenja premještajem; ispražnjeni prostor se ne koristi). Premješteni komad mora u zoni imati gornji rub ≤ MaxY najvišeg preostalog komada (okvir + S, 0° ili 90°, raster ±1 ćelija). Fiksni se ne premještaju. *Novi MaxY* = najniži tako dokazivi; *blokira* = najviši komad koji u toj granici ostaje.

| skup | strategija | iskoristivih zatvorenih zona | stari MaxY | najbolji novi MaxY | premješteno komada | smanjenje [mm] | visina gabarita [mm] | smanjenje visine | blokira |
|---|---|---|---|---|---|---|---|---|---|
| sub + fi55 | NFP | 0 | 65 | 65 | 0 | 0 | 55 → 55 | 0,0 % | nema iskoristivih zatvorenih zona |
| sub + fi55 | Row | 0 | 65 | 65 | 0 | 0 | 55 → 55 | 0,0 % | nema iskoristivih zatvorenih zona |
| K — katalog 10 × 4 | NFP | 0 | 360.4 | 360.4 | 0 | 0 | 350 → 350 | 0,0 % | nema iskoristivih zatvorenih zona |
| K — katalog 10 × 4 | Row | 0 | 470 | 470 | 0 | 0 | 460 → 460 | 0,0 % | nema iskoristivih zatvorenih zona |
| D — DXFPAR | NFP | 2 | 476.6 | 476.6 | 0 | 0 | 467 → 467 | 0.0 % | 1. odozgo: 339 × 467, MaxY 476.6 |
| D — DXFPAR | Row | 3 | 476.6 | 476.6 | 0 | 0 | 467 → 467 | 0.0 % | 1. odozgo: 339 × 467, MaxY 476.6 |
| LUBANJA — 3 + 12 utora + 2 sub | NFP | 0 | 198.4 | 198.4 | 0 | 0 | 188 → 188 | 0,0 % | nema iskoristivih zatvorenih zona |
| LUBANJA — 3 + 12 utora + 2 sub | Row | 0 | 218.4 | 218.4 | 0 | 0 | 208 → 208 | 0,0 % | nema iskoristivih zatvorenih zona |
| K + fiksni blok 300 × 300 usred lima | NFP | 1 | 650 | 650 | 0 | 0 | 640 → 640 | 0.0 % | 1. odozgo: 300 × 300, MaxY 650 (fiksni) |
| K + fiksni blok 300 × 300 usred lima | Row | 1 | 650 | 650 | 0 | 0 | 640 → 640 | 0.0 % | 1. odozgo: 300 × 300, MaxY 650 (fiksni) |
| 52 DXF-a | NFP | 27 | 2167 | 2167 | 0 | 0 | 2157 → 2157 | 0.0 % | 1. odozgo: 496 × 2157, MaxY 2167 |
| 52 DXF-a | Row | 0 | 3372.4 | 3372.4 | 0 | 0 | 3362 → 3362 | 0,0 % | nema iskoristivih zatvorenih zona |
