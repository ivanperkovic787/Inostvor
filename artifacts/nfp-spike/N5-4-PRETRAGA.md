# N5.4 spike — skaliranje pretrage (N postavljenih + jedan novi)

Lim 2000 × 1000 mm, margina 10 mm, razmak 5 mm, ε = 0.02 mm.
Geometrije: `sub_93x51` i `fi55`; rotacije `[0°, 90°]`. Dakle **k = 2**, **r = 2**.

NFP se računa za KANONSKE obrise pa translatira na položaj komada:
`NFP(A na p, B) = NFP(A, B) + p`. Zato položaj nije u ključu.

| N | k | (k·r)² | promašaja (kum.) | novih ključeva | pogodaka (kum.) | kandidata | po komadu | dohvat [ms] | generiranje [ms] | validacija [ms] |
|---|---|---|---|---|---|---|---|---|---|---|
| 1 | 2 | 16 | 2 | 2 | 0 | 469 | 469 | 1761.88 | 63.65 | 12.59 |
| 2 | 2 | 16 | 4 | 2 | 2 | 914 | 457 | 769.76 | 108.88 | 36.53 |
| 4 | 2 | 16 | 8 | 4 | 6 | 1813 | 453.3 | 1555.55 | 504.96 | 172.74 |
| 8 | 2 | 16 | 8 | 0 | 22 | 3626 | 453.3 | 0.34 | 2491.37 | 1121.2 |
| 16 | 2 | 16 | 8 | 0 | 54 | 7252 | 453.3 | 0.85 | 8597.47 | 4194.46 |

## Kako se čita

**Zasićenje:** ako `novih ključeva` padne na 0 dok N raste, skup potrebnih NFP parova
je zatvoren i odrediv iz ulaza — predračun se može odraditi unaprijed, s napretkom i
otkazivanjem. Ako i dalje raste, granica je postavljena krivo.

**Rast kandidata:** vrhovi NFP-a daju linearni član, presjeci NFP × NFP kvadratni.
Koji dominira vidi se iz stupca `po komadu`: ako je konstantan, linearni; ako raste
s N, kvadratni.

**Dohvat** je gotovo cijeli keš (osim prvih nekoliko), pa mjeri cijenu pogotka i
translacije, ne izračuna.
