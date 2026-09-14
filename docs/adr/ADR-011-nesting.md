# ADR-011 — Nesting kao opći sustav (Sheet, Placement, Nesting Profile)

**Status:** prihvaćeno (odluka vlasnika projekta)
**Datum:** 2026-07-28
**Kontekst:** V2, nakon ADR-010 (Part-centrična backend domena).
**Izvedba:** vidi §Inkrementi na dnu — N1 napravljen 2026-09-14.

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

---

## Inkrementi izvedbe (UI i wiring, nakon 2026-09-14)

**Zatečeno stanje prije N1:** domenski model, ugovori, `ShelfNestingStrategy` i `NestingService` **postojali
su i bili registrirani u DI**, ali ih **nitko nije zvao** — nijedan poziv iz `Inostvor.ViewModels`. Motor je
bio napisan i mrtav. Uz to nije postojala nijedna komanda za dodavanje lima, pa čvor „Limovi" nikad nije ni
imao sadržaj.

### Odluke donesene uz N1 (Ivan, 2026-09-14)

**Ključ grupe = `Stroj · Materijal · Debljina`** („Manufacturing Group"). Pojam nije nov — XML dokumentacija
na `Part.Machine` ga je već imenovala. Stroj je u ključu **namjerno**: jednostrojnost lima (odluka uz nalaz
10.8, „lim ima jedan stroj") time prestaje biti provjera koju netko mora zvati i postaje **posljedica
grupiranja**. Dijelovi različitih strojeva fizički ne mogu završiti u istoj grupi.

**Lim NEMA stroj.** Lim je sirovina: materijal, debljina, širina, visina. Koji ga stroj reže određuju pozicije
koje na njega stanu. `SheetStock` zato ostaje nepromijenjen — prvotna sumnja da mu nedostaje `MachineId` bila
je promašena. „Ako lima nema na lageru, kreira se na licu mjesta" (N2).

**Nesting je treći `WorkspaceMode`**, ne panel u Jobu. Ulazi se komandom iz trake, neposredno prije „Single
Part mode" (položaj privremen do nalaza 10.7). Ne traži odabranu poziciju — nesting je operacija nad cijelim
poslom, pa nema pickera.

**Nesting je mjesto UREĐIVANJA, ne preglednik.** Sve što se ondje definira piše na `Part` i preživi spremanje;
u Single Partu je pozicija zatim već definirana. Dosljedno ADR-033 (`Part` je autoritet).

**Nedefinirane pozicije se VIDE**, odvojeno i sa **svim** razlozima nabrojanima („nema stroja · nema
debljine"), a ne samo prvim — inače operater popravi jedno pa dobije isti dio natrag.

### N1 — mod + grupiranje (napravljeno)

- `ManufacturingGroupKey/Group/Grouping` + `UnclassifiedPart` u Coreu; čista funkcija, deterministički
  redoslijed. Kriterij „klasificiran" je **isti kao gate G3** u `ReadyForGCodeEvaluator`, da Nesting i
  checklist spremnosti ne mogu tvrditi različito o istom dijelu.
- `WorkspaceMode.Nesting`, `IsNestingMode`, `EnterNestingModeCommand`, `NestingViewModel`.
- Osvježavanje ide kroz **postojeći** `JobViewModel.Reprocessed` — bez novog notification lanca.
- 12 testova; jezgra je `RazlicitStroj_RazliciteGrupe` — jedino mjesto koje bi primijetilo da stroj ispadne
  iz ključa i da jednostrojnost tiho nestane.
- **Izmjereno u aplikaciji:** na 20 pozicija pet grupa po debljini; na drugom projektu dvije grupe
  (Aluminij/Čelik, isti stroj i debljina) + jedna nedefinirana pozicija s razlogom „nema materijala".

**Nije u N1, ostaje za dovršetak:** sličice pozicija (definirane s ispunom, nedefinirane samo obrisom),
klik na poziciju i desni klik → `Part Properties` kroz ADR-037 ruter.

**N2 (sljedeće):** limovi — dodavanje/kreiranje na licu mjesta, i tek nakon toga poziv `INestingService`.
