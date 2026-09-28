# N3 — razjašnjenje NFP-a

Generirano iz `NfpClarificationTests`. Poredak je UNAPRIJED zaključan na
`MinkowskiDiff(B, A)`; provjera kolizije je neovisna (booleov presjek).

## Prstenovi po paru

| par | prstenova | površine [mm²] | orijentacije | okvir najvećeg |
|---|---|---|---|---|
| pravokutnik ÷ pravokutnik | 2 | 12600 · 1800 | CCW · CW | 140 × 90 |
| L ÷ pravokutnik | 2 | 10725 · 725 | CCW · CW | 125 × 125 |
| L ÷ L | 2 | 19100 · 100 | CCW · CW | 160 × 160 |
| krug ÷ krug | 2 | 9486.3 · 1959.6 | CCW · CW | 109.9 × 109.95 |

## Stvarni dijelovi

| par | A točaka | B točaka | NFP točaka | NFP okvir | neslaganja |
|---|---|---|---|---|---|
| 1.dxf ÷ 1.dxf | 4 | 4 | 8 | 100 × 40 | 0 |
| 100x100_20xHF.dxf ÷ 100x100_20xHF.dxf | 4 | 4 | 8 | 200 × 200 | 0 |
| sub_93x51.dxf ÷ fi55.dxf | 28 | 53 | 81 | 147.8 × 105.9 | 0 |
| LUBANJA_VW_200x190.dxf ÷ sub_93x51.dxf | 720 | 28 | 336 | 292.9 × 239.3 | 0 |
