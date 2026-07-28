# ADR-012 — Nesting → Toolpath → G-code po limu (SheetProgram)

**Status:** prihvaćeno (odluka vlasnika projekta)
**Datum:** 2026-07-28
**Kontekst:** V2 backend završetak, nakon ADR-011 (nesting).

## Cilj

Zatvoriti CAM lanac `Parts → Nesting → Placements → Toolpath transform → SheetProgram
→ Postprocessor → G-code`. Nakon ove faze UI ne nosi nikakvu CAM logiku.

## 1. SheetProgram — potpuno normaliziran (operacije, ne parovi)

NE spajamo ToolpathPrograme i NE vežemo placement 1:1 s toolpathom (jer common-line/
bridge/chain/micro-joint/ručne izmjene razbijaju taj odnos — zajednički rez nije ni
dio A ni dio B).

```
SheetProgram { SheetId, Placements: Placement[], Operations: ISheetOperation[], Statistics: SheetStatistics }
ISheetOperation                 // extension point (kao IReportContributor)
  PlacementOperation { PlacementId, Toolpath }   // RC1: 100 % operacija
  (buduće: CommonLineOperation, BridgeOperation, ChainOperation, MicroJointOperation…)
```

`ISheetOperation` izlaže `Toolpath` (rez koji emitira) — postprocesor iterira operacije
i emitira svaku, bez grananja po tipu. Odnos operacije prema placementima je specifičan
operaciji (PlacementOperation → jedan; CommonLineOperation → dva placementa + vlastiti
rez). `Placements[]` daje raspored (za prikaz/upite), `Operations[]` daje redoslijed
rezanja. Model se više nikad ne mijenja za nove vrste operacija.

## 2. IToolpathTransformService

`Transform(ToolpathProgram program, Placement placement) → ToolpathProgram`.

Mijenja SAMO geometriju; ne dira feed, leadove, kerf, MoveKind. Kompozicija:
mirror → rotacija → translacija (lokalne → koordinate lima).

Eksplicitno transformira (i to je zapisano jer je CW↔CCW najlakše mjesto za bug):
- **Point** (start/end linija, PiercePoint, RapidMove From/To),
- **Vector** (smjer),
- **Arc center**,
- **Arc direction**: mirror INVERTIRA namotaj luka (CW↔CCW). Robustan pristup:
  transformiraj start/end/center točke luka i za mirror invertiraj `IsCcw`, pa
  rekonstruiraj `ArcSeg.FromStartEndCenter` — jedna staza za rotaciju i mirror,
  bez ručnog računanja kutova.

Mirror konvencija (zapisana da nema dvojbe): `Horizontal` negira X (lijevo↔desno),
`Vertical` negira Y (gore↔dolje).

Statistika programa se NE dira ovdje (transform je izometrija → duljine očuvane);
agregacija je posao kompozitora (t. 6).

## 3. ISheetProgramComposer (komponira, ne gradi)

`Compose(NestingLayout layout, IReadOnlyList<PartResult> parts) → IReadOnlyList<SheetProgram>`
(jedan po `NestedSheet`). Za svaki `Placement`: nađi toolpath dijela (po `PartId`,
lookup — NEOVISNO o redoslijedu ulaza), `Transform`, dodaj kao `PlacementOperation`.
Naziv "Compose" jer komponira postojeće rezultate, ne gradi geometriju.

## 4. Postprocesor — jedan emitter, dva ulaza

`IPostProcessor` dobiva `Generate(SheetProgram)` uz `Generate(ToolpathProgram)`. BEZ
dupliciranja: iz `GCodePostBase` izdvaja se jezgra `EmitBody(builder, sequences,
technology)`.
- `Generate(ToolpathProgram)` = header + `EmitBody(program.Sequences, program.Technology)` + footer.
- `Generate(SheetProgram)` = header (stats lima) + za svaku operaciju: `EmitBody(op.Toolpath.Sequences, op.Toolpath.Technology)` + footer.

Isti emitter emitira jedan dio ILI cijeli lim. Visine (pierce/cut) iz tehnologije SVAKOG
dijela. `IPostProcessor` je u `Sdk.Post`, `SheetProgram` u `Core.Abstractions` (Sdk već
ovisi o Core — nema cikla).

## 5. Common-line = razlog normalizacije

Common-line NEĆE mijenjati toolpathove nego umetnuti `CommonLineOperation` MEĐU postojeće
operacije u listi. Zato su operacije normalizirane i lista ostaje lista.

## 6. SheetStatistics — agregat, ne kopija

`SheetStatistics` se RAČUNA iz statistika operacija (zbroj duljina/vremena/pierceva +
broj operacija), ne kopira. Nema dupliciranja izvora istine.

## 7. Testovi (test-first)

- **Transform**: 0°/90°/180°/270°, mirror X, mirror Y, mirror+rotacija; **round-trip**
  (inverz vraća identičan toolpath).
- **Statistika/invarijantnost**: transform ne mijenja duljinu, vrijeme, pierce count.
- **Composer**: 2 dijela → 2 placementa → 2 toolpatha → 1 SheetProgram s 2 operacije;
  **neovisnost o redoslijedu** (isti dijelovi, drugačiji redoslijed kolekcije → isti SheetProgram).
- **G-code**: 1 SheetProgram → 1 TAP, redoslijed očuvan.
- **Determinizam**: 5 generiranja → bajt-identično.

## 8. Sloj i budućnost

Novi tipovi (`SheetProgram`, `SheetStatistics`, `ISheetOperation`, `PlacementOperation`,
`IToolpathTransformService`, `ISheetProgramComposer`) → `Core.Abstractions`. Implementacije
(`ToolpathTransformService`, `SheetProgramComposer`) → `Core.Services`. Postprocesor →
`Inostvor.Post`/`Sdk.Post`. Nijedna ovisnost na UI/WinUI/Skia/ViewModel.

Bez refaktora omogućuje: common-line, bridge, chain, micro-joints, islands, auto-reorder,
više strojeva, više limova i **paralelnu generaciju limova** (svaki SheetProgram nezavisan).

## Redoslijed implementacije

Model (`SheetProgram`/`ISheetOperation`/`PlacementOperation`/`SheetStatistics`) +
`IToolpathTransformService` → `ToolpathTransformService` + testovi (transform, invarijantnost,
round-trip) → `ISheetProgramComposer` + testovi → postprocesor `Generate(SheetProgram)`
(refaktor `EmitBody`) + golden/determinizam testovi.
