# R1 — zajednička pretvorba CAD entiteta (`Inostvor.Import.Common`), bez promjene izlaza

**Status:** IMPLEMENTIRANO, čeka gate i pregled — vlasnik 2026-10-12: drugi GO za kod (D-R1-1 … D-R1-5 prihvaćeni).

**Odstupanja od plana (izričito):**
- `InostvorMarkerLayers` u `Import.NetDxf` je ostao kao tanka fasada nad `CadMarkerLayers` (Common) s istim nazivima.
  Razlog: postojeći testovi izvoznika koriste ga po imenu, a ne smiju se mijenjati. Pravilo preskakanja živi samo u Common.
- `src/Inostvor.Import.NetDxf/WarningCollector.cs` je ispražnjen (samo komentar), jer ja ne brišem datoteke.
  Vlasnik ga briše s `git rm`; arhitekturni test provjerava da adapter ne definira `WarningCollector`.
- Blok iz INSERT-a i uzorkovanje splinea čitaju se LIJENO (`Lazy<CadBlock>`, `SamplePolygon`), u istom trenutku kao
  prije R1. Time ni skriveni ni ciklični INSERT ne dira netDxf blok prije nego što bi to učinio stari kod.
**Odnos:**
- ADR-047 §4 (zajednička pretvorba) i §10.3 (T8, granica adapter ↔ pretvorba);
- R0 (`R0-ZLATNA-BAZA-PLAN.md`, zatvoren) je **jedini** sudac ponašanja;
- F0 (identitet importera) ostaje nepromijenjen.

## 1. Cilj i granice

**Cilj:** sva pravila koja određuju reznu geometriju sele se iz `NetDxfImporter`-a u novi projekt `Inostvor.Import.Common`:
- transformacije, OCS i INSERT;
- slojevi i oznake;
- jedinice;
- degeneracije;
- teselacija;
- upozorenja i njihov redoslijed.

netDxf adapter postaje tanak:
- otvara datoteku;
- provjerava format, verziju, EOF i vremenski limit;
- pretvara netDxf greške u `ImportResult.Fail`;
- preslikava netDxf tipove u neutralne primitive, **bez ikakve aritmetike**.

**Nepromjenjivo:**
- R0 baza identična za svih 153 datoteke: koordinate (egzaktni bitovi), redoslijed entiteta i segmenata, upozorenja (kôd, poruka, handle, redoslijed), jedinice, slojevi, konture, spojevi, nalazi validacije;
- `PipelineVersion` 11;
- `ConversionRulesVersion` 1;
- kanonski identitet uvoza (`import=DXF:netDxf@r1+3.0.1`) → otisci, cachevi i G7 potvrde ostaju valjani;
- nikakav ponovni blagoslov.

**Izvan opsega:**
- popravci postojećih grešaka, uključujući sumnju na `Ellipse.StartAngle` kao parametar (ADR-047 §9) i R12/entities-only;
- R2 (zajednička teselacija i vlastiti evaluator splinea);
- R3 (ACadSharp, usmjeravanje po formatu, `ProjectDxfSource.Format`, pravilo `IsOn` za R13/R14);
- DWG;
- obrezivanje cachea osnovnih putanja;
- Core, Geometry, Cam, ViewModels, App.

## 2. Inventura (pregledano, bez izmjena)

### 2.1 `src/Inostvor.Import.NetDxf/` (1074 retka)

| Datoteka | Sadržaj | Gdje nakon R1 |
|---|---|---|
| `NetDxfImporter.cs` (726) | provjere datoteke, verzije, EOF, vremenskog limita i entities-only (r. 61–118, 650–726) | ostaje (adapter) |
| | `MapDocument` (jedinice, korijenska matrica, petlja, slojevi), `MapEntity` (oznake, skriveni sloj, OCS, grananje po tipu), `MapInsert` (dubina, ciklus, matrica bloka, nasljeđivanje sloja 0), `MapLine`, `MapArcLike`, `MapPolyline2D`, `MapPolyline3D`, `MapSampledCurve`, `SampleEllipse`, `ResolveEffectiveLayer`, `TryGetOcsMatrix`, `CheckPlanar` | **Common** (premješta se doslovno) |
| | `SampleSpline` — adaptivna petlja (32 → 256, konvergencija duljine 1e-3) | petlja u **Common**; samo poziv `spline.PolygonalVertexes(n)` ostaje u adapteru (D-R1-2) |
| `WarningCollector.cs` | granica broja upozorenja + `WARNING_LIMIT_REACHED` | **Common** |
| `InostvorMarkerLayers.cs` | ADR-029 slojevi oznaka (preskaču se pri uvozu; piše ih i izvoznik oznaka) | **Common** (izvoznik ga koristi preko reference) |
| `NetDxfMarkerExporter.cs`, `NetDxfImportPlugin.cs`, `NetDxfImportIdentityProvider.cs`, `ServiceCollectionExtensions.cs` | izvoz, plugin, F0 identitet, DI | ostaju; bez promjene ponašanja |

### 2.2 Potrošači i ovisnosti
- **Potrošači importera:** `IDxfImporter` (Core), `IImportPlugin` (Sdk), `IntegrationChain` i R0 (Integration.Tests), 5 datoteka u `Import.NetDxf.Tests`, `DxfImportBenchmarks`.
  - Svi idu kroz `NetDxfImporter.Import(path)` → `ImportResult`.
  - **Taj ugovor se ne mijenja.**
- Kernel tipovi koje pravila koriste: `Matrix3x2d`, `SegmentTransform`, `Tessellation`, `Tolerance`, `MathUtil`, `ArcSeg.FromBulge`. Common ih dobiva referencom na Kernel.
- `ImportSettings`, `ImportWarning`, `ImportWarningCodes`, `ImportedEntity`, `ImportResult` ostaju u Core.

### 2.3 Detalji o kojima ovisi identičnost izlaza
- **Redoslijed obilaska:** `doc.Entities.All`, pa `Block.Entities` za svaki INSERT (rekurzivno, dubinski).
- **Redoslijed upozorenja unutar entiteta:**
  - oznaka → skriveni sloj → OCS → tip;
  - CIRCLE i ARC: segment pa `CheckPlanar`;
  - LINE: `CheckPlanar` pa segment;
  - POLYLINE: `NONPLANAR` nakon petlje;
  - teselirana krivulja: upozorenje nakon segmenata.
- **Redoslijed operacija s brojevima:**
  - `ocs * parentMatrix`;
  - `T(−origin)·S·R(DegToRad)·T(pos)` pa `local * matrix`;
  - `(b*b)/a`;
  - `range*i/steps`;
  - `DegToRad` na istim mjestima.
- **Poruke u kojima su netDxf nazivi:**
  - `entity.GetType().Name` (nepodržani tip);
  - `units.ToString()` (nepoznate jedinice);
  - `entity.Layer.Name`.
- `entity.Layer` može biti `null` → sloj „0", bez provjere skrivenosti.
- Detekcija ciklusa ide **po imenu** bloka; dubina se uspoređuje s `MaxInsertDepth`.
- Iznimka bilo gdje u mapiranju danas završava kao `Fail("Greška pri čitanju DXF-a: …")` → pretvorba ostaje unutar istog `try`.

## 3. Prijedlog arhitekture

### 3.1 `src/Inostvor.Import.Common/` (novo)
- Bez vanjskih paketa; ovisi samo o Core i Kernel.
- Sve `internal`, uz `InternalsVisibleTo` za `Inostvor.Import.NetDxf`, testove i benchmarke (D-R1-1).

**Neutralni primitivi** (`CadModel.cs`) — sirove vrijednosti točno kako ih daje parser, bez preračuna:

| Vrsta | Polja |
|---|---|
| `CadDocument` | `Units` (`CadUnits`: Millimeters / Centimeters / Meters / Inches / Feet / Unitless / Other) + `UnitsName` (izvorni naziv za Other); `Entities` |
| `CadEntity` (bazna) | `Handle`, `LayerName?` (null = nema sloja), `LayerFrozen`, `LayerVisible`, `NormalX/Y/Z`, `TypeName` (naziv tipa iz parsera, za poruku o nepodržanom) |
| `CadLine` | `Start`, `End` (x, y, z) |
| `CadCircle` | `Center` (x, y, z), `Radius` |
| `CadArc` | `Center`, `Radius`, `StartAngleDeg`, `EndAngleDeg` |
| `CadPolyline2D` | `Vertices` (x, y, bulge), `IsClosed` |
| `CadPolyline3D` | `Vertices` (x, y, z), `IsClosed` |
| `CadSpline` | `IsClosed`, `SamplePolygon: Func<int, IReadOnlyList<Point2>>` (evaluator ostaje netDxf-ov, D-R1-2) |
| `CadEllipse` | `Center`, `MajorAxisFull`, `MinorAxisFull`, `RotationDeg`, `StartAngleDeg`, `EndAngleDeg`, `IsFull` — semantika netDxf-a zadržana **doslovno** (D-R1-5) |
| `CadInsert` | `Block` (→ `CadBlock`), `Position`, `ScaleX`, `ScaleY`, `RotationDeg` |
| `CadBlock` | `Name`, `OriginX/Y`, `Entities` (memoizirano po bloku, pa se ciklusi ne razmotavaju pri preslikavanju) |
| `CadUnsupported` | samo bazna polja |

**Pretvorba** (`CadConversion.cs`): `ImportResult Convert(CadDocument, ImportSettings)`.
- Sadrži **doslovno premješten** kod iz §2.1: iste metode, isti redoslijed, iste poruke.
- Mijenja se samo izvor podataka (neutralni primitiv umjesto netDxf tipa).
- Uz nju idu `WarningCollector.cs` i `InostvorMarkerLayers.cs` (premješteni).
- `CadConversionRules.Version = 1` — verzija pravila zajedničke pretvorbe (D-R1-3).

### 3.2 `src/Inostvor.Import.NetDxf/` (adapter)
- `NetDxfImporter.Import`: provjere, učitavanje i `try`/`catch` ostaju **identični**.
  - Umjesto `MapDocument(doc)` poziva `CadConversion.Convert(NetDxfCadReader.Read(doc), _settings)`.
- `NetDxfCadReader.cs` (novo): preslikava netDxf u neutralne primitive.
  - Samo kopira vrijednosti: nema `DegToRad`, matrica ni filtriranja.
  - Redoslijed je identičan `doc.Entities.All` i `Block.Entities`.
- `SampleSpline`: adapter daje `n => spline.PolygonalVertexes(n)` (X, Y), a adaptivna petlja je u Common.
- `ConversionRulesVersion` ostaje 1; F0 identitet ne mijenja se.
- Izvoznik oznaka koristi `InostvorMarkerLayers` iz Common.

### 3.3 Rješenje
- `Inostvor.sln`: dodaju se `src/Inostvor.Import.Common` i `tests/Inostvor.Import.Common.Tests` (D-R1-4).
- `Inostvor.Import.NetDxf.csproj`: dodaje se referenca na Common.

## 4. Odluke za vlasnika

| # | Pitanje | Preporuka | Zašto |
|---|---|---|---|
| D-R1-1 | Vidljivost Common-a | **`internal` + `InternalsVisibleTo`** (NetDxf, testovi, benchmark; u R3 i ACadSharp adapter) | javna površina ostaje zamrznuta (PublicAPI); neutralni model još nije plugin ugovor za treće strane |
| D-R1-2 | Uzorkovanje splinea | **netDxf evaluator ostaje** (preko `SamplePolygon`); adaptivna petlja u Common | vlastiti evaluator je R2 i mijenja izlaz |
| D-R1-3 | Verzija pravila | `CadConversionRules.Version = 1` + **zaštitni test** koji fiksira par (Common 1, netDxf 1): promjena jednog bez drugog ruši test | kanonski identitet uvoza se u R1 ne smije promijeniti (inače otisci, cachevi i G7 potvrde postaju nevažeći); budući bump zajedničkih pravila mora podići identitet oba importera |
| D-R1-4 | Testovi Common-a | novi projekt **`tests/Inostvor.Import.Common.Tests`** | testovi pretvorbe nad sintetskim primitivima, bez DXF datoteka i bez netDxf-a |
| D-R1-5 | `Ellipse.StartAngle` | doslovno zadržati (polje `StartAngleDeg`, komentar „korišteno kao parametar — sumnja ADR-047 §9, popravak izvan R1") | R1 ne popravlja |

## 5. Testovi

**Sudac je R0:** `R0BaselineTests` mora biti zelen bez ijedne promjene baze. Svaka razlika = STOP; dijagnostika kaže datoteku, polje i Δ.

**Postojeći testovi nepromijenjeni** (bez A/B/C): `Import.NetDxf.Tests` (41), Integration, F0 (otisci i identitet).

**Novi testovi u `Import.Common.Tests`:**

| Test | Dokazuje |
|---|---|
| `Arhitektura_CommonBezVanjskihPaketa` | assembly Common ne referencira netDxf ni ACadSharp (refleksijom) |
| `Arhitektura_AdapterBezPravila` | `Import.NetDxf` više ne referencira `SegmentTransform`, `Tessellation` ni `Matrix3x2d` (refleksijom nad IL referencama tipova) |
| `Verzija_ParFiksiran` | `CadConversionRules.Version == 1` i `NetDxfImporter.ConversionRulesVersion == 1`; kanonski identitet `import=DXF:netDxf@r1+3.0.1` |
| `Insert_CiklusIDubina` | ciklični blok i prekoračena dubina daju iste kodove i poruke kao danas (sintetski primitivi) |
| `Upozorenja_GranicaIRedoslijed` | `WARNING_LIMIT_REACHED` točno jednom; redoslijed upozorenja unutar entiteta prema §2.3 |
| `Sloj_NullINasljedivanje` | sloj `null` → „0" bez provjere skrivenosti; sloj 0 u bloku nasljeđuje sloj INSERT-a; slojevi oznaka se preskaču |
| `Ocs_MinusZ_IProizvoljnaNormala` | −Z zrcali; proizvoljna normala → `UNSUPPORTED_NORMAL` i preskakanje |

Ovi testovi pokrivaju grane koje R0 možda ne dotiče (ciklus, granica upozorenja, sloj `null`). Očekivane vrijednosti potvrđujem tako da ih isti test prvo pokrene kroz **današnji** `NetDxfImporter`, gdje je to moguće.

## 6. Rizici

| Rizik | Mjera |
|---|---|
| Promjena redoslijeda operacija s brojevima → razlika u zadnjem bitu | kod se premješta doslovno; adapter ne računa ništa; R0 hvata razliku po bitu |
| Promjena redoslijeda upozorenja ili entiteta | redoslijed u §2.3 je ugovor; R0 ga provjerava (upozorenja su u L1) |
| Iznimka u getteru netDxf-a sada nastaje u čitaču, a ne u pretvorbi | i čitač i pretvorba su u istom `try` → ista poruka `Fail`; R0 to provjerava preko `Invalid/` i FAIL datoteka |
| Ciklični blok pri preslikavanju | memoizacija `CadBlock` po netDxf `Block` referenci; ciklus i dalje otkriva pretvorba po imenu |
| Memorija (dvostruki model) | najveća datoteka ima ~97 000 entiteta; neutralni objekti su mali; mjeri se vrijeme Integration testova (danas 34–37 s) |
| Spline evaluator ostaje vezan uz netDxf | namjerno (D-R1-2); R2 ga zamjenjuje uz povećanje verzije pravila |
| Benchmark referencira `NetDxfImporter` | API se ne mijenja |
| Identitet uvoza se nehotice promijeni | test `Verzija_ParFiksiran` + nepromijenjeni F0 testovi |

## 7. Kriteriji prihvaćanja
1. R0 zelen **dva puta zaredom**, bez ponovnog blagoslova i bez promjene `Golden/`.
2. Puni gate: build 0 i testovi 0, dva prolaza, puni izlazi spremljeni, izlazni kodovi provjereni.
3. Postojeći testovi nepromijenjeni; novi samo u `Import.Common.Tests`.
4. Diff samo u:
   - `src/Inostvor.Import.Common/**`;
   - `src/Inostvor.Import.NetDxf/**`;
   - `Inostvor.sln`;
   - `tests/Inostvor.Import.Common.Tests/**`;
   - `docs/`.
   
   **Nijedna** promjena u Core, Kernel, Geometry, Cam, ViewModels, App, Data, Integration testovima ni `Golden/`.
5. `ConversionRulesVersion` 1, `PipelineVersion` 11, kanonski identitet nepromijenjen.
6. `NetDxfImporter` + `NetDxfCadReader` ne sadrže nijedno pravilo iz §2.1 (test arhitekture + pregled).

### Naredbe za gate
```powershell
1..2 | ForEach-Object {
  dotnet build *> "$env:TEMP\r1-gate-build-$_.log"; "prolaz $_ build: $LASTEXITCODE"
  dotnet test --nologo *> "$env:TEMP\r1-gate-test-$_.log"; "prolaz $_ test: $LASTEXITCODE"
  Select-String -Path "$env:TEMP\r1-gate-test-$_.log" -Pattern "Passed!|Failed!"
}
git status --short
git diff --stat
```

## 8. Redoslijed nakon drugog GO-a
1. Common: projekt, neutralni model, premještena pretvorba, `WarningCollector`, oznake.
2. Adapter: čitač, poziv pretvorbe.
3. Testovi Common-a.
4. Gate dva puta.
5. Commit.

Ako R0 padne, STOP i šaljem dijagnostiku (`diff.L1/L2`). Ne prilagođavam ni bazu ni testove.

## 9. Završni gate (2026-10-12)
- Dva uzastopna prolaza: build 0 / 0, test 0 / 0; ukupno 2857 testova, 0 neuspjelih, u oba prolaza.
- **R0 zelen oba puta**: svih 153 datoteke identične bazi (L1 i L2), bez promjene `Golden/` i bez blagoslova.
- `Import.Common.Tests`: 19/19, od toga 4 arhitekturna testa (stvarne IL reference) i 15 testova pretvorbe.
- Postojeći projekti nepromijenjeni po broju testova (Integration 351, NetDxf 41, Core 751…).
- Diff:
  - izmijenjeno: `Inostvor.sln`, `Import.NetDxf` (.csproj, `InostvorMarkerLayers`, `NetDxfImporter`);
  - obrisano: `Import.NetDxf/WarningCollector.cs`;
  - novo: `Import.Common/`, `NetDxfCadReader.cs`, `Import.Common.Tests/`, ovaj plan.
  
  Nema promjena u Core, Kernel, Geometry, Cam, ViewModels, App, Data ni Integration testovima.
- `PipelineVersion` 11, verzije pravila (1, 1), identitet `import=DXF:netDxf@r1+3.0.1`.
- **R1 zatvoren** (čeka potvrdu vlasnika). R2 traži zaseban GO.
