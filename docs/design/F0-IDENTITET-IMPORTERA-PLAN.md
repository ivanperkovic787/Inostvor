# F0 — identitet importera u otisku CAD dijela (inventura i mini-plan)

**Status:** IMPLEMENTIRANO, čeka gate i pregled vlasnika — vlasnik 2026-10-12: GO za kod F0-b; G7 potvrde se ne
migriraju (bilješka u CHANGELOG.md); promjena testova C prihvaćena. R0 ne započinje prije prihvaćanja F0.
**Odnos:** ADR-047 §5.4 i §10; ADR-006 (cache), ADR-014 (otisak), ADR-035 Inc 1 (perzistirani cache), ADR-032 (G7 potvrda).

## 1. Inventura (pregledano, bez izmjena)

### 1.1 Gdje se računa otisak
- `Core/Services/PartFingerprintService.Compute(Part, IReadOnlyList<ProjectDxfSource>)` — **jedino** mjesto.
  - `kind=` pa grana po `PartSourceKind`:
    - **Dxf:** `dxf=<DxfSourceId>:<Sha256>`;
    - **Shape:** `shape=<TemplateId>` + sortirani parametri.
  - Zajednički dio: debljina, nul-točka, isključene konture, tehnologija.
  - Grana Shape **ne dodiruje** izvore ni importer → prirodna granica CAD ↔ katalog.
- Granica uvoza je lista `ImportedEntity`: `PartGeometryResolver` za Dxf zove `IDxfImporter`, za Shape katalog;
  sve nakon toga (ContourBuilder, klasifikacija, CAM) zajedničko je objema vrstama.

### 1.2 Tko troši otisak (sve se invalidira automatski kad se otisak promijeni)
| Potrošač | Gdje | Perzistira se | Provjera valjanosti |
|---|---|---|---|
| `CachingPartProcessor` (PartResult u memoriji) | Core/Services/PartFingerprintService.cs | ne | ključ = otisak |
| Base-toolpath cache (Layer 1) | `PartProcessor` r. ~128; `InMemoryBaseToolpathCache` | da, `cache/base-toolpaths.json` | snapshot: `PipelineVersion`; unos: ključ = otisak |
| Per-part cache Single Parta | `SinglePartViewModel` r. ~563 → `SinglePartFingerprint.SheetProgram` → `ToolpathValidity(…, PipelineVersion)` | da | `PartToolpathCache.FindValid` |
| G7 potvrda odstupanja | `Part.DeviationAcknowledgedFingerprint` (`SinglePartViewModel` r. ~285) | **da, u dokumentu** | jednakost s trenutnim otiskom |

### 1.3 Mehanizam koji NE koristi otisak dijela
- **Projektni (ADR-006) cache** `ToolpathCache`: `MainViewModel.CurrentCache()` r. ~362 i
  `ProjectStore` r. ~354 — ključ `CacheKey.ComputeInputHash(DxfSources, Technology)`.
- Živ je: `LastToolpath` se postavlja u `MainViewModel` r. ~1243.
- Ključ nosi SHA-256 izvora, ali ne importer → **isti rizik** kao otisak dijela.
- Nije spomenut u ADR-047 §5.4 → ulazi u F0 (§3, točka 4).

### 1.4 Importer danas
- `Import.NetDxf`: `NetDxfImporter` (internal), `NetDxfImportPlugin`.
- DI: `IDxfImporter` ← `IImportPlugin.CreateImporter()`.
- Paket `netDxf` 3.0.1 (Directory.Packages.props).
- Nema verzije pravila pretvorbe ni identiteta importera.

## 2. Model (prijedlog)

- **Core (bez znanja o bibliotekama):**
  - `sealed record ImportIdentity(string Format, string ImporterId, int RulesVersion, string PackageVersion)`;
  - `Canonical()` = `import=<Format>:<ImporterId>@r<RulesVersion>+<PackageVersion>`;
  - `IImportIdentityProvider { ImportIdentity For(ProjectDxfSource source); }`.
- **Import.NetDxf:** implementacija `NetDxfImportIdentityProvider`.
  - `Format = "DXF"`, `ImporterId = "netDxf"`.
  - `RulesVersion = NetDxfImporter.ConversionRulesVersion` (nova ručna konstanta = 1).
  - `PackageVersion` se čita iz assemblyja netDxf-a: `AssemblyInformationalVersion`, ako je nema, `AssemblyName.Version`.
  - Registrira se u `AddInostvorNetDxf…` uz `IDxfImporter`.
- **R3 kasnije:** provider bira po `ProjectDxfSource.Format` (T7); ACadSharp dobiva vlastiti `ImporterId` i `RulesVersion`.
  - Zajednička konverzija (T8) ima **svoju** verziju pravila koja ulazi u `RulesVersion` oba importera.
  - Promjena zajedničkih pravila tako invalidira i DXF i DWG.
- **Otisak (Dxf grana):** nakon `dxf=…` dodaje se redak `<identity.Canonical()>`.
- **Shape grana:** bez promjene.
- **`PartFingerprintService`** dobiva **obavezan** konstruktorski parametar `IImportIdentityProvider`.
  - Nema zadanog konstruktora i nema „nepoznatog" identiteta.
  - Krivo ožičen DI tako ne može tiho dati otisak bez importera.

**Odstupanje od plana (izričito):** `ProjectStore` i `MainViewModel` primaju provider kao **opcionalan** parametar
(67 + 5 mjesta u testovima grade ih ručno). Bez providera projektni cache projekta s DXF izvorima se **ne sprema i ne
prihvaća** (sigurno: preračun). To nije „nepoznati identitet" — ključ se tada uopće ne računa. Projekt bez izvora
radi kao prije. `PartFingerprintService` provider prima **obavezno**, kako je odlučeno. Sučelje: `GetIdentity`
(ne `For` — CA1716, ključna riječ VB-a).

## 3. Mini-plan (redoslijed; kod tek uz GO)

1. **Testovi prvo** (§4), crveni gdje očekivano.
2. Core: `ImportIdentity`, `IImportIdentityProvider` i PublicAPI.
3. `PartFingerprintService`: obavezan provider; redak `import=` samo u Dxf grani.
4. `CacheKey.ComputeInputHash` dobiva provider.
   - Za svaki izvor pridružuje `Canonical()` uz Sha.
   - Pozivi: `MainViewModel` r. ~362, `ProjectStore` r. ~354.
   - Projekt bez DXF izvora → hash nepromijenjen.
5. Import.NetDxf: provider + `ConversionRulesVersion` + DI.
   - `App.xaml.cs`: `PartFingerprintService` iz DI-ja s providerom (danas `AddSingleton<IPartFingerprintService, PartFingerprintService>` — ostaje, DI ubrizgava).
6. Testovi koji ručno grade `PartFingerprintService` — **promjena C, mehanička**.
   - 32 mjesta u 13 datoteka (Core.Tests 3, ViewModels.Tests 10).
   - Svi idu preko jednog pomoćnika `TestFingerprints.Create()` s fiksnim testnim identitetom.
   - Isto za 10 poziva `ComputeInputHash` u testovima.
   - Bez promjene očekivanih vrijednosti, osim ondje gdje test izričito provjerava novi redak.
7. ADR-047 §5.4 → odluka; komentar uz `CacheKey.PipelineVersion` s pravilom iz §6.

**Izvan opsega:** `PipelineVersion` se ne povećava (§6); format projekta se ne mijenja (ništa novo se ne
perzistira); `ProjectDxfSource.Format` (to je T7/R3); obrezivanje cachea (§5.3, zasebna odluka).

## 4. Testovi prije koda

| # | Test | Dokazuje |
|---|---|---|
| T1 | Isti izvor i Sha; identitet se razlikuje samo u `PackageVersion` → drugi otisak; zasebno samo u `RulesVersion` → drugi otisak | promjena biblioteke **i** naših pravila neovisno mijenjaju otisak |
| T2 | Dio iz kataloga: otisak jednak **zlatnoj vrijednosti snimljenoj prije F0** (literal); provider koji baca iznimku pri pozivu nikad nije pozvan | oblici bez nove ovisnosti i bez promjene otiska |
| T3 | Base-toolpath cache seedan unosom pod otiskom s identitetom v1; obrada s v2 → generator pozvan točno jednom, novi unos spremljen, bez iznimke | stari unos se sigurno ne koristi |
| T4 | Dva identiteta koja se razlikuju samo u `Format` (DXF / DWG), isti bajtovi i Id → različit `Canonical()` i otisak | DXF i DWG nikad isti pečat |
| T5 | Propagacija promjene identiteta: (a) `PartToolpathCache.FindValid` vraća null; (b) projektni `ToolpathCache` se pri učitavanju odbacuje (`ProjectStore`); (c) G7 potvrda prestaje vrijediti | invalidacija stiže do svake spremljene putanje |
| T6 | `NetDxfImportIdentityProvider`: `ImporterId = "netDxf"`, `RulesVersion = ConversionRulesVersion`, `PackageVersion` = verzija iz Directory.Packages.props (3.0.1) | nadogradnja paketa vidljiva; test pada pri nadogradnji dok se ne pregleda (D4) |
| T7 | Stari `.ino` (spremljen prije F0, s base cacheom i potvrdom G7) → izvori, tehnologija, dijelovi i Undo/Redo netaknuti; DXF dijelovi preračunati; oblici iz cachea | kompatibilnost bez gubitka |
| T8 | Mješoviti posao (n DXF + m oblika) otvoren nakon F0 → generator pozvan točno n puta | opseg invalidacije |

## 5. Kompatibilnost i opseg invalidacije

### 5.1 Što se događa sa starim projektom
- Ništa se ne briše niti migrira. Otisak je izveden, ne pohranjen; jedina pohranjena kopija je G7 potvrda.
- Pri prvom otvaranju DXF dijelovi dobivaju nove otiske:
  - base cache, per-part cache i projektni cache za njih promašuju → **jedan ponovni izračun CAD putanja**;
  - unosi oblika pogađaju (otisak nepromijenjen).
- Izvori, tehnologija, dijelovi i Undo/Redo ne ovise o otisku → netaknuti (T7).
- Starija verzija INOSTVOR-a koja otvori projekt spremljen nakon F0: format je isti → radi; samo promašuje cache.

### 5.2 Vidljiva posljedica — treba odluku vlasnika
**G7 potvrde odstupanja na DXF dijelovima prestaju vrijediti.**
- Operater ih mora ponovno potvrditi u Single Partu prije izvoza G-koda.
- To je u skladu s pravilom „potvrda vrijedi za točno onaj rezultat koji je pregledan" — nakon F0 nije dokazano da je rezultat isti.
- **Preporuka:** prihvatiti i navesti u bilješkama izdanja.
- Alternativa (ne preporučuje se): jednokratna migracija potvrde — potvrdila bi rezultat koji nitko nije pregledao.

### 5.3 Rast `.ino` (provjera tražena u §5.4 ADR-a)
- `InMemoryBaseToolpathCache` nikad ne uklanja unose.
- `Snapshot()` sprema sve, uključujući unose pod starim otiscima → nakon F0 (i inače, nakon svake izmjene dijela) `.ino` nosi mrtve unose.
- To nije greška valjanosti, ali je rast.
- **Prijedlog:** zasebna mala faza (obrezivanje snapshota na otiske trenutnih dijelova pri spremanju), ne unutar F0.

## 6. Odnos prema `PipelineVersion` — jedno pravilo, bez preklapanja

Granica je lista `ImportedEntity`.

| Mijenja se… | Povećava se | Invalidira |
|---|---|---|
| bilo što **prije** `ImportedEntity` za CAD (paket, naša pravila uvoza/pretvorbe, buduća zajednička konverzija T8) | `RulesVersion` dotičnog importera (paket automatski) | samo CAD dijelove tog importera |
| bilo što **nakon** `ImportedEntity` (ContourBuilder, klasifikacija, kerf, arc fitting, leadovi, redoslijed, IR, oblik serijaliziranog cachea) | globalni `PipelineVersion` | sve |
| katalog oblika (generiranje `ImportedEntity` iz parametara) | globalni `PipelineVersion` (kao danas) | sve |

- Svaka promjena povećava **točno jedan** brojač — onaj čiji je sloj promijenjen. Nijedan ne zamjenjuje drugi.
- `PipelineVersion` i dalje gate-a cijele perzistirane snapshotove.
- **Posljedica za R2 (zajednička teselacija):**
  - ako R2 mijenja samo pretvorbu CAD krivulja, povećava se `RulesVersion`, a ne `PipelineVersion`;
  - ADR-047 §4.5 trenutačno kaže `PipelineVersion + 1` — uskladiti pri odluci o R2;
  - ako R2 dira i oblike ili zajednički dio nakon `ImportedEntity`, povećava se `PipelineVersion`.

## 7. R0 — pravilo ulaznog skupa (zabilježeno sada, provodi se u R0)
- **Uključeno:** svaka datoteka s nastavkom `.dxf` (bez obzira na velika/mala slova) pod `tests/TestData/` koju git prati.
- **Isključeno:**
  - `tests/TestData/ByVendor/dwg dopuna/` — referentni DXF-ovi za C0.2, izvezeni samo kao par DWG-u; nisu dio postojećeg DXF ponašanja; necommitano;
  - `tests/TestData/ByVendor/examples dwg dxf/` — necommitano, mogući kupčevi crteži bez odobrenja; ne smije u bazu.
- **Izlaz R0:** popis (relativna putanja, veličina, SHA-256) + rezultat po datoteci, sortirano ordinalno po putanji.
  - Broj datoteka = broj redaka popisa.
  - Skeniranje radnog stabla (bez gita) daje 180 `.dxf`, od toga 10 + 17 u isključenim mapama; konačni broj daje R0 po pravilu „prati ga git".
