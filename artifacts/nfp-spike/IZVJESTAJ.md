# N2 spike — MinkowskiDiff kao temelj NFP-a

Generirano iz `NfpSpikeTests`. **Mjerenje, ne funkcionalnost.**

Clipper2 1.5.4.0

## pravokutnik ÷ pravokutnik

- A: 4 točaka, B: 4 točaka
- `MinkowskiDiff(A, B)` → 2 prsten(ova), prvi ima 11 točaka
- upotrebljiv poredak: **MinkowskiDiff(B, A)**
- NFP okvir: 140 × 90 mm, 12 točaka

| translacija | presjek [mm²] | stvarno preklapanje | NFP članstvo | slaže se |
|---|---|---|---|---|
| (25, 15) | 1200 | da | unutra | ✓ |
| (100, 0) | 0 | ne | na rubu | ✓ |
| (100.5, 0) | 0 | ne | izvan | ✓ |
| (190, 140) | 0 | ne | izvan | ✓ |
| (-25, -15) | 225 | da | unutra | ✓ |
| (-25, 0) | 450 | da | unutra | ✓ |
| (-25, 15) | 450 | da | unutra | ✓ |
| (-25, 30) | 450 | da | unutra | ✓ |
| (-25, 45) | 225 | da | unutra | ✓ |
| (-25, 60) | 0 | ne | na rubu | ✓ |
| (-25, 75) | 0 | ne | izvan | ✓ |
| (0, -15) | 600 | da | unutra | ✓ |
| (0, 0) | 1200 | da | unutra | ✓ |
| (0, 15) | 1200 | da | unutra | ✓ |
| (0, 30) | 1200 | da | unutra | ✓ |
| (0, 45) | 600 | da | unutra | ✓ |
| (0, 60) | 0 | ne | na rubu | ✓ |
| (0, 75) | 0 | ne | izvan | ✓ |
| (25, -15) | 600 | da | unutra | ✓ |
| (25, 0) | 1200 | da | unutra | ✓ |
| (25, 15) | 1200 | da | unutra | ✓ |
| (25, 30) | 1200 | da | unutra | ✓ |
| (25, 45) | 600 | da | unutra | ✓ |
| (25, 60) | 0 | ne | na rubu | ✓ |
| (25, 75) | 0 | ne | izvan | ✓ |
| (50, -15) | 600 | da | unutra | ✓ |
| (50, 0) | 1200 | da | unutra | ✓ |
| (50, 15) | 1200 | da | unutra | ✓ |
| (50, 30) | 1200 | da | unutra | ✓ |
| (50, 45) | 600 | da | unutra | ✓ |
| (50, 60) | 0 | ne | na rubu | ✓ |
| (50, 75) | 0 | ne | izvan | ✓ |
| (75, -15) | 375 | da | unutra | ✓ |
| (75, 0) | 750 | da | unutra | ✓ |
| (75, 15) | 750 | da | unutra | ✓ |
| (75, 30) | 750 | da | unutra | ✓ |
| (75, 45) | 375 | da | unutra | ✓ |
| (75, 60) | 0 | ne | na rubu | ✓ |
| (75, 75) | 0 | ne | izvan | ✓ |
| (100, -15) | 0 | ne | na rubu | ✓ |
| (100, 0) | 0 | ne | na rubu | ✓ |
| (100, 15) | 0 | ne | na rubu | ✓ |
| (100, 30) | 0 | ne | na rubu | ✓ |
| (100, 45) | 0 | ne | na rubu | ✓ |
| (100, 60) | 0 | ne | na rubu | ✓ |
| (100, 75) | 0 | ne | izvan | ✓ |
| (125, -15) | 0 | ne | izvan | ✓ |
| (125, 0) | 0 | ne | izvan | ✓ |
| (125, 15) | 0 | ne | izvan | ✓ |
| (125, 30) | 0 | ne | izvan | ✓ |
| (125, 45) | 0 | ne | izvan | ✓ |
| (125, 60) | 0 | ne | izvan | ✓ |
| (125, 75) | 0 | ne | izvan | ✓ |

## L-oblik ÷ pravokutnik

- A: 6 točaka, B: 4 točaka
- `MinkowskiDiff(A, B)` → 2 prsten(ova), prvi ima 15 točaka
- upotrebljiv poredak: **MinkowskiDiff(B, A)**
- NFP okvir: 125 × 125 mm, 16 točaka

| translacija | presjek [mm²] | stvarno preklapanje | NFP članstvo | slaže se |
|---|---|---|---|---|
| (25, 25) | 225 | da | unutra | ✓ |
| (100, 0) | 0 | ne | na rubu | ✓ |
| (100.5, 0) | 0 | ne | izvan | ✓ |
| (175, 175) | 0 | ne | izvan | ✓ |
| (-25, -25) | 0 | ne | na rubu | ✓ |
| (-25, 0) | 0 | ne | na rubu | ✓ |
| (-25, 25) | 0 | ne | na rubu | ✓ |
| (-25, 50) | 0 | ne | na rubu | ✓ |
| (-25, 75) | 0 | ne | na rubu | ✓ |
| (-25, 100) | 0 | ne | na rubu | ✓ |
| (-25, 125) | 0 | ne | izvan | ✓ |
| (0, -25) | 0 | ne | na rubu | ✓ |
| (0, 0) | 625 | da | unutra | ✓ |
| (0, 25) | 625 | da | unutra | ✓ |
| (0, 50) | 625 | da | unutra | ✓ |
| (0, 75) | 625 | da | unutra | ✓ |
| (0, 100) | 0 | ne | na rubu | ✓ |
| (0, 125) | 0 | ne | izvan | ✓ |
| (25, -25) | 0 | ne | na rubu | ✓ |
| (25, 0) | 625 | da | unutra | ✓ |
| (25, 25) | 225 | da | unutra | ✓ |
| (25, 50) | 125 | da | unutra | ✓ |
| (25, 75) | 125 | da | unutra | ✓ |
| (25, 100) | 0 | ne | na rubu | ✓ |
| (25, 125) | 0 | ne | izvan | ✓ |
| (50, -25) | 0 | ne | na rubu | ✓ |
| (50, 0) | 625 | da | unutra | ✓ |
| (50, 25) | 125 | da | unutra | ✓ |
| (50, 50) | 0 | ne | izvan | ✓ |
| (50, 75) | 0 | ne | izvan | ✓ |
| (50, 100) | 0 | ne | izvan | ✓ |
| (50, 125) | 0 | ne | izvan | ✓ |
| (75, -25) | 0 | ne | na rubu | ✓ |
| (75, 0) | 625 | da | unutra | ✓ |
| (75, 25) | 125 | da | unutra | ✓ |
| (75, 50) | 0 | ne | izvan | ✓ |
| (75, 75) | 0 | ne | izvan | ✓ |
| (75, 100) | 0 | ne | izvan | ✓ |
| (75, 125) | 0 | ne | izvan | ✓ |
| (100, -25) | 0 | ne | na rubu | ✓ |
| (100, 0) | 0 | ne | na rubu | ✓ |
| (100, 25) | 0 | ne | na rubu | ✓ |
| (100, 50) | 0 | ne | izvan | ✓ |
| (100, 75) | 0 | ne | izvan | ✓ |
| (100, 100) | 0 | ne | izvan | ✓ |
| (100, 125) | 0 | ne | izvan | ✓ |
| (125, -25) | 0 | ne | izvan | ✓ |
| (125, 0) | 0 | ne | izvan | ✓ |
| (125, 25) | 0 | ne | izvan | ✓ |
| (125, 50) | 0 | ne | izvan | ✓ |
| (125, 75) | 0 | ne | izvan | ✓ |
| (125, 100) | 0 | ne | izvan | ✓ |
| (125, 125) | 0 | ne | izvan | ✓ |

## L-oblik ÷ L-oblik

- A: 6 točaka, B: 6 točaka
- `MinkowskiDiff(A, B)` → 2 prsten(ova), prvi ima 16 točaka
- upotrebljiv poredak: **MinkowskiDiff(B, A)**
- NFP okvir: 160 × 160 mm, 17 točaka

| translacija | presjek [mm²] | stvarno preklapanje | NFP članstvo | slaže se |
|---|---|---|---|---|
| (25, 25) | 575 | da | unutra | ✓ |
| (100, 0) | 0 | ne | na rubu | ✓ |
| (100.5, 0) | 0 | ne | izvan | ✓ |
| (210, 210) | 0 | ne | izvan | ✓ |
| (-25, -25) | 0 | ne | izvan | ✓ |
| (-25, 0) | 700 | da | unutra | ✓ |
| (-25, 25) | 625 | da | unutra | ✓ |
| (-25, 50) | 600 | da | unutra | ✓ |
| (-25, 75) | 600 | da | unutra | ✓ |
| (-25, 100) | 0 | ne | na rubu | ✓ |
| (-25, 125) | 0 | ne | izvan | ✓ |
| (0, -25) | 700 | da | unutra | ✓ |
| (0, 0) | 2000 | da | unutra | ✓ |
| (0, 25) | 1550 | da | unutra | ✓ |
| (0, 50) | 1200 | da | unutra | ✓ |
| (0, 75) | 700 | da | unutra | ✓ |
| (0, 100) | 0 | ne | na rubu | ✓ |
| (0, 125) | 0 | ne | izvan | ✓ |
| (25, -25) | 625 | da | unutra | ✓ |
| (25, 0) | 1550 | da | unutra | ✓ |
| (25, 25) | 575 | da | unutra | ✓ |
| (25, 50) | 250 | da | unutra | ✓ |
| (25, 75) | 125 | da | unutra | ✓ |
| (25, 100) | 0 | ne | na rubu | ✓ |
| (25, 125) | 0 | ne | izvan | ✓ |
| (50, -25) | 600 | da | unutra | ✓ |
| (50, 0) | 1200 | da | unutra | ✓ |
| (50, 25) | 250 | da | unutra | ✓ |
| (50, 50) | 0 | ne | izvan | ✓ |
| (50, 75) | 0 | ne | izvan | ✓ |
| (50, 100) | 0 | ne | izvan | ✓ |
| (50, 125) | 0 | ne | izvan | ✓ |
| (75, -25) | 600 | da | unutra | ✓ |
| (75, 0) | 700 | da | unutra | ✓ |
| (75, 25) | 125 | da | unutra | ✓ |
| (75, 50) | 0 | ne | izvan | ✓ |
| (75, 75) | 0 | ne | izvan | ✓ |
| (75, 100) | 0 | ne | izvan | ✓ |
| (75, 125) | 0 | ne | izvan | ✓ |
| (100, -25) | 0 | ne | na rubu | ✓ |
| (100, 0) | 0 | ne | na rubu | ✓ |
| (100, 25) | 0 | ne | na rubu | ✓ |
| (100, 50) | 0 | ne | izvan | ✓ |
| (100, 75) | 0 | ne | izvan | ✓ |
| (100, 100) | 0 | ne | izvan | ✓ |
| (100, 125) | 0 | ne | izvan | ✓ |
| (125, -25) | 0 | ne | izvan | ✓ |
| (125, 0) | 0 | ne | izvan | ✓ |
| (125, 25) | 0 | ne | izvan | ✓ |
| (125, 50) | 0 | ne | izvan | ✓ |
| (125, 75) | 0 | ne | izvan | ✓ |
| (125, 100) | 0 | ne | izvan | ✓ |
| (125, 125) | 0 | ne | izvan | ✓ |

## krug ÷ krug (tesselirano)

- A: 63 točaka, B: 39 točaka
- `MinkowskiDiff(A, B)` → 2 prsten(ova), prvi ima 104 točaka
- upotrebljiv poredak: **MinkowskiDiff(B, A)**
- NFP okvir: 109.901 × 109.952 mm, 103 točaka

| translacija | presjek [mm²] | stvarno preklapanje | NFP članstvo | slaže se |
|---|---|---|---|---|
| (20.04, 20.01) | 703.804 | da | unutra | ✓ |
| (80, 0.01) | 0 | ne | izvan | ✓ |
| (80.5, 0.01) | 0 | ne | izvan | ✓ |
| (159.95, 159.96) | 0 | ne | izvan | ✓ |
| (-19.94, -19.98) | 0 | ne | izvan | ✓ |
| (-19.94, 0.01) | 40.174 | da | unutra | ✓ |
| (-19.94, 20.01) | 177.087 | da | unutra | ✓ |
| (-19.94, 40) | 123.372 | da | unutra | ✓ |
| (-19.94, 59.99) | 0 | ne | izvan | ✓ |
| (-19.94, 79.99) | 0 | ne | izvan | ✓ |
| (-19.94, 99.98) | 0 | ne | izvan | ✓ |
| (0.05, -19.98) | 39.877 | da | unutra | ✓ |
| (0.05, 0.01) | 462.571 | da | unutra | ✓ |
| (0.05, 20.01) | 701.072 | da | unutra | ✓ |
| (0.05, 40) | 633.981 | da | unutra | ✓ |
| (0.05, 59.99) | 237.411 | da | unutra | ✓ |
| (0.05, 79.99) | 0 | ne | izvan | ✓ |
| (0.05, 99.98) | 0 | ne | izvan | ✓ |
| (20.04, -19.98) | 176.082 | da | unutra | ✓ |
| (20.04, 0.01) | 700.794 | da | unutra | ✓ |
| (20.04, 20.01) | 703.804 | da | unutra | ✓ |
| (20.04, 40) | 703.803 | da | unutra | ✓ |
| (20.04, 59.99) | 461.57 | da | unutra | ✓ |
| (20.04, 79.99) | 0 | ne | izvan | ✓ |
| (20.04, 99.98) | 0 | ne | izvan | ✓ |
| (40.02, -19.98) | 122.219 | da | unutra | ✓ |
| (40.02, 0.01) | 632.876 | da | unutra | ✓ |
| (40.02, 20.01) | 703.813 | da | unutra | ✓ |
| (40.02, 40) | 703.812 | da | unutra | ✓ |
| (40.02, 59.99) | 379.743 | da | unutra | ✓ |
| (40.02, 79.99) | 0 | ne | izvan | ✓ |
| (40.02, 99.98) | 0 | ne | izvan | ✓ |
| (60.01, -19.98) | 0 | ne | izvan | ✓ |
| (60.01, 0.01) | 236.387 | da | unutra | ✓ |
| (60.01, 20.01) | 460.924 | da | unutra | ✓ |
| (60.01, 40) | 379.503 | da | unutra | ✓ |
| (60.01, 59.99) | 76.255 | da | unutra | ✓ |
| (60.01, 79.99) | 0 | ne | izvan | ✓ |
| (60.01, 99.98) | 0 | ne | izvan | ✓ |
| (80, -19.98) | 0 | ne | izvan | ✓ |
| (80, 0.01) | 0 | ne | izvan | ✓ |
| (80, 20.01) | 0 | ne | izvan | ✓ |
| (80, 40) | 0 | ne | izvan | ✓ |
| (80, 59.99) | 0 | ne | izvan | ✓ |
| (80, 79.99) | 0 | ne | izvan | ✓ |
| (80, 99.98) | 0 | ne | izvan | ✓ |
| (99.99, -19.98) | 0 | ne | izvan | ✓ |
| (99.99, 0.01) | 0 | ne | izvan | ✓ |
| (99.99, 20.01) | 0 | ne | izvan | ✓ |
| (99.99, 40) | 0 | ne | izvan | ✓ |
| (99.99, 59.99) | 0 | ne | izvan | ✓ |
| (99.99, 79.99) | 0 | ne | izvan | ✓ |
| (99.99, 99.98) | 0 | ne | izvan | ✓ |

