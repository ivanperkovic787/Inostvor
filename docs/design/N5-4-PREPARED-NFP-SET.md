# N5.4 — dizajn `PreparedNfpSet` i njegovog producenta

Dizajn, **bez koda i bez API-ja**. Podloga: `N5-4-ODLUKA-PREDAJA.md` (eksplicitna predaja, definicija
(a) — `(k·r)²` uključujući `(A,A)`), `N5-4-INVENTAR-NFP.md`.

---

## 0. Nalaz koji treba riješiti prvi: singleton keš može vratiti zastarjeli NFP

N4 je u `src/Inostvor.Cam/ServiceCollectionExtensions.cs:30-31` zapisao:

> „ključ nosi sve o čemu rezultat ovisi, pa zastarjeti ne može."

**To je netočno.** `NestingGeometryKey` nosi `PartId`, a `PartId` identificira **dio**, ne njegovu
geometriju. Parametarski oblik regenerira se s istim `Id`:

```csharp
// src/Inostvor.ViewModels/PartItemViewModel.cs:110
Edit(_part with { Source = PartSource.FromShape(_part.Source.ShapeTemplateId, values) });
```

`with` zadržava `Id`. Nakon izmjene parametara singleton `NestingCollisionService` bi za isti ključ
vratio NFP **stare** geometrije. Stanje je dosežno: operater promijeni dimenziju oblika i ponovno
pokrene raspored u istoj sesiji.

### Što to znači za odluku o ključu

- **Unutar jednog `PreparedNfpSet`** ključ `(PartId, Rotation)` je **ispravan**: set se gradi za
  jedan poziv, iz geometrije tog trenutka, pa `PartId` preslikava na točno jednu geometriju.
- **Keš ispod predračuna** preživljava između poziva — tu `PartId` nije dovoljan.

### Opcije za keš ispod

| | kako | cijena |
|---|---|---|
| (i) | u ključ keša dodati identitet geometrije — postoji gotov `PartProcessingFingerprint` (`IPartFingerprintService`) | javni `NestingGeometryKey` dobiva polje. **Provjereno:** otisak uključuje tehnologiju (`PartFingerprintService.cs:64`), pa bi keš **prekomjerno** poništavao na promjenu tehnologije — siguran smjer (samo dodatni promašaji), ali nepotreban trošak. Alternativa: uži, samo-geometrijski otisak |
| (ii) | keš po pozivu, ne singleton | gubi ponovnu uporabu: drugi „Rasporedi" nad istim limom ponovno troši desetke sekundi |
| (iii) | poništavanje na promjenu geometrije dijela | novi signal i nova odgovornost; lako se zaboravi jedan put izmjene |

**ODLUKA (zaključano):** (i) s **užim, samo-geometrijskim otiskom** — ne `PartProcessingFingerprint`,
jer NFP keš tehnologiju ne smije poznavati. Invalidacija je odbijena: traži pouzdano hvatanje svake
promjene geometrije, veže keš za životni ciklus UI/modela i više ne dopušta lokalni dokaz da je
`Get()` ispravan.

```
NestingGeometryFingerprint = otisak vanjske konture, NEROTIRANI okvir, prije tessellacije
NestingGeometryKey         = (Geometry, RotationDegrees, SpacingMm, ToleranceMm)   — bez PartId
NFP keš                    = (Stationary: NestingGeometryKey, Moving: NestingGeometryKey)
```

Postojeći `NestingGeometryKey` je proširen, ne uveden paralelni model: `PartId` je zamijenjen
otiskom. Posljedica: dva dijela istog oblika dijele NFP (ispravno). Stari unos smije ostati u kešu,
ali se za novu geometriju više nikad ne vraća.

**Granica identiteta (Tvrda granica):**

| gdje | identitet | dovoljan? |
|---|---|---|
| `PreparedNfpSet` — varijanta unutar jednog poziva | `PartId + Rotation` | **da** — skup se gradi iz geometrije tog trenutka |
| singleton NFP keš — preživljava pozive | `PartId + Rotation` | **ne** — upravo taj bug; zato otisak |

`PartId` ostaje identitet poslovnog dijela, ali nije identitet geometrije.

---

## 1. `PreparedNfpSet` — semantika

**Potpun, nepromjenjiv skup NFP-ova za jedan poziv raspoređivača.**

### 1.1 Dvije razine identiteta

| razina | nosi | zašto |
|---|---|---|
| **skup** | razmak, tolerancija tessellacije (i kasnije redukcijska politika) | isti su za cijeli poziv; NFP izračunat za razmak 5 ne vrijedi za razmak 10 |
| **ključ** | `(PartId, Rotation)` nepomičnog × `(PartId, Rotation)` pomičnog | tvoja zaključana formulacija |

Pretraga mora moći provjeriti da je skup pripremljen **za njezine parametre** — inače je moguće
predati skup od razmaka 5 pretrazi koja očekuje 10, i ništa to ne bi uhvatilo. Taj se nesklad
tretira kao **greška ugovora**, isto kao promašaj ključa.

### 1.2 Sadržaj

- **varijante**: `(PartId, Rotation)` → nesting obris (napuhan, normaliziran);
- **NFP-ovi**: svih `(k·r)²` uređenih parova varijanti → `NfpRegion`, uključujući `(A, A)`;
- **dohvat**: postoji → vrati; ne postoji → greška ugovora, **nikad izračun**.

Varijante su dio skupa, a ne samo NFP-ovi, jer ih pretraga treba za Inner Fit (gabarit orijentiranog
obrisa) — inače bi ih računala sama, i to je opet skriveni geometrijski rad.

### 1.3 Dvije razine u pretrazi

```
PRIPREMA                         PRETRAGA
PartId + Rotation                PlacementId
      ↓                                ↓
ključ varijante                  PartId + ODABRANA Rotation
      ↓                                ↓
NfpRegion                        dohvat iz PreparedNfpSet
```

`PlacementId` pripada pretrazi, `PartId + Rotation` pripremljenoj geometriji.

---

## 2. Producent — odakle geometrija, bez drugog DXF uvoza

### 2.1 Danas

`NestingGeometryService.Resolve(part, dxfSources, options)` radi dvije stvari zajedno:

```
Part + DXF  →  resolver + pipeline  →  konture          ← ponovni uvoz
konture     →  Outer → Tessellate → Inflate(½ razmak) → Normalize  →  obris
```

A ViewModel **već ima konture** — `PartItemViewModel.PreviewScene` se gradi iz `result.Contours`
(`PartItemViewModel.cs:660`), iz istog pipelinea.

### 2.2 Prijedlog: razdvojiti na dva koraka i zakretati KONTURE, ne obris

```
PartResult.Contours                      (već razriješene, bez uvoza)
      ↓
PlacementTransform(Position = 0, Rotation = θ).Apply(contour)
      ↓
[postojeće] Outer → Tessellate → Inflate(½ razmak) → Normalize
      ↓
obris varijante (PartId, θ)
```

Zašto zakretati **konture prije tessellacije**, a ne gotov obris:

- **nijedna od dvije opcije iz inventara nije potrebna.** `Normalize` ne treba izlaziti iz
  `private`, jer se izvodi zadnji kao i dosad; a postojeći tok ostaje jedan, samo dobiva zakrenute
  konture na ulazu;
- **`PlacementTransform.Apply(Contour)` već postoji** i ispravno rekonstruira lukove, uključujući
  obrnuti namotaj pri zrcaljenju, i čuva `Kind` — pa izbor vanjske konture i dalje radi;
- **tessellacija lukova događa se u konačnoj orijentaciji** — nema diskretizacije u jednoj
  orijentaciji pa rotacije poligona;
- **zrcaljenje kasnije dolazi besplatno**: `Normalize` vraća CCW nakon što zrcaljenje okrene u CW;
- transformacija ide kroz **jedini izvor** — nigdje drugi `Zakreni`.

Izmjena N1 servisa svodi se na **novi ulaz iz kontura** koji dijeli postojeće privatne korake;
`Resolve` postaje „razriješi konture pa pozovi taj ulaz s θ = 0" i ponaša se isto kao dosad.

### 2.2a Implementirano (korak 2) — zaključane pojedinosti

- **Ugovor:** `INestingGeometryService.FromContours(partId, contours, rotationDegrees, options)`.
  `partId` ide na poligon, ne u ključ.
- **Nalaz — nul-točka (Tvrda granica):** `PartProcessor` pomiče geometriju za `OriginOffset`
  (ADR-021) prije cjevovoda, `Resolve` ne. `Placement.Position`, canvas i gabaritni raspoređivač
  žive u okviru `PartResult.Contours`. NFP iz `Resolve` bio bi za takav dio pomaknut za offset —
  zato su `PartResult.Contours` **jedini ispravan izvor**, ne samo jeftiniji.
- **Kut** se normalizira na [0, 360) PRIJE transformacije (360° ≡ 0°, −90° ≡ 270°: isti ključ i isti
  obris). Kvantizacija necijelih kutova i zrcaljenje nisu u ovom koraku.
- **θ = 0 ne ide kroz `PlacementTransform.Apply`** — vraća se ista instanca konture. Transformacija
  rekonstruira lukove iz start/end/središta, pa bi zadnji bitovi mogli odstupiti od današnjeg
  `Resolve`-a. Zaključano testom `NulaStupnjeva_NeIdeKrozPlacementTransform`.
- **θ ≠ 0:** lokalni `Placement { SheetId = Guid.Empty, Position = (0,0), RotationDegrees = θ }` kroz
  `PlacementTransform` — bez novog javnog konstruktora.
- **Otisak** se uzima s nerotirane konture.

### 2.3 Gdje živi producent

| dio | projekt | zašto |
|---|---|---|
| obris varijante, `MinkowskiDiff` | `Inostvor.Cam` | jedini smije vidjeti Clipper (ADR-001) — **sinkrono, bez tokena** |
| petlja predračuna, token, napredak | `Inostvor.Core` | treba samo sučelja `INestingGeometryService` i `INestingCollisionService` |
| `PreparedNfpSet` | `Inostvor.Core` | predaje se pretrazi, koja ne smije vidjeti Cam |

Async **ne ulazi u Cam**. To je granica koju je odluka tražila.

### 2.4 Tok producenta

```
ulaz: konture po PartId, dopuštene rotacije, razmak, tolerancija, token, napredak
  1. varijante: svaki (PartId, θ) → obris                       [k·r izračuna, brzo]
  2. parovi: (k·r)² uređenih parova, deterministički poredani
  3. za svaki par, redom:
        token.ThrowIfCancellationRequested()                   ← točka prekida
        NfpRegion ← INestingCollisionService (sinkrono, nedjeljivo)
        napredak(i / ukupno)
  4. nepromjenjiv PreparedNfpSet
```

**Deterministički poredak parova** je dio ugovora: isti ulaz → isti redoslijed → isti napredak i
isti djelomični rezultat pri prekidu.

### 2.4a Implementirano (korak 3) — zaključane pojedinosti

- **Tipovi (Core.Abstractions):** `NfpVariantKey(PartId, RotationDegrees)`,
  `NfpPreparationProgress(Done, Total)`, `NfpPartContours`, `NfpPreparationInput`, `PreparedNfpSet`.
- **Producent (Core.Services):** `PreparedNfpSetBuilder.Prepare(input, progress, ct)` — sinkrono, s
  tokenom; asinkronost je na pozivatelju.
- **Kanonski kut** dolazi iz `NestingPolygon.Key.RotationDegrees` (Cam normalizacija). Core nema
  vlastitu normalizaciju. Pretraga smije tražiti samo kutove iz `PreparedNfpSet.Rotations`.
- **Nepromjenjivost:** kolekcije se pri konstrukciji kopiraju (`ReadOnlyCollection` nad vlastitim
  nizom), interne mape su `FrozenDictionary`. Skup ne drži referencu na kolizijski servis.
- **Dio bez obrisa** (`FromContours` → `null` pod BILO KOJIM kutom) → `UnresolvedPartIds`, bez ijedne
  varijante i NFP-a. Skup ne donosi poslovnu odluku; pretraga odlučuje.
  **Zamijenjeno u N5.4 koraku 4.1** (`N5-4-DIZAJN-SPAJANJE.md` §1): `Prepare` je razdvojen na
  `ResolveVariants` → `NfpVariantResolution` (nosi `UnresolvedPartIds`) i `PreparePairs`, koji
  nepotpuno razrješenje odbija bez ijednog izračuna. `PreparedNfpSet.UnresolvedPartIds` je uklonjen.
- **Promašaj** (`Get`, `Variant`) i **nesklad parametara** (`EnsureCompatible`) →
  `InvalidOperationException`.
- **Napredak:** `(0, v²)` prije prvog para, zatim `(i, v²)` nakon svakog.
- **Prekid:** provjera prije svakog para; `OperationCanceledException`, nikad djelomičan skup.

**Prekid unutar para nije moguć.** Najgora latencija je jedan par — 28–56 s za LUBANJA-klasu
(`N5-4-INVENTAR-NFP.md` §2.3).

---

## 3. Testabilni invarijanti

1. **Potpunost:** za `k` dijelova i `r` rotacija skup ima točno `(k·r)²` NFP-ova, uključujući `(A,A)`.
2. **Dohvat bez izračuna:** pretraga nad skupom uz `INestingCollisionService` koji **baca** radi
   normalno — dokaz da pretraga ne računa.
3. **Promašaj je iznimka**, ne izračun ni `null`.
4. **Nesklad parametara je iznimka** — skup za razmak 5 odbijen od pretrage za razmak 10.
5. **Determinizam:** dva poziva s istim ulazom daju iste ključeve istim redom.
6. **Prekid između parova:** token prekinut nakon `n` parova → točno `n` izračuna, bez
   djelomičnog skupa predanog pretrazi.
7. **Bez drugog uvoza:** producent ne poziva `IPartGeometryResolver` — samo prima konture.
8. **Zastarjelost keša (§0):** izmjena geometrije uz isti `PartId` daje **novi** NFP u sljedećem
   pozivu.

## 4. Otvoreno

1. ~~Opcija za keš ispod~~ — zaključano u §0.
2. **Što ide pretrazi uz skup** — skup nosi varijante i NFP-ove; placementi, korisna ploha i
   dopuštene rotacije dolaze iz postojećeg ulaznog obrasca. Zaseban NFP ulazni zapis
   (`N5-2-ARRANGE-INPUT.md` §2.5) ostaje za dizajn pretrage, ne za ovaj korak.
3. **Djelomičan predračun nakon prekida** — ne predaje se pretrazi (invariant 6). Ostaje li u kešu
   ispod? Nije netočan ako je §0 riješen, ali to je odluka o kešu, ne o skupu.
