# V1 — veliki lim (stvarno_veliki_file.ino): NFP korak po korak (dijagnostika, produkcija nepromijenjena)

Generirano: 2026-10-03 16:32:59. Stanje: ****raspoređivač se nije odazvao na prekid u 3 min — proces testa se gasi**** nakon 3.2 min. Limit: 10 min / 4 GB radne memorije — dosegnut: limit memorije 4 GB (radna memorija 4.1 GB). Server GC: ne, dretvi: 12. Najveća izmjerena radna memorija: 4.08 GB.

Lim 8000 × 4000, margina 10, razmak 5, kutovi [0°, 90°]; 56 kandidata + 3 zaključana (DXFSHEA1/2/3 na pozicijama iz projekta).

**Poziv izvora u tijeku:** pomični grunf_hajduk_800x1000_greske_popravljeno_2 0°, nepomičnih 12, traje 186 s.

## B) Raspored korak po korak (FFD redoslijed kandidata)

| korak | komad | ukupno [s] | u izvoru NFP [s] | pretraga [s] | novih parova | najveći NFP [vrhova] | ukupno vrhova vraćenih NFP-ova | radna memorija [GB] | GC heap [GB] |
|---|---|---|---|---|---|---|---|---|---|
| 1 | DXFSHEA5 | 0.5 | 0.1 | 0.4 | 6 | 516 | 1,196 | 0.24 | 0.01 |
| 2 | DXFSHEA6 | 0.1 | 0.1 | 0.0 | 8 | 516 | 1,425 | 0.21 | 0.01 |
| 3 | DXFPART5 | 0.4 | 0.4 | 0.0 | 10 | 485 | 3,246 | 0.13 | 0.04 |
| 4 | DXFPART2 | 0.5 | 0.5 | 0.0 | 12 | 606 | 4,695 | 0.15 | 0.03 |
| 5 | DXFPART4 | 1.1 | 1.1 | 0.0 | 14 | 579 | 4,443 | 0.22 | 0.08 |
| 6 | F-757-LB | 0.4 | 0.4 | 0.0 | 16 | 558 | 4,918 | 0.13 | 0.04 |
| 7 | DXFPAR0111 | 1.6 | 1.6 | 0.0 | 18 | 744 | 9,857 | 0.22 | 0.13 |
| 8 | DXFPAR0118 | 1.0 | 1.0 | 0.0 | 20 | 824 | 9,969 | 0.17 | 0.08 |
| 9 | DXFPAR0115 | 0.7 | 0.7 | 0.0 | 22 | 588 | 8,344 | 0.16 | 0.08 |
| **10** | **grunf_hajduk_800x1000_greske_popravljeno_2** (u tijeku) | 185.6 | 0.0 | | | 0 | 0 | | |

FFD redoslijed: 1. DXFSHEA5, 2. DXFSHEA6, 3. DXFPART5, 4. DXFPART2, 5. DXFPART4, 6. F-757-LB, 7. DXFPAR0111, 8. DXFPAR0118, 9. DXFPAR0115, 10. grunf_hajduk_800x1000_greske_popravljeno_2, 11. DXFPAR0123, 12. DXFPUNC1, 13. DXFPAR10, 14. DXFPUNC3, 15. DXFPART8, 16. DXFPAR0107, 17. DXFPUNC5, 18. DXFPAR0117, 19. DXFSHEA4, 20. DXFPART3, 21. DXFPART6, 22. DXFPAR0113, 23. DXFPAR0109, 24. DXFPAR0108, 25. DXFPAR0102, 26. DXFPAR0100, 27. DXFPART1, 28. DXFPART0, 29. DXFPUNC4, 30. DXFPAR0124, 31. DXFPAR0110, 32. DXFPAR0106, 33. DXFPAR0101, 34. DXFPUNC2, 35. DXFPAR0120, 36. DXFPUNC0, 37. DXFPAR11, 38. DXFPART9, 39. DXFPAR0122, 40. DXFPUNC6, 41. DXFPAR0112, 42. DXFPAR0116, 43. DXFPART7, 44. DXFPAR0103, 45. hajduk_210x210_plasma, 46. DXFPAR0105, 47. LUBANJA_VW_200x190, 48. DXFPAR0121, 49. DXFPAR0119, 50. DXFPAR0114, 51. DXFSHEA7, 52. 100x100_20xHF, 53. sub_93x51, 54. DXFPAR0104, 55. fi55, 56. 1

## A) Obrisi po dijelu (silazno po broju segmenata)

| dio | okvir [mm] | kontura / zatvorenih | segmenata | status obrisa | vrhova obrisa 0° | vrhova obrisa 90° | obris 0°+90° [ms] |
|---|---|---|---|---|---|---|---|
| grunf_hajduk_800x1000_greske_popravljeno_2 | 801 × 972 | 158 / 158 | 96,617 | Outline | 22,778 | 23,444 | 453 |
| LUBANJA_VW_200x190 | 200 × 188 | 21 / 21 | 2,465 | Outline | 886 | 888 | 7 |
| sub_93x51 | 93 × 51 | 20 / 4 | 1,737 | Outline | 100 | 100 | 0 |
| hajduk_210x210_plasma | 211 × 211 | 41 / 31 | 968 | Outline | 206 | 206 | 0 |
| DXFSHEA1 (zaključan) | 2083 × 262 | 198 / 198 | 305 | Outline | 318 | 318 | 1 |
| DXFSHEA3 (zaključan) | 2157 × 496 | 75 / 75 | 289 | Outline | 176 | 176 | 0 |
| F-757-LB | 1200 × 300 | 116 / 115 | 253 | Outline | 116 | 116 | 0 |
| DXFPUNC1 | 860 × 819 | 46 / 46 | 159 | Outline | 264 | 264 | 0 |
| DXFPAR0103 | 182 × 218 | 9 / 9 | 153 | Outline | 622 | 622 | 2 |
| DXFSHEA2 (zaključan) | 2057 × 438 | 38 / 38 | 141 | Outline | 176 | 176 | 0 |
| DXFPAR0113 | 527 × 295 | 19 / 15 | 121 | Outline | 487 | 488 | 6 |
| DXFPAR0102 | 339 × 467 | 22 / 22 | 88 | Outline | 558 | 559 | 1 |
| DXFPUNC0 | 293 × 162 | 22 / 22 | 81 | Outline | 316 | 316 | 0 |
| DXFPAR0106 | 350 × 350 | 2 / 2 | 78 | Outline | 480 | 480 | 1 |
| 100x100_20xHF | 100 × 100 | 20 / 20 | 64 | Outline | 56 | 56 | 0 |
| DXFPUNC2 | 300 × 200 | 23 / 23 | 58 | Outline | 116 | 116 | 0 |
| DXFPUNC4 | 396 × 255 | 14 / 14 | 52 | Outline | 228 | 228 | 0 |
| DXFSHEA4 | 636 × 281 | 18 / 18 | 48 | Outline | 176 | 176 | 0 |
| DXFPAR0101 | 302 × 187 | 5 / 5 | 39 | Outline | 628 | 628 | 9 |
| DXFPUNC3 | 750 × 100 | 8 / 8 | 38 | Outline | 120 | 120 | 0 |
| DXFPAR0112 | 210 × 268 | 6 / 6 | 35 | Outline | 219 | 219 | 0 |
| DXFPAR0105 | 203 × 175 | 9 / 9 | 30 | Outline | 226 | 226 | 0 |
| DXFPART4 | 1200 × 650 | 1 / 1 | 30 | Outline | 323 | 323 | 1 |
| DXFPAR0116 | 250 × 152 | 7 / 7 | 28 | Outline | 157 | 157 | 0 |
| DXFPAR0123 | 964 × 418 | 2 / 2 | 28 | Outline | 432 | 433 | 1 |
| DXFPAR0111 | 1165 × 897 | 1 / 1 | 24 | Outline | 375 | 375 | 1 |
| DXFPART7 | 225 × 87 | 1 / 1 | 23 | Outline | 322 | 322 | 1 |
| DXFPAR0124 | 373 × 308 | 1 / 1 | 22 | Outline | 223 | 223 | 1 |
| DXFPAR0108 | 471 × 220 | 6 / 6 | 20 | Outline | 177 | 176 | 0 |
| DXFPAR0118 | 1130 × 810 | 1 / 1 | 20 | Outline | 202 | 202 | 0 |
| DXFPAR0120 | 298 × 221 | 3 / 3 | 20 | Outline | 176 | 176 | 0 |
| DXFSHEA5 | 1650 × 55 | 5 / 5 | 20 | Outline | 56 | 56 | 0 |
| DXFPART3 | 461 × 592 | 1 / 1 | 18 | Outline | 311 | 311 | 1 |
| DXFPAR0104 | 65 × 65 | 9 / 9 | 17 | Outline | 114 | 114 | 0 |
| DXFPAR0107 | 227 × 685 | 1 / 1 | 17 | Outline | 222 | 221 | 0 |
| DXFPUNC5 | 670 × 257 | 11 / 11 | 17 | Outline | 56 | 56 | 0 |
| DXFPUNC6 | 244 × 270 | 11 / 11 | 17 | Outline | 72 | 72 | 0 |
| DXFPAR0117 | 660 × 215 | 1 / 1 | 16 | Outline | 292 | 292 | 1 |
| DXFPAR0121 | 84 × 177 | 6 / 6 | 16 | Outline | 83 | 83 | 0 |
| DXFPAR10 | 800 × 470 | 2 / 2 | 16 | Outline | 64 | 64 | 0 |
| DXFPART9 | 280 × 230 | 1 / 1 | 16 | Outline | 152 | 152 | 0 |
| DXFSHEA6 | 1650 × 55 | 4 / 4 | 16 | Outline | 56 | 56 | 0 |
| DXFPAR0100 | 439 × 414 | 2 / 2 | 14 | Outline | 351 | 351 | 1 |
| DXFPAR0119 | 162 × 80 | 1 / 1 | 14 | Outline | 159 | 159 | 1 |
| DXFPAR0122 | 278 × 265 | 1 / 1 | 14 | Outline | 156 | 156 | 0 |
| DXFPART8 | 720 × 240 | 1 / 1 | 14 | Outline | 210 | 210 | 1 |
| DXFPAR0110 | 258 × 360 | 1 / 1 | 13 | Outline | 171 | 171 | 0 |
| DXFPAR0115 | 1110 × 580 | 2 / 2 | 12 | Outline | 131 | 131 | 0 |
| DXFPART2 | 1457 × 311 | 2 / 2 | 12 | Outline | 202 | 198 | 0 |
| DXFPART5 | 1515 × 337 | 1 / 1 | 12 | Outline | 195 | 195 | 0 |
| DXFPAR0109 | 440 × 510 | 1 / 1 | 11 | Outline | 194 | 194 | 0 |
| DXFPART6 | 530 × 322 | 1 / 1 | 11 | Outline | 141 | 141 | 0 |
| DXFSHEA7 | 100 × 50 | 8 / 8 | 11 | Outline | 56 | 56 | 0 |
| DXFPAR0114 | 124 × 118 | 1 / 1 | 10 | Outline | 110 | 110 | 0 |
| DXFPART0 | 400 × 203 | 1 / 1 | 10 | Outline | 95 | 95 | 0 |
| 1 | 50 × 20 | 2 / 2 | 10 | Outline | 56 | 56 | 0 |
| DXFPART1 | 405 × 171 | 2 / 2 | 9 | Outline | 254 | 254 | 0 |
| DXFPAR11 | 285 × 285 | 1 / 1 | 6 | Outline | 79 | 79 | 0 |
| fi55 | 55 × 55 | 1 / 1 | 1 | Outline | 106 | 106 | 2 |
