# P4 — priprema NFP skupa na velikom poslu (mjerenje)

Generirano: 2026-10-01 21:41 — `NfpPripremaVelikiPosaoTests` (trait `Mjerenje`). **Produkcija nije mijenjana.** Razmak 5 mm, tesselacija 0.05 mm, kutovi [0°, 90°], jezgri: 12. Jedno pokretanje.

## 1. Dijelovi i varijante

Dijelova 52; varijanti 104 (nerazriješeno: 0); okvirnih (više tijela): 0; različitih geometrija (otisak): 52 od 52. **Parova v² = 10,816.**

Vrijeme: učitavanje i obrada DXF-ova 457 ms; varijante (`FromContours`, napuhivanje) 114 ms.

| vrhova obrisa po varijanti | min | median | p95 | max | Σ |
|---|---|---|---|---|---|
| sirovi (bez napuhivanja), t = 0.05 | 4 | 58 | 250 | 352 | 8,406 |
| **napuhani (produkcija)**, t = 0.05 | 56 | 177 | 558 | 628 | 23,187 |

Najveće varijante (napuhani obris):

| varijanta | status | vrhova sirovo | vrhova napuhano |
|---|---|---|---|
| DXFPAR0101@0 | Outline | 352 | 628 |
| DXFPAR0101@90 | Outline | 352 | 628 |
| DXFPAR0103@0 | Outline | 255 | 622 |
| DXFPAR0103@90 | Outline | 255 | 622 |
| DXFPAR0102@90 | Outline | 225 | 559 |
| DXFPAR0102@0 | Outline | 225 | 558 |
| DXFPAR0113@90 | Outline | 209 | 488 |
| DXFPAR0113@0 | Outline | 209 | 487 |
| DXFPAR0106@0 | Outline | 48 | 480 |
| DXFPAR0106@90 | Outline | 48 | 480 |
| DXFPAR0123@90 | Outline | 250 | 433 |
| DXFPAR0123@0 | Outline | 250 | 432 |

## 2. Parovi — slučajni uzorak 600 od 10,816 (sjeme 20261001), slijedno

| mjera | vrijednost |
|---|---|
| vrijeme para [ms] min / median / p95 / max | 3.7 / 54.7 / 289.8 / 866.5 |
| srednje vrijeme para [ms] | 89.7 |
| **procjena ukupne pripreme, slijedno** (srednje × v², 95 % interval) | **16.2 min** (± 1.4 min) |
| ovisnost o n·m (umnožak vrhova): t ∝ (n·m)^b, b / korelacija r (log–log) | 1.12 / 0.98 |
| uzorak, zidno vrijeme [s] | 53.8 |
| **iskorištenost CPU-a** tijekom uzorka (CPU vrijeme procesa / zidno vrijeme; stroj ima 12 jezgri) | **0.96 jezgre** (8 % stroja) |

Vrijeme para po kvintilu umnoška vrhova n·m:

| kvintil | n·m raspon | n | median [ms] | µs po 1 000 (n·m) | udio ukupnog vremena uzorka |
|---|---|---|---|---|---|
| 1 | 3,136 – 16,074 | 120 | 14.8 | 1304.1 | 3 % |
| 2 | 16,102 – 26,752 | 120 | 33.3 | 1455.3 | 8 % |
| 3 | 26,760 – 41,250 | 120 | 54.1 | 1524.5 | 12 % |
| 4 | 41,976 – 73,416 | 120 | 95.7 | 1737.9 | 22 % |
| 5 | 73,644 – 386,884 | 120 | 202.0 | 1817.4 | 54 % |

Najskuplji parovi u uzorku:

| nepomični | pomični | n | m | ms |
|---|---|---|---|---|
| DXFPAR0100@0 | DXFPAR0106@90 | 351 | 480 | 867 |
| DXFPAR0103@0 | DXFPAR0103@90 | 622 | 622 | 733 |
| DXFPAR0102@90 | DXFPAR0102@90 | 559 | 559 | 688 |
| DXFPAR0103@0 | DXFPAR0102@0 | 622 | 558 | 582 |
| DXFPAR0103@0 | DXFPAR0123@0 | 622 | 432 | 529 |
| DXFPAR0106@90 | DXFPAR0106@90 | 480 | 480 | 519 |
| DXFPART4@0 | DXFPAR0102@90 | 323 | 559 | 443 |
| DXFPAR0101@90 | DXFPAR0111@0 | 628 | 375 | 436 |
| DXFPAR0111@90 | DXFPAR0106@0 | 375 | 480 | 424 |
| DXFPUNC0@90 | DXFPAR0101@0 | 316 | 628 | 413 |

Dijelovi koji nose najviše posla (udio Σ n·m preko svih parova; svaki par se dijeli pola-pola na svoja dva dijela):

| dio | vrhova @0 / @90 | udio Σ n·m |
|---|---|---|
| DXFPAR0101 | 628 / 628 | 5.4 % |
| DXFPAR0103 | 622 / 622 | 5.4 % |
| DXFPAR0102 | 558 / 559 | 4.8 % |
| DXFPAR0113 | 487 / 488 | 4.2 % |
| DXFPAR0106 | 480 / 480 | 4.1 % |
| DXFPAR0123 | 432 / 433 | 3.7 % |
| DXFPAR0111 | 375 / 375 | 3.2 % |
| DXFPAR0100 | 351 / 351 | 3.0 % |
| DXFPART4 | 323 / 323 | 2.8 % |
| DXFPART7 | 322 / 322 | 2.8 % |

## 3. Strukturna zalihost (prebrojano, ne mjereno)

- Rotacijske klase (nepomični, pomični, Δ kut): 8,112 od 10,816 parova → redundantno 25.0 % (N5.6: uz [0°, 90°] uvijek 25 %; dedup nije uveden).
- Parovi istog dijela sa samim sobom (v): 104 (1.0 %).
- Ista geometrija pod različitim imenom: 0 dijelova (keš po otisku ih već dijeli).

> Samo mjerenje. Produkcija nije mijenjana; nikakva optimizacija nije uvedena. Odluke su zasebni koraci s GO-om.
