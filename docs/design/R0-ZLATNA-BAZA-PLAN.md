# R0 — zlatna baza DXF uvoza (inventura i mini-plan)

**Status:** IMPLEMENTIRANO (testovi + skripta), čeka blagoslov i pregled vlasnika — vlasnik 2026-10-12: GO za kod R0
(revizija 2). `src/` nije diran. R1 blokiran do prihvaćanja baze.

**Odstupanja od plana (izričito):**
- `Ulaz_Nepromijenjen`, `L1_Identican` i `L2_Identican` spojeni su u jednu teoriju `Datoteka_IdenticnaBazi` — jedan
  uvoz po datoteci umjesto tri (vrijeme gatea). Poruke ostaju odvojene: ulaz, L1, L2 i sažetak.
- `tools/bless-r0.ps1` sam generira manifest (korak 2) nakon provjere da je HEAD `7d2a841` i da `src/` i
  `tests/TestData/` nemaju izmjena. Necommitane R0 datoteke su dopuštene — bez njih blagoslov ne postoji.
- Uvoz prekinut vremenskim limitom (30 s, ovisi o opterećenju) ruši R0 izričitom porukom; ne ulazi u bazu.
**Odnos:**
- ADR-047 §4.5 i §10.4 (redoslijed R0 → R1 → R2 → R3);
- F0 (`F0-IDENTITET-IMPORTERA-PLAN.md`, zatvoren, commit `7d2a841`).

## 1. Cilj i granice

**Cilj:** prije bilo kakvog refaktora (R1) zamrznuti **trenutačno** ponašanje DXF uvoza nad svim praćenim DXF datotekama iz `tests/TestData`, tako da R1 može dokazati „izlaz identičan, egzaktne koordinate".

- **R0 bilježi stanje, ne ispravnost.** Postojeće greške (npr. sumnja na `Ellipse.StartAngle`, ADR-047 §9) ulaze u bazu kakve jesu.
- Ispravci su zasebne odluke **nakon** R1 i nikad se ne miješaju s R1.

**U opsegu:**
- popis ulaza (manifest);
- deterministički kanonski zapis rezultata po datoteci;
- zlatna datoteka;
- regresijski test;
- skripta za blagoslov.

**Izvan opsega:**
- **sav** produkcijski kod (`src/` se ne dira);
- `PipelineVersion`, `ConversionRulesVersion`, `ImportIdentity`, cachevi;
- DWG i ACadSharp;
- `Inostvor.Import.Common`;
- obrezivanje cachea osnovnih putanja;
- CAM i G-kod (§4.2).

## 2. Postojeće stanje (pregledano, bez izmjena)

### 2.1 Arhitektura i datoteke

| Što | Gdje |
|---|---|
| Uvoz | `src/Inostvor.Import.NetDxf/NetDxfImporter.cs` → `ImportResult` |
| Rezultat uvoza | `Success`, `Error`, `Entities` (`ImportedEntity`: segmenti, sloj, `SourceType`, handle), `Warnings` (`Code`, `Message`, handle), `SourceUnits`, `UnitScaleToMm`, `Layers` |
| Segmenti | `LineSeg` i `ArcSeg` (`Center`, `Radius`, `StartAngle`, `SweepAngle`) |
| Geometrijski lanac | `ContourBuilder` → `ContourClassifier` → `ToolpathValidator` (kao u `IntegrationChain.RunFull`) |
| Postojeći DXF testovi | `Import.NetDxf.Tests` (pojedinačne značajke); `Integration.Tests/ByVendorRegressionTests` (pinani brojevi za nekoliko stvarnih datoteka) |
| Postojeći zlatni obrazac | `tools/bless-golden.ps1` + `Post.Tests/Golden*` (ručni blagoslov nakon pregleda) |
| Lociranje podataka | `TestDataLocator` / `IntegrationChain`: penjanje do `Inostvor.sln` → `tests/TestData` |

### 2.2 Ulazni skup — stanje radnog stabla (git nije pokretan)

| Mapa | `.dxf`/`.DXF` |
|---|---|
| `ByVendor/` | 146 (od toga `dwg dopuna/` 10, `examples dwg dxf/` 17) |
| `Simple/` | 12 |
| `Nested/` | 5 |
| `Decorative/` | 4 |
| `Invalid/` | 4 |
| `OpenContours/` | 3 |
| `Regression/` | 3 |
| `Holes/` | 2 |
| `LargeFiles/` | 1 |

- Radno stablo bez dviju isključenih mapa daje 153 datoteke. To je **orijentacija, ne rezultat** — konačan broj daje manifest iz gita (§4.1).
- U `ByVendor/` postoje i mape `DXF/` i `test smoke/` te nastavak `.DXF` velikim slovima; pravilo ih uključuje ako ih git prati.

## 3. Problem koji R0 rješava

Danas nijedan test ne pokriva **cijeli** skup s egzaktnom geometrijom:
- `ByVendorRegressionTests` pina samo brojeve (konture, sekvence) za nekoliko datoteka;
- testovi importera provjeravaju pojedinačne značajke.

Refaktor iz R1 mogao bi promijeniti koordinatu, redoslijed entiteta, sloj, upozorenje ili jedinice u bilo kojoj od ~150 datoteka, a da nijedan test ne padne. R0 to pretvara u **crveni test** s točnom datotekom i razinom razlike.

## 4. Predložene izmjene (samo testovi, alati, dokumentacija)

### 4.1 Manifest — popis koji određuje git
- `tests/Inostvor.Integration.Tests/Golden/R0/manifest.txt` — sirovi izlaz koji generira vlasnik:
  ```powershell
  git -c core.quotepath=off ls-files tests/TestData | Where-Object { $_ -match '(?i)\.dxf$' } | Set-Content -Encoding utf8 tests\Inostvor.Integration.Tests\Golden\R0\manifest.txt
  ```
  - `core.quotepath=off` zbog razmaka i ne-ASCII imena.
  - `(?i)` hvata i `.DXF`.
- **Isključenja** su u kodu i dokumentirana; primjenjuju se i kad bi te mape kasnije bile praćene:
  - `ByVendor/dwg dopuna/` — referentni DXF-ovi parova za C0.2 (izvezeni kao par DWG-u); nisu dio postojećeg ponašanja DXF uvoza i imaju vlastitu svrhu u R3;
  - `ByVendor/examples dwg dxf/` — mogući kupčevi crteži bez odobrenja vlasnika; ne smiju u bazu.

### 4.2 Što se bilježi po datoteci (dvije razine)

**L1 — uvoz (primarno za R1):**
- uspjeh ili greška: normalizirana poruka, apsolutna putanja zamijenjena s `<putanja>`;
- `SourceUnits`, `UnitScaleToMm`, `Layers`;
- upozorenja (kôd, poruka, handle) redoslijedom kojim nastaju;
- za svaki entitet, redoslijedom: `SourceType`, sloj, handle, segmenti.
  - `L x1 y1 x2 y2`
  - `A cx cy r start sweep`
  - brojevi u formatu `"R"` (InvariantCulture) — egzaktni bitovi, uključujući `-0`.

**L2 — geometrija (sekundarno):**
- `ContourBuilder` + `ContourClassifier` + validator s postavkama `Default`;
- za svaku konturu: Id, vrsta, zatvorenost, smjer, kanonski segmenti;
- kôdovi nalaza validacije (sortirani).

**CAM i G-kod NE ulaze:** mijenjaju se s `PipelineVersion` (R2 i kasnije) i zamutili bi signal R1.

### 4.3 Referentna baza — strukturirani zapisi + sažetak (D-R0-1, revizija 2)

Hash je dokaz razlike, ne njezin uzrok. Zato se u git spremaju **oba** sloja:

**(a) Strukturirani referentni zapisi — po jedan par po DXF-u**
- Putanja: `Golden/R0/records/<relativna putanja DXF-a>.L1.txt.gz` i `.L2.txt.gz`.
  - Struktura mapa prati `tests/TestData`, pa nema sudara imena; razmaci ostaju.
- Sadržaj je kanonski tekst, redak po zapisu, tab-odvojeno, brojevi u formatu `"R"`:
  ```
  #R0 L1 v1
  file    <rel. putanja>
  status  OK | FAIL | EXCEPTION:<tip>
  error   <normalizirana poruka>
  units   <SourceUnits>  <UnitScaleToMm>
  layer   <i>  <ime>
  warning <i>  <kôd>  <handle>  <poruka>
  entity  <i>  <SourceType>  <sloj>  <handle>  <broj segmenata>
  seg     <i>  <j>  L  x1 y1 x2 y2
  seg     <i>  <j>  A  cx cy r start sweep
  ```
  ```
  #R0 L2 v1
  contour <id>  <vrsta>  <zatvorena>  <smjer>  <sloj>  <broj segmenata>
  cseg    <id>  <j>  L|A  …
  finding <kôd>  <ozbiljnost>  <kontura>
  ```
- **Gzip:**
  - procjena bez kompresije je ~25–35 MB (≈134 000 koordinatnih točaka u 153 datoteke; jedna datoteka, `grunf_hajduk_800x1000_greske_popravljeno_2.dxf`, nosi ~97 000);
  - kanonski tekst se dobro sažima → očekivano **~4–8 MB** ukupno;
  - `.gz` git prepoznaje kao binarno (`.gitattributes`: `* text=auto` ne dira binarno), pa nema CRLF problema.
- **Stabilnost u gitu:**
  - test i blagoslov uspoređuju **raspakirani sadržaj**, ne bajtove `.gz`;
  - blagoslov prepisuje zapis **samo ako se sadržaj razlikuje**;
  - drugi zlib ili runtime zato ne stvara lažni diff.
- **Ograničenje veličine kao kriterij:** ako ukupna veličina zapisa prijeđe 15 MB, javljam prije commita i ne commitam. Opcije su tada izdvajanje najveće datoteke ili Git LFS — odluka vlasnika.

**(b) Sažetak `Golden/R0/baseline.tsv` — čitljiv diff u gitu**
- Jedan redak po DXF-u, ordinalno sortirano. Stupci:
  - putanja, veličina i SHA-256 ulaza;
  - status;
  - broj entiteta, segmenata i upozorenja;
  - SHA-256 raspakiranog L1;
  - broj kontura po vrsti;
  - SHA-256 raspakiranog L2.
- Zaglavlje: commit blagoslova, .NET runtime, netDxf `PackageVersion`, `ConversionRulesVersion`, `PipelineVersion` (samo kontekst).

**(c) Dijagnostika pri padu — obje strane i razlika po polju**
- Test zapisuje u izlaznu mapu testa (`bin/…/r0-dijagnostika/<rel. putanja>/`, već ignorirana; putanja se ispisuje u poruci):
  - `expected.L1.txt` (raspakirana referenca);
  - `actual.L1.txt` (stvarni izlaz);
  - isto za L2;
  - `diff.txt`.
- `diff.txt` je strukturiran, ne tekstualni diff:
  - usporedba redak po redak prema ključu zapisa (`entity i`, `seg i j`, `warning i`, `contour id`…);
  - za svako odstupanje: ključ, polje, očekivano, dobiveno i Δ za brojeve (npr. `seg 123 0 L x2: očekivano 10, dobiveno 10.000000000000002, Δ=1.8e-15`);
  - promjena broja zapisa → prvi indeks razilaženja + broj viška/manjka po vrsti zapisa;
  - prvih 200 razlika i ukupan broj po vrsti polja.
- Poruka testa navodi datoteku, razinu (L1/L2), broj razlika i prve tri, te putanju do `diff.txt`.
- Postojeća mapa `artifacts/` u korijenu se ne koristi: nije u `.gitignore`.

**Odbačena varijanta:** hash-only baza uz rekonstrukciju reference s `7d2a841`. Ovisi o checkoutu starog commita, istom runtimeu i ponovnom buildu pri svakoj dijagnozi — krhko i sporo.

### 4.4 Testovi (`Integration.Tests/R0/`)

| Test | Dokazuje |
|---|---|
| `Manifest_JeIzvorIstine` | skup datoteka na disku (bez isključenja) = manifest; razlika po imenu (nova nepraćena ili nestala datoteka = crveno) |
| `Baza_PokrivaManifest` | svaka stavka manifesta ima redak u sažetku i oba zapisa (L1, L2), i obrnuto (nema siročadi) |
| `Sazetak_OdgovaraZapisima` | SHA-256 u sažetku = hash raspakiranih referentnih zapisa (sažetak i zapisi ne mogu se razići) |
| `Ulaz_Nepromijenjen` (teorija po DXF-u) | veličina i SHA-256 ulaza = baza |
| `L1_Identican` (teorija po DXF-u) | stvarni kanonski L1 = referentni zapis; pri padu dijagnostika (c) |
| `L2_Identican` (teorija po DXF-u) | isto za L2 |
| `Kanonski_Deterministican` | dva uvoza iste datoteke u istom procesu → isti zapis (obična, `Invalid` i najveća datoteka) |
| `IzmijenjenaKopija_Pada` | kopija jednog DXF-a u temp mapi s jednom izmijenjenom koordinatom → L1 različit, a `diff.txt` imenuje točno taj segment i polje; stvarni ulazi se ne diraju |
| `DiffAlat_PokazujePoljeIDeltu` | jedinični test usporedbe zapisa na malim ručnim primjerima (promijenjeno polje, dodan ili uklonjen zapis) |

- Iznimka importera (umjesto `Fail`) bilježi se kao status `EXCEPTION:<tip>`. Test pada samo na **promjenu** u odnosu na bazu.

### 4.5 Blagoslov
- `tools/bless-r0.ps1`:
  - postavlja `INOSTVOR_R0_BLESS=1` i pokreće samo R0 testove;
  - u tom načinu test zapisuje sažetak i zapise (samo promijenjene) i namjerno **pada** s porukom „baza zapisana — pregledaj", pa se ne može slučajno pozeleniti;
  - na kraju ispisuje sažetak za pregled: broj po statusu, popis FAIL/EXCEPTION s porukama, ukupnu veličinu zapisa.
- Blagoslov se radi **jednom**, na čistom `main` (`7d2a841`), prije R1. Kasnije samo uz izričitu odluku vlasnika.

## 5. Regresijski rizici

| Rizik | Mjera |
|---|---|
| CAD uvoz: R0 slučajno mijenja ponašanje | `src/` se ne dira; diff R0 commita ne smije sadržavati `src/` |
| Identitet dijela / cache (F0) | R0 ne računa otiske ni cache; F0 testovi ostaju nepromijenjeni |
| DWG | ništa; dvije mape izričito isključene |
| Determinizam na drugom računalu ili runtimeu | `"R"` je egzaktan, ali `Math.Sin/Cos` se može razlikovati u zadnjem bitu na drugom runtimeu; runtime je u zaglavlju baze; R1 se mjeri na istom računalu i runtimeu; razlika bez promjene koda = STOP, ne ponovni blagoslov |
| Poruke s putanjom (`Datoteka ne postoji: …`, `ex.Message`) | normalizacija na `<putanja>`; prijevod poruka iznimki ovisi o kulturi → test postavlja InvariantCulture i za UI kulturu |
| Vrijeme izvođenja (~150 uvoza + L2; najveća datoteka > 2 MB) | mjeri se u gateu; Integration danas ~18 s; očekivanje < +30 s — ako je više, javljam prije prihvaćanja |
| Razmaci i ne-ASCII imena | `core.quotepath=off`; putanje u bazi s `/` |
| Line endings baze (git autocrlf) | parser čita retke neovisno o CRLF/LF; hashevi se računaju iz memorije, ne iz datoteke |
| Teorija sa ~150 redaka i nedostaje manifest | `MemberData` čita manifest; ako ga nema, jedan redak s jasnom porukom umjesto pada discoveryja |

## 6. Kriteriji prihvaćanja
1. Manifest generiran gitom na čistom stablu `7d2a841`. Broj datoteka = broj redaka nakon isključenja; razlog isključenja zapisan.
2. Baza blagoslovljena jednom. U zaglavlju su commit, runtime, netDxf, `ConversionRulesVersion` i `PipelineVersion`. Svaki redak ima putanju, veličinu i SHA-256. **Za svaki DXF postoje referentni zapisi L1 i L2.** Ukupna veličina zapisa ≤ 15 MB (inače STOP i odluka).
3. Vlasnik je pregledao sažetak baze: broj datoteka po statusu (OK / Fail / EXCEPTION) i popis Fail/EXCEPTION s porukama.
4. Puni gate zelen: build 0/0 i svi testovi. R0 testovi zeleni **dva puta zaredom** bez blagoslova.
5. Diff R0 commita: samo datoteke iz §8; **nijedna** u `src/`.
6. Kontrolni dokaz da baza hvata promjenu **i objašnjava je**: izmijenjena kopija jednog DXF-a daje crveni L1, a `diff.txt` imenuje točan segment, polje, staru i novu vrijednost.

### Naredbe za gate
```powershell
dotnet build 2>&1 | Select-String -Pattern "error|warning|Build succeeded" | Select-Object -First 40
dotnet test --nologo 2>&1 | Select-String -Pattern "Passed!|Failed!|error" | Select-Object -First 40
dotnet test tests\Inostvor.Integration.Tests --nologo --filter "FullyQualifiedName~R0" 2>&1 | Select-String -Pattern "Passed!|Failed!|error"
```

## 7. Redoslijed nakon GO-a
1. Kod testova, kanonskog zapisa i skripte.
2. Vlasnik generira manifest (§4.1).
3. Vlasnik pokreće `tools\bless-r0.ps1` i šalje sažetak.
4. Pregled sažetka (§6.3).
5. Gate dva puta.
6. Commit.

Do kraja R0 nema nikakvog refaktora.

## 8. Očekivani opseg datoteka

| Datoteka | Novo / izmjena | Napomena |
|---|---|---|
| `tests/Inostvor.Integration.Tests/R0/R0Canonical.cs` | novo | kanonski zapis L1/L2 (normalizacija putanja, InvariantCulture, `"R"`) |
| `tests/Inostvor.Integration.Tests/R0/R0RecordDiff.cs` | novo | usporedba zapisa po ključu i polju, Δ za brojeve |
| `tests/Inostvor.Integration.Tests/R0/R0Baseline.cs` | novo | manifest, isključenja, sažetak, gzip čitanje i pisanje, blagoslov |
| `tests/Inostvor.Integration.Tests/R0/R0BaselineTests.cs` | novo | testovi iz §4.4 |
| `tests/Inostvor.Integration.Tests/R0/R0RecordDiffTests.cs` | novo | jedinični testovi diff alata |
| `tests/Inostvor.Integration.Tests/Golden/R0/manifest.txt` | novo (generira vlasnik) | izlaz `git ls-files` |
| `tests/Inostvor.Integration.Tests/Golden/R0/baseline.tsv` | novo (blagoslov) | sažetak |
| `tests/Inostvor.Integration.Tests/Golden/R0/records/**.L1.txt.gz`, `**.L2.txt.gz` | novo (blagoslov) | ~2 × broj DXF-ova; očekivano 4–8 MB |
| `tests/Inostvor.Integration.Tests/Inostvor.Integration.Tests.csproj` | možda izmjena | samo ako zatreba referenca na Geometry/Import (danas ih već koristi `IntegrationChain`) |
| `tools/bless-r0.ps1` | novo | |
| `docs/design/R0-ZLATNA-BAZA-PLAN.md` | izmjena | status i rezultat |
| `src/**` | **bez izmjena** | |

Postojeći testovi se ne mijenjaju (nema promjene A/B/C).

## 9. Rezultat blagoslova (2026-10-12, commit `7d2a8418`, .NET 9.0.17, netDxf 3.0.1)

**Opseg:**
- manifest: 180 praćenih DXF-ova, od toga 27 isključenih → 153 u bazi;
- 306 zapisa;
- veličina 14,67 MB, od čega tri `grunf_*` datoteke čine ~96 %;
- prihvaćeno kao referentni snimak (vlasnik).

**Klasifikacija statusa — provjereno neovisno o importeru, čitanjem sirovih ulaza:**

| Skupina | Broj | Provjera |
|---|---|---|
| Očekivano odbijanje: DXF bez HEADER sekcije (entities-only) | 53 | nijedna nema sekciju `HEADER` |
| Očekivano odbijanje: R12 | 2 | `$ACADVER` = `AC1009` |
| Očekivano odbijanje: namjerno neispravno (`Invalid/`) | 2 | `not_a_dxf`, `truncated` |
| Neočekivana iznimka ili prekid (EXCEPTION, timeout) | **0** | — |
| Uspješan uvoz (OK) | 96 | L2 `OK` za svih 96; **ispravnost geometrije se NE tvrdi** — baza čuva što kod danas daje |

**Upozorenja u OK uvozima (kontekst za R1/R2):**

| Kôd | Broj |
|---|---|
| `SPLINE_TESSELLATED` | 433 |
| `UNITLESS_ASSUMED_MM` | 60 |
| `ELLIPSE_TESSELLATED` | 18 |
| `DEGENERATE_ENTITY` | 10 |
| `WARNING_LIMIT_REACHED` | 2 |
| `ARC_EQUAL_ANGLES` | 1 |
| `NONUNIFORM_SCALE` | 1 |

## 10. Završni gate (2026-10-12)
- Dva uzastopna prolaza: build 0 / 0, test 0 / 0; ukupno 2838 testova, 0 neuspjelih, u oba prolaza.
- Integration testovi: 185 → 351. Novih 166 = 153 teorije po datoteci + 6 R0 testova + 7 testova alata za usporedbu.
- Vrijeme Integration testova: 18 s → 34–37 s (+16–19 s, unutar očekivanih +30 s).
- `git diff --stat -- src` prazan. Nepraćeno su samo R0 datoteke, `Golden/` i `tools/bless-r0.ps1`, uz ovaj plan.
- **R0 zatvoren.** R1 traži zaseban GO.
