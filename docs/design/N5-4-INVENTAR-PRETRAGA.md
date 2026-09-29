# N5.4 korak 4 — inventar za spajanje `PreparedNfpSet` s pretragom (samo čitanje)

Ništa nije mijenjano. Bez koda, bez dizajna algoritma, bez odluka — samo stanje koda i nalazi.
Oznake: **[I]** postoji i koristi se · **[E]** postoji, nije spojeno (ili samo u testovima) ·
**[N]** ne postoji.

---

## 1. Što pretraga danas stvarno treba i gdje je veza placement → `PartId`

### 1.1 Ulaz koji postoji — `SheetArrangeInput` (`Core/Abstractions/SheetArrange.cs`)

| polje | sadržaj | za NFP |
|---|---|---|
| `UsableSheetBounds` | ploha s marginom već odbijenom (VM, `NestingViewModel.cs:1171-1174`) | treba — IFP se računa iz nje |
| `SpacingBetweenPartsMm` | ukupan razmak | u NFP-u je već **u obrisima**; `PreparedNfpSet.EnsureCompatible` provjerava isti broj |
| `AllowedRotationsDegrees` | `CanonicalRotations` (`:1302`): **cijeli** stupnjevi, normalizirani, bez duplikata, **u poretku profila** (poredak = preferencija) | vidi 1.3 |
| `Placements` | zatečeni redoslijed = autoritet redoslijeda rezanja | treba — isto |
| `OrientedBounds` | sirovi gabarit po `(PlacementId, kut)`, `Position = 0` | NFP ga ne treba za koliziju; vidi 1.4 |

### 1.2 Veza placement → `PartId` — **[I], jedno mjesto**

- `Placement.PartId` je izravno polje zapisa.
- Jedino preslikavanje dio ↔ geometrija je u `PripremiRaspored`:
  `var items = _job.Parts.ToDictionary(p => p.Part.Id)` (`NestingViewModel.cs:1185`), pa
  `items[placement.PartId].PreviewScene.Contours`.
- Više placementa dijeli isti `PartId` → ista varijanta `(PartId, kut)` u `PreparedNfpSet`. Iz
  placementa do NFP-a je dakle `placement.PartId` + odabrani kut — ništa više ne treba.

### 1.3 Kutovi — skup se poklapa, poredak ne

- VM kutovi su **cijeli brojevi** (`IReadOnlyList<int>` u profilu) normalizirani u [0, 360). Cam
  `NormalizeDegrees` nad istim cijelim brojem daje **isti `double`** → `PreparedNfpSet.Rotations` i
  `AllowedRotationsDegrees` imaju iste vrijednosti. Kvantizacija danas nije potrebna.
- **Poredak se razlikuje:** ulaz je u poretku preferencije profila, `PreparedNfpSet.Rotations`
  uzlazno. Članstvo daje skup, poredak ulaz.

### 1.4 Nalaz A — rub lima: dvije izvedbe istog ugovora danas ne bi slagale isto

- **Row (N5.2)**: sirovi gabarit mora stati u `UsableSheetBounds`; komad smije **dodirnuti** rub
  korisne plohe. Zapisano: „Prema rubu lima razmaka nema (margina je već u `UsableSheetBounds`)"
  (`N5-4-INVENTAR.md:174`).
- **Mjerni spikeovi** (`NestingCandidateSpikeTests.cs:94-97`, `NestingSearchScalingTests.cs:133-136`,
  `NestingSearchAabbTests.cs:87-90`): IFP iz **napuhanog** obrisa (`polygon.Bounds`) → do ruba ostaje
  margina **+ razmak/2**.
- Posljedica: ista `SheetArrangeInput` dala bi NFP rasporedu uži lim od Row-a za `razmak/2` po
  strani. Otvoreno za dizajn pretrage — ne odlučuje se ovdje.

### 1.5 Izlaz — što pretraga mora proizvesti

- `Placement.Position` — kod NFP-a je translacija kandidata **izravno** `Position`: obris iz
  `FromContours` je u okviru `PlacementTransform` uz `Position = 0`. Pravilo „kut − Min" je pravilo
  gabaritnog prostora; IFP formula `usable.Min − bb.Min` ga već sadrži.
- `Placement.RotationDegrees` — iz dopuštenog skupa.
- `Placement.BoundingBox` — Row ga postavlja (`RowSheetArrangeStrategy.cs:128`) na **sirovi**
  okvir. NFP izvedba mora ga postaviti isto (iz `OrientedBounds` + `Position`), ne iz napuhanog obrisa.

---

## 2. `ISheetArrangeStrategy` — ugovor i mjesta predaje (bez izbora)

### 2.1 Postojeći ugovor

```csharp
interface ISheetArrangeStrategy { string Id; string DisplayName; SheetArrangeResult Arrange(SheetArrangeInput input); }
interface ISheetArrangeStrategyProvider { Strategies; Resolve(string id); }   // nepoznat id → Row, nikad iznimka
```

- Sinkrono, bez tokena, bez napretka — **namjerno nepromijenjeno** u N5.4 lifecycleu.
- Strategije su DI singletoni (`App.xaml.cs`); izbor po `profile.Settings["arrange.strategy"]`
  (`NestingViewModel.cs:1217-1218`).
- `SheetArrangeInput` je „čisti podatak", a `N5-2-ARRANGE-INPUT.md` §2.5 je zaključao da NFP
  izvedba dobiva **vlastiti** ulazni zapis.
- VM komentar (`:1064-1066`) već kaže: „Za NFP token mora ići do mjesta dugog rada — to je zaseban
  korak."

### 2.2 Konkretna mjesta gdje bi `PreparedNfpSet` mogao ući

| # | mjesto | što se dira |
|---|---|---|
| a | novo polje u `SheetArrangeInput` | postojeći zapis; sukob s §2.5 („vlastiti ulazni zapis") |
| b | zaseban ulazni zapis + zasebno sučelje NFP strategije | novi ugovor; provider danas zna samo `ISheetArrangeStrategy` |
| c | VM dvofazno: `PreparedNfpSetBuilder` pa strategija, oboje unutar `Task.Run` (`:1082-1084`) | `ArrangeOpenSheetAsync`, `PlanRasporeda` (`:1129`) |
| d | konstruktor strategije po pozivu | isključeno činjenicom: strategije su DI singletoni |

**Pitanje koje prethodi svakom izboru:** VM mora znati **treba li** razriješena strategija NFP prije
nego što plati predračun — Row ga ne smije platiti. Danas VM o strategiji zna samo `Id` i
`DisplayName`.

---

## 3. Postojeći tokovi neuspjeha — gdje se danas odlučuje

### 3.1 Tko proizvodi koji ishod

| ishod | proizvođač | uvjet | mjesto |
|---|---|---|---|
| `NoChange` | VM | nema raspoređivača / lima / komada | `NestingViewModel.cs:1144-1160` |
| `InvalidSheet` | VM | nema zalihe; margina ≥ pola lima | `:1166-1182` |
| `PieceDoesNotFit` | **VM** | placement bez dijela u poslu („dio je obrisan") | `:1190-1198` |
| `PieceDoesNotFit` | **VM** | `PlacementOrientation.Bounds` = `null` („nema mjerljivu geometriju") | `:1206-1210` |
| `PieceDoesNotFit(id)` | **strategija** | komad sam ne stane na praznu plohu ni u jednoj orijentaciji (`StaneSam`) | `RowSheetArrangeStrategy.cs:69-75` |
| `CannotArrangeAll` | strategija | pojedinačno stanu, zajedno ne | `:95-100` |
| `NoChange` | strategija | izračunano = postojeće | `:132` |
| `StrategyContractViolation` | VM | drukčiji multiset `Placement.Id` | `:1271-1277` |
| `Cancelled` / `Stale` | VM (async) | prekid / lim promijenjen | `:1086-1114` |

VM komentar na `:1193-1195` već bilježi da dva VM uzroka dijele `PieceDoesNotFit`, a razlikuju se
samo tekstom — „kandidat za vlastiti ishod kad se pokaže da treba".

### 3.2 Gdje `UnresolvedPartIds` dodiruje postojeće tokove — činjenice, bez odluke

- **`PlacementOrientation.Bounds` = `null` ⇔ dio nema nijedan segment** (`PlacementOrientation.cs:32`).
- **`FromContours` = `null`** kad nema vanjske konture, ima **više vanjskih** (više tijela), ili je
  obris degeneriran.
- Dakle **nisu isti skup:** dio s dva tijela danas **prolazi** VM provjeru (ima gabarit) i Row ga
  slaže, a u NFP skupu bio bi u `UnresolvedPartIds`. Nijedan postojeći ishod to ne pokriva točno.
- Najbliži presedan u kodu je VM grana „nema mjerljivu geometriju" (`:1206`) — VM, prije
  strategije, `PieceDoesNotFit` bez `FailedPlacementId` u rezultatu, uzrok samo u tekstu.
- Ekvivalent `StaneSam` u NFP svijetu je prazan IFP — ta je odluka već kod strategije.

---

## 4. VM lifecycle i stvarni izvor kontura

### 4.1 Što postoji — **[I]**

| korak | mjesto | napomena |
|---|---|---|
| snimka lima **iz rasporeda** | `:1156` | ne iz `OpenSheet` (regresija zatvorena) |
| plan nepromjenjiv, sastavljen na UI dretvi | `:1129`, `:1137-1230` | pozadina čita bez sinkronizacije |
| rad na pozadini | `Task.Run(..., ct)` `:1082-1084` | token prekida samo **prije** starta |
| prekid tijekom rada | `:1097-1101` | rezultat se odbacuje; strategija se ne zaustavlja |
| zastarjelost | `ReferenceEquals(sad, plan.Lim)` + `OpenSheet?.Id` `:1109-1114` | |
| commit na UI dretvi | `ConfigureAwait(true)`, `PredajRaspored` na **trenutni** raspored `:1116`, `:1279-1288` | |
| status | jedan tekst „Raspoređivanje u tijeku…" `:1077`, `IsArranging` | nema napretka |

### 4.2 Izvor kontura — **[I], provjereno**

- `PartItemViewModel.SetResult` (`PartItemViewModel.cs:656-661`):
  `new RenderScene(result.Contours, [])`; `RenderScene.Contours` je **ista referenca** liste
  (`RenderScene.cs:26`). Dakle `PreviewScene.Contours` ≡ `PartResult.Contours`, s nul-točkom.
- Izravno: `internal PartResult? Result` (`PartItemViewModel.cs:721`).
- Bez rezultata → `RenderScene.Empty` → prazne konture → danas VM „nema mjerljivu geometriju";
  u NFP-u `FromContours` → `null`.

### 4.3 Nalaz B — zastarjelost pokriva lim, ne geometriju dijela

- Provjera je `ReferenceEquals` **lima**. Izmjena parametara oblika tijekom rada → reprocess →
  `SetResult` mijenja konture dijela, ali **ne** mijenja `NestedSheet` referencu.
- Row traje milisekunde — nebitno. NFP predračun traje do desetaka sekundi — rezultat izračunat nad
  starom geometrijom mogao bi proći provjeru i biti upisan.
- Nije odluka ovog inventara; bilježi se kao uvjet za dizajn koraka 4.

### 4.4 Nalaz C — prekid

- S `PreparedNfpSetBuilder` token radi **tijekom predračuna** (između parova).
- Pretraga ostaje bez tokena; izmjereno 1,69 s za N = 16 (`sub` + `fi55`, samo taj opseg —
  `ZAKLJUCAK-N5-4.md`). Prekid tijekom pretrage bi, kao danas, samo odbacio rezultat.

---

## 5. Gdje bi se ugradili zaključani mjerni nalazi

| nalaz | danas | produkcijski primitivi koji već postoje |
|---|---|---|
| **generiranje kandidata** (vrhovi NFP-a ∪ vrhovi IFP-a ∪ presjeci granica, dedup na rešetki, sort Y pa X) | **[E] samo u testovima**: `NestingSearchAabbTests.Generiraj` / `Presjeci` / `Dedup` (`:170-204`, `:281-337`), kopija u `NestingSearchScalingTests` | `LineLineIntersection.TryIntersect` (Kernel) **[I]**; `LineSeg` **[I]** |
| **AABB predfiltar** (margina 1e-3 > `Tolerance.Geometric` 1e-6; identičan skup) | **[E] samo u testovima**: konstanta `FiltarMargina` (`NestingSearchAabbTests.cs:55`), `Intersects` / `Contains` s marginom | `Aabb.Intersects(other, tol)`, `Aabb.Contains(p, tol)` **[I]**; `NfpRegion.Bounds` **[I]**; NFP postavljenog komada = NFP + `Position` (N5.4 zaključak) |
| **ε = 0,02 mm** (kandidat na granici NFP-a dopušten; `Forbids` NE koristiti) | **[E] samo u testovima**: `Eps` konstante; `MjernaGeometrija.DoPrstena(...) > Eps && Unutra(...)` | `LineSeg.DistanceTo(Point2)` **[I]** (udaljenost do prstena je kompozicija); `NfpRegion.Forbids` **[I] ali zaključano kao neupotrebljivo za kandidate** (`PointInPolygon` nedefiniran na granici) |

**Mjesto u kodu:** sve tri stvari trebaju samo Kernel primitive i `PreparedNfpSet` — dakle
`Inostvor.Core`, bez Clippera. Nijedna danas ne postoji u `src/`.

**Ograničenje mjerenja koje ostaje:** svi spikeovi računaju IFP iz napuhanog obrisa (nalaz A, §1.4).

---

## 5a. ODLUKA A (zaključano) — rub lima

**IFP = sirova orijentirana geometrija + `MarginFromEdge`. Razmak pripada isključivo NFP-u među
komadima.** Isti rubni ugovor kao Row: prema rubu korisne plohe razmaka nema.

```
RUB LIMA:   sirovi orijentirani dio  →  IFP u korisnoj plohi (margina već odbijena)
DIO ↔ DIO:  A + razmak/2,  B + razmak/2  →  NFP  →  ukupni razmak = SpacingBetweenParts
```

- Napuhani `NestingPolygon` se za IFP **ne koristi**.
- Mjerni spikeovi koji su IFP računali iz napuhanog obrisa ostaju mjerni dokaz za tada testiranu
  geometriju — **nisu proizvodni ugovor** za PRESLOŽI. Row se ne usklađuje sa spikeom.

**Izvor sirovog orijentiranog okvira (provjereno u kodu):** `PreparedNfpSet` danas nosi SAMO napuhane
obrise (`FromContours` napuhuje). Za pravokutnu korisnu plohu IFP treba samo **okvir**, a sirovi
orijentirani okvir već postoji: `SheetArrangeInput.OrientedBounds[(PlacementId, kut)]`, iz
`PlacementOrientation.Bounds` — ista `PlacementTransform`, egzaktni lukovi (ne tetive). Novi Clipper
ni novi izvor geometrije nisu potrebni. Test `OkvirObrisa_OdgovaraPlacementOrientation` već
potvrđuje da je napuhani okvir = taj okvir ± razmak/2 (tol 0,06).

## 6. Sažetak nalaza (bez odluka)

| | nalaz | čeka |
|---|---|---|
| A | rub lima: Row dodiruje rub korisne plohe, spikeovi ostavljaju + razmak/2 | **zaključano — §5a** |
| B | zastarjelost ne vidi izmjenu geometrije dijela tijekom dugog predračuna | dizajn VM toka |
| C | prekid radi u predračunu, ne u pretrazi | prihvatiti ili ne |
| D | `UnresolvedPartIds` ≠ „nema mjerljivu geometriju": dio s više tijela prolazi Row, pada u NFP | odluka o ishodu |
| E | VM ne zna treba li strategija NFP prije plaćanja predračuna | izbor mjesta predaje (§2.2) |
| F | kandidati, predfiltar i ε postoje samo u testovima | dizajn pretrage |
