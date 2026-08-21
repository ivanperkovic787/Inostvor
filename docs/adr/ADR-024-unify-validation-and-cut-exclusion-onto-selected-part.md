# ADR-024 — Unify Validation, Review and Cut Exclusions onto Part (gašenje zadnje RC1 domene)

**Status:** PRIHVAĆENO (odluka vlasnika projekta, 2026-08-01)
**Kontekst:** Otkriven bug: canvas prikaže KRIVI dio. HUD/selekcija/galerija kažu DXFPAR0113, ali
klik „ne reži konturu #4" u Validation kartici prerenderira DXFPAR0105 (s putanjom) preko canvasa.

**Pravi uzrok nije Viewport — postoje DVIJE domene.** RC1 domena još uvijek živi paralelno uz RC2:

```
RC1 (legacy)                         RC2 (Part/Job model)
GeometryPipelineResult               Part
  ├── Validation                       ├── Geometry
  ├── Review                           ├── Toolpath
  ├── ExcludedContours                 ├── Review
  └── Scene                            └── Scene
```

`MainViewModel` drži legacy `LastPipeline` (`GeometryPipelineResult`) koji NEOVISNO o selekciji pokreće
Validation karticu (`Issues`) i REZATI/NE REZATI (`_excludedContourIds`), i piše u `Viewport.SetScene`
jednako kao `ShowSelectedPart`. Dok god RC1 domena postoji, isti bug se može vratiti na drugom mjestu.

## Odluka

**Ovaj ADR gasi ZADNJU RC1 domenu.** Sve što ovisi o odabranom dijelu dolazi iz JEDNOG izvora —
uvodimo arhitektonski koncept **`CurrentPartContext`** (koncept, ne nužno tip):

```
Part → PartResult → { Scene, Issues, Properties, HUD }
```

Ne smije postojati nijedan drugi tok koji puni canvas/Validation. Legacy `GeometryPipelineResult` kao
izvor scene/nalaza se povlači.

### Invarianta (zapisana namjerno)

> U svakom trenutku **Explorer, Gallery, Canvas, HUD, Properties i Validation predstavljaju isti
> `PartId`** (onaj iz `SelectionService.Current`). Bilo koji prikaz koji pokazuje drugi `PartId` je bug.

## Faza 1 — Validation & Scene prate odabrani dio (popravlja bug)

- `ShowSelectedPart` je JEDINI pisač scene i nalaza. `Issues` odabranog dijela su **eksplicitno**:

  ```
  Issues = ValidationFindings (PartResult.Validation) + ReviewFindings (PartResult.Review)
  ```

  (isti `IssueDisplay`/`SuggestionsFor` aparat; prazna/sekcijska selekcija → `Issues = []`).
- Legacy `LastPipeline` VIŠE NIJE izvor scene ni Validation kartice. `ProcessDxfAsync` (single
  „Otvori DXF") smije validirati u status/log (dijagnostika), ali NE prepisuje canvas dijela.
- `ZoomToIssue` radi nad scenom odabranog dijela.

Rezultat: Validation UVIJEK odgovara dijelu na canvasu; nestaje prikaz tuđe putanje.

## Faza 2 — Cut exclusions kao per-part stanje

REZATI/NE REZATI seli s globalnog legacy `_excludedContourIds` na **`Part`**:

- **`ContourId` value object** (ne sirovi `int`): `readonly record struct ContourId(int Value)`. Danas je
  `4`, sutra može biti `Outer-0`/`Hole-2`/GUID — uvodimo ga ODMAH da kasnije nema migracije.
- **Domena:** `Part.ExcludedContourIds` (skup `ContourId` koje se NE REŽU; default prazno). Kao
  `OriginOffset` (ADR-021): nepromjenjivo, putuje s projektom.
- **Processor ODLUČUJE rezati/ne rezati — NE briše geometriju.** Precizno:

  ```
  Contour → CutCandidate → ShouldCut? → (da) Toolpath | (ne) —
  ```

  Za isključenu konturu: geometrija POSTOJI, kontura POSTOJI, Review POSTOJI, Validation POSTOJI —
  samo NEMA Toolpath. Ta ista kontura kasnije nosi bridge/tabs/etch/common-line (zato ne brišemo).
- **Fingerprint (ADR-014):** raste za točno jedan izvor invalidacije — `ExcludedContourIds`.
- **Persistencija:** serijalizira se s `Part`-om (bez migracije; stari projekti = prazno).
- **VM/UI:** komanda „ne reži konturu #N" u Validation kartici uređuje `ExcludedContourIds` ODABRANOG
  dijela → reobrada → `ShowSelectedPart` re-renderira taj dio. Undoable (pravilo #5).
- **Legacy:** `_excludedContourIds` + `CutExclusionCommand` nad `LastPipeline` se povlače; Extensions
  kanal (ADR-005) migrira na per-part zapis ili se čita kao prazno.

## Slojevi

- **Kernel/Core:** `ContourId`; `Part.ExcludedContourIds`; `PartProcessor` odluka rezanja;
  `PartFingerprintService`; persistencija.
- **ViewModels:** `ShowSelectedPart` puni `Issues = Validation + Review`; REZATI komanda nad odabranim
  dijelom; uklanjanje `LastPipeline` kao canvas/Validation izvora. PublicAPI + testovi.
- **App:** Validation kartica ostaje bindana na `Issues` — bez strukturne izmjene.

## Redoslijed (build-gate po fazi)

1. **Faza 1:** Validation + scena isključivo iz odabranog dijela; retirati `LastPipeline` canvas write.
   **Build-gate uključuje invarijantni test:** selekcija dijela → `Issues` = Validation+Review TOG dijela;
   REZATI stari (legacy) put NE dira canvas; svi prikazi nose isti `PartId`.
2. **Faza 2:** `ContourId` + `Part.ExcludedContourIds` + processor odluka + fingerprint + persistencija +
   per-part REZATI komanda.

## Ne-ciljevi

- Bez promjene renderera/layera (ADR-023).
- Bez diranja nestinga (ADR-011).
- Legacy single-„Otvori DXF" validacija u status/log ostaje (dijagnostika), samo ne prepisuje canvas.
