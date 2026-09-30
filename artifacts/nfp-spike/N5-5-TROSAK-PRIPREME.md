# N5.5 — Trošak pripreme NFP skupa (mjerenje)

Generirano: 2026-09-30 16:51 — `NfpPreparationCostTests` (trait `Mjerenje`).

Razmak 5 mm (napuhivanje 2.5 mm), tessellacija 0.05 mm, kutovi [0, 90]. Produkcijski `FromContours` i `NestingCollisionService` (nova instanca po paru, keš ne sudjeluje). Produkcija nije mijenjana.

Kriteriji:

- **geometrijska ekvivalentnost** varijanti: nakon translacije u ishodište Hausdorff ≤ 0.10 mm (2 × tessellacija);
- **egzaktna podudarnost**: isti broj vrhova i svaki vrh unutar 1e-9 mm — zaseban broj, ne miješa se s geometrijskom;
- **zajednička rotacija para**: par (A′, B′) je duplikat para (A, B) ako postoji k·90° takav da je R·A ≅ A′ i R·B ≅ B′ — samo se broji;
- **redukcija (N4)**: sirovi obris → DP ε 0.05 → napuhivanje s arc tolerancijom 0.10. `prodor` = najveća udaljenost vrha produkcijskog obrisa koji ostaje IZVAN reduciranog (ulazak u razmak);
- **gate metode**: N4 lanac BEZ redukcije mora dati produkcijski obris, Hausdorff ≤ 0.002 mm (rešetka Clippera 1 µm).

Vremena: par ispod 100 ms mjeri se tri puta (medijan), inače jednom. Jedno pokretanje; N4 je izmjerio ~2× rasipanje između pokretanja.

## K — katalog (10 oblika, svi parovi)

### Gate metode

**PROŠLO** — najveći Hausdorff N4 lanca bez redukcije prema produkciji: 0 mm (20 varijanti po obrisu).

### (1) Varijante

| varijanta | tip | status | vrhova | klasa geom. | klasa egz. | kontrola [mm] |
|---|---|---|---|---|---|---|
| krug50@0 | std.circle | Outline | 100 | G0 | E0 | 0 |
| krug50@90 | std.circle | Outline | 100 | G1 | E1 | 0 |
| krug80@0 | std.circle | Outline | 126 | G2 | E2 | 0 |
| krug80@90 | std.circle | Outline | 126 | G2 | E3 | 0 |
| prsten100@0 | inostvor.shape.ring | Outline | 142 | G3 | E4 | 0 |
| prsten100@90 | inostvor.shape.ring | Outline | 142 | G3 | E5 | 0 |
| hex60@0 | std.hexagon | Outline | 60 | G4 | E6 | 0 |
| hex60@90 | std.hexagon | Outline | 60 | G5 | E7 | 0 |
| prav120x60@0 | std.rectangle | Outline | 56 | G6 | E8 | 0 |
| prav120x60@90 | std.rectangle | Outline | 56 | G7 | E9 | 0 |
| prav80x40r5@0 | std.rectangle | Outline | 100 | G8 | E10 | 0 |
| prav80x40r5@90 | std.rectangle | Outline | 100 | G9 | E11 | 0 |
| kvad60@0 | std.rectangle | Outline | 56 | G10 | E12 | 0 |
| kvad60@90 | std.rectangle | Outline | 56 | G10 | E12 | 0 |
| utor100x20@0 | std.slot | Outline | 98 | G11 | E13 | 0 |
| utor100x20@90 | std.slot | Outline | 98 | G12 | E14 | 0 |
| utor60x15@0 | std.slot | Outline | 86 | G13 | E15 | 0 |
| utor60x15@90 | std.slot | Outline | 86 | G14 | E16 | 0 |
| ploca150x100@0 | inostvor.shape.plate4holes | Outline | 100 | G15 | E17 | 0 |
| ploca150x100@90 | inostvor.shape.plate4holes | Outline | 100 | G16 | E18 | 0 |

### (1) Parovi — 400 izmjerenih, ukupno **27.6 s** bez redukcije

Po tipu para (stacionarni × pomični):

| tip para | parova | ukupno [ms] | prosjek [ms] | najviše [ms] | udio |
|---|---|---|---|---|---|
| std.circle × std.circle | 16 | 3170 | 198.1 | 744.4 | 11.5 % |
| inostvor.shape.ring × inostvor.shape.ring | 4 | 2742 | 685.6 | 1302.5 | 9.9 % |
| inostvor.shape.ring × std.circle | 8 | 1470 | 183.8 | 342.0 | 5.3 % |
| std.circle × inostvor.shape.ring | 8 | 1372 | 171.5 | 327.4 | 5 % |
| std.circle × std.rectangle | 24 | 1283 | 53.5 | 124.4 | 4.6 % |
| std.rectangle × std.rectangle | 36 | 1280 | 35.6 | 222.1 | 4.6 % |
| std.rectangle × std.circle | 24 | 1236 | 51.5 | 122.7 | 4.5 % |
| std.slot × std.slot | 16 | 1142 | 71.4 | 187.0 | 4.1 % |
| std.rectangle × inostvor.shape.ring | 12 | 967 | 80.5 | 151.3 | 3.5 % |
| std.circle × std.slot | 16 | 927 | 57.9 | 99.2 | 3.4 % |
| inostvor.shape.ring × std.rectangle | 12 | 918 | 76.5 | 153.5 | 3.3 % |
| std.slot × std.circle | 16 | 913 | 57.1 | 105.1 | 3.3 % |
| std.rectangle × std.slot | 24 | 774 | 32.2 | 52.3 | 2.8 % |
| std.slot × std.rectangle | 24 | 759 | 31.6 | 52.2 | 2.7 % |
| std.slot × inostvor.shape.ring | 8 | 733 | 91.6 | 135.8 | 2.7 % |
| inostvor.shape.ring × std.slot | 8 | 725 | 90.7 | 131.2 | 2.6 % |
| std.circle × inostvor.shape.plate4holes | 8 | 629 | 78.7 | 126.9 | 2.3 % |
| inostvor.shape.plate4holes × std.circle | 8 | 620 | 77.6 | 136.1 | 2.2 % |
| inostvor.shape.plate4holes × inostvor.shape.ring | 4 | 508 | 127.1 | 153.5 | 1.8 % |
| inostvor.shape.plate4holes × inostvor.shape.plate4holes | 4 | 492 | 123.0 | 188.1 | 1.8 % |
| inostvor.shape.ring × inostvor.shape.plate4holes | 4 | 491 | 122.7 | 142.5 | 1.8 % |
| inostvor.shape.plate4holes × std.rectangle | 12 | 478 | 39.9 | 75.6 | 1.7 % |
| std.rectangle × inostvor.shape.plate4holes | 12 | 478 | 39.8 | 74.2 | 1.7 % |
| inostvor.shape.plate4holes × std.slot | 8 | 476 | 59.6 | 76.1 | 1.7 % |
| std.slot × inostvor.shape.plate4holes | 8 | 476 | 59.4 | 81.6 | 1.7 % |
| std.hexagon × std.circle | 8 | 389 | 48.6 | 77.4 | 1.4 % |
| std.circle × std.hexagon | 8 | 387 | 48.4 | 77.2 | 1.4 % |
| std.hexagon × inostvor.shape.ring | 4 | 279 | 69.8 | 86.9 | 1 % |
| inostvor.shape.ring × std.hexagon | 4 | 279 | 69.7 | 87.3 | 1 % |
| std.hexagon × std.rectangle | 12 | 247 | 20.6 | 37.8 | 0.9 % |
| std.rectangle × std.hexagon | 12 | 247 | 20.6 | 36.4 | 0.9 % |
| std.hexagon × std.slot | 8 | 229 | 28.6 | 33.9 | 0.8 % |
| std.slot × std.hexagon | 8 | 222 | 27.7 | 35.6 | 0.8 % |
| std.hexagon × std.hexagon | 4 | 105 | 26.3 | 41.9 | 0.4 % |
| inostvor.shape.plate4holes × std.hexagon | 4 | 103 | 25.7 | 28.3 | 0.4 % |
| std.hexagon × inostvor.shape.plate4holes | 4 | 101 | 25.3 | 25.9 | 0.4 % |

Najskuplji parovi:

| stacionarni | pomični | vrhova A + B | NFP vrhova | ms |
|---|---|---|---|---|
| prsten100@0 | prsten100@0 | 142 + 142 | 316 | 1302.5 |
| prsten100@90 | prsten100@90 | 142 + 142 | 309 | 983.3 |
| krug80@0 | krug80@0 | 126 + 126 | 286 | 744.4 |
| krug80@90 | krug80@90 | 126 + 126 | 272 | 672.6 |
| prsten100@0 | krug80@0 | 142 + 126 | 273 | 342 |
| krug80@0 | prsten100@0 | 126 + 142 | 278 | 327.4 |
| prsten100@90 | prsten100@0 | 142 + 142 | 284 | 232.7 |
| prsten100@0 | krug80@90 | 142 + 126 | 275 | 231.7 |
| krug80@0 | prsten100@90 | 126 + 142 | 277 | 231.4 |
| krug50@0 | krug50@0 | 100 + 100 | 200 | 229 |

### (2) Dupliciranje

> **PODCIJENJENO — zamijenjeno.** Ova tablica koristi poravnanje po min okviru, koje zbog faze vrhova
> mnogokuta lažno razdvaja ekvivalentne varijante (`N5-5-KRUG50.md`). Geometrijski brojevi ovdje su
> donja granica; važeći su u `N5-5-DUPLICIRANJE.md`. Egzaktni brojevi, vremena i redukcija nisu pogođeni.

| razina | ukupno varijanti → efektivno različitih | spojeno: isti dio, drugi kut | spojeno: različit `PartId` | parova V² | različitih po translaciji | + zajednička rotacija |
|---|---|---|---|---|---|---|
| geometrijska (≤ 0,10 mm) | **20 → 17** | 3 | 0 | 400 | 289 | 149 |
| egzaktna (vrhovi) | **20 → 19** | 1 | 0 | 400 | 361 | 190 |

Vrijeme koje otpada na duplikate (geometrijska razina, redoslijed producenta): po translaciji **9.1 s (33 %)**; uz zajedničku rotaciju **17.0 s (61.6 %)**.

### (3) Redukcija obrisa (N4, samo mjerenje)

| varijanta | vrhova prije | vrhova poslije | Hausdorff [mm] | prodor unutra [mm] |
|---|---|---|---|---|
| krug50@0 | 100 | 100 | 0 | 0 |
| krug50@90 | 100 | 100 | 0 | 0 |
| krug80@0 | 126 | 126 | 0 | 0 |
| krug80@90 | 126 | 126 | 0 | 0 |
| prsten100@0 | 142 | 142 | 0 | 0 |
| prsten100@90 | 142 | 142 | 0 | 0 |
| hex60@0 | 60 | 18 | 0.0986 | 0.0986 |
| hex60@90 | 60 | 18 | 0.0986 | 0.0986 |
| prav120x60@0 | 56 | 16 | 0.0985 | 0.0985 |
| prav120x60@90 | 56 | 16 | 0.0985 | 0.0985 |
| prav80x40r5@0 | 100 | 56 | 0.0219 | 0.0219 |
| prav80x40r5@90 | 100 | 56 | 0.0219 | 0.0219 |
| kvad60@0 | 56 | 16 | 0.0985 | 0.0985 |
| kvad60@90 | 56 | 16 | 0.0985 | 0.0985 |
| utor100x20@0 | 98 | 68 | 0.0116 | 0.0116 |
| utor100x20@90 | 98 | 68 | 0.0116 | 0.0116 |
| utor60x15@0 | 86 | 60 | 0.016 | 0.016 |
| utor60x15@90 | 86 | 60 | 0.016 | 0.016 |
| ploca150x100@0 | 100 | 72 | 0.0116 | 0.0116 |
| ploca150x100@90 | 100 | 72 | 0.0116 | 0.0116 |

Vrijeme parova: bez redukcije **27.6 s**, s redukcijom **15.0 s** (omjer 1.8×).
Najveći Hausdorff: 0.0986 mm; najveći prodor unutra: **0.0986 mm**.

> **Skup D je UZORAK.** Izmjereno je 10 od 100 uređenih parova (svaki dio sa sobom pod 0° i pet
> križnih pod 0°). Vremena KARAKTERIZIRAJU odabrane parove; ona **nisu procjena ukupnog DXFPAR
> troška**. Brojevi varijanti, vrhova i dupliciranja su potpuni (svih 10 varijanti / 100 parova).

## D — tijek uzorka (upis po paru)

| stacionarni | pomični | vrhova | ms prije | vrhova red. | ms poslije |
|---|---|---|---|---|---|
| DXFPAR0101@0 | DXFPAR0101@0 | 628 + 628 | 620992.3 | 560 + 560 | 564684.8 |
| DXFPAR0102@0 | DXFPAR0102@0 | 558 + 558 | 524645.3 | 358 + 358 | 58814.3 |
| DXFPAR0103@0 | DXFPAR0103@0 | 622 + 622 | 1100759.6 | 330 + 330 | 37152 |
| DXFPAR0104@0 | DXFPAR0104@0 | 114 + 114 | 759.9 | 114 + 114 | 749.5 |
| DXFPAR0105@0 | DXFPAR0105@0 | 226 + 226 | 11714.9 | 166 + 166 | 3783.2 |
| DXFPAR0101@0 | DXFPAR0102@0 | 628 + 558 | 48860.7 | 560 + 358 | 22610.4 |
| DXFPAR0102@0 | DXFPAR0103@0 | 558 + 622 | 44407.4 | 358 + 330 | 7048.4 |
| DXFPAR0103@0 | DXFPAR0104@0 | 622 + 114 | 3083.5 | 330 + 114 | 1072.9 |
| DXFPAR0104@0 | DXFPAR0105@0 | 114 + 226 | 770.6 | 114 + 166 | 496.4 |
| DXFPAR0105@0 | DXFPAR0101@0 | 226 + 628 | 14508.3 | 166 + 560 | 7676.1 |

## D — DXFPAR0101–0105 (uzorak od 10 parova)

### Gate metode

**PROŠLO** — najveći Hausdorff N4 lanca bez redukcije prema produkciji: 0 mm (10 varijanti po obrisu).

### (1) Varijante

| varijanta | tip | status | vrhova | klasa geom. | klasa egz. | kontrola [mm] |
|---|---|---|---|---|---|---|
| DXFPAR0101@0 | DXFPAR0101 | Outline | 628 | G0 | E0 | 0 |
| DXFPAR0101@90 | DXFPAR0101 | Outline | 628 | G1 | E1 | 0 |
| DXFPAR0102@0 | DXFPAR0102 | Outline | 558 | G2 | E2 | 0 |
| DXFPAR0102@90 | DXFPAR0102 | Outline | 559 | G3 | E3 | 0 |
| DXFPAR0103@0 | DXFPAR0103 | Outline | 622 | G4 | E4 | 0 |
| DXFPAR0103@90 | DXFPAR0103 | Outline | 622 | G5 | E5 | 0 |
| DXFPAR0104@0 | DXFPAR0104 | Outline | 114 | G6 | E6 | 0 |
| DXFPAR0104@90 | DXFPAR0104 | Outline | 114 | G6 | E7 | 0 |
| DXFPAR0105@0 | DXFPAR0105 | Outline | 226 | G7 | E8 | 0 |
| DXFPAR0105@90 | DXFPAR0105 | Outline | 226 | G8 | E9 | 0 |

### (1) Parovi — 10 izmjerenih (UZORAK), ukupno **2370.5 s** bez redukcije

Po tipu para (stacionarni × pomični):

| tip para | parova | ukupno [ms] | prosjek [ms] | najviše [ms] | udio |
|---|---|---|---|---|---|
| DXFPAR0103 × DXFPAR0103 | 1 | 1100760 | 1100759.6 | 1100759.6 | 46.4 % |
| DXFPAR0101 × DXFPAR0101 | 1 | 620992 | 620992.3 | 620992.3 | 26.2 % |
| DXFPAR0102 × DXFPAR0102 | 1 | 524645 | 524645.3 | 524645.3 | 22.1 % |
| DXFPAR0101 × DXFPAR0102 | 1 | 48861 | 48860.7 | 48860.7 | 2.1 % |
| DXFPAR0102 × DXFPAR0103 | 1 | 44407 | 44407.4 | 44407.4 | 1.9 % |
| DXFPAR0105 × DXFPAR0101 | 1 | 14508 | 14508.3 | 14508.3 | 0.6 % |
| DXFPAR0105 × DXFPAR0105 | 1 | 11715 | 11714.9 | 11714.9 | 0.5 % |
| DXFPAR0103 × DXFPAR0104 | 1 | 3084 | 3083.5 | 3083.5 | 0.1 % |
| DXFPAR0104 × DXFPAR0105 | 1 | 771 | 770.6 | 770.6 | 0 % |
| DXFPAR0104 × DXFPAR0104 | 1 | 760 | 759.9 | 759.9 | 0 % |

Najskuplji parovi:

| stacionarni | pomični | vrhova A + B | NFP vrhova | ms |
|---|---|---|---|---|
| DXFPAR0103@0 | DXFPAR0103@0 | 622 + 622 | 1145 | 1100759.6 |
| DXFPAR0101@0 | DXFPAR0101@0 | 628 + 628 | 803 | 620992.3 |
| DXFPAR0102@0 | DXFPAR0102@0 | 558 + 558 | 1287 | 524645.3 |
| DXFPAR0101@0 | DXFPAR0102@0 | 628 + 558 | 1148 | 48860.7 |
| DXFPAR0102@0 | DXFPAR0103@0 | 558 + 622 | 1446 | 44407.4 |
| DXFPAR0105@0 | DXFPAR0101@0 | 226 + 628 | 838 | 14508.3 |
| DXFPAR0105@0 | DXFPAR0105@0 | 226 + 226 | 570 | 11714.9 |
| DXFPAR0103@0 | DXFPAR0104@0 | 622 + 114 | 572 | 3083.5 |
| DXFPAR0104@0 | DXFPAR0105@0 | 114 + 226 | 423 | 770.6 |
| DXFPAR0104@0 | DXFPAR0104@0 | 114 + 114 | 263 | 759.9 |

### (2) Dupliciranje

> **PODCIJENJENO — zamijenjeno.** Ova tablica koristi poravnanje po min okviru, koje zbog faze vrhova
> mnogokuta lažno razdvaja ekvivalentne varijante (`N5-5-KRUG50.md`). Geometrijski brojevi ovdje su
> donja granica; važeći su u `N5-5-DUPLICIRANJE.md`. Egzaktni brojevi, vremena i redukcija nisu pogođeni.

| razina | ukupno varijanti → efektivno različitih | spojeno: isti dio, drugi kut | spojeno: različit `PartId` | parova V² | različitih po translaciji | + zajednička rotacija |
|---|---|---|---|---|---|---|
| geometrijska (≤ 0,10 mm) | **10 → 9** | 1 | 0 | 100 | 81 | 57 |
| egzaktna (vrhovi) | **10 → 10** | 0 | 0 | 100 | 100 | 99 |

Vrijeme duplikata se za uzorak NE računa — uzorak nije reprezentativan za redoslijed svih parova.

### (3) Redukcija obrisa (N4, samo mjerenje)

| varijanta | vrhova prije | vrhova poslije | Hausdorff [mm] | prodor unutra [mm] |
|---|---|---|---|---|
| DXFPAR0101@0 | 628 | 560 | 0.0987 | 0.0987 |
| DXFPAR0101@90 | 628 | 560 | 0.0987 | 0.0987 |
| DXFPAR0102@0 | 558 | 358 | 0.0992 | 0.0992 |
| DXFPAR0102@90 | 559 | 359 | 0.0992 | 0.0992 |
| DXFPAR0103@0 | 622 | 330 | 0.0985 | 0.0985 |
| DXFPAR0103@90 | 622 | 330 | 0.0985 | 0.0985 |
| DXFPAR0104@0 | 114 | 114 | 0 | 0 |
| DXFPAR0104@90 | 114 | 114 | 0 | 0 |
| DXFPAR0105@0 | 226 | 166 | 0.0341 | 0.0341 |
| DXFPAR0105@90 | 226 | 166 | 0.0341 | 0.0341 |

Vrijeme parova: bez redukcije **2370.5 s**, s redukcijom **704.1 s** (omjer 3.4×) — UZORAK.
Najveći Hausdorff: 0.0992 mm; najveći prodor unutra: **0.0992 mm**.

## Doseg

- Mjerenje, ne odluka. Nijedna optimizacija nije uvedena; `PreparedNfpSet`, ključ, producent i pretraga nepromijenjeni.
- Zajednička rotacija para i redukcija su samo kvantificirane.
- `prodor` se mjeri na vrhovima produkcijskog obrisa (uzorak granice), ne na cijelim bridovima.
- Svi parovi po paru: `N5-5-PAROVI-K.csv`, `N5-5-PAROVI-D.csv`.
