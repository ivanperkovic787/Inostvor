# Eksperiment — isti ulaz kroz pet SheetCAM postova

Generirano iz `SheetCamReproTests`. **Nije proizvodni kod.**

## Pretpostavke

- SheetCAM-ov redoslijed poziva NIJE poznat iz Lua datoteka; pretpostavljen je i
  identičan za svih pet (vidi `SheetCamPost.Run`). Izlazi su usporedivi MEĐUSOBNO,
  ali se NE SMIJU uspoređivati sa stvarnim SheetCAM izlazom.
- Modalno potiskivanje implementirano je po Lua API semantici
  (`ModalText`/`ModalNumber`/`NonModalNumber`).
- Predgrijavanje i završna odgoda su 0 (plazma bez preheata).

## Ulaz

- sekvenci: 2, duljina reza: 141.4 mm
- SafeZ 10, PierceHeight 3.8, CutHeight 1.5, PierceTime 0.6, Feed 3000

## Reprodukcija po postu

| post | redaka | rupe |
|---|---|---|
| `Mach3 plasma.scpost` | 28 | — |
| `UCCNC plasma.scpost` | 26 | M31 kadenca po refDistance=250 mm nije emitirana; na ovom ulazu bi se pojavila 0x |
| `Mach3 plasma no Z.scpost` | 23 | — |
| `Mach3 THC pre-pierce.scpost` | 34 | — |
| `UCCNC plasma with scriber.scpost` | 29 | toolClass == MarkerTool: pojam drugog alata u toolpathu ne postoji<br>scriberX/Y/Z: offset alata po osi ne postoji u modelu<br>scriberAxis: prebacivanje NAZIVA osi (Z -> A) ne postoji<br>M08/M09 za graver: drugi aktuator uz baklju ne postoji<br>M31 kadenca po refDistance=250 mm nije emitirana (isto kao UCCNC plasma) |
