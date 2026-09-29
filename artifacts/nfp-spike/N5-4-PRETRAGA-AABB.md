# N5.4 spike — AABB predfiltar nad pretragom

Pokus identičan `N5-4-PRETRAGA.md` (baseline, nepromijenjen), uz JEDINU promjenu:
gabaritni predfiltar prije stvarne geometrije. Obje varijante u ISTOM pokretanju,
nad ISTIM NFP-ovima; filtrirana ide prva, pa je ubrzanje konzervativno.

| N | NFP-ova | NFP parova | parova kroz filtar | kandidata | provjera | provjera kroz filtar | gen. bez [ms] | gen. AABB [ms] | val. bez [ms] | val. AABB [ms] | ukupno AABB [ms] | isti skup |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 2 | 1 | 1 | 469 | 259 | 127 | 29.26 | 41.55 | 7.95 | 9.87 | 51.43 | da |
| 2 | 4 | 6 | 6 | 914 | 1161 | 473 | 126.37 | 93.67 | 36.31 | 30.57 | 124.24 | da |
| 4 | 8 | 28 | 10 | 1813 | 5409 | 995 | 469.22 | 210.45 | 163.68 | 56.03 | 266.48 | da |
| 8 | 16 | 120 | 31 | 3626 | 29932 | 3368 | 2256.14 | 666.67 | 1056.83 | 159.86 | 826.52 | da |
| 16 | 32 | 496 | 73 | 7252 | 132258 | 8114 | 8137.16 | 1377.92 | 3736.18 | 315.33 | 1693.25 | da |

## Kako se čita

- **parova kroz filtar** / **provjera kroz filtar** — koliko stvarnog geometrijskog rada
  ostaje nakon predfiltra. Ako raste linearno s N, filtar pretvara O(N²) u O(N).
- **isti skup** — kandidati i broj prihvatljivih identični s baselineom. Test pada ako nisu.
- Baseline je izmjeren **ponovno u ovom pokretanju**; stari `N5-4-PRETRAGA.md` ostaje kao
  zapis mjerenja koje je pokazalo potrebu za filtrom.

## Doseg ovih brojeva

Vremena su mjerenje **generiranja i validacije kandidata** za konkretan skup
`sub_93x51` + `fi55`, rotacije `[0°, 90°]`, i konkretan raspored (mreža s korakom 150 mm).
**Nisu opća tvrdnja o performansama N5.4.** Preostali trošak je ~18–19 ms po paru koji se
preklapa i raste s O(v²) u broju vrhova, pa geometrija s više vrhova (npr. LUBANJA-klasa)
daje drukčije brojke; gušći raspored daje više parova kroz filtar.
