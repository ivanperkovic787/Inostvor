# ADR-019 — Galerija dijelova (Lantek-stil traka piktograma)

**Status:** PRIHVAĆENO (odluka vlasnika projekta, 2026-07-31)
**Kontekst:** Dijelovi se danas vide samo kao tekstualni popis u Project Exploreru (stablo). Profesionalni
CAM sustavi (Lantek „Part viewer", SigmaNEST) imaju vodoravnu galeriju piktograma dijelova — brz vizualni
pregled i odabir. Vlasnik traži isto: traku na dnu s piktogramom + nazivom + količinom + oznakom faze.

## Odluka

Dodati **vodoravnu galeriju dijelova** na dnu (IZNAD Output konzole). Explorer (stablo) OSTAJE netaknut —
galerija je DODATNA projekcija istih dijelova, ne zamjena.

Načela (u skladu s ADR-013 nadalje):

1. **Jedan izvor selekcije:** isti `ISelectionService` upravlja Explorerom, galerijom, Canvasom i
   Propertiesima. Klik na pločicu = `SelectItem(part)`; odabir bilo gdje istakne pločicu.
2. **Thumbnail iz STVARNE geometrije:** renderira se iz `PartResult.Contours` (RenderScene → Skia,
   isti put kao katalog/canvas), NE statična ikona. Osvježava se na reobradu (živ prikaz dimenzija).
3. **Pločica:** thumbnail + badge faze (`PartStage`) + naziv + količina (×N).
4. **Odabrana pločica** ima jasno vizualno označen okvir/pozadinu.

## 1. Podaci (ViewModel)

`PartItemViewModel` (već je projekcija dijela) dobiva `PreviewScene` (`RenderScene` iz `Result.Contours`,
ili prazna dok nema rezultata), osvježava se u `SetResult`. Galerija se veže na `JobViewModel.Parts`
(žива kolekcija) + `Reprocessed` (osvježi sličice) + `ISelectionService.Changed` (istakni odabranu).

## 2. Prikaz (App)

`PartGalleryView` (vodoravni `ListView`/`ItemsControl`) nad `JobViewModel.Parts`. Za svaki dio renderira
piktogram (WriteableBitmap, isti postupak kao `ShapeCatalogPicker`) i slaže pločicu (thumbnail + badge +
naziv + „×N"). Rebuild na `Reprocessed`/`CollectionChanged`; selekcija se sinkronizira s
`ISelectionService`. Klik → `SelectItem(part.Part)`. Bez logike u XAML-u osim vezanja.

Badge faze: mala točka u boji (GeometryReady sivo, ToolpathReady zeleno, AwaitingToolpath žuto, Error
crveno), tooltip = `StageLabel`.

## 3. Layout + Output konzola (AutoCAD stil)

Da galerija dobije prostor, Output konzola postaje **kompaktna po defaultu** (~3 retka), a **F2** je
razvuče na cijelu i skupi natrag (kao AutoCAD tekst prozor). Redoslijed dna prozora:
Canvas → **Galerija dijelova** (Auto) → splitter → Output konzola (kompaktna/F2) → statusna traka.

## 4. Utjecaj

- **ViewModels:** `PartItemViewModel.PreviewScene` (izvedeno iz rezultata). Bez novog izvora istine.
- **App:** `PartGalleryView` (kontrola + tile rendering), umetnut red u `MainWindow`; F2 na konzoli.
- Reuse: `ISelectionService`, `SceneRenderer`, thumbnail postupak iz `ShapeCatalogPicker`.
- Ne dira Explorer/Canvas/Properties seam-ove — samo se pretplaćuje na iste.

## 5. Redoslijed

1. Konzola kompaktna + F2 (oslobodi prostor).
2. `PartItemViewModel.PreviewScene` + test.
3. `PartGalleryView` + umetanje u layout + wiring selekcije.
4. Build-gate + ručni smoke (pločice se pojave/odaberu/osvježe; F2 konzola).
