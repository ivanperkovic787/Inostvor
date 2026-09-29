# N4 — tolerancija, Douglas-Peucker i posljedice

Generirano iz `NestingToleranceTests`. **Mjerenje, ne test** — nema pragova.

Razmak je svugdje 0 mm, pa `Inflate` (Clipper) ne sudjeluje — mjeri se samo
aproksimacija obrisa, bez druge aproksimacije iz zaobljenja spojeva.

## 0. Od čega je vanjska kontura sastavljena

Tolerancija djeluje SAMO na lukove: `TessellateArc` dijeli luk po sagitti, a svaki
drugi segment doprinosi točno jednu točku. Ovaj odjeljak zato odlučuje ima li
labavija tolerancija ikakav manevarski prostor.

| dio | lukova | ostalih segmenata | udio lukova |
|---|---|---|---|
| LUBANJA_VW_200x190.dxf | 2 | 704 | 0.3 % |
| sub_93x51.dxf | 4 | 4 | 50 % |
| fi55.dxf | 1 | 0 | 100 % |
| 1.dxf | 0 | 4 | 0 % |

## 1. Nesting tessellation tolerance → broj točaka

| dio | 0.05 | 0.10 | 0.20 | 0.50 | 1.00 | smanjenje |
|---|---|---|---|---|---|---|
| LUBANJA_VW_200x190.dxf | 720 | 716 | 713 | 710 | 708 | 1.0× |
| sub_93x51.dxf | 28 | 20 | 16 | 12 | 12 | 2.3× |
| fi55.dxf | 53 | 37 | 27 | 17 | 12 | 4.4× |
| 1.dxf | 4 | 4 | 4 | 4 | 4 | 1.0× |

Maksimalno odstupanje tessellacije je po konstrukciji **jednako toleranciji** i uvijek
ide prema UNUTRA (tetiva leži unutar konveksnog luka), pa ga ne treba mjeriti — ali
to jamstvo vrijedi samo za lukove. Za segmente iz odjeljka 0 tolerancija ne znači ništa.

## 2. Douglas-Peucker nad obrisom pri toleranciji 0.05

Odstupanje se mjeri od SVAKE točke finog obrisa do granice reduciranog, s predznakom:

- **van** — fina točka je IZVAN reduciranog poligona, dakle materijal strši iz nesting
  obrisa. To je opasan smjer: troši razmak između komada.
- **unutra** — reducirani je širi od stvarnog dijela. Gubi se prostor, ali je sigurno.
- **konkavno** — najveće odstupanje na udubljenim (refleksnim) vrhovima. Tu se zatvaraju
  uski utori, pa je ovaj stupac važniji od ukupnog maksimuma.

| dio | ε [mm] | točaka | van [mm] | unutra [mm] | konkavno [mm] |
|---|---|---|---|---|---|
| LUBANJA_VW_200x190.dxf | 0.05 | 274 | 0.049 | 0.049 | 0.049 |
| LUBANJA_VW_200x190.dxf | 0.10 | 206 | 0.099 | 0.1 | 0.1 |
| LUBANJA_VW_200x190.dxf | 0.20 | 156 | 0.186 | 0.199 | 0.199 |
| LUBANJA_VW_200x190.dxf | 0.50 | 98 | 0.446 | 0.408 | 0.408 |
| LUBANJA_VW_200x190.dxf | 1.00 | 72 | 0.999 | 0.997 | 0.997 |
| sub_93x51.dxf | 0.05 | 28 | 0 | 0 | 0 |
| sub_93x51.dxf | 0.10 | 28 | 0 | 0 | 0 |
| sub_93x51.dxf | 0.20 | 17 | 0.17 | 0 | 0 |
| sub_93x51.dxf | 0.50 | 15 | 0.338 | 0 | 0 |
| sub_93x51.dxf | 1.00 | 9 | 0.67 | 0 | 0 |
| fi55.dxf | 0.05 | 53 | 0 | 0 | 0 |
| fi55.dxf | 0.10 | 53 | 0 | 0 | 0 |
| fi55.dxf | 0.20 | 32 | 0.193 | 0 | 0 |
| fi55.dxf | 0.50 | 21 | 0.385 | 0 | 0 |
| fi55.dxf | 1.00 | 16 | 0.769 | 0 | 0 |
| 1.dxf | 0.05 | 4 | 0 | 0 | 0 |
| 1.dxf | 0.10 | 4 | 0 | 0 | 0 |
| 1.dxf | 0.20 | 4 | 0 | 0 | 0 |
| 1.dxf | 0.50 | 4 | 0 | 0 | 0 |
| 1.dxf | 1.00 | 4 | 0 | 0 | 0 |

## 3. Posljedica na uski konkavni utor

Sintetički dio: pravokutnik 100 × 60 mm s utorom širine **2 mm** i dubine **30 mm**,
uzorkovan svakih 0.1 mm. Stvarni dijelovi ne moraju imati takav detalj, pa se pitanje
postavlja izravno: pri kojoj ε utor prestaje postojati.

Zatvaranje utora vidi se kao SKOK površine: pun utor nosi 2 × 30 = 60 mm².

| ε [mm] | točaka | površina [mm²] | Δ površine [mm²] | utor |
|---|---|---|---|---|
| 0.05 | 8 | 5940 | 0 | očuvan |
| 0.10 | 8 | 5940 | 0 | očuvan |
| 0.20 | 8 | 5940 | 0 | očuvan |
| 0.50 | 8 | 5940 | 0 | očuvan |
| 1.00 | 8 | 5940 | 0 | očuvan |
| 2.00 | 7 | 5970 | +30 | **ZATVOREN** |

## 4. `LUBANJA ÷ LUBANJA` nakon redukcije

Puni obris (886 + 886) nije završio ni nakon 122 s. Ovdje se ide od NAJJAČE redukcije
prema najslabijoj, pa ako se opet objesi, u tablici već stoji dokle se stiglo.

| ε [mm] | točaka | NFP [ms] | NFP/s | van [mm] | konkavno [mm] |
|---|---|---|---|---|---|
| 1.00 | 72 | 882.41 | 1 | 0.999 | 0.997 |
| 0.50 | 98 | 2394.82 | 0 | 0.446 | 0.408 |
| 0.20 | 156 | 8263.37 | 0 | 0.186 | 0.199 |
| 0.10 | 206 | 15684.54 | 0 | 0.099 | 0.1 |

> **Zaključak se NE donosi ovdje.** Brzina iz odjeljka 4 ne smije sama proglasiti
> Douglas-Peucker rješenjem: ako ε koja daje upotrebljivu brzinu istovremeno zatvara
> utor iz odjeljka 3 ili pomiče granicu prema van više nego što razmak podnosi, to je
> jednako valjan nalaz protiv njega.
