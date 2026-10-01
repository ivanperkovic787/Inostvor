# H — ZAKLJUČAK: `HasCollision` po stvarnom metalu

Status: **ZATVORENO** (H1 → H2 → H3). Datum: 2026-10-01.

---

## 1. Problem

Oznaka „za provjeru" (`PlacedPartViewModel.HasProblem = HasCollision || IsOutsideSheet`) računala je `HasCollision`
po gabaritu (AABB): komad je bio crven čim mu se pravokutni okvir siječe s okvirom drugog komada. Za konkavne oblike i
komade u rupama to je davalo lažne uzbune — na gustom NFP rasporedu gotovo svaki komad je bio crven, iako se metal
nigdje ne dodiruje (slika s lubanjama; N5.5 §5).

## 2. Odluka

- **`HasCollision` = stvarno preklapanje metala** dvaju postavljenih komada:
  - granice (zatvoreni obrisi) se sijeku → kolizija;
  - metal jednog komada leži na metalu drugog (even-odd preko vanjskih kontura i rupa) → kolizija;
  - **rupa je slobodan prostor**: komad potpuno unutar rupe drugog nije kolizija;
  - razmak između komada nije kolizija.
- **Dodir metala je kolizija** (konzervativno — za plazmu dva komada sa zajedničkom granicom nisu neovisna).
- **Tolerancija: `Tolerance.Geometric` = 1e-6 mm** (ugrađena u presjek segmenata Kernela), bez dodatnog praga.
- **`PlacedMetal` (Core) je autoritet**: `PlacedMetal.From(placement, contours)` + `Overlaps(other)`.
- **AABB ostaje samo prefiltar** unutar `Overlaps` (uz istu toleranciju, da ostane nadskup dodira).
- `IsOutsideSheet` i `HasProblem` nepromijenjeni.

## 3. H1 — mjerenje (prije promjene)

`NestingCollisionH1Tests` (trait `Mjerenje`), `artifacts/nfp-spike/N5-9-H1-KOLIZIJA.md`. Rasporedi iz produkcijskog NFP
raspoređivača; simulirano povlačenje svakog komada (20 × 5 mm), svaka korak puna obnova.

| raspored | crveno danas → po metalu (mirno) | gabaritni put | metal (dodatak) | ukupno median / p95 / max |
|---|---|---|---|---|
| K (katalog 10 × 4, 800 × 800) | **20 / 40 → 0 / 40** | 0,17 ms | 0,22 ms | 0,39 / 0,46 / 1,4 ms |
| LUBANJA (3 + 12 + 2, 1500 × 500) | 0 / 17 → 0 / 17 | 2,4 ms | 0,03 ms (max 9,4) | 2,5 / 4,5 / 12,1 ms |

Provjera mjerne jezgre prema Clipper površini presjeka: **0 promašaja na 15 453 para**; dodir otkriven 25 puta.

## 4. H2 — Core (`PlacedMetal`)

`src/Inostvor.Core/Services/PlacedMetal.cs`; `PlacedMetalTests` (11 testova, svaki provjerava i simetriju):
preklapanje, razmak, dodir u kutu, **kolinearni brid (cijeli i djelomični)**, konkavni L s komadom u udubini, komad na
metalu većeg, komad u rupi / preko ruba rupe, ugniježđeni otok u rupi, lukovi (prsten: u rupi / na metalu / 1 mm
razmaka / dodir izvana). Gate **2303 / 0 / 0**.

## 5. H3 — ViewModel + UI smoke

`NestingViewModel.RebuildPlacements`: `PlacedMetal` jednom po komadu po obnovi, `BoundingBox = metal.Bounds` (ista mjera
kao dosadašnji gabarit iz kontura), parovi i < j kroz `Overlaps`, obje strane označene. Uklonjen `DrawnBounds`.
Regresija: `NestingMetalCollisionTests` (komad u udubini L-a, komad u rupi — nijedan nije za provjeru); postojeći testovi
kolizije u `NestingPlacementTests` bez izmjene provjera (ažurirana dva zastarjela komentara). Gate **2305 / 0 / 0**.

**UI smoke** (raspored s lubanjama, 40 komada): prije gotovo sve crveno → sada **„3 za provjeru"**. Preostala tri su
**stvarni dodiri metala** iz ručnog povlačenja (utor 35 uz lubanju 16; maske lubanja 15 i 16) — po odluci „dodir =
kolizija" ispravno, **nije bug**. Povlačenje lubanje bez subjektivnog trzaja: izmjerena latencija (najgore ~12 ms po
obnovi) je prihvatljiva, **bez predmemorije**.

## 6. Izvan opsega

- **Povreda razmaka** (metal bliže od zadanog razmaka) — druga razina provjere, skuplja (udaljenost); nije uvedena.
- **Slaganje komada u rupe drugih komada** (nesting-in-holes) — oznaka sada ispravno ne buni komad u rupi, ali
  raspoređivači takve položaje i dalje ne traže.
