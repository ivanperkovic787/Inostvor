# N5.4 korak 4 — inventar za dizajn spajanja `PreparedNfpSet` + pretraga (samo čitanje)

Ništa nije mijenjano. Bez koda, bez dizajna algoritma. Činjenice iz koda + otvorena pitanja.

**Zaključano prije ovog inventara:**

- **A** — IFP = sirova orijentirana geometrija + `MarginFromEdge`; razmak samo u NFP-u
  (`N5-4-INVENTAR-PRETRAGA.md` §5a).
- **1a** — `INfpSheetArrangeStrategy : ISheetArrangeStrategy`; VM predračun gradi samo kad je
  razriješena strategija tog tipa, unutar istog `Task.Run`.
- **2a** — commit dopušten samo ako je lim ista referenca **i** `PartResult.Contours` svakog dijela na
  limu ista referenca.

---

## 1. Ulazni zapis NFP strategije

### 1.1 Što strategija treba — sve već postoji

| podatak | izvor | uloga |
|---|---|---|
| korisna ploha | `SheetArrangeInput.UsableSheetBounds` | IFP (odluka A) |
| razmak | `SheetArrangeInput.SpacingBetweenPartsMm` | već u obrisima; provjera sukladnosti sa skupom |
| kutovi, **poredak preferencije** | `SheetArrangeInput.AllowedRotationsDegrees` | redoslijed isprobavanja |
| placementi, poredak rezanja | `SheetArrangeInput.Placements` | iteracija, identitet, `PartId` |
| **sirovi orijentirani okvir** | `SheetArrangeInput.OrientedBounds[(PlacementId, kut)]` | IFP (odluka A) **i** izlazni `BoundingBox` |
| napuhani obris varijante | `PreparedNfpSet.Variant((PartId, kut))` | — (pretraga ga ne treba izravno osim za predfiltar) |
| NFP para | `PreparedNfpSet.Get(s, m)` | kolizija |
| neriješeni dijelovi | `PreparedNfpSet.UnresolvedPartIds` | vidi §3 |

**Činjenica:** potpis oblika `Arrange(SheetArrangeInput input, PreparedNfpSet prepared)` pokriva sve
bez novog zapisa.

### 1.2 Nesklad s ranijim dokumentom

`N5-2-ARRANGE-INPUT.md` §2.5 predviđa da N5.4 dobije **vlastiti ulazni zapis** s poljem po
`(placement, orijentacija)` → transformirani obris. Odluka o predaji (`N5-4-ODLUKA-PREDAJA.md`) je
identitet varijante postavila na `(PartId, kut)`, a NFP-ove u `PreparedNfpSet`. Polje po placementu
time više nije potrebno. §2.5 treba ažurirati kad se dizajn zaključa — ne odlučuje se ovdje.

### 1.3 Relacije sukladnosti — tko ih danas može provjeriti

| relacija | stanje |
|---|---|
| razmak skupa = razmak ulaza | `EnsureCompatible(NestingGeometryOptions)` postoji; ulaz nosi razmak |
| tolerancija skupa = očekivana | **ni `SheetArrangeInput` ni `NestingProfile` nemaju toleranciju** (`NestingProfile.cs`: Id, Name, StrategyId, MarginFromEdge, SpacingBetweenParts, AllowedRotations, Settings). Jedini izvor je default `NestingGeometryOptions.TessellationToleranceMm = 0.05` |
| kutovi ulaza ⊆ `prepared.Rotations` | vrijedi za cijele stupnjeve (inventar pretrage §1.3); nitko to ne provjerava |
| svaki `placement.PartId` ∈ varijante ∪ `UnresolvedPartIds` | nitko to ne provjerava |

### 1.4 Naslijeđena `Arrange(SheetArrangeInput)` na NFP strategiji

- `INfpSheetArrangeStrategy` nasljeđuje i metodu bez skupa. Njezino ponašanje mora biti definirano.
- **Činjenica:** sinkrona `ArrangeOpenSheet()` (`NestingViewModel.cs:1043-1052`) zove izravno
  `plan.Strategija.Arrange(plan.Ulaz)`. Zaključana je testovima N5.2. Ako profil odabere NFP
  strategiju, sinkroni put bi pogodio baš tu metodu.
- Otvoreno: baca / sinkroni put također priprema / sinkroni put ostaje samo za ne-NFP strategije.

### 1.5 Kako producent dolazi do VM-a

- `NestingViewModel` konstruktor (`:315-324`) danas prima samo `ISheetArrangeStrategyProvider?`;
  nema `INestingGeometryService`, `INestingCollisionService` ni `PreparedNfpSetBuilder`.
- `PreparedNfpSetBuilder` **nije DI-registriran** (korak 3 ga namjerno nije registrirao).
- `INestingGeometryService` i `INestingCollisionService` su singletoni u `AddInostvorCam`.
- `MainViewModel` prosljeđuje `sheetArrange` u `NestingViewModel` — isti put bi nosio producent.

### 1.6 Ulaz producenta iz VM-a

- Konture po `PartId`: `items[placement.PartId]` (`:1185`) → `PreviewScene.Contours` ≡
  `Result.Contours` (ista referenca, inventar pretrage §4.2).
- **Ista mapa referenci** je snimka za odluku 2a — ono što ide producentu je točno ono što se na
  commitu uspoređuje.
- Dio bez rezultata (`Result == null`) → prazne konture → **već danas** pada u VM ranu provjeru
  „nema mjerljivu geometriju" (`:1206-1210`) prije ikakvog rada. Producent takav dio dakle nikad ne
  vidi.

---

## 2. Dvije faze statusa i napretka

### 2.1 Što postoji

- `ArrangeStatus` (string) + `IsArranging` (bool). Nema svojstva napretka.
- Jedan tekst tijekom rada: „Raspoređivanje u tijeku…" (`:1077`).
- XAML: status `TextBlock` NoWrap + tooltip; „Prekini" vidljiv preko `IsArranging`.

### 2.2 Napredak s pozadinske dretve — nalaz o dretvama i poretku

- Producent javlja `IProgress<NfpPreparationProgress>` **iz `Task.Run`**.
- `NestingViewModel` nema `IDispatcherService`. `Progress<T>` hvata `SynchronizationContext` pri
  konstrukciji:
  - u WinUI-ju (konstruiran na UI dretvi) — izvještaji idu na UI dretvu;
  - u xUnit testovima nema konteksta — izvještaji idu na thread pool, dakle `ArrangeStatus` bi se
    postavljao izvan UI dretve.
- **Poredak:** `Progress<T>.Report` **postavlja poruku asinkrono**. Zadnji izvještaj može biti
  obrađen **nakon** što je VM već napisao završni status („Lim je automatski raspoređen…",
  „prekinuto", „odbačen") — i prepisati ga. Postojeći tok to nema jer danas nema napretka.

### 2.3 Faze koje kod prirodno ima

| faza | izvor | napredak | prekid |
|---|---|---|---|
| priprema varijanti | producent, prije parova | ne javlja se (jeftino) | provjera po dijelu |
| priprema NFP parova | producent | `Done / Total`, `Total` poznat unaprijed | **između parova**; latencija do jednog para — 28–56 s za LUBANJA-klasu |
| pretraga | strategija | nema | nema tokena; rezultat se odbacuje na povratku |
| commit | VM, UI dretva | — | — |

Otvoreno iz `N5-4-INVENTAR-NFP.md` §5.3 pitanje 4: treba li status reći „prekidam nakon trenutnog
para".

### 2.4 Prekid i zastarjelost u postojećem kodu

- `catch (OperationCanceledException)` (`:1086-1092`) danas znači „prekid PRIJE starta" (komentar).
  Ako producent baci OCE unutar `Task.Run`, isti catch hvata i prekid **tijekom** pripreme — ishod
  je isti (`Cancelled`), komentar više ne bi bio točan.
- Provjera zastarjelosti je na jednom mjestu (`:1109-1114`); odluka 2a tu dodaje usporedbu kontura.
- **Činjenica za 2a:** App koristi `CachingPartProcessor` (`App.xaml.cs:84-91`); nepromijenjeni dio
  dobiva **istu instancu** `PartResult` → ista lista kontura. Promjena **tehnologije** mijenja otisak
  obrade → nov `PartResult` s novom listom kontura iste geometrije → `Stale` u sigurnom smjeru. U VM
  testovima bez keširajućeg procesora svaki reprocess daje nove liste.

---

## 3. `UnresolvedPartIds` i postojeći model ishoda

### 3.1 Što je u praksi neriješeno

- Prazne konture VM hvata ranije (§1.6). Dakle u `UnresolvedPartIds` realno završavaju samo dijelovi
  s **više vanjskih kontura** (više tijela) ili **degeneriranim obrisom** nakon napuhivanja.
- Takav dio **danas prolazi Row** (ima gabarit).

### 3.2 Gdje i kada je to poznato

- VM rane provjere (`InvalidSheet`, oba `PieceDoesNotFit` razloga) rade se **na UI dretvi, prije
  `Task.Run`**.
- `UnresolvedPartIds` se zna tek **unutar producenta**, na pozadinskoj dretvi — nakon faze varijanti,
  **prije** faze parova.
- **Činjenica:** producent nakon faze varijanti **nastavlja** s parovima; nema ranog izlaza. Ako
  ishod za neriješeni dio bude neuspjeh operacije, svi parovi ostalih dijelova plate se uzalud.

### 3.3 Postojeći ishodi koji bi mogli nositi neriješeni dio — bez izbora

| ishod | proizvođač danas | nosi id? | presedan |
|---|---|---|---|
| `PieceDoesNotFit` (VM, rano) | VM | samo u tekstu statusa | „nema mjerljivu geometriju" (`:1206`) |
| `PieceDoesNotFit(id)` | strategija | `FailedPlacementId` | `StaneSam` (`RowSheetArrangeStrategy.cs:69-75`) |
| novi ishod | — | — | VM komentar `:1193-1195` već predviđa „vlastiti ishod kad se pokaže da treba" |

Nijedan nije odabran.

---

## 3a. ZAKLJUČANO nakon inventara

- **S3 — nema NFP-a bez pripreme.** NFP strategija se NIKAD ne izvršava kroz naslijeđenu
  `Arrange(input)`. Ta metoda ne smije interno pripremati (to bi vratilo skriveni predračun). Sinkroni
  `ArrangeOpenSheet()` ostaje valjan za Row i postojeće strategije; ako je razriješena
  `INfpSheetArrangeStrategy`, sinkroni put je odbijen kao pogrešna konfiguracija puta. Jedini valjani
  NFP put: async `Prepare → Arrange(input, prepared)`.
- **S5 — napredak.** Producent ostaje neovisan o dretvama (`IProgress.Report`, bez dispatchera). VM
  upravlja UI-jem: faza rada (priprema NFP-a → traženje → terminalni ishod), terminalni status
  postavlja VM na UI dretvi nakon `await`, a zakašnjeli izvještaj **stare operacije** (lokalna
  generacija/`operationId`) se ignorira. Bez generičkog progress okvira.
- **Tolerancija** ima eksplicitan izvor za konkretan poziv: orkestracija je izračuna i preda i
  producentu i provjeri sukladnosti. Producent je ne nagađa.
- **Neriješeni dio ne plaća predračun.** Između faze varijanti i faze parova postoji jasna točka:
  `UnresolvedPartIds` neprazan → odluka o ishodu **bez** ijednog NFP izračuna; prazan → `v²` parova.
- **S7 ostaje otvoren** — što ishod znači za dio koji postoji, ali za NFP nema jednoznačan obris.

### 3b. Posljedice zaključanog za već commitani kod (činjenice, bez izmjene)

- **Producent iz koraka 3 radi suprotno od zadnje točke:** nakon faze varijanti nastavlja s parovima
  preostalih dijelova, a test `DioBezObrisa_UUnresolvedBezVarijanti` to **zaključava**
  (`NfpCount = 4`, 4 poziva kolizije). Uskladiti ga znači svjesno promijeniti postojeći test i API
  producenta (npr. razdvojiti fazu varijanti od faze parova) — to je dio dizajna spajanja, ne tiha
  izmjena.
- **Odbijanje sinkronog puta** treba ishod ili iznimku. `StrategyContractViolation` danas znači
  „drukčiji multiset `Placement.Id`" — nije isto; izbor ide u dizajn.
- **Generacija** štiti od zakašnjelog izvještaja, ali ne mijenja dretvu: u testovima bez
  `SynchronizationContext`-a `Progress<T>` i dalje javlja s thread poola.

## 4. Sažetak otvorenih pitanja za dizajn spajanja

| # | pitanje | ovisi o |
|---|---|---|
| S1 | potpis `INfpSheetArrangeStrategy.Arrange(input, prepared)` bez novog zapisa, ili zapis | §1.1–1.2 |
| S2 | tko provjerava relacije sukladnosti (§1.3); tolerancija: izvor **zaključan kao eksplicitan** (§3a), vrijednost/mjesto otvoreno | §1.3 |
| S3 | **zaključano** (§3a); otvoreno samo: ishod ili iznimka pri odbijanju sinkronog puta | §1.4 |
| S4 | kako producent stiže u VM (DI, konstruktor) | §1.5 |
| S5 | **zaključano** (§3a) | §2.2 |
| S6 | tekst prekida s latencijom jednog para | §2.3 |
| S7 | ishod za neriješeni dio — **otvoreno**; rani izlaz prije parova **zaključan** (§3a) | §3 |
