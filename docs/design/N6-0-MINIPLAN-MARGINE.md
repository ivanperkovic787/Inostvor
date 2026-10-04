# N6.0 — Margina i razmak po limu (inventar + mini-plan, čeka GO)

Status: **inventar gotov; mini-plan s otvorenim tehničkim odlukama D1–D5; bez koda.** Datum: 2026-10-03.
Podloga: `N6-INVENTAR-VISE-LIMOVA.md` §7 (M1–M6) i §9. **Opseg:** autoritet za `EdgeMargin` / `PartSpacing` prelazi s
`NestingProfile` posla na konkretni `NestedSheet`, uz tehnologiju, default, migraciju i UI. **NE:** N6 raspoređivanje,
`Popuni`, više limova, Shelf (T1), Single Part, `AllowedRotations` (ostaje u profilu).

## 1. `NestedSheet` i persistencija

| točka | stanje (kod) |
|---|---|
| model | `NestedSheet` (record): `Id`, `SheetStockId`, `MachineId`, `Width`/`Height` (samo virtualni okvir), `Placements`, `CutOrderStrategyId`, `WorkOrigin`, `Utilization` — nema margine ni razmaka |
| gdje nastaje | (1) `NestingViewModel.OpenSheetFor` — jedini produkcijski put za nesting lim (materijalizira lim zalihe kad ga za taj stroj još nema); (2) `SinglePartLayoutFactory` — virtualni radni okvir Single Parta (izvan opsega); (3) `ShelfNestingStrategy` — mrtav put (T1) |
| JSON | projekt je ZIP s `project.json`; `ProjectDocument` se serijalizira IZRAVNO (bez DTO-a) kroz `ProjectJson.Options` (ignorira null) |
| verzije | `ProjectStore.CurrentFormatVersion = 2`; lanac `IProjectMigration` nad `JsonNode` (v → v+1), postoji v1→v2 (path rules) |
| stari projekti | lim bez novih polja bi se deserijalizirao na C# default — zato treba eksplicitna migracija v2→v3 (prazni i puni limovi isto) |

## 2. Tehnologija i SQLite

| točka | stanje (kod) |
|---|---|
| model | `TechnologyEntry` (Id, Name, Material, ThicknessMm, Gas, Amperage, `Settings: TechnologySettings`, Status, Version, Source, …, `Extra`) |
| SQLite | tablica `technologies (id, name, format, json)` — cijeli entry je JSON u jednom stupcu; repozitorij `TechnologyRepository` |
| lookup | `TechnologyProfileLookup.Find(profiles, material, thickness)` → kandidati po Status → Version → Name (ADR-034, bez stroja) |
| nalaz | **`TechnologySettings` ulazi u otisak / toolpath dijela** (ADR-040 A-3, snapshot u dio) — polja margine/razmaka tamo bi promijenila otiske i pokrenula reobradu svih dijelova. Zato NE u `TechnologySettings`. |
| posljedica | nova polja na `TechnologyEntry` kao NULLABLE (`EdgeMarginMm?`, `PartSpacingMm?`): JSON u SQLite → **bez promjene SQL sheme**; postojeći zapisi = null = „nije zadano" → fallback |
| UI | Technology Library Editor (postojeći panel) treba dva polja; `TechnologyEntryValidator` — ≥ 0 |

## 3. Čitači sadašnjih vrijednosti (potpuna pretraga `src`)

| mjesto | čita | za koji lim | namjena |
|---|---|---|---|
| `NestingViewModel.PripremiRaspored` ~1662–1680 | `profile.MarginFromEdge` | otvoreni lim | korisna ploha (IFP Row / NFP), poruka „Margina prevelika" |
| `NestingViewModel.PripremiRaspored` ~1737–1755 | `profile.SpacingBetweenParts` | otvoreni lim | `SheetArrangeInput.SpacingBetweenPartsMm` + `NestingGeometryOptions` (NFP obris, ključ, `EnsureCompatible`) |
| `NestingViewModel` ~2555–2574 (`NextFreeCorner`) | oba | otvoreni lim | ručni smještaj novog komada |
| `NestingViewModel.RebuildPlacements` ~2708 | `SpacingBetweenParts` | otvoreni lim | S1 povreda razmaka (`MinimumDistance`, `HasSpacingViolation`, HUD) |
| `ShelfNestingStrategy`, `NestingService` | profil | — | mrtav put, T1 — ne dira se |
| `JobViewModel`, `ProjectDocument`, `NestingProfile` | profil kao cjelina | — | nosi i `StrategyId`, `AllowedRotations`, `Settings` (izbor raspoređivača) — ostaje |
| Core / Cam (`SheetArrangeInput`, `NestingGeometryOptions`, `NfpArrangeContract`, `LazyNfpProvider`, `PreparedNfpSet`, `NestingGeometryService`) | vrijednost koju im preda VM | — | NE čitaju profil; ostaju nepromijenjeni |

Nema drugih referenci (DTO / klon / serijalizacija je izravna). **Nula neobjašnjenih.**

## 4. NFP kompatibilnost

- Razmak ulazi u `NestingGeometryOptions.SpacingBetweenPartsMm` → obris (napuhavanje S/2), `NestingGeometryKey.SpacingMm`
  i razrješenje (`NfpVariantResolution.SpacingMm`); `EnsureCompatible` i `NfpArrangeContract` provjeravaju razmak.
- `NestingCollisionService` je SINGLETON (keš dijeljen svim limovima) — ključ nosi razmak, pa dva lima s različitim
  razmakom NIKAD ne dijele NFP. `LazyNfpProvider` nastaje po pokretanju. **Nakon N6.0 ništa se tu ne mijenja** — VM
  samo predaje razmak lima umjesto razmaka profila.

## 5. S1

`RebuildPlacements` za otvoreni lim: `MinimumDistance(b, razmak)`, prag `razmak − 0,1` → `HasSpacingViolation`, HUD.
Nakon N6.0: razmak otvorenog LIMA. Promjena razmaka lima → obnova → amber po M5.

## 6. UI

- Postojeće: alatna traka lima nosi per-lim postavku **Nul-točka** (`DropDownButton` + flyout); Properties panel je za
  dijelove; editor profila posla ne postoji; Technology Library Editor postoji.
- Prirodno mjesto: **drugi `DropDownButton` uz Nul-točku**, npr. „Margina 10 · Razmak 5" → flyout s dva broja, oznakom
  izvora (tehnologija / zadano 10/5 / ručno) i „Vrati na tehnologiju". Promjena = korak povijesti + prljav projekt
  (isti put kao ostale izmjene rasporeda).

## 7. Testovi (klasifikacija)

| datoteka | što radi | kategorija |
|---|---|---|
| VM: `NestingPlacementTests`, `NestingCutBoundsTests`, `NestingCutOrderStrategyTests`, `NestingSelectionBandTests`, `NestingSheetPropertiesTests` | postavljaju `NestingProfile` (margina 0, razmak 10) da bi lim imao tu geometriju | ovisno o D1: **C** (ako fallback čita profil) ili **B** (harness postavlja vrijednosti lima) |
| VM: `NestingSpacingViolationTests` | razmak profila → S1 | isto |
| VM: `NestingNfpArrangeTests:64` | `SpacingMm == job.NestingProfile.SpacingBetweenParts` | **A** (tvrdnja mijenja izvor: razmak LIMA) |
| VM: `JobNestingProfileTests`, `NestingArrangeStrategySelectionTests` | profil posla kao cjelina / izbor raspoređivača | C |
| Data: `NestingProfileRoundTripTests`, `ProjectStoreTests` (margina 12 u profilu) | round-trip profila | C (profil ostaje u modelu) |
| Core: `ShelfNestingStrategyTests`, `NestingServiceTests` | Shelf | C (T1) |
| Integration: komentari u `NfpClarificationTests`, `NestingGeometryServiceTests` | samo XML komentar | C |

**Novi testovi N6.0:** migracija v2→v3 (prazan i popunjen lim dobivaju vrijednosti profila; ponovno spremanje / učitavanje
bez gubitka); default iz tehnologije (podudaranje materijal + debljina; null polje → fallback; nema tehnologije →
fallback); operaterova promjena (korak povijesti, Undo, prljavo); **dva lima iste zalihe s različitom marginom /
razmakom** — raspored, ručni smještaj i S1 svaki koristi svoje; NFP: različiti razmaci → različiti ključevi (nema
dijeljenja); M5: promjena ne pomiče komade, amber gdje treba.

## 8. Otvorene tehničke odluke (za GO)

- **D1 — fallback lanac.** Zaključano je „fallback 10 / 5". Prijedlog: `tehnologija → vrijednosti profila posla →`
  (profil je u svim stvarnim projektima 10 / 5 jer editora nema). Učinak: isti rezultat u praksi, a ~6 VM testova ostaje
  **C** jer njihov profil i dalje određuje novi lim. Alternativa: tvrdih 10 / 5 i harness tih testova (B).
- **D2 — polja na `TechnologyEntry`** (nullable), ne na `TechnologySettings` (otisak dijela). Prijedlog: DA.
- **D3 — UI:** `DropDownButton` uz Nul-točku (gore). Prijedlog: DA.
- **D4 — izvor vrijednosti na limu:** spremiti samo vrijednosti, ili i oznaku izvora (tehnologija / zadano / ručno) za
  prikaz. Prijedlog: i oznaku — UI tada ne nagađa, a „Vrati na tehnologiju" ima smisla.
- **D5 — Single Part** ima vlastitu, operaterom uređivu marginu (`SinglePartViewModel.MarginMm`) za virtualni okvir —
  izvan N6.0, nepromijenjen. Prijedlog: DA.

## 9. Redoslijed implementacije (nakon GO)

1. Core: polja na `NestedSheet` (+ D4); `TechnologyEntry` polja; validator. PublicAPI.
2. Data: migracija projekta v2→v3; format verzija 3.
3. VM: default pri `OpenSheetFor` (lookup → D1 lanac); četiri čitača prelaze na otvoreni lim; promjena vrijednosti lima
   (korak povijesti).
4. App: flyout uz Nul-točku; dva polja u Technology Library Editoru.
5. Testovi (novi + A / B prema D1) → gate → smoke (stari projekt se otvara s istim rasporedom; promjena razmaka →
   amber; dva lima različitih vrijednosti).

## 10. Faza 1 — Core + Data + VM (2026-10-03, čeka gate)

- **Core:** `NestingValueSource` (Technology / Fallback / Manual); `NestedSheet.EdgeMarginMm` / `EdgeMarginSource` /
  `PartSpacingMm` / `PartSpacingSource` (zadano 10 / 5 / Fallback); `TechnologyEntry.EdgeMarginMm?` / `PartSpacingMm?`
  (validator ≥ 0); `SheetNestingDefaults.Apply` — prvi kandidat `TechnologyProfileLookup.Find`, po polju neovisno,
  inače profil posla (Fallback).
- **Data:** `SheetNestingParametersV2ToV3Migration` (svaki lim bez polja ← profil ili 10 / 5, izvor Fallback; postojeća
  polja netaknuta); `CurrentFormatVersion = 3`; registrirano u DI.
- **VM:** `OpenSheetFor` upisuje vrijednosti SAMO pri materijalizaciji; četiri čitača (`PripremiRaspored` margina +
  razmak, `NextFreeCorner`, S1 u `RebuildPlacements`) čitaju LIM. Profil ostaje za `StrategyId` / `AllowedRotations`.
- **Testovi:** `SheetNestingParametersMigrationTests` (6, uključujući mali gate v2 → v3 → ponovno otvaranje),
  `NestingSheetParametersN60Tests` (6). Izmjene postojećih: A — `ProjectStoreTests` `FormatVersion` 2 → 3 (dva mjesta);
  B — ručno složeni v1 / v2 projekti u `ProjectStoreTests` (4) i `PathRulePersistenceTests` (1) dobivaju migraciju v2→v3
  u konstruktoru `ProjectStore`. Ostalo C.

Gate faze 1: **2458 / 0 / 0**; uz ispravak poruke `PieceDoesNotFit` (naziv pozicije umjesto Id-a) **2460 / 0 / 0**.

## 11. Faza 2 — izmjena na limu + UI (2026-10-04, čeka gate)

- **VM:** `SetOpenSheetSpacing` — promijenjena vrijednost dobiva izvor Manual, nepromijenjena zadržava svoj; neispravna
  (negativna / NaN / ∞) se odbija; bez promjene nema koraka povijesti; jedan `ReplaceSheet` = jedan korak. Komadi se ne
  pomiču (M5) — obnova preračuna S1. Tekstna polja + `ApplySheetSpacingCommand` (zarez ili točka, Enter);
  `ResetSheetSpacingToTechnologyCommand` primjenjuje TRENUTNU tehnologiju (D4), inače profil. Uređivanje zaključano
  dok raspored traje.
- **UI:** `DropDownButton` „Margina X · Razmak Y" uz Nul-točku; flyout s dva polja, oznakom izvora, Primijeni i
  Vrati na tehnologiju. Editor tehnologije: sekcija NESTING (prazno = nije zadano).
- **Testovi:** `NestingSheetParametersN60Tests` +13 (ručna izmjena, izvor po polju, bez koraka za iste vrijednosti,
  neispravne vrijednosti, parsiranje teksta, Vrati na tehnologiju s izmijenjenom tehnologijom, invarijanta D1, M5 amber
  bez pomaka, dva lima iste zalihe), `NestingNfpArrangeTests` +1 (NFP izvor nosi razmak lima),
  `TechnologyEditorNestingDefaultsTests` +5. Postojeći C.

Gate faze 2: **2479 / 0 / 0**. Smoke: amber pri većem razmaku, Undo / Redo, neispravan unos — u redu.
**Nalaz smokea:** neprimijenjen unos ostajao je u poljima flyouta (traka 20 / 5, polja 10 / 3), a zatvaranje ga je
tiho odbacivalo — „Presloži lim" radio je sa starim vrijednostima.

## 12. Odluka A — flyout je privremeni editor (2026-10-04)

- **Dogovoreno ponašanje:** otvaranje flyouta puni polja stvarnim stanjem lima; zatvaranje (klik izvan, uključujući
  klik na naredbu) primjenjuje valjanu izmjenu kao jedan korak povijesti; nevaljan unos ne mijenja lim; bez izmjene nema
  koraka; Primijeni / Enter primjenjuju bez zatvaranja.
- **Tvrda granica (invarijanta):** nakon zatvaranja flyouta polja ne mogu prikazivati vrijednosti različite od
  `NestedSheet`.
- **Kod:** `BeginSheetSpacingEdit` (Opening), `CommitSheetSpacingEdit` (Closing, Primijeni, Enter) — commit uvijek
  završava osvježavanjem polja iz lima. `Closing` se okida na pritisak izvan flyouta, prije klika na naredbu.
- **Testovi:** +7 u `NestingSheetParametersN60Tests`, uključujući obavezni slučaj 20 / 5 → upis 10 / 3 → zatvaranje →
  Presloži lim (Row) koristi marginu 10 i razmak 3 (provjereno na okvirima, ne vizualno).
- **Obavezni smoke:** lim 20 / 5 → otvori → upiši 10 / 3 → klik izravno na Presloži lim → raspored s 10 / 3.

Gate odluke A: **2486 / 0 / 0**.
**Smoke (aplikacija, 100x100.ino, 600 × 600, NFP):** unos u flyout bez Primijeni → zatvaranje → Presloži lim: traka
„Margina 10 · Razmak 3", raspored 40 / 40; zatim 20 / 8 → Presloži lim: odabrani komad u donjem lijevom kutu ima kut
gabarita **X = 20, Y = 20** (brojčano, traka) — margina lima stvarno korištena. Ranije: amber pri razmaku 15, Undo /
Redo, nevaljan unos — u redu.
**Opaženo izvan N6.0:** gabarit reza (zelena linija) uključuje ulaze, koji mogu ući u pojas margine — margina se
primjenjuje na obris komada, ne na putanju (stanje i prije N6.0).
**Smoke — Vrati na tehnologiju:** tehnologija Čelik 2 mm = 15 / 3 → postojeći lim ostao na ručnim vrijednostima dok
operater nije izričito kliknuo; nakon klika 15 / 3, izvor „iz tehnologije"; Presloži lim (NFP) → kut gabarita komada
**X = 15, Y = 15**.

## 13. Zatvaranje — **N6.0 ZATVOREN** (2026-10-04)

- Gate **2486 / 0 / 0**; smoke: migracija v2 → v3, ručna izmjena, amber, Undo / Redo, nevaljan unos, odluka A (unos bez
  Primijeni → zatvaranje → Presloži lim), Vrati na tehnologiju — margina brojčano potvrđena dvaput (20 i 15).
- Opaženo: gumb margine / razmaka je onemogućen (siv) dok NFP raspored traje.
- **Otvoreno izvan N6.0:** amber za komad u pojasu margine; ulazi (lead-in) u pojasu margine.
