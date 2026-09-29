# N5.4 korak 4 — dizajn spajanja `PreparedNfpSet` + pretraga

Dizajn, **bez koda**. Podloga: `N5-4-INVENTAR-SPAJANJE.md` (zaključano §3a: S3, S5, tolerancija,
rani izlaz) i `N5-4-INVENTAR-PRETRAGA.md` §5a (odluka A). **S7 nije odlučen** — dizajn ostavlja
jasno mjesto za njegov ishod.

Oznake: **Prijedlog** (čeka potvrdu) · **Izvedeno** (slijedi iz zaključanog).

---

## 1. Producent u dvije faze — `PreparedNfpSet` nastaje tek nad potpunim razrješenjem

### 1.1 Oblik

```
PreparedNfpSetBuilder
  ResolveVariants(NfpPreparationInput, CancellationToken)          → NfpVariantResolution
  PreparePairs(NfpVariantResolution, IProgress<…>?, CancellationToken) → PreparedNfpSet

NfpVariantResolution          (nepromjenjiv, internal konstruktor — nastaje SAMO iz ResolveVariants)
  SpacingMm, ToleranceMm
  Variants            : ReadOnlyCollection<NfpVariantKey>   — deterministički poredak
  UnresolvedPartIds   : ReadOnlyCollection<Guid>
  IsComplete          => UnresolvedPartIds.Count == 0
  (interno: obrisi varijanti)
```

### 1.2 Invarijanta koja isključuje djelomičan skup — **Prijedlog**

- `PreparePairs` nad razrješenjem s `IsComplete == false` **baca** `InvalidOperationException` —
  **prije** ijednog poziva kolizijskog servisa.
- `PreparedNfpSet` ima internal konstruktor i nastaje **isključivo** u `PreparePairs`.
- Dakle: **ne postoji tip ni put kojim bi skup s neriješenim dijelom mogao doći do pretrage.**
- `PreparedNfpSet.UnresolvedPartIds` **se uklanja** — bio bi uvijek prazan, dakle mrtvo polje (isti
  razlog zbog kojega su uklonjeni `LockedByUser` / `PlacementStatus.Collision` iz ugovora).

```
ResolveVariants ──► NfpVariantResolution
                        │
            IsComplete? ├── NE ──► VM: terminalni ishod (S7), 0 NFP izračuna
                        │
                        └── DA ──► PreparePairs ──► PreparedNfpSet (v², bez neriješenih)
                                                        │
                                                        ▼
                                          INfpSheetArrangeStrategy.Arrange
```

### 1.3 Što se svjesno mijenja u commitanom kodu i testovima — **eksplicitni popis**

| gdje | danas | nakon |
|---|---|---|
| `PreparedNfpSetBuilder.Prepare` | jedna metoda | **uklonjena**; `ResolveVariants` + `PreparePairs` |
| `PreparedNfpSet.UnresolvedPartIds` | postoji | **uklonjeno** |
| test `DioBezObrisa_UUnresolvedBezVarijanti` | očekuje `NfpCount = 4`, 4 poziva | razrješenje nosi `[B]`; `PreparePairs` baca; **0 poziva** |
| test `DioBezObrisaPodJednimKutom_CijeliDioNerijesen` | čita `skup.UnresolvedPartIds` | čita `razrješenje.UnresolvedPartIds` |
| test `Skup_JeNepromjenjiv` | cast na `UnresolvedPartIds` skupa | isto nad razrješenjem |
| pomoćnik `Pripremi` + ostali Core testovi | `Prepare(...)` | `ResolveVariants` pa `PreparePairs` — **ista očekivanja** |
| `PreparedNfpSetIntegrationTests` | `Prepare`, `UnresolvedPartIds.ShouldBeEmpty()` | dvije faze; provjera prelazi na razrješenje |
| novi testovi | — | `PreparePairs` odbija nepotpuno razrješenje (0 poziva); `ResolveVariants` ne zove koliziju; razrješenje nepromjenjivo |

`Prepare` se ne zadržava kao prečac: bio bi put koji preskače VM odluku.

---

## 2. S1 — `Arrange(input, prepared)`, bez novog zapisa

### 2.1 Oblik — **Prijedlog**

```csharp
interface INfpSheetArrangeStrategy : ISheetArrangeStrategy
{
    SheetArrangeResult Arrange(SheetArrangeInput input, PreparedNfpSet prepared);
}
```

- **Bez novog zapisa.** `SheetArrangeInput` već nosi sve što ne ovisi o NFP-u (inventar spajanja
  §1.1); `PreparedNfpSet` je zaseban nepromjenjiv objekt s vlastitim životnim ciklusom. Zapis koji bi
  ih samo omotao ne bi dodao ni jednu invarijantu.
- `N5-2-ARRANGE-INPUT.md` §2.5 se ažurira: „vlastiti ulazni zapis s obrisom po placementu" zamijenjen
  je `PreparedNfpSet`-om s identitetom `(PartId, kut)`; konvencije ključa, koordinatnog sustava i
  `Position = 0` ostaju.

### 2.2 Naslijeđena `Arrange(input)` — **Izvedeno iz S3**

- NFP strategija je implementira kao **grešku ugovora**: `InvalidOperationException`, bez ikakvog
  izračuna i bez rezervnog ponašanja.

### 2.3 Sinkroni `ArrangeOpenSheet()` — **Prijedlog**

- Činjenica: nema produkcijskog pozivatelja (samo `NestingAutoArrangeTests`); naredba koristi async.
- Ako je razriješena `INfpSheetArrangeStrategy` → `InvalidOperationException` („NFP strategija traži
  asinkroni tok s pripremom"). To je pogrešan **put u kodu**, ne korisničko stanje — operater do
  njega ne može doći, pa ishod za UI ne treba.
- Row i ostale strategije: ponašanje N5.2 **nepromijenjeno**.

---

## 3. S2 — tolerancija i provjera sukladnosti

### 3.1 Izvor — **Prijedlog**

- `NestingProfile` nema polje; uvođenje polja je persistencija — izvan opsega.
- Imenovana konstanta na **jednom** mjestu: `NestingGeometryOptions.DefaultTessellationToleranceMm`
  (0,05), a svojstvo `TessellationToleranceMm` joj se veže kao default.
- **Orkestracija (VM, `PripremiRaspored`) gradi `NestingGeometryOptions` izričito** — razmak iz istog
  izraza kao `SheetArrangeInput.SpacingBetweenPartsMm`, tolerancija iz konstante — i sprema ih u plan.
  Isti objekt ide producentu. Producent ništa ne nagađa.

### 3.2 Tko provjerava što — **Prijedlog**

| relacija | provjerava | zašto tu |
|---|---|---|
| razmak skupa = razmak ulaza | **strategija**, na ulazu u `Arrange(input, prepared)` | geometrijski ugovor o kojem ona ovisi; zna samo ulaz i skup |
| tolerancija | **VM**, `prepared.EnsureCompatible(plan.Opcije)` — izričit korak između `PreparePairs` i `Arrange` (§6.2) | pretraga o toleranciji ne ovisi; samo orkestracija zna očekivanu. Obrambena provjera, ne mehanizam odlučivanja |
| kutovi ulaza ⊆ `prepared.Rotations` | strategija, na ulazu | inače bi `Get` pao usred pretrage |
| svaki `placement.PartId` ima varijante | strategija, na ulazu | isto — rana, jasna greška umjesto kasnog promašaja |

Sve su **greške ugovora** (`InvalidOperationException`), ne ishodi. Danas async tok ne hvata
iznimke strategije osim OCE-a — isto vrijedi i za Row (`Lokalni` baca); ponašanje se ne mijenja.

---

## 4. S4 — DI put `PreparedNfpSetBuilder → NestingViewModel`

**Prijedlog:**

- `App.xaml.cs`: `AddSingleton<PreparedNfpSetBuilder>()` — bez stanja; ovisnosti su postojeći
  singletoni iz `AddInostvorCam`.
- `MainViewModel` konstruktor: novi opcijski parametar `PreparedNfpSetBuilder? nfpBuilder = null`,
  proslijeđen u `NestingViewModel` — isti obrazac kao `sheetArrange`.
- `NestingViewModel` konstruktor: `PreparedNfpSetBuilder? nfpBuilder = null` i
  `IDispatcherService? dispatcher = null` (vidi §5.2).
- Konkretan razred, ne novo sučelje: VM testovi grade pravi producent nad lažnim geometrijskim i
  kolizijskim servisom (kao Core testovi).
- **Razriješena NFP strategija, a producent `null`** → `InvalidOperationException`: nedosljedna DI
  konfiguracija, ne korisničko stanje.
- PublicAPI: ViewModels (dva konstruktora), Core (§1.3).

---

## 5. S5/S6 — faze, napredak, prekid, terminalni status

### 5.1 Faza rada — **Izvedeno iz S5**

VM-privatno stanje: `Mirovanje → PripremaNfp → Trazenje → Mirovanje`, plus brojač **generacije**
operacije (povećava se na svakom pokretanju).

### 5.2 Kanal napretka — **Prijedlog: postojeći `IDispatcherService`**

- Već postoji u Core (`IDispatcherService.Enqueue`, `HasThreadAccess`) i koristi ga
  `ConsoleViewModel` — nije novi okvir.
- VM predaje producentu vlastiti mali `IProgress<NfpPreparationProgress>` koji svaki izvještaj šalje
  kroz `dispatcher.Enqueue(...)`. Primjena na UI dretvi piše status **samo ako**
  `generacija == trenutna && faza == PripremaNfp`.
- Zašto ne `Progress<T>`: ovisi o `SynchronizationContext`-u uhvaćenom pri konstrukciji — u testovima
  ga nema i izvještaji bi pisali s thread poola. Dispatcher je eksplicitan i u testu zamjenjiv
  (sinkroni lažni dispatcher).
- Prijelaz u `Trazenje` javlja se istim kanalom (pozadina ga signalizira nakon `PreparePairs`), pa
  svaki UI zapis tijekom rada prolazi istu zaštitu.
- Bez dispatchera (postojeći testovi, Row put) napredak se ne javlja; Row ga ionako nema.

### 5.3 Tekstovi — **Prijedlog**

| trenutak | tekst |
|---|---|
| početak, Row | „Raspoređivanje u tijeku…" (**nepromijenjeno**) |
| početak, NFP | „Priprema geometrije…" |
| napredak parova | „Priprema geometrije: {done} / {total} parova" |
| prekid zatražen u `PripremaNfp` | „Prekidam nakon trenutnog para…" — upisuje ga naredba prekida na UI dretvi, uz istu zaštitu generacije |
| prijelaz u `Trazenje` | „Traženje rasporeda…" |
| prekid zatražen u `Trazenje` | „Prekidam…" (pretraga nema token; rezultat se odbacuje na povratku) |
| terminal: prekinuto | postojeći tekst |
| terminal: lim promijenjen | postojeći tekst |
| terminal: **geometrija dijela promijenjena** (novo, 2a) | „Geometrija dijela promijenjena je tijekom raspoređivanja. Rezultat je odbačen." — isti ishod `Stale` |
| terminal: neriješeni dio | **S7 — otvoreno** |

### 5.4 Trenutak terminalnog statusa — **Izvedeno iz S5**

Točno jedan: odmah nakon `await Task.Run(...)` (UI dretva, `ConfigureAwait(true)`). Prvi korak je
**`faza = Mirovanje`** — od tog trenutka svaki zakašnjeli izvještaj ili poruka prekida je
odbačena zaštitom. Tek zatim terminalni tekst i eventualni commit.

---

## 6. Async / stale lifecycle nakon spajanja

### 6.1 Plan (UI dretva, `PripremiRaspored`) — proširenje

```
PlanRasporeda
  Lim                 — snimka iz rasporeda (postojeće)
  Strategija          — razriješena (postojeće)
  Ulaz                — SheetArrangeInput (postojeće)
  Opcije              — NestingGeometryOptions, izričito (§3.1)            [novo]
  Konture             — PartId → referenca PartResult.Contours, za svaki    [novo]
                        PartId na limu; ISTA mapa ide producentu i provjeri 2a
```

Rane VM provjere (`InvalidSheet`, oba `PieceDoesNotFit` razloga) ostaju gdje jesu, prije `Task.Run`.

### 6.2 Tok

```
UI:        PripremiRaspored → plan  (ili rani ishod)
           strategija je INfp…?  ── NE ──► postojeći Row tok (uz provjeru 2a na kraju)
                                 ── DA ──► producent null? → InvalidOperationException
           generacija++, faza = PripremaNfp, IsArranging, „Priprema geometrije…"

POZADINA (jedan Task.Run, token):
           razrješenje = ResolveVariants(…)
           ako !razrješenje.IsComplete → vrati Nerijeseno(razrješenje)        [0 NFP-ova]
           skup = PreparePairs(razrješenje, napredak, token)
           VM: skup.EnsureCompatible(plan.Opcije)        — izričit VM korak (§3.2), NE u
                                                           producentu ni u strategiji
           javi prijelaz u Trazenje
           vrati Rezultat(strategija.Arrange(ulaz, skup))

UI:        faza = Mirovanje, IsArranging = false
           1. OCE ili token zatražen        → Cancelled
           2. lim ≠ referenca               → Stale  (postojeći tekst)
           3. ijedna kontura ≠ referenca    → Stale  (novi tekst)
           4. Nerijeseno                    → S7 (otvoreno)
           5. inače                         → PredajRaspored (postojeće)
```

**Poredak 1 → 5 je namjeran:** prekid je operaterova odluka; zastarjelost poništava sve izračunano
nad starim stanjem — uključujući i zaključak „neriješeno", koji je mogao nastati nad starom
geometrijom; tek nad valjanim stanjem ima smisla S7 ishod.

### 6.3 Row put

- Tok **nepromijenjen**, osim provjere 2a (korak 3) — i ona prvi put zatvara istu latentnu rupu
  za Row.
- Komentar `catch (OperationCanceledException)` („prekid PRIJE starta") postaje netočan i ispravlja
  se: hvata i prekid tijekom NFP pripreme.

---

## 7. Testabilne tvrdnje (za kasniji GO implementacije)

1. Nepotpuno razrješenje → `PreparePairs` baca, **0** poziva kolizije; VM daje S7 ishod bez commita.
2. `ResolveVariants` ne zove kolizijski servis.
3. `PreparedNfpSet` se ne može dobiti ni jednim putom osim `PreparePairs` nad potpunim razrješenjem.
4. Sinkroni `ArrangeOpenSheet()` s NFP strategijom baca; s Row strategijom — postojeći testovi zeleni
   bez izmjene.
5. Naslijeđena `Arrange(input)` NFP strategije baca bez izračuna.
6. Zakašnjeli izvještaj napretka stare generacije ne prepisuje terminalni status.
7. Izmjena kontura jednog dijela tijekom rada → `Stale`, bez `ReplaceSheet` (NFP i Row).
8. Nepromijenjena referenca kontura → nema lažnog `Stale`.
9. Nesklad razmaka / kuta / nedostajuća varijanta → iznimka na ulazu strategije, ne usred pretrage.
10. Prekid tijekom pripreme → `Cancelled`; token se provjerava **između** parova, pa se tekući
    `MinkowskiDiff` dovršava prije prekida (najgori slučaj 28–56 s za LUBANJA-klasu). Dok traje:
    „Prekidam nakon trenutnog para…".

## 8. Otvoreno

- **S7** — ishod za neriješeni dio (mjesto u toku je §6.2 korak 4).
- Redoslijed implementacije (prijedlog, zaseban GO po sloju): producent u dvije faze → sučelje +
  provjere sukladnosti → VM tok + DI → pravi NFP raspoređivač (pretraga) kao zaseban korak.
