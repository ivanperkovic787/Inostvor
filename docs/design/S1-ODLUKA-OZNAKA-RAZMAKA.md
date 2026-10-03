# S1 — ODLUKA: oznaka povrede razmaka

Status: **ODLUKA ZAKLJUČANA, implementacija zaseban korak (čeka GO).** Datum: 2026-10-03.
Podloga: `artifacts/nfp-spike/S1-POVREDA-RAZMAKA.md` (kontrola prošla; 5 rasporeda + krug u prstenu).

## Zaključano

| | odluka |
|---|---|
| **Metoda** | točna geometrijska udaljenost zatvorenih obrisa (segment–segment: pravac–pravac, pravac–luk, luk–luk), ne tesselirani obrisi |
| **Prag** | povreda razmaka ⇔ metal se ne dodiruje (H3 `Overlaps` = false) **i** d < S − 0,1 mm |
| **Semantika** | povreda razmaka ≠ kolizija; kolizija ima prednost (par u koliziji se ne mjeri) |
| **Boja** | amber/narančasta oznaka; crvena ostaje za koliziju i izlazak iz lima; kad komad ima oboje, vidi se crvena |
| **G-kod** | povreda razmaka **ne blokira** G-kod — upozorenje, ne greška |

Obrazloženje (izmjereno): mirni NFP rasporedi imaju vlastito odstupanje do 0,083 mm ispod S (tesselirani obrisi), pa
τ = 0,1 mm ne daje nijednu lažnu uzbunu na 5 skupova; približavanja ≥ ~0,2 mm otkriva sva; točna metoda je i
preciznija i brža (median ≤ 0,11 ms po obnovi lima).

## Nalaz koji treba znati prije implementacije

**Kolizija danas NE blokira G-kod.** `SheetGCodeReadinessEvaluator` gleda samo dijelove i njihove putanje
(klasifikacija, rezultat obrade) — ni `HasCollision` ni `IsOutsideSheet` ne ulaze u gate; oznaka je od N2b-2
namjerno „samo upozorava, ništa ne brani". Pretpostavka „kolizija = blokirajuća greška" zato trenutno ne vrijedi.

Za odluku o povredi razmaka to ne mijenja ništa (ona ne blokira ni u jednom slučaju). Je li kolizija (H3, stvarni
metal) trebala blokirati G-kod — **zasebna odluka**, izvan ove.

## Prijedlog opsega implementacije (za GO)

- Core: točna udaljenost (iz S1 sonde u produkcijski servis, isti algoritam) + `SpacingViolation` po paru, samo za
  parove čiji su okviri bliži od S i nisu u koliziji.
- VM: `PlacedPartViewModel.HasSpacingViolation`; HUD „N za provjeru" broji odvojeno ili zajedno (odluka u koraku).
- Render: amber vanjski obris; crveni (problem) ima prednost.
- Testovi: paritet s S1 sondom na istim primjerima; mirni NFP raspored bez oznake; Δ ≥ 0,2 mm označen; kolizija bez
  amber oznake.
