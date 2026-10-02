# N5.12 — NFP na primjerima prepreka (mjerenje, NFP nepromijenjen)

Lažna pravokutna geometrija i egzaktan pravokutni NFP (kao u `NfpSheetArrangeStrategyTests`); razmak 4 (konstanta ovog testnog razreda), kutovi [0°, 90°].

## P1 — prečka 100 × 580 preko cijele visine, 10 × 150 × 150

- ishod: **Success**
- lijevo od prečke: 4, desno: 6
- razine MinY: 0, 154
- najmanja udaljenost do prečke: 4

## P2 — blok 300 × 300 usred lima, 40 × 100 × 100

- ishod: **Success**
- komada u traci pokraj bloka (cijela visina unutar bloka): 7
- komada iznad bloka (MinY ≥ vrh bloka): 0
- najviši MaxY: 620; najmanja udaljenost do bloka: 4
