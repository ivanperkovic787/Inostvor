# ADR-011 — Nesting kao opći sustav (Sheet, Placement, Nesting Profile)

**Status:** prihvaćeno (odluka vlasnika projekta)
**Datum:** 2026-07-28
**Kontekst:** V2, nakon ADR-010 (Part-centrična backend domena).

## Odluka

Nesting NIJE "algoritam koji slaže pravokutnike" nego domena. `Sheet` i `Placement`
postaju TRAJNI domenski objekti (ravnopravni s `Part`), algoritam je zamjenjiva
strategija odabrana kroz **Nesting Profile**, a sva V1 ograničenja su posljedica
odabrane strategije, ne arhitekture.

## Hijerarhija

```
Project ── Parts (definicije)          [izvor istine, persist]
        ── Sheets = SheetStock         [izvor istine, persist]
        ── NestingProfile              [izvor istine, persist — koji + kako]
        └─ NestingLayout               [ODLUKA korisnika, persist]
              └─ NestedSheet
                    └─ Placement
```

## 1. NestingLayout je PERSISTIRAN, ne cache

Za razliku od toolpatha (izveden), nesting raspored je KORISNIČKA ODLUKA i sprema se
u projekt od početka. Auto-raspored je početna vrijednost; nakon reotvaranja projekt
reproducira IDENTIČAN raspored. Zato `NestingLayout`, `NestedSheet`, `Placement` žive
u `Core.Model.Project` (izvor istine, JSON persist), a ne među izvedenim rezultatima.

## 2. Placement kao zaseban objekt + LockedByUser

```
Placement { Id, PartId, SheetId, Position, RotationDegrees, Mirror, BoundingBox, Status, LockedByUser }
```

- `Position` + `RotationDegrees` + `Mirror` = kompozitni transform (držani eksplicitno).
- `LockedByUser` od početka: budući Auto Nest NE pomiče ručno zaključane dijelove.
- `Status` (enum: Placed, Unplaced, Collision…) — proširiv.
- Bez promjene modela: collision/ručno pomicanje → `Status`/`Position`/`LockedByUser`;
  common-line/bridge/chain → ZASEBNI objekti na `NestedSheet` koji referenciraju
  `Placement.Id`; remnant → poseban tip lima.

## 3. Nesting Profile (kako se slaže) — analogno Technology/Machine

```
NestingProfile { Id, Name, StrategyId, MarginFromEdge, SpacingBetweenParts, AllowedRotations, Settings }
```

Shelf NIJE ugrađeni algoritam nego jedna vrijednost `StrategyId` unutar profila.
Profil nosi pravila (rub, razmak, dopuštene rotacije) i settings-bag za parametre
specifične strategiji. V1 = jedan profil (Shelf); arhitektura spremna za više bez
promjene modela. Projekt UGRAĐUJE aktivni profil (kao Technology/Machine).

## 4. Nesting Engine potpuno zamjenjiv

```
INestingStrategy.Nest(NestingInput) -> NestingLayout
NestingInput { NestingPart[] (PartId + Footprint(Aabb) + Quantity), SheetStock[], NestingProfile, LockedPlacements[] }
```

- Strategija je ČISTA GEOMETRIJA (otisci ulaze, raspored izlazi) → testabilna bez pipelinea.
- Registracija bez diranja jezgre: `INestingStrategyProvider` (obrazac `ICutOrderStrategy`/
  `IPostProcessorPlugin`). Nove strategije (Shelf → Guillotine → Skyline → Genetic → AI).
- Otisci (Aabb) se izvode iz geometrije dijela u zasebnom koraku (`NestingService`), ne
  u strategiji. Nesting radi nad Parts+Sheets, NE nad JobResult.

## 5. V1 opseg (posljedica strategije)

`ShelfNestingStrategy`: rektangularni bin-packing, rotacije 0°/90°, bez common-line/
bridge/remnant. Sve to je ŠTO Shelf podržava — buduće strategije proširuju bez modela/jezgre.

## 6. Report

`SheetUtilizationContributor : IReportContributor` čita `NestingLayout`: broj limova,
iskorištenost, otpad, (kasnije) ostatci, common/bridge/chain rezovi, vrijeme po limu.
Report model se ne mijenja; `ReportContext` raste aditivno (opcionalno nesting polje).

## 7. Smjer: tri biblioteke

Kao što danas postoji Technology Library, planiraju se tri paralelne biblioteke
(isti obrazac repozitorija + editora):
- **Technology Library** — kako se reže.
- **Machine Library** — čime se reže.
- **Nesting Library** — kako se slaže (`NestingProfile`).

## Sloj

- Persistirani domenski tipovi (`Placement`, `NestedSheet`, `NestingLayout`,
  `UnplacedPart`, `NestingProfile`, enumi) → `Core.Model.Project`.
- Ulazni/strategijski tipovi (`NestingPart`, `NestingInput`, `INestingStrategy`,
  `INestingStrategyProvider`) → `Core.Abstractions`.
- `ShelfNestingStrategy`, provider, `NestingService` → `Core.Services` (izlučivo u
  `Inostvor.Nesting` plugin modul kasnije bez preinake).

## Redoslijed (arhitektura → testovi → kod, bez UI-a)

Domenski model + `INestingStrategy`/provider → `ShelfNestingStrategy` + testovi (čista
geometrija) → `NestingService` (otisci) + testovi → `SheetUtilizationContributor`.
