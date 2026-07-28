# ADR-010 — Part-centrična arhitektura V2

**Status:** prihvaćeno (odluka vlasnika projekta)
**Datum:** 2026-07-28
**Kontekst:** V2 — prijelaz s "jedan DXF → jedan toolpath" na posao s više dijelova.

## Odluka

`Part` (Dio) postaje **osnovna jedinica cijelog sustava**. `ProjectDocument` je
kolekcija `Part`-ova. Sav budući razvoj (katalog oblika, više DXF-ova, nesting,
ostaci lima, common-line/bridge/chain cutting, optimizacija, budući CNC procesi)
projektira se oko te kolekcije, bez novog refaktora arhitekture.

### 1. Definicija vs. izvedeni rezultat

- **`Part`** = definicija (izvor DXF/Template, materijal, debljina, tehnologija,
  proces, količina, boja). Izvor istine, persistira se. `Part.Id` je trajni Guid
  (ADR-006), NIKAD ovisan o DXF-u ili nazivu datoteke.
- **`PartResult`** = izvedeni rezultat (konture, validacija, review-nalazi,
  **kolekcija toolpathova**, statistika). Deterministički se računa iz `Part`,
  može se cacheirati (hash + verzija pipelinea), ali nije izvor istine.

### 2. Kolekcija toolpathova od početka

`PartResult.Toolpaths` je LISTA `PartToolpath` (svaki nosi svoj proces/operaciju),
čak i ako RC1 koristi samo jedan (plazma rez). Time marking, drilling, milling i
drugi procesi ulaze bez promjene modela.

### 3. Per-Part servis (UI-neovisan orkestrator)

`IPartProcessor.Process(Part) → PartResult` orkestrira POSTOJEĆE module:

```
Part → IPartGeometryResolver → IGeometryPipeline → IToolpathGenerator → Review → PartResult
```

Simulacija i Postprocesor NISU dio servisa — oni su potrošači `PartResult.Toolpaths`,
izvedeni na zahtjev. Nesting kasnije samo poziva isti servis po dijelu. Ovo je
ekstrakcija orkestracije koju danas radi `MainViewModel` (nula throwaway koda).

### 4. Ujedinjen izvor geometrije

`IPartGeometryResolver.Resolve(PartSource) → IReadOnlyList<ImportedEntity>` s
strategijama (otvoren skup): `Dxf` (importer) i `Shape` (katalog templatea). Oboje
daje ISTI tip → ista `IGeometryPipeline`. NEMA posebne CAM grane za template.

### 5. Razina posla

`IJobProcessor.Process(ProjectDocument) → JobResult` poziva `IPartProcessor` po
dijelu i agregira. Nesting/common-line/bridge/chain su transformacije nad
kolekcijom prije CAM-a — sjedaju kao koraci orkestratora, bez diranja jezgre.

### 6. Manufacturing Report — zaseban, proširiv, po opsegu

Odvojen od Validation (geometrija ispravna?) i Review (što je proizvodno sporno?):
Report je operaterski sažetak (statistika + nalazi + spremnost). Gradi ga ZASEBAN
`ReportBuilder` kao potrošač `PartResult`-a, NE `PartProcessor`. Parametriran je
**opsegom** (`ReportScope`: Part / Job / Sheet / Factory) pa ista infrastruktura
gradi sve razine. Proširenje bez refaktora kroz `IReportContributor` (svaki dodaje
sekcije/retke; budući: iskorištenost lima, otpad, common-cuts, bridge-cuts,
micro-jointovi, potrošni dijelovi…).

Slojevi: **Validation → Review → Report** (svaki distinktan).

### 7. Machine Capabilities (bez grananja po tipu stroja)

`MachineProfile.Capabilities` = deklarativan skup (`MachineCapability`: Thc,
FloatingHead, Ohmic, Marker, Drill, Rotary…). Kod provjerava `profile.Has(cap)`,
nikad ne grana po tipu stroja. Nove sposobnosti = nove enum vrijednosti, bez
izmjene postojećeg koda. Zamjenjuje raniji `HasThc` bool (ADR-009).

## Slojevitost

Kontrakti (`IPartProcessor`, `IPartGeometryResolver`, `PartResult`, `PartToolpath`,
`IJobProcessor`, `JobResult`, `ManufacturingReport`, `IReportContributor`) →
`Core.Abstractions`. Orkestratori (`PartProcessor`, `JobProcessor`,
`ManufacturingReportBuilder`) → `Core.Services`, ovise samo o `Core.Abstractions`
sučeljima; konkretne implementacije DI-em (`AddInostvor…`). `CutProcess` ostaje
neutralan; budući procesi = nove tehnologije/strategije, ne nove grane.

## Posljedice

- Sve buduće značajke rade nad `Part` kolekcijom — nema drugog arhitektonskog refaktora.
- `MainViewModel` postaje tanki pozivatelj per-Part servisa.
- Report i simulacija su potrošači istih `PartResult` podataka.
- `MachineProfile.HasThc` uklonjen u korist `Capabilities` (breaking, ali rano u V2).

## Redoslijed implementacije

Machine Capabilities → `PartResult`/`IPartGeometryResolver` → `IPartProcessor` →
`IJobProcessor` → Manufacturing Report → (dovršetak kataloga) → UI. Test-first,
deterministički, bez heuristika gdje postoji geometrijski dokaz.
