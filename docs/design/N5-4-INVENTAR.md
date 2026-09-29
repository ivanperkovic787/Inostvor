# N5.4 — inventar postojećeg NFP puta (prolaz 1, samo čitanje)

Ništa nije mijenjano: bez izmjena koda, bez testova, bez commita.

Oznake: **[I]** implementirano i u produkcijskom putu · **[E]** postoji ali nije spojeno
(eksperiment/spike) · **[D]** samo dokumentirano, koda nema.

---

## 1. NFP geometrija

### 1.1 Clipper most — `src/Inostvor.Cam/Offset/ClipperAdapter.cs`

Jedina datoteka u solutionu koja dodiruje Clipper2 (ADR-001, µm, skala 1000).

| metoda | ulaz | izlaz | stanje |
|---|---|---|---|
| `InflateClosed(ccwRing, deltaMm, arcToleranceMm = 0)` | CCW prsten, mm | `List<List<Point2>>`, svaki CCW | **[I]** |
| `MinkowskiDiff(pattern, path)` | dva prstena | `List<List<Point2>>` | **[E]** |
| `IntersectionArea(a, b)` | dva prstena | `double` | **[E]** |
| `PointInPolygon(ring, point)` | prsten + točka | `int` (1/0/−1) | **[E]** |

`arcToleranceMm = 0` ide **doslovno starim putem** (`Clipper.InflatePaths`); vrijednost > 0
koristi `ClipperOffset` s postavljenim `ArcTolerance`. Uveden u N4 kao **mjerni hook**; nitko ga
u produkciji ne prosljeđuje.

### 1.2 Nesting geometrija — `src/Inostvor.Cam/Nesting/NestingGeometryService.cs` **[E]**

`INestingGeometryService.Resolve(part, dxfSources, options)` →
`NestingPolygon?` (`src/Inostvor.Core/Abstractions/NestingGeometry.cs`).

Put: `IPartGeometryResolver` → `IGeometryPipeline` → **jedna** `Outer` kontura (više outera →
`null`) → `Tessellate` → `Inflate(spacing/2)` → `Normalize`.

- **Vanjski/unutarnji prsteni:** vraća **samo vanjsku** konturu. Rupe se ne prosljeđuju.
- **Determinizam:** `Normalize` orijentira na CCW i rotira prsten tako da počinje leksikografski
  najmanjom točkom. Obrazloženje u kodu: bez toga isti ulaz može dati isti oblik s drugom
  početnom točkom, ovisno o verziji Clippera.
- **Razmak:** napuhivanje je **pola** `SpacingBetweenPartsMm`, jer je to UKUPAN razmak.
- Registriran u DI (`src/Inostvor.Cam/ServiceCollectionExtensions.cs`), ali **nijedan
  produkcijski pozivatelj ne postoji** — zove se samo iz mjerenja.

### 1.3 NFP servis — `src/Inostvor.Cam/Nesting/NestingCollisionService.cs` **[E]**

`INestingCollisionService.GetForbiddenTranslations(stationary, moving)` → `NfpRegion`
(`src/Inostvor.Core/Abstractions/NestingCollision.cs`).

- keš: `ConcurrentDictionary<(NestingGeometryKey Stationary, NestingGeometryKey Moving), NfpRegion>`,
  živi koliko instanca (registrirana kao singleton);
- `CacheHits` / `CacheMisses` su `internal` — mjerni podatak, ne dio ugovora;
- poredak zaključan: **uzorak = pomični**, **staza = nepomični** (N2/N3);
- `Outer(rings)` uzima prsten najveće **apsolutne** površine; drugi prsten (rupa) se **namjerno
  zanemaruje** jer odgovara translacijama „pomični je u cijelosti unutar nepomičnog", a to JEST
  kolizija. Vrijedi samo dok §1.2 vraća isključivo vanjsku konturu.
- `NfpRegion.Forbids(t)` = `Bounds.Contains(t) && MathUtil.PointInPolygon(Outline, t)`.

### 1.4 Predobrada poligona

| stavka | stanje | gdje |
|---|---|---|
| tessellacija lukova (sagitta) | **[I]** | `src/Inostvor.Kernel/Tessellation.cs` → `TessellateArc(arc, chordTolerance)` |
| uklanjanje dupliciranja zadnje točke | **[I]** | `NestingGeometryService.Tessellate` |
| **Douglas-Peucker** | **[E], samo u testovima** | `tests/Inostvor.Integration.Tests/MjernaGeometrija.cs` → `DouglasPeucker(prsten, eps)` |
| **Inner Fit Polygon** | **[D]** — koda NEMA | opisan u `docs/design/N5-DEFINICIJE.md` §3 |

Pretraga `douglas|simplify|RamerDouglas` po `src/` daje **nula** pogodaka. Pretraga
`innerfit|inner fit|IFP` po `src/` daje samo `AddIfPresent` iz `GCodeNaming.cs` — lažni pogodak.

### 1.5 Testovi

**Ugovorni** (u svakodnevnom gateu), `tests/Inostvor.Integration.Tests/NfpBenchmarkTests.cs`:
`Kes_PogadjaZaIstiParKljuceva`, `DrugaRotacija_JeDrugiKljuc`, `ZamjenaMjesta_DajeDrugoPodrucje`.

---

## 2. Transformacije i geometrijski identitet

### 2.1 `src/Inostvor.Core/Services/PlacementTransform.cs` **[I]**

Jedan izvor istine. Kompozicija je **mirror → rotacija → translacija**:

```
p_lim = R(θ) · M · p_dio + Position
M_H: (x,y) → (−x, y)      M_V: (x,y) → (x, −y)
```

`Apply(ISegment)` rekonstruira luk iz transformiranih start/end/center uz **invertiran namotaj**
kad je mirror aktivan (`_flipWinding`).

### 2.2 `src/Inostvor.Core/Services/PlacementOrientation.cs` **[I]**

- `Bounds(placement, contours)` → `Aabb?` — gabarit NA LIMU iz stvarne geometrije;
- `Rotate` / `ToggleMirror` — mijenjaju orijentaciju **zadržavajući središte gabarita**
  (`KeepingCenter`), jer DXF geometrija ne mora biti oko (0,0);
- `Normalize(degrees)` → `[0, 360)`.

### 2.3 Lokalni sustav i `Position` za geometriju kojoj minimum nije (0,0)

Rješeno i zaključano: **`Position` je translacija ishodišta DIJELA**, ne kut gabarita. Izvod je
`Position = željeniKut − orijentiraniGabarit.Min`.

- ručni put: `NestingViewModel.PlaceOnOpenSheet` (`Position = corner − box.Min`), uz zapisani
  kvar koji je to popravio;
- automatski put: `RowSheetArrangeStrategy.Proba` radi isto iz `OrientedBounds.Min`;
- **`ShelfNestingStrategy` tu grešku još ima** (`Position = margin + cursorX`), ali nije spojena.

### 2.4 Dokazi (svi u svakodnevnom gateu)

| tvrdnja | test |
|---|---|
| `(Vertical, θ+180°) ≡ (Horizontal, θ)`, prag 1e-9, 5 kutova, 2 stvarna obrisa | `NestingTransformIdentityTests` |
| čuvar: zrcaljenje te obrise stvarno mijenja (> 1 mm) | isto |
| kanonizacija ne mijenja geometriju, nikad ne vraća `Vertical` | isto |
| puni krug 4 × 90° vraća **bitwise** isti kut, oba smjera | `NestingRotationIdentityTests` |
| geometrija se nakon punog kruga vraća unutar 1e-9 mm (`KeepingCenter` je povratan) | isto |
| necijeli kut traži kvantizaciju; rešetka 1e-6° to jamči | isto |

### 2.5 Može li postojeći kod dati nesting geometriju za ključ `(PlacementId, RotationDegrees)`?

**Djelomično — i to je ključni nalaz ovog odjeljka.**

Danas `NestingViewModel.ArrangeOpenSheet` gradi `OrientedBounds` ovako:

```
probe = placement with { Position = (0,0), RotationDegrees = θ }
box   = PlacementOrientation.Bounds(probe, item.PreviewScene.Contours)
```

To daje **gabarit**. Za NFP treba **transformirani obris**, a lanac do njega je razlomljen:

- `NestingGeometryService.Resolve` uzima `Part` + `ProjectDxfSource` i **sam** razrješava
  geometriju kroz `IPartGeometryResolver`, a ViewModel već ima gotove `PreviewScene.Contours`;
- `Resolve` ne zna za rotaciju — `NestingPolygon.Key` se puni s `RotationDegrees: 0.0` uz
  komentar da stoji ondje da uvođenje rotacija ne postane tihi promašaj keša;
- `PlacementTransform.Apply(Point2)` može rotirati gotov obris, ali tada se gubi
  `Normalize` (CCW + leksikografski najmanja početna točka) iz §1.2 — a determinizam keša o njemu
  ovisi.

**Ugovor `SheetArrangeInput` se pritom NE mora mijenjati**: ključ ostaje
`SheetArrangeOrientationKey(PlacementId, RotationDegrees)`, mijenja se samo tip **vrijednosti**
(`Aabb` → obris). To je bilo predviđeno u `N5-2-ARRANGE-INPUT.md` §2.5.

---

## 3. Trenutni N5.2 spoj

Put, s točnim mjestima:

```
MainWindow.xaml  (gumb Rasporedi → AutoArrangeCommand)
  → NestingViewModel.ArrangeOpenSheet()            src/Inostvor.ViewModels/NestingViewModel.cs
      ArrangeStatus = ""                            (briše se na početku)
      OpenSheetBounds  → usable = bounds − margina po strani
      if (usable ≤ 0) → InvalidSheet                (PRIJE poziva strategije)
      CanonicalRotations(profile.AllowedRotations)  → [0,360), bez duplikata, poredak profila
      za svaki placement × rotaciju:
          PlacementOrientation.Bounds(probe, item.PreviewScene.Contours)  ← GDJE SE RAČUNA AABB
      → SheetArrangeInput { UsableSheetBounds, SpacingBetweenPartsMm, AllowedRotationsDegrees,
                            Placements, OrientedBounds }
  → _arrange.Resolve(profile.Settings["arrange.strategy"] ?? "")    ← IZBOR STRATEGIJE
      SheetArrangeStrategyProvider                 src/Inostvor.Core/Services/SheetArrangeStrategyProvider.cs
  → RowSheetArrangeStrategy.Arrange(input)         src/Inostvor.Core/Services/RowSheetArrangeStrategy.cs
      StaneSam → PieceDoesNotFit(id)
      FFD: maxSide ↓, minSide ↓, Placement.Id
      Smjesti → Proba(kut) po rotacijama          ← GDJE SE PRIMJENJUJE RAZMAK (Sudara)
      izlaz u ORIGINALNOM poretku liste
  → VM: multiset Placement.Id                      ← GDJE SE PROVJERAVA VALJANOST
      ne poklapa se → StrategyContractViolation
  → ReplaceSheet(layout, sheet with { Placements }, countsChanged: false,
                 "Automatski raspored lima")       → NotifyEditedWithoutReprocess → Undo snapshot
```

**Razmak** se primjenjuje isključivo u `RowSheetArrangeStrategy.Sudara` — euklidski, između
gabarita, `max(gapX,0)² + max(gapY,0)² ≥ s²`. Prema rubu lima razmaka nema (margina je već u
`UsableSheetBounds`).

### 3.1 Što bi NFP dirao (bez prijedloga izvedbe)

| mjesto | priroda zahvata |
|---|---|
| `NestingViewModel.ArrangeOpenSheet` — petlja koja puni `OrientedBounds` | mora proizvesti **obrise**, ne gabarite |
| `SheetArrangeInput.OrientedBounds` | tip vrijednosti; ključ ostaje |
| nova izvedba `ISheetArrangeStrategy` | živi u `Inostvor.Cam` (jedini smije vidjeti Clipper), ne u `Core.Services` |
| `SheetArrangeStrategyProvider` | ništa — nova registracija, isti provider |
| `RowSheetArrangeStrategy` | **ništa** — ostaje kao izvedba i kao fallback |
| `SheetArrangeResult`, ishodi, validacija, `ReplaceSheet` | **ništa** |

---

## 4. Predračun, napredak i otkazivanje

**Ovo je najveća rupa u inventaru.**

| traženo (N4.f) | u `src/` |
|---|---|
| `CancellationToken` | **NULA pogodaka u cijelom `src/`** |
| `IProgress<T>` / `new Progress<T>` | **NULA pogodaka** |
| dugotrajni posao u pozadini | samo dva `Task.Run`: `MainViewModel.ProcessDxfAsync` i `NetDxfImporter` |
| povratak na UI thread | `IDispatcherService` / `DispatcherService` (`src/Inostvor.App/Services/DispatcherService.cs`) — `Enqueue(Action)`, provjerava `HasThreadAccess` |
| status operacije u UI | `MainViewModel.StatusText` (statusna traka) i `NestingViewModel.ArrangeStatus` (uz gumb) — oba **sinkrona, jednokratna** |
| keš i njegov vijek | `NestingCollisionService._cache`, DI singleton; ključ nosi sve o čemu rezultat ovisi, pa **invalidacija ne postoji i ne treba** |

Postojeći obrazac dugotrajnog posla je: `await Task.Run(...)` bez tokena, bez napretka, bez
mogućnosti prekida. `ProcessDxfAsync` traje koliko traje.

Za N4.f zahtjeve (napredak, otkazivanje, deterministički redoslijed) **nema ničega za ponovnu
uporabu osim `IDispatcherService`**.

---

## 5. Rezultati mjerenja

Pet mjerenja, svako označeno `[Trait("Kategorija", "Mjerenje")]`, **isključeno iz svakodnevnog
gatea** (`Inostvor.runsettings`). Namjerno pokretanje: `dotnet test` sa zastavicom `settings` i
datotekom `Mjerenja.runsettings`.

| test | datoteka | artefakt |
|---|---|---|
| `IzmjeriTrosak` | `NfpBenchmarkTests.cs` | `artifacts/nfp-spike/N4-BENCHMARK.md` |
| `IzmjeriToleranciju` | `NestingToleranceTests.cs` | `N4-TOLERANCIJA.md` |
| `IzmjeriZaobljenjeSpoja` | `NestingInflateTests.cs` | `N4-INFLATE.md` |
| `IzmjeriKombiniranuRedukciju` | `NestingReductionTests.cs` | `N4-REDUKCIJA.md` |
| `IzmjeriEpsilonGranice` | `NestingEpsilonTests.cs` | `N5-EPSILON.md` |

Ulazi: `tests/TestData/ByVendor/` — `1.dxf`, `fi55.dxf`, `sub_93x51.dxf`,
`LUBANJA_VW_200x190.dxf`.

### Ključne izmjerene brojke

| nalaz | vrijednost |
|---|---|
| LUBANJA, sirovi obris (razmak 0, tess. 0.05) | **720** točaka; nakon napuhivanja 5 mm → **886** |
| sastav vanjske konture LUBANJE | 2 luka, **704** ostala segmenta (0,3 % lukova) |
| `LUBANJA ÷ LUBANJA` pun obris | **nije završio ni nakon 122 s** |
| `LUBANJA ÷ LUBANJA` nakon DP 0,05 + arc 0,10 (323 točke) | **28,35 s**, NFP 610 točaka |
| `LUBANJA ÷ sub_93x51` (886+100) | 2,7 s |
| `sub ÷ sub` (56+56, arc 0,10) | 34 ms |
| skaliranje (krugovi) | udvostručenje točaka → **~8×** skuplje, dakle ~(n·m)^1.5 |
| **isti broj točaka, drugi oblik** | LUBANJA je **20–40× skuplja od kruga** |
| keš: 100 komada / 3 oblika | 9 izračuna, 1172 ms — **isto kao 10 komada** |
| `NfpRegion.Forbids` upit | **0,7–2,4 µs** |
| DP 0,05 na LUBANJI | 720 → **274** točke, odstupanje 0,0496 mm |
| DP + arc 0,10 zajedno | 886 → **323**, odstupanje **0,0998** (NE zbroj 0,15) |
| arc tolerancija, `1.dxf` | 56 → **12** točaka (arc 0,25), NFP 176 ms → 1,3 ms |
| arc tolerancija, LUBANJA | 886 → 843 — **5 %**, praktički ništa |
| ε granice NFP-a | **≈ 0,01 mm**, sustavno negativan; odabrano **0,02** |
| pomak u prostoru translacije ↔ razmak | **1:1** (0,001 → 1,0 mm dalo 0,9986 mm) |

Zaključci: `artifacts/nfp-spike/ZAKLJUCAK-N4.md`.

Odvojeno postoji BenchmarkDotNet projekt `benchmarks/Inostvor.Benchmarks/` (AabbTree, konture,
DXF import, presjeci, render, toolpath) — **nema NFP benchmark** i nije korišten u N4.

---

## 6. Zaključak

### 6.1 Spremno za N5.4

1. **Ugovor se ne mijenja.** `SheetArrangeInput` / `SheetArrangeResult` / ishodi / validacija /
   `ReplaceSheet` ostaju; mijenja se tip vrijednosti u `OrientedBounds` i dolazi nova izvedba
   `ISheetArrangeStrategy`.
2. **Clipper most postoji** i ima sve potrebne primitive (`MinkowskiDiff`, `InflateClosed` s
   arc tolerancijom, `IntersectionArea`, `PointInPolygon`).
3. **NFP servis s kešem postoji** i izmjeren je: trošak je po jedinstvenom uređenom paru, ne po
   komadu; upit je 2 µs.
4. **Transformacijski identitet je dokazan** (mirror, rotacija, kvantizacija) i pokriven testovima
   u gateu.
5. **ε je izmjeren** (0,01; odabrano 0,02) i poznata je 1:1 veza pomaka i razmaka.
6. **Provider i DI obrazac** primaju novu strategiju bez ijedne izmjene.
7. **Mjerenja su izvan gatea**, ali ponovljiva.

### 6.2 Nedostaje

1. **Inner Fit Polygon** — nema koda, samo definicija.
2. **Generiranje kandidata** (vrhovi NFP ∩ IFP, presjeci granica, deterministički poredak) — nema
   ničega.
3. **Provjera granice s ε** — `NfpRegion.Forbids` koristi `MathUtil.PointInPolygon`, koji u
   vlastitoj dokumentaciji kaže da su **točke na rubu nedefinirane**, a kandidati su po definiciji
   na rubu.
4. **Rotirani obris** — `NestingGeometryService` ne zna za rotaciju; `NestingPolygon.Key` nosi
   `RotationDegrees: 0.0`.
5. **Douglas-Peucker u produkciji** — postoji samo u testnom pomoćniku.
6. **Predračun s napretkom i otkazivanjem** — `CancellationToken` i `IProgress` **ne postoje
   nigdje u `src/`**.
7. **Put od `PreviewScene.Contours` do nesting obrisa** — `NestingGeometryService` kreće od
   `Part` + `ProjectDxfSource`, a ViewModel ima gotove konture. Dva različita ulaza za istu
   geometriju.

### 6.3 Otvorena arhitektonska pitanja

1. **Gdje nastaje rotirani nesting obris** — u `NestingGeometryService` (koji bi morao primiti
   rotaciju i zadržati `Normalize`), ili u adapteru transformacijom gotovog obrisa (uz rizik da
   se izgubi determinizam početne točke)?
2. **Koja redukcijska politika ulazi u produkciju** — DP 0,05 je izmjereno „uklanjanje
   redundancije" (720 → 274 uz 0,05 mm), arc 0,10 pomaže samo jednostavnim dijelovima. Ako uđu,
   **ε se mora ponovno izmjeriti** (N5.1.3 to izričito obvezuje).
3. **Predračun: sinkrono uz zamrznut UI, ili nova asinkrona infrastruktura?** 28 s po paru i
   `(k·r)²` parova čine sinkrono neupotrebljivim, a infrastrukture nema. Ovo je najveći komad
   posla i **nije geometrijski**.
4. **Preživljava li keš sesiju?** Danas je singleton u procesu. Trajni keš znači novi storage i
   novo pitanje invalidacije — N4 ga je izričito odbio dok se ne izmjeri isplativost.
5. **Što s dijelovima koji imaju više vanjskih kontura** — `Resolve` vraća `null`. U gabaritnom
   putu to ne smeta jer gabarit uvijek postoji; u NFP putu takav dio nema obris.

### 6.4 Sljedeći uski inventarski prolaz — prijedlog

**Inner Fit i generiranje kandidata nad JEDNIM parom**, bez ikakvog spajanja: uzeti dva stvarna
obrisa, izračunati IFP za pravokutni lim, generirati skup kandidata (vrhovi NFP-a i IFP-a),
prebrojati ih i izmjeriti koliko ih je valjano uz ε = 0,02. To bi dalo tri broja kojih nemamo:
**koliko kandidata nastaje po paru**, **koliko ih preživi provjeru**, i **koliko sama provjera
traje** — a upravo o njima ovisi je li pretraga izvediva nakon što je predračun gotov.

Alternativa bi bila prvo riješiti §6.3.3 (asinkroni predračun), ali to je infrastrukturni posao
koji ne bi rekao ništa novo o geometriji.
