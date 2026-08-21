# ADR-029 — Izvoz DXF-a s oznakama grešaka (gap-report za popravak u CAD-u)

**Status:** PRIHVAĆENO (odluka vlasnika, 2026-08-09)
**Datum:** 2026-08-09

**Kontekst:** Dok ne postoji ugrađeni editor geometrije, operater neispravne DXF-ove (nezatvorene
konture, samopresjeci) mora popraviti u AutoCAD-u. Treba mu **vidljiva karta grešaka** — DXF s
originalnom geometrijom i oznakama na točnim koordinatama problema. Inostvor već ima sve podatke:
`Contour.Polyline` (linije + lukovi, mm) i `ValidationIssue.Location` (Point2, mm).

## Odluka

Novi **izvozni put** (ništa u geometriji/validaciji se ne mijenja): samostalan DXF `<dio>_greske.dxf`
koji sadrži vjernu geometriju dijela + oznake grešaka, razlikovane **oblikom I bojom po TIPU**.

### Sadržaj i konvencije

- **Geometrija** (`Contour.Polyline` → netDxf `Line`/`Arc`, vjerno, ne teselirano) na layeru
  `INOSTVOR_GEOMETRIJA` — normalan, **editabilan** (tu se popravlja).
- **Oznake** na `ValidationIssue.Location`, po tipu (razlikovanje na prvi pogled). Svaka oznaka =
  **veliki marker** (vidljivost) + **mali unutarnji kružić** (`radius × 0.18`) koji označava TOČNU
  lokaciju + tekst `KOD #id`. Marker-layeri dijele prefiks `INOSTVOR_GRESKE_` (za uvozni preskok):
  - `SELF_INTERSECTION` → **crveni KVADRAT** (layer `INOSTVOR_GRESKE_SAMOPRESJEK`)
  - `OPEN_CONTOUR` → **žuti KRUŽIĆ** (layer `INOSTVOR_GRESKE_GAP`)
  - `AUTO_JOINED_GAP` (Info, ADR-026 zaliječen) → **cyan KRUŽIĆ** (layer `INOSTVOR_GRESKE_ZATVORENO`)
  - ostale greške s lokacijom → žuti kružić (layer `INOSTVOR_GRESKE_OSTALO`)
  Boje (crvena/žuta/cyan) biramo tako da su **vidljive na crnoj podlozi** (AutoCAD model space);
  plava je bila nevidljiva pa je zamijenjena cyanom.
- **Svi layeri s oznakama i tekstom su ZAKLJUČANI (`IsLocked`)** — vidljivi kao referenca dok se
  geometrija popravlja, ali se ne mogu editirati/pomaknuti. (Namjerno *locked*, ne *frozen*: frozen
  bi ih u CAD-u SAKRIO, a trebaju biti vidljivi kao vodilja.)
- **Uvozni preskok:** kad se popravljeni DXF vrati, `NetDxfImporter` **preskače sve layere s
  prefiksom `INOSTVOR_GRESKE_`** — uvozi se samo geometrija; operater NE mora ručno brisati oznake.
- **Radijus oznake** auto = `clamp(dijagonala_gabarita × 0.01, 0.5, 5.0)` mm — vidljiv na svakoj skali.

### Arhitektura (slojevito, test-first)

- **Core ugovor:** `IMarkerDxfExporter.Export(path, geometry, issues)` — čist, UI-neovisan.
- **Implementacija:** `NetDxfMarkerExporter` u `Inostvor.Import.NetDxf` (netDxf 3.0.1 `DxfDocument` +
  `Line`/`Arc`/`Circle`/`Text` + `Save`), `internal`, DI kroz `AddInostvorImport`.
- **UI (Inc.2):** per-dio komanda „Izvezi DXF s oznakama grešaka" (gumb u Properties) →
  `IFileSaveService.PickSavePathAsync(dio+"_greske", ".dxf")` → exporter.
- **Test:** izvezi u temp → **učitaj natrag netDxf-om** → tvrdi: kružić na (gap) i (healed)
  koordinatama, kvadrat (samopresjek), geometrija prisutna, marker-layeri `IsLocked`, geometrijski
  layer editabilan, greške bez lokacije preskočene. Determinizam.

## Posljedice

- Isključivo aditivno: nema promjene postojeće geometrije, validacije, toolpatha ni persistencije.
- netDxf se prvi put koristi i za **pisanje** (dosad samo čitanje) — kontroliran, u našem mm-prostoru.
- Inkrementi: **Inc.1** Core ugovor + exporter + test (dokaz netDxf write); **Inc.2** VM komanda +
  Properties gumb (WinUI, ručni smoke).
