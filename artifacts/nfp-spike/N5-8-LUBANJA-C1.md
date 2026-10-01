# N5.8 L1 — LUBANJA kroz produkcijski C1

Generirano: 2026-10-01 06:04 — `NfpLubanjaC1Tests` (trait `Mjerenje`). **Produkcija nije mijenjana.** Razmak 5 mm, tessellacija 0.05 mm, kutovi [0°, 90°]. Jedno pokretanje. Ref (jedna Clipperova unija) se ne pokreće: N4 — LUBANJA × LUBANJA nije završio ni nakon 122 s.

## (1) Varijante

| dio | kut | status | vrhova (napuhano) | vrhova (sirovo) | okvir [mm] |
|---|---|---|---|---|---|
| LUBANJA_VW_200x190 | 0 | Outline | 886 | 720 | 205 × 193.4 |
| LUBANJA_VW_200x190 | 90 | Outline | 888 | 720 | 193.4 × 205 |
| sub_93x51 | 0 | Outline | 100 | 28 | 97.9 × 55.9 |
| sub_93x51 | 90 | Outline | 100 | 28 | 55.9 × 97.9 |
| utor60x15 | 0 | Outline | 86 | 30 | 65 × 20 |
| utor60x15 | 90 | Outline | 86 | 30 | 20 × 65 |

## (2) Parovi kroz produkcijski C1 i (3) validnost prema stvarnom presjeku

Validnost: ugovor danas (vanjski prsten popunjen). **Opasno** = NFP dopušta translaciju na kojoj se napuhani obrisi stvarno preklapaju (površina presjeka > 1e-6 mm²); konzervativno = NFP zabranjuje a slobodno je. Topologija iz `ClipperAdapter.MinkowskiDiffBlocks` (isti izračun), samo opisno.

| nepomični | pomični | vrhova | **C1 [ms]** | vrhova NFP | prstenova (vanj. / rupa / otok) | točaka provjereno | konzervativno | **opasno** |
|---|---|---|---|---|---|---|---|---|
| utor60x15@0 | LUBANJA_VW_200x190@0 | 86 + 886 | **484** | 892 | 1 / 27 / 3 | 2353 | 0 | **0** |
| LUBANJA_VW_200x190@0 | utor60x15@0 | 886 + 86 | **126** | 879 | 1 / 103 / 1 | 2341 | 0 | **0** |
| LUBANJA_VW_200x190@0 | sub_93x51@0 | 886 + 100 | **127** | 812 | 1 / 60 / 1 | 2293 | 0 | **0** |
| sub_93x51@0 | LUBANJA_VW_200x190@0 | 100 + 886 | **170** | 774 | 1 / 4 / 0 | 2347 | 0 | **0** |
| LUBANJA_VW_200x190@0 | LUBANJA_VW_200x190@0 | 886 + 886 | **1424** | 1712 | 1 / 3 / 0 | 2287 | 0 | **0** |
| LUBANJA_VW_200x190@0 | LUBANJA_VW_200x190@90 | 886 + 888 | **1516** | 1802 | 1 / 0 / 0 | 2287 | 0 | **0** |

Opasnih točaka ukupno: **0** ✓.

## (4) Cijeli tok: 3 × LUBANJA + 12 × utor 60×15 + 2 × sub

Lim 1500 × 500 mm, margina 10 mm. Produkcijski `ResolveVariants` → `PreparePairs` (C1) → `NfpSheetArrangeStrategy.Arrange`. Provjera na STVARNIM proizvodnim konturama (nenapuhani obrisi pod izabranim kutom, pomaknuti na izabrani položaj).

- varijante: 6, **11 ms**; parovi: 36 NFP-ova, **8376 ms** (232.7 ms/par);
- pretraga (`Arrange`): **714 ms**, ishod `Success`, postavljeno 17 / 17;
- **ukupno: 9102 ms**.

Provjera rasporeda (stvarne proizvodne konture):

- najveća površina preklapanja: **0 mm²**;
- najmanji razmak među komadima: **4.996 mm** (zadano 5, prag ≥ 4.9);
- komada izvan korisne plohe: 0;
- okvir rasporeda: 1475.4 × 188.4 mm.

> Samo mjerenje. Odluka o trajnom guardu i aplikacijskom smokeu je zaseban korak.
