# Ručni prolaz kroz aplikaciju — 2026-09-03

**Svrha:** naći ono što se iz koda ne vidi. Bez popravljanja usput.

**Oznake:**

- `BUG` — objektivno pogrešno
- `UX` — radi, ali korisnik mora nagađati što se dogodilo
- `FRICTION` — nije bug, ali tok nepotrebno tjera na razmišljanje

**Posebno pratiti:** trenutke „što se upravo dogodilo i zašto?". Ako treba otvoriti kod ili se prisjetiti
arhitekture da bi se razumio UI, to je nalaz — i onda kad je implementacija ispravna.

---

## 1. DXF → otvaranje i prikaz

**ČISTO** — bez primjedbi.

## 2. Klasifikacija kontura (otvorena · vanjska · rupa · oblik)

**ČISTO** — bez primjedbi.

## 3. Tehnologija

### 3.1 `BUG` — PAD APLIKACIJE pri spremanju nove tehnologije — **PROLAZ PREKINUT**

```
System.ArgumentException: .NET number values such as positive and negative infinity
cannot be written as valid JSON.
   → Inostvor.Data.Sqlite.TechnologyRepository.Save(TechnologyEntry entry)
   → JsonSerializer.Serialize(entry, ProjectJson.Options)
```

Neko `double` polje tehnologije ima `NaN` ili `Infinity` u trenutku spremanja.

**Vjerojatan uzrok (NEPROVJERENO):** `TechnologyEditorViewModel` veže ~10 `double` polja izravno na `NumberBox`
(KerfWidth, FeedRate, PierceTime, PierceHeight, CutHeight, LeadInLength, LeadOutLength, OvercutLength,
ThicknessMm, Amperage). **Prazan `NumberBox` daje `NaN`.** Kod NOVE tehnologije polja su prazna dok se ne
ispune → prvo spremanje puca.

Isti razred problema riješen je u `ConditionRuleEditorViewModel` (NaN ↔ null), ali `TechnologyEditorViewModel`
tu zaštitu nikad nije dobio.

**Ozbiljnost:** pad uništava nespremljeni rad. Baza vjerojatno ostaje čitava (iznimka je PRIJE upisa), ali to
treba potvrditi.

**Pitanja za popravak (ne u prolazu):** gdje je granica — validacija u VM-u prije `ToEntry()`, ili obrana i u
`TechnologyRepository.Save`? Postoji li isti propust u `MachineProfileRepository` i drugim repozitorijima koji
serijaliziraju doubles?

---

#### 3.1 — RIJEŠENO (inventar potvrdio hipotezu, popravak proveden)

**Potvrđen lanac uzroka.** Hipoteza je bila točna. `TechnologyLibraryView.xaml` veže 10 `NumberBox`-eva TwoWay
na `double` (Debljina, Amperaža, Kerf, Feed, Pierce delay, Pierce visina, Cut visina, Ulaz duž., Izlaz duž.,
Overcut). Prazan `NumberBox` → `NaN` → `ToEntry()` bez ijedne provjere → `TechnologyLibraryViewModel.Save()` bez
`CanExecute` i bez validatora → `JsonSerializer` → pad. Nijedan od tih `NumberBox`-eva nije imao ni `Minimum`.

**Zašto se provuklo — asimetrija:** Path Rules editor ima Core validator, `IsValid` u VM-u i gejtan Save;
editor tehnologije nije imao ništa od toga. NaN↔null u `ConditionRuleEditorViewModel` bio je svjesna odluka za
pravila, ali pitanje nikad nije postavljeno za tehnologiju.

**Granica je domena/editor** (odluka korisnika): NaN se zaustavlja u Coreu i UI-ju, ne u JSON sloju — obrana u
`ProjectJson` i dalje bi značila iznimku, samo s ljepšom porukom.

**Popravak (4 sloja):**

1. `Inostvor.Core.Services.TechnologyEntryValidator` — `IsFinite` za svih 10 polja, `≥ 0` za većinu,
   `> 0` za Debljina i Feed, naziv ne smije biti prazan. Validira SAMO polja koja editor izlaže; RapidRate,
   tolerancije i `CutOrderStrategyId` namjerno ostaju izvan (korisnik ih ne može ispraviti → trajno zaključan Save).
2. `TechnologyEditorViewModel.IsValid` / `ValidationMessage` + `OnPropertyChanged` override koji preračunava
   valjanost na SVAKU promjenu (bez popisa `NotifyPropertyChangedFor` koji bi se zaboravilo dopuniti).
3. `TechnologyLibraryViewModel`: `SaveCommand` s `CanExecute`, `SaveBlockedReason`, pretplata na editor
   (`OnEditorChanged` + `PropertyChanged`) → gejt se osvježava uživo. `New()` sada daje Debljinu 1 mm (Feed 750
   dolazi iz `TechnologySettings.Default`), pa nova tehnologija nije nevaljana samo zato što je upravo otvorena.
4. XAML: `Minimum` na svih 10 polja (Debljina 0.1, Feed 1, ostali 0) + razlog blokade ispisan uz zasivljeni Spremi.

**Nađena još DVA ulaza istog razreda kvara** (nisu bili prijavljeni u prolazu) — oba ruše SPREMANJE PROJEKTA
umjesto tehnologije, jer NaN preko `Part` završi u `ProjectStore`:

- `PartItemViewModel.ThicknessMm` (Properties)
- `ImportClassificationViewModel.ThicknessMm` (dijalog pri uvozu DXF-a — NaN bi ušao u SVAKI uvezeni dio)

Oba riješena istim principom: nevaljan unos se ODBIJA, prikaz se vraća na zadnju valjanu vrijednost — bez
izmišljanja nule koju korisnik nikad nije upisao. Bez novog validatora; oba su čisti setter-guardovi.

**Ručno potvrđeno nakon popravka:** spremanje nove tehnologije prolazi. Prolaz se nastavlja od koraka 3.

**Zatvoreno kao:** svi trenutno poznati UI ulazi za Debljinu/Tehnologiju su zaštićeni.
`MachineProfileRepository` serijalizira doubles istim putem, ali njegova polja nisu vezana na `NumberBox`, pa
nema poznatog ulaza za NaN.

### 3.2 `BUG` (odgođeno, izvan opsega popravka 3.1) — aplikacija umire na svaku iznimku iz repozitorija

Nema `Application.UnhandledException` handlera niti `try/catch` u ijednoj `Save` komandi. NaN je bio samo prvi
pronađeni okidač; SQLite locked, pun disk ili bilo koja druga iznimka ubija aplikaciju jednako.
Odluka korisnika: zaseban problem, ne ulazi u ovaj increment.

#### 3.2 — RIJEŠENO

Inventar je potvrdio najgoru varijantu: **nijedan** od tri mogućih handlera nije bio pretplaćen
(`Application.UnhandledException`, `AppDomain.CurrentDomain.UnhandledException`,
`TaskScheduler.UnobservedTaskException`). Greške su do korisnika dolazile samo kroz šest točkastih
`try/catch` blokova s `CA1031` potiskivanjem i kroz `StatusText`.

**Tri izvora, tri različite uloge** — namjerno se ne tretiraju jednako:

| Izvor | Uloga |
|---|---|
| `Application.UnhandledException` | jedina koja može LIJEČITI (UI thread, oporaviv) |
| `AppDomain.CurrentDomain.UnhandledException` | terminalno — samo svjedoči, pa `Log.CloseAndFlush()` |
| `TaskScheduler.UnobservedTaskException` | dijagnostika; okida se tek pri GC-u faultanog taska |

**DEBUG / RELEASE razdvajanje:** u DEBUG-u se `Handled` NE postavlja — programska greška mora ostati vidljiva
razvoju. U RELEASE-u se postavlja i korisnik dobiva poruku. Nikad tiho: uvijek `LogError` s punim stackom.

Poruka je namjerno formulirana kao **best-effort containment, ne jamstvo**: „Promjene nakon zadnje uspješne
radnje možda nisu pouzdane — preporučujemo spremanje pod novim imenom i ponovno pokretanje." Stack se
korisniku ne prikazuje, ali se navodi tip iznimke i putanja do loga.

**Naknadni nalaz korisnika:** XAML generirani `InitializeComponent()` (`App.g.i.cs`) u DEBUG-u **već**
pretplaćuje `UnhandledException` i radi `Debugger.Break()`. Registrira se u konstruktoru `App()`, dakle prije
`OnLaunched`, pa prvi prekine, a naš zatim zapiše. Doprinos naše DEBUG grane je dakle **zapis**, ne prekid —
zabilježeno u kodu da netko kasnije ne „popravi" handler misleći da DEBUG nije pokriven.

**Dvije odluke o opsegu.** Handleri se instaliraju odmah nakon Serilog konfiguracije, a prije izgradnje
hosta — tako je pokriven i pad tijekom DI registracije. I koriste statički `Serilog.Log`, ne `ILogger` iz
DI-ja: mreža ne smije ovisiti o kontejneru koji možda nije ni nastao. `LogUnexpected` je sam u `try/catch`,
pa mreža nema vlastiti failure path.

**Hitni autosave NIJE u 3.2** (odluka korisnika): spašavanje rada pri padu otvara vlastita pitanja — je li
dokument konzistentan, smije li se prepisati valjani autosave, kako ga sljedeći start prepoznaje, što ako
sam autosave baci. Zaseban zadatak.

**Provjereno:** DEBUG smoke s namjernom iznimkom (F9 → `InvalidOperationException`). Log sadrži
`[ERR] Neočekivana greška (Application.UnhandledException): System.InvalidOperationException` s punim stackom
i mjestom bacanja.

**HIPOTEZA (neprovjereno):** RELEASE grana — dijalog korisniku i `Handled = true`. Provjerena je samo kroz
kod, ne kroz pokrenuti Release build.

## 4. Path rules (kreiranje · validacija · spremanje · primjena · stale)

**ČISTO** — bez primjedbi. (Nalazi A-8.3.7/8/9 iz razvoja već su zatvoreni prije prolaza.)

## 5. Job canvas / legenda

**ČISTO** — bez primjedbi.

## 6. Single Part

### 6.1 `UX` + nedostaje funkcija — Materijal i Debljina nisu uređivi u Single modu

Nakon uvoza DXF-a klasifikacija se može mijenjati SAMO u Properties. U Single modu su Materijal i Debljina
prikazani, ali zaključani — a upravo je Single mod mjesto gdje se dio priprema za rez, pa je i mjesto gdje se
otkrije da je debljina kriva.

**Zahtjev (Ivan):** oba polja uređiva i u Single modu; izmjena se automatski odražava u Properties.

**Pravilo pri promjeni klasifikacije — ODLUČENO:**

1. Ako za novi (Materijal + Debljina) NEMA nijedne tehnologije → birač je zasivljen i prazan.
2. Ako ima barem jednu → bira se iz ponude. **Nikad auto-prebacivanje.**
3. Promjena mora dati VIDLJIVO upozorenje da je klasifikacija promijenjena i da treba odabrati novu tehnologiju.
4. Izvoz G-koda je do tada blokiran.

#### 6.1 — RIJEŠENO

Točke 1–4 su se ispunile **same** čim je klasifikacija postala uređiva: ponuda tehnologija, upozorenje i
blokada izvoza već rade kroz ADR-033/034 i naloge 7.1/7.3b. Trebalo je dodati samo put upisa.

**Načelo: Single Part ne dobiva vlastitu klasifikacijsku logiku.** Oba puta završavaju na postojećim
setterima `PartItemViewModel`-a, koje panel već ima u `Rebuild()`:

```csharp
persistMaterial:  v  => item.Material = v;
persistThickness: mm => item.ThicknessMm = mm;
materials:        () => item.AvailableMaterials;
```

Odatle „besplatno" dolaze NaN-zaštita (3.1), odbacivanje spurious praznog materijala, „ista vrijednost =
bez izmjene", `Edit()` → `Reprocess()` → otisak → kompatibilnost → dirty → Undo snapshot. Popis materijala
je **isti objekt** koji vidi Properties — nema druge implementacije koja bi se mogla razići.

**Materijal** se primjenjuje odmah (ComboBox nema tipkanja). **Debljina** ide kroz `ThicknessText` +
„Primijeni": tipkanje ne dira dokument ni povijest, pa je jedan potvrđeni unos jedan Undo korak, a ne jedan
po znaku. `ThicknessMm` je ostao **isključivo** stvarna vrijednost iz `Part` — pending vrijednost živi
odvojeno, da se ne stvori druga istina. Neispravan unos ne dira dokument i objašnjava se kroz
`ThicknessInputError`; tihi no-op je klasa problema koju je ovaj prolaz cijelo vrijeme gasio.

**Asimetrija koju vrijedi zapamtiti:** `Material` **nije** u `PartProcessingFingerprint`, a `thickness`
jest. Promjena materijala je zato cache-hit — `PartResult` ostaje identičan, pada samo kompatibilnost
(provenance `MaterialAtApply`) i Layer-2 valjanost (`SinglePartFingerprint` sadrži `material=`). Promjena
debljine okida stvarnu reobradu. Korisniku izgleda isto, sustavu nije — korisno kad se jednom zapitamo zašto
je jedno trenutačno a drugo nije.

**Dopuna:** ↶ ↷ dodani su i u Single Part traku. Prečaci rade globalno od 10.2c, ali rotacija i klasifikacija
mijenjaju se isključivo ondje, pa je bilo krivo da gumbi postoje samo ondje gdje se te izmjene ne rade.

**Neobjašnjeno, zabilježeno:** vezanje tih dvaju `Command`-a preko `{x:Bind ViewModel.UndoCommand}` rušilo je
aplikaciju pri pokretanju — `NullReferenceException` u `CanvasView.Attach`, u ugniježđenom `Bindings.Update()`
tijekom MainWindow-ovog inicijalnog binding prolaza. Bisekcijom je potvrđeno da su te dvije veze okidač; uzrok
**nije utvrđen**. Zaobiđeno spajanjem `Command`-a iz code-behinda, što ne dira generirani binding graf. Ako se
ponovi drugdje, ovo je trag.

**Stanje implementacije (inventar, ne pretpostavka):**

| Dio pravila | Status |
|---|---|
| 1 — prazna ponuda kad nema tehnologije | `TechnologyProfileLookup.Find` već vraća praznu listu; nedostaje samo zasivljenje + objašnjenje |
| 2 — bez auto-prebacivanja | **već vrijedi** (`TechnologyCompatibility`, ADR-033/034: „Nikad auto-prebacivanje") |
| 3 — vidljivo upozorenje | **NEDOSTAJE** — pravilo se izvršava tiho |
| 4 — blokiran G-kod | **već vrijedi** (`ReadyForGCodeEvaluator` čita `TechnologyCompatible`) |

Dakle domenska odluka je odavno donesena i ugrađena; nedostaje uređivost polja i to da korisnik VIDI zašto je
izvoz odjednom pao. Isti propust vjerojatno postoji i u Properties, gdje su polja uređiva, ali upozorenja nema —
provjeriti u koraku 7.

**Procjena posla:** srednja, jedan increment. Seam za persistenciju iz Single Parta u živi `Part` već postoji
(`persistApply` / `persistRotation` / `persistOrigin`); treba peta žica `persistClassification(material, thickness)` —
namjerno JEDNA za oba polja, jer bi dvije značile dvije reobrade i međustanje s novim materijalom i starom
debljinom u kojem lookup vraća krivu tehnologiju.

Rizici koje treba svjesno riješiti, ne otkriti u hodu:

- povratna petlja: `Refresh()` i `ApplyEntry()` upisuju `Material`/`ThicknessMm` iz `_part` → otvaranje setera
  bez `_suppressEdit` obrasca (postoji u `PartItemViewModel`) vrti reobradu u krug
- `ApplyEntry` radi i OBRNUTI smjer (primjena tehnologije upisuje klasifikaciju u dio) — veza postaje dvosmjerna
- notifikacija ponude materijala: točno mjesto regresije iz A-8.3.6e (promjena debljine obrisala je materijal);
  vrijedi pravilo iz ARCHITECTURE.md — javiti samo kad se vrijednost stvarno promijenila
- NaN na Debljini — isti guard kao u nalazu 3.1

Opseg: ~6–8 datoteka, ~15 testova. Veličinom usporedivo s A-8.3.6d/e/f.

### 6.2 `BUG` (rizik gubitka rada) — nigdje ne postoji zaštita od izlaska s nespremljenim promjenama

Dva mjesta, isti rizik:

1. **Izlaz iz Single Parta** („← Natrag") nema gumb Spremi niti upit. Sve što je u Single Partu napravljeno
   (rotacija, nul-točka, margina, primijenjena tehnologija, izrađena putanja) živi u dokumentu, ali se ne
   sprema samo od sebe.
2. **Zatvaranje aplikacije** ne pita „želite li spremiti promjene projekta?". Zatvoriš prozor i rad je otišao.

Sesija zna je li dokument prljav (`ProjectSession.MarkDirty`, autosave postoji), pa podatak za upit postoji —
nedostaje mu samo mjesto gdje bi se pojavio.

**Pitanja za inventar:** postoji li seam za presretanje zatvaranja prozora (WinUI `AppWindow.Closing`) i je li
`IMessageService.ConfirmAsync` dovoljan, ili treba tri opcije (Spremi / Odbaci / Odustani)? Vrijedi li isto za
prijelaz Job ↔ Single Part, ili je taj prijelaz samo promjena prikaza istog dokumenta (tada gumb Spremi u
Single Partu nije zaštita nego udobnost)?

Ovo je jedini nalaz u bilježnici koji može uništiti **korisnikov rad**, a ne samo prikazati krivu informaciju.

---

#### 6.2 — RIJEŠENO

**Inventar je promijenio opseg zahtjeva.** Provjerom svih izlaznih puteva:

| Put | Gubi li se rad? |
|---|---|
| Zatvaranje aplikacije · Novi projekt · Otvori projekt | **DA** |
| Job ↔ Single Part · promjena odabranog dijela · Otvori DXF | ne — isti dokument u memoriji |

Traženi gumb „Spremi" u Single Partu **nije zaštita** — izlaz iz Single Parta ništa ne odbacuje. Ostaje kao
moguća udobnost, ne kao dio ovog popravka.

**Autoritet:** `ProjectSession.IsDirty` — jedini flag koji prati sve izmjene, uredno postavljan
(`Update`/`Mutate`/`MarkDirty`) i čišćen (`MarkClean` na Spremi/Novi/Otvori). Nije trebao novi paralelni sustav.
`ProjectViewModel.IsDirty` NIJE korišten: postavlja se samo u `AddDxf` i nigdje se ne čita — kao zaštita bi bio
lažno umirujuć. Ostaje kao zaseban cleanup.

**Riješeno:** `UnsavedChangesChoice` (Cancel/Save/Discard) + `IMessageService.AskUnsavedChangesAsync` (zaseban
od `ConfirmAsync`); `MainViewModel.ConfirmDiscardUnsavedAsync()` kao jedini čuvar; gejtani „Novi projekt" i
„Otvori projekt"; zatvaranje preko `AppWindow.Closing` (otkaži → pitaj → programski zatvori), jer se `Closed`
ne može otkazati pa ondje „Odustani" ne postoji.

**Rubni slučaj koji je lako promašiti:** korisnik odabere „Spremi" pa odustane u biraču datoteka. Nastavak je
blokiran — inače bi odustajanje od spremanja tiho značilo odbacivanje.

**Autosave nije dirán** i ostaje zaštita od pada. `MarkCleanExit()` se sada zove samo kroz potvrđeno zatvaranje;
„Odustani" nikad ne dođe do njega, pa sentinel i ponuda oporavka ostaju živi.

#### 6.2 — ISPRAVAK nakon prve isporuke (rupa koju je prvi inventar propustio)

Korisnik je javio: otvori stari projekt → ukloni tehnologiju s dijela → otvori drugi projekt → **nije pitalo**.

**Moj prvi inventar bio je netočan.** Tvrdio sam da se `IsDirty` „uredno održava". Provjerio sam gdje se
`MarkDirty`/`MarkClean` **zovu**, ali ne i dopire li do njih **svaka izmjena**.

Stvarno stanje: `MainViewModel.cs:790` označavao je prljavim samo `Parts.CollectionChanged` (dodavanje/brisanje
dijela). `_job.Reprocessed` (r. 817) samo je osvježavao canvas. Rotacija i nul-točka imale su ručno dodan
`MarkDirty` u `SinglePartPanel`. Dakle prljavost se pratila **po pozivnom mjestu**, a ne po izmjeni — svako novo
mjesto koje uredi dio moralo se sjetiti javiti.

Posljedica: izmjena tehnologije, materijala, debljine, količine, stroja ili isključenih kontura reobradila je
posao, a projekt ostao „čist" i tiho se gubio.

**Ispravak (jedan redak):** `_job.Reprocessed += (_, _) => _session.MarkDirty();`

Provjera semantike prije koda (na traženje korisnika): svi pozivatelji `Reprocess()` su mutacije dokumenta.
Promjena biblioteke tehnologija NE ide tim putem nego kroz zaseban `TechnologyLibraryChanged` (A-8.3.6d), pa
nema lažnog prljanja iz vanjskog konteksta. `LoadDocument` također reobrađuje, ali `NewProject` i
`OpenProjectAsync` zovu `MarkClean()` **nakon** njega. Podjela na „dirty" i „ne-dirty" reobradu nije potrebna.

**Test koji je pao i to je bilo korisno:** prvi pokušaj testa uklanjao je tehnologiju s dijela koji je nema
(`AddDxfPart` po ADR-016 stvara dio bez tehnologije), pa je `ClearTechnology()` bio no-op. Ispravno — ništa se
nije promijenilo. Test je prepravljen da prvo primijeni tehnologiju, a dodan je i suprotni koji zaključava da
uklanjanje nepostojeće tehnologije NE prlja projekt.

### 6.4 `UX` — stanje „ima nespremljenih promjena" nigdje nije vidljivo

Otkriveno pri verifikaciji 6.2. Korisnik je zatvorio aplikaciju i nije dobio upit, pa je posumnjao da je zaštita
pokvarena. Provjerom (rotiraj → zatvori) potvrđeno je da guard radi — projekt je jednostavno bio čist.

Ali to se **nije moglo znati pogledom**. `ProjectSession.IsDirty` postoji, točan je i sada gejta tri destruktivna
puta, a korisnik ga vidi tek kad ga aplikacija pita na izlasku. Do tada ne zna je li mu rad spremljen.

Prijedlog: zvjezdica uz naziv projekta u naslovnoj traci ili statusnoj liniji („ino1.ino *"). U kodu je već
zabilježena namjera — `ProjectSession.IsDirty` nosi komentar *„UI prikaz (npr. „*" u naslovu) dolazi kasnije"*.
Ovo je taj „kasnije".

Mali zahvat, ali uklanja cijelu klasu sumnje: je li se moj rad spremio.

#### 6.4 — RIJEŠENO (oba indikatora)

Inventar prije koda pokazao je da **nijedan od dva prikaza nema na što se vezati**, i da je stvarni nedostatak
samo jedan: `ProjectSession.IsDirty` bilo je nijemo svojstvo. Nema `PropertyChanged`, `ProjectSession` nije
`ObservableObject`, a vrijednost se postavljala na četiri mjesta (`Update`, `MarkDirty`, `StoreToolpath`,
`MarkClean`) bez ikakve obavijesti. Sve ostalo je bilo posljedica toga.

**Seam:** `ProjectSession.DirtyChanged` + privatni `SetDirty(bool)` kroz koji idu sva četiri mjesta.
Emitira se **samo na stvarnom prijelazu** vrijednosti — `Update()` se zove na svaku mutaciju dokumenta, pa bi
bezuvjetna emisija bila šum na svakoj izmjeni. Logika prljavosti nije dirnuta ni jednim slovom; `IsDirty`
ostaje jedini autoritet, a `ProjectViewModel.IsDirty` ostaje mrtav kao i dosad (6.2).

**Projekcija:** `MainViewModel` dobiva `HasUnsavedChanges` (čisto zrcalo sesije, održava se pretplatom) i
`ProjectDisplayName` (ime DATOTEKE, ne `ProjectDocument.Name` koji je najčešće „Bez naziva"), iz kojih su
izvedeni `WindowTitle` i `ProjectStateText`. ViewModel ne odlučuje ništa — samo projicira.

**Odluka koja je promijenila prvotni prijedlog.** Prvotna ideja bila je prikazati
`Projekt otvoren: ino1.ino — nespremljene promjene`, dakle nadopisati indikator na `StatusText`. Inventar je
pokazao da bi to bilo arhitektonski krivo: `StatusText` je ZADNJA PORUKA i prepisuje se na ~12 mjesta
(„Poništeno", „G-kod spremljen: …", „Import neuspješan…"). Lijepljenje bi značilo ili da svaka nova poruka
briše indikator iako projekt i dalje ima nespremljene promjene, ili da svaka promjena prljavosti briše
korisniku zadnju poruku. Zato statusna traka ima **dva odvojena polja**: lijevo poruka, desno stanje projekta.
Ista informacija koju je korisnik tražio, samo u polju koje je za nju odgovorno.

```
Projekt spremljen: ino1.ino                 ino1.ino — nespremljene promjene
```

**Naslov:** `Window.Title` u WinUI 3 nije `DependencyProperty` i ne može se `x:Bind`-ati — postavlja se ručno
iz postojećeg `PropertyChanged` handlera u `MainWindow`. Statusna traka se veže normalno.

**Testovi** (`DirtyIndicatorTests.cs`, dva razreda): emisija na prijelazu, izostanak emisije na ponovljenom
`MarkDirty()`, i — na izričit zahtjev — `MarkDirty → MarkClean → MarkDirty` mora emitirati **tri** puta.
Taj zadnji zaključava da „emitiraj samo pri promjeni" nije slučajno izvedeno kao „emitiraj samo prvi put".
Uz to: Save/Open/New čiste indikator, ime prati putanju spremanja, a promjena prljavosti **ne dira**
`StatusText`.

Napomena za budućnost: zasebna komanda „Spremi kao" ne postoji — nakon prvog spremanja `ProjectViewModel`
zapamti `FilePath` i birač se više ne otvara. Test to bilježi umjesto da glumi ponašanje kojeg nema.

### 6.3 `OPAŽANJE` (neriješeno) — crtkani potez iz nul-točke povremeno nevidljiv

Pri prvom pokušaju s pomaknutom nul-točkom vodeći brzi hod (nula → prvi probod) nije bio vidljiv; nakon
resetiranja na izvornu nulu jest, a pri ponovnom pokušaju s pomaknutom nulom opet jest.

Lanac je u kodu ispravan: `ToolpathGenerator.cs:112-115` gradi prvi `RapidMove` iz `(0,0)`,
`ToolpathTransformService.cs:30` transformira i `From` i `To`. Nakon 7.4 placement je identiteta, pa taj potez
mora počinjati točno na nul-točki.

Nije reproducirano pouzdano — moguće je da je riječ o vidljivosti (kratak potez kroz geometriju) ili o
osvježavanju scene. **Korisnik prati dalje.** Ne dirati dok se ne reproducira.

Neovisno o tome: vodeći brzi hod je jedini potez koji operatera zanima prije starta (odakle baklja kreće), a
danas se crta isto kao svi prijelazi između kontura. Kandidat za vlastiti vizualni tretman.

---

**ZATVORENO 2026-09-14 — nije reproducibilno.**

Drugi dio nalaza (vlastiti vizualni tretman) je u međuvremenu odrađen: `SceneRenderer` ima `FirstRapidColor`
(ljubičasta, ne koristi se drugdje u paleti) i deblji potez (1.8 vs 1.0 px), uz komentar koji imenuje 6.3.

Prvi dio (povremena nevidljivost) **nije se ponovio**. Korisnik, nakon ciljane provjere s nul-točkom daleko
izvan dijela i s nul-točkom na centru: *„ljubičasto se vidi u svim slučajevima"*. Odluka: **ne dirati ništa.**

Iz koda su usput isključena tri uzroka, da se ne traže ponovno ako se ikad vrati:

- **Nije crtkanje** — `CreateDash([6,4], 0)` počinje fazom „uključeno", pa se i vrlo kratak potez iscrta.
- **Nije culling** — rapidi se crtaju bezuvjetno, izvan `QueryVisible` petlje koja gejta geometriju.
- **Nije sloj** — `ViewportLayers.Toolpath` ugasio bi i rez, što bi bilo odmah vidljivo.

Ostaje zabilježeno, ali NEPOTVRĐENO, jedino strukturno opažanje: `RenderScene.Bounds` računa se isključivo iz
kontura, pa `ZoomExtents` ne zna za rapide. Ako se nevidljivost ikad vrati s nul-točkom daleko izvan dijela,
to je prvo mjesto za pogledati — ali danas nema pojave koja bi to opravdala kao popravak.

## 7. Ponovna izmjena tehnologije / ruleseta

### 7.1 `UX` — nakon promjene debljine ZASTARJELA putanja ostaje nacrtana, a checklist si proturječi

Promjena debljine na dijelu s primijenjenom tehnologijom: izvoz G-koda ispravno pocrveni (prije je bio zelen),
dakle domensko pravilo iz 6.1 radi. Ali stanje na ekranu je proturječno:

- zaglavlje kaže **Čelik · 8 mm**
- legenda putanje kaže **ČE-2mm** — putanja je izračunata za STARU tehnologiju
- putanja je i dalje **nacrtana punim intenzitetom**, kao da vrijedi
- checklist: ✗ „Tehnologija nije kompatibilna s klasifikacijom", a **odmah ispod** ✓ „Materijal / debljina / stroj OK"

Dva retka govore o istoj stvari, jedan crveno jedan zeleno. Operater koji gleda samo crtež vidi valjan rez.

Uz to, jedan uzrok proizvodi **četiri** crvena retka (nekompatibilna tehnologija · potrebno ponovno izračunati ·
nema valjanog reza), bez naznake koji je korijenski i što učiniti. Nigdje ne piše „odaberi novu tehnologiju".

**Potvrđeno A/B snimkama (2 mm zeleno → 8 mm crveno), isti dio, ista sesija.** Nakon promjene debljine
PET mjesta u sučelju tvrdi različite stvari istovremeno:

| Mjesto | Stanje na 8 mm |
|---|---|
| Desni panel | 🔴 Nije spremno za G-kod |
| Gumb putanje | „Ponovno stvori putanju" → **„Kreiraj putanju"** — dakle app smatra da putanje NEMA |
| Crtež | putanja i dalje nacrtana, punim intenzitetom |
| Legenda (dolje lijevo) | **„Putanja spremna"** + pravila STARE tehnologije |
| Traka simulacije | `0.0/62.2 s` — vrijeme starog reza; simulacija se i dalje može pokrenuti |

Gumb i statistika se dakle ISPRAVNO ponašaju (blok „Procijenjeno vrijeme / Broj probijanja / Duljina reza"
nestane), ali crtež, legenda i simulacija ostaju na starom stanju. Nije riječ o jednom propuštenom osvježenju
nego o tome da ti potrošači ne slušaju isti signal.

**Dodatno `UX`:** redak „Tehnologija nije kompatibilna s klasifikacijo**r**" je vizualno **odrezan** — panel je
preuzak i tekst se ne prelama. Najvažnija poruka u cijelom bloku je jedina koja se ne može pročitati do kraja.

**Otvorena pitanja (za mini-plan, ne za prolaz):**

1. Treba li zastarjela putanja nestati s crteža, ili ostati prigušena/prekrižena kao trag? (Brisanje je iskrenije,
   ali gubi kontekst „ovo je bilo izračunato za 2 mm".)
2. Treba li checklist razlikovati KORIJEN od posljedica, umjesto da nabraja četiri jednakovrijedna ✗?
3. Formulacija „Materijal / debljina / stroj OK" — što taj redak zapravo provjerava? Danas zvuči kao izravna
   negacija retka iznad.
4. Smije li se simulacija pokrenuti nad putanjom koja je proglašena nevaljanom?

---

**ZATVORENO 2026-09-13 — nalaz je već bio riješen, evidencija je zaostala.**

Inventar je pokazao da su M1, M2 i M4 (ranija sesija) zatvorili sve što je prolaz opisao. Nalaz je u tablici
ipak stajao kao „otvoreno" — to je nalaz sam za sebe o našoj evidenciji, ne o kodu.

| Prolaz (8 mm) | Danas |
|---|---|
| putanja nacrtana punim intenzitetom | `PlacedToolpath` vraća `null` čim `PlacedToolpathState != Ready` (M1) |
| legenda „Putanja spremna" | `HudStage = vm.ToolpathStatusText` → „Putanja zastarjela — tehnologija ne odgovara klasifikaciji" (M2) |
| legenda pravila STARE tehnologije | `PathRuleLegendText.BuildUsage(placedProgram)` nad istim `null` |
| simulacija `0.0/62.2 s`, pokretljiva | `Simulation.SetProgram(placedProgram)` nad istim `null` |
| ✗ „nekompatibilna" + ✓ „Materijal / debljina / stroj OK" | G3 sada glasi „Klasifikacija popunjena (materijal, debljina, stroj)" (M4) |

Crtež, legenda i simulacija čitaju **jednu instancu** `PlacedToolpath`, dohvaćenu jednom u `SinglePartHost`
(izričita invarijanta u komentaru). „Ne slušaju isti signal" iz prolaza više ne stoji — slušaju isti objekt.
Odrezani tekst je također riješen: checklist redak je iz horizontalnog `StackPanela` (koji djetetu daje
neograničenu širinu, pa se `TextWrapping` nikad ne aktivira) prebačen u `Grid` `Auto`+`*`.

Odgovori na četiri pitanja gore: **1.** nestaje; **3.** riješeno tekstom, logika nedirnuta; **4.** ne može,
program je `null`; **2.** nije riješeno — jedan uzrok i dalje pali G2, G5 i G6 kao tri jednakovrijedna ✗.

**Odluke korisnika (2026-09-13):**

> Stari nalaz 7.1 nije više reproduktivan u opisanom obliku. Runtime smoke potvrđuje da se nevaljana/zastarjela
> putanja ne prikazuje i da se simulacija ne može pokrenuti. Status „Nespremljene promjene" u testiranom
> scenariju bio je očekivan zbog nespremljene izmjene, a ne dokaz greške 7.1.

I: **ne otvara se novi zadatak oko G2–G6** (pitanje #2) dok ne postoji konkretna korisnička pritužba ili
reproduciran problem.

### 7.2 `UX` — „Ukloni tehnologiju" je konzistentan (dokaz da je 7.1 propuštena žica), ali vodi u slijepu ulicu

Klik na „Ukloni tehnologiju" nakon promjene na 8 mm: crtež očišćen, legenda kaže **„Nema putanje"**, panel crven.
**Sve se slaže.** To je važan protuprimjer 7.1 — mehanizam za usklađeno gašenje prikaza POSTOJI i radi; kod
promjene klasifikacije jednostavno nije spojen. Dakle 7.1 nije arhitektonsko ograničenje nego propuštena žica.

Ali stanje u koje se time dolazi je **slijepa ulica**:

- „Primijeni profil" je **zasivljen** — jer za Čelik 8 mm nema nijedne tehnologije. Pravilo 1 iz 6.1 dakle
  već radi.
- **Nigdje ne piše zašto** je zasivljen. Nema teksta „nema tehnologije za Čelik · 8 mm".
- Iz Single moda se iz toga NE MOŽE izaći, jer debljina ovdje nije uređiva (nalaz 6.1). Jedini izlaz je
  natrag u Properties.

Ovo je najjači argument za 6.1: bez uređive klasifikacije u Single modu, Single mod ima stanje iz kojeg nema
izlaza unutar samog moda.

Isti obrazac kao kod „Spremi" u biblioteci tehnologija prije nalaza 3.1: zasivljen gumb bez objašnjenja je samo
drugi način da korisnik ne zna što se dogodilo. Rješenje je već dogovoreno tamo — razlog blokade stoji uz gumb.

Napomena: ovo je ISTI propust koji je 6.1 predvidio za Properties — pravilo se izvršava, ali se ne objašnjava.

---

**ZATVORENO 2026-09-13 — runtime potvrđeno.**

Oba kraka nalaza su pokrivena, svaki iz drugog smjera:

- **Objašnjenje uz zasivljeni gumb:** `SinglePartViewModel.ApplyProfileBlockedReason` (komentar izrijekom
  imenuje 7.2), vezan u `SinglePartPanelView.xaml` s `TextWrapping`, vidljiv kad `NoTechnology`, osvježavan u
  `RecomputeReadiness`. Izmjereno na ekranu: Čelik · 9 mm → „Primijeni profil" zasivljen, **odmah ispod**
  „Nema tehnologije za Čelik · 9 mm — dodaj je u Biblioteci tehnologija."
- **Slijepa ulica:** riješena nalazom **6.1** (zatvoren u istoj sesiji) — materijal i debljina su uređivi
  unutar Single Parta, pa se iz stanja izlazi bez povratka u Properties. Vidljivo na istoj snimci.

Obrazloženje korisnika za evidenciju:

> Stari nalaz „zasivljeni gumb bez objašnjenja / slijepa ulica u Single Partu" više nije reproducibilan.
> `ApplyProfileBlockedReason` daje konkretan razlog neposredno uz zasivljeni gumb, a 6.1 je omogućio
> uređivanje materijala i debljine unutar Single Parta. Runtime smoke potvrđuje oba kraka.

### 7.3 `BUG` — Job sloj i dalje smatra nekompatibilnu putanju važećom (otkriveno pri verifikaciji C1)

Nakon što je C1 zatvorio Single Part stranu, ručna provjera je pokazala da **isti razred greške postoji u Job
sloju**. Dio na 8 mm, tehnologija primijenjena na 2 mm:

| Mjesto | Tvrdi |
|---|---|
| Single Part | „Nema putanje" — ispravno (M1 + C1) |
| Job canvas | crta putanju za 2 mm + legendu „ČE-2mm" |
| Faza dijela | **„Spremno za rez"** |
| Birač tehnologije | „Odaberi tehnologiju…" (prazno), iako dio NOSI snimku |

Potvrđeno u kodu — dva mjesta ne pitaju `TechnologyCompatibility.IsCompatible`, koji već postoji u Coreu i
koriste ga `ReadyForGCodeEvaluator` (G2) i `PlacedToolpathState` (M1):

- `MainViewModel.cs:795` — `LastToolpath = result.Toolpaths.Count > 0 ? result.Toolpaths[0].Program : null;`
- `PartStageResolver.cs:33` — `return result.HasToolpath ? PartStage.ToolpathReady : PartStage.AwaitingToolpath;`

**Zašto je ozbiljnije od 7.1:** `PartStage` nije prikaz nego DOMENSKA izjava o fazi dijela — ide u badge u
stablu, u galeriju i u Properties. Aplikacija dakle na više mjesta tvrdi „Spremno za rez" dok istovremeno
`ReadyForGCode` blokira izvoz.

**Priznanje pogreške u pristupu (moje):** M1 sam napravio kao gate *u `SinglePartViewModel`*, a trebao je biti
mišljen kao pravilo domene — „nekompatibilna snimka znači da putanja ne vrijedi, svugdje". Time sam zakrpao
jedno mjesto i propustio dva, umjesto da postavim pitanje na razini domene.

**Podjela:**

- **7.3a** `PartStageResolver` — nekompatibilna snimka ne smije dati `ToolpathReady`. Domenski popravak,
  ispravlja badge/galeriju/Properties odjednom.
- **7.3b** `MainViewModel.LastToolpath` — isti gate kao `PlacedToolpath`; Job prestaje crtati nevažeću putanju
  i njezinu legendu.
- **7.3c** `PARKIRANO` — birač tehnologije neka prikaže primijenjenu snimku uz oznaku da ne odgovara
  (npr. „Čelik-2mm — nije kompatibilno s 8 mm") umjesto praznog „Odaberi tehnologiju…". Zasebna UX odluka;
  dodiruje `AvailableTechnologies`, mjesto već jedne regresije (A-8.3.6e), pa se NE miješa s domenskim
  popravkom.

**Napomena o `PipelineVersion`:** ne mijenja se automatski. Ako inventar potvrdi da se mijenja samo valjanost i
izvedeno stanje, a ne generirani toolpath/G-kod — ostaje 9.

### 7.4 `OTVORENO` — što nul-točka u Single Partu uopće znači (otkriveno pri verifikaciji 7.3)

**Mjerenje (tri izvoza istog dijela, mijenjana samo nul-točka):**

```
nul-točka        X raspon              Y raspon            početak reza
izvorna       3.415 .. 66.17      25.377 .. 66.209      X32.827 Y30.087
centar        3.413 .. 66.17      25.378 .. 66.209      X32.828 Y30.087
gornji desni  3.414 .. 66.17      25.377 .. 66.209      X48.203 Y34.792
```

Okvir programa je **identičan** u sva tri. Promijenili su se redoslijed rezanja i mjesto proboda, ali ne i
koordinatni sustav izlaza.

**Objašnjenje (potvrđeno kodom + mjerenjem):** geometrija ovog DXF-a sjedi daleko od ishodišta (~529, 1961 —
karakteristika crteža, ne bug). `PartProcessor` je translatira za −`OriginOffset`, pa konture dođu blizu nule.
Zatim Single Part **ponovno pozicionira** dio na virtualni radni okvir po `bounds + margina` i time poništi
razliku. Nul-točka utječe na udaljenosti → mijenja redoslijed i lead, ali nula programa ostaje kut okvira.

**Ovo NIJE odmah bug — nedostaje odluka što kontrola treba značiti:**

- **(a) nula programa** — G-kod počinje od nje, koordinate se pomiču. Tada je ovo bug u Single Part izvozu.
- **(b) pivot rotacije i referenca prikaza** — nula programa je uvijek kut radnog okvira. Tada nije bug, ali
  kontrola obmanjuje: mijenja rez na način koji operater ne može predvidjeti.

Iz ADR-021 i ADR-035 (2·C-3b1d) ne da se pouzdano iščitati koja je bila namjera; oba se čitanja daju obraniti
iz komentara u kodu.

**Provjera koja razdvaja slučajeve (nije izvedena):** izvoz istog dijela iz **Job trake** prije i poslije pomaka
nul-točke. Job ne radi placement na virtualni okvir; ako se ondje koordinate pomaknu, nula radi i problem je
lokaliziran na Single Part izvoz.

**Napomena uz C1:** promjena nul-točke sada automatski preračuna putanju bez klika na „Kreiraj putanju" —
otisak dijela uključuje `OriginOffset`, pa cache promaši i C1 preuzme svjež rezultat. To je očekivano ponašanje,
ne nuspojava.

### 7.5 `BUG` (kandidat) — „Spremno za rez" na dijelu čije se rupe fizički ne mogu izrezati

Zapaženo na DXFPAR0104 (Čelik 5 mm, kerf 5.0 mm). Manufacturing Findings javlja:

```
Rupa #5 (okvir 2.0×2.0 mm) uža je od kerfa 5.0 mm — offset nestaje i detalj se NEĆE izrezati.
Rupa #6, #7, #8 — isto.
Lead izostavljen na konturi #2 (okvir 31.86×9.74 mm): otpad preuzak za lead — plamen probija NA REZU,
moguća oštećenja ruba.
```

Istovremeno **Faza: Spremno za rez**, `ReadyForGCode` zeleno, izvoz dopušten.

Nalazi su ispravno **detektirani i ispisani** — sustav zna. Ali ne utječu ni na fazu ni na gate izvoza, pa
program izlazi na stroj s geometrijom koja fizički neće nastati. Rezultat neće odgovarati DXF-u, a operater to
saznaje tek s izrezanog komada.

Isti obrazac kao 7.1/7.3 („sustav zna, UI ne objašnjava"), ali stupanj više: ovdje sustav zna i **eksplicitno
napiše**, a odluka o spremnosti to ignorira.

**Pitanja za inventar (nije riješeno):** je li `ManufacturingFinding` težine Warning ili Error? Ulazi li uopće
u `ReadyForGCodeEvaluator`? Treba li „detalj se neće izrezati" blokirati izvoz, ili tražiti izričitu potvrdu?
Odgovor nije očit — operater ponekad svjesno reže komad znajući da sitni detalji otpadaju.

Zaseban nalaz, NE veže se uz 7.4.

---

#### 7.5 — RIJEŠENO (promjena odluke, ne popravak buga)

**Inventar je pokazao zašto nalazi nisu utjecali:** `SinglePartReadinessInput` ih nije imao, a G1 broji samo
`Validation.Issues` težine `Error` — svi `ManufacturingFinding` su `Warning`. To NIJE bio propust nego zapisana
odluka (ADR-007: *„RC1: Warning — operater odlučuje, putanja se ne blokira"*).

**Odluka korisnika (B):** ne tvrda zabrana nego **izričita potvrda**. Obrazloženje: *„Znam da će ova rupa 2×2
nestati zbog kerfa i svejedno želim izrezati komad"* — CAM ne smije odlučivati umjesto operatera. Ali UI više ne
smije reći „Spremno za rez" dok G-kod radi nešto drugo od DXF-a.

**Razdvajanje klasa nalaza** (zaključano):

| Kod | U gejt? |
|---|---|
| `KERF_REMOVES_CONTOUR` — detalj se ne izreže | **DA** |
| `KERF_SPLITS_CONTOUR` — ostaje most materijala | **DA** |
| lead nalazi — probod na rezu | **NE** (geometrija ispravna, samo rizik kvalitete) |

`Severity` NIJE mijenjan iz Warning u Error — gejt je zasebna odluka nad KLASOM nalaza, da se RC1 model
dijagnostike ne pomiješa s poslovnom odlukom o izvozu.

**Riješeno:** `FindingClassification` (Core, po stabilnom KODU ne po tekstu) · `Part.DeviationAcknowledgedFingerprint` ·
**G7** u `ReadyForGCodeEvaluator` · gumb „Potvrđujem odstupanje" čija vidljivost dolazi iz evaluatora, ne iz broja
nalaza. Job izvoz nasljeđuje isti gate preko `ReadyForGCode`.

**Zašto potvrda nije boolean:** spremljena je kao otisak CAM-ulaza. Promjena tehnologije, kerfa, debljine,
geometrije ili izuzimanja iz reza mijenja `PartProcessingFingerprint` → potvrda prestaje vrijediti **sama od
sebe**, bez ijedne dodatne grane. Otisak kaže ŠTO će CAM napraviti; potvrda kaže da je operater TAJ rezultat
vidio i prihvatio. Potvrda NIJE dio otiska — inače bi mijenjala ono što potvrđuje.

Potvrda ide na DIO, ne na komad: isti CAM ulaz daje isti rezultat za svih N komada.

`PipelineVersion` ostaje 10 — mijenja se odluka o spremnosti, ne generirani toolpath.

**Dva postojeća testa promijenjena, ne obrisana:** `Ready_SviGateoviDrze_SpremnoZaGcode` i
`KreirajPutanju_SviGateovi_ReadyTrue` — `Gates.Count` 6 → 7 (dodan G7), uz komentar zašto.

**Regresija koju je 7.5 sam uveo, popravljena prije commita:** gumb akcije putanje bio je vezan na
`ReadyForGCode`. Dok je G7 bio jedini gate koji nikad ne pada na inače spremnom dijelu, to je slučajno radilo;
otkad G7 može pasti, UI je pisao „Kreiraj putanju" iako je putanja postojala i bila aktualna. Vezano na
`HasToolpath`. Ista greška kao u 7.1 — dvije različite tvrdnje spojene u jedno svojstvo:

| Svojstvo | Tvrdnja |
|---|---|
| `HasToolpath` / `PlacedToolpathState` | postoji li putanja i kakvo joj je stanje |
| `ReadyForGCode` | smije li se rezultat izvesti |

**Dopuna (2026-09-09): potvrda je postala POVRATNA.** Bila je jednosmjerna — klik greškom nije se dao ispraviti,
jer promjena pa vraćanje na staro vrati isti otisak i potvrda opet vrijedi. Dodan
`RevokeDeviationAcknowledgementCommand`; persist seam `Action<string>` → `Action<string?>`, gdje `null` znači
poništi (polje je ionako nullable, pa nema drugog callbacka za isto svojstvo). Poništenje NE traži dodatnu
potvrdu — vodi u sigurnije stanje (G7 opet blokira izvoz).

Postavljanje i poništavanje idu kroz JEDAN privatni `SetAcknowledgement(string?)`, pa je strukturno nemoguće
poništiti a ne proći readiness put.

**Greška uhvaćena u smokeu:** `NeedsDeviationAcknowledgement` i `HasAcknowledgedDeviation` dodani su kao
računata svojstva BEZ notifikacije. `Gates` je `ObservableProperty` pa se checklist osvježavao, a gumbi ostajali
na staroj vrijednosti — korisnik je vidio „Poništi potvrdu" uz checklist koji traži potvrdu. Prekršeno je
pravilo iz ARCHITECTURE.md (izvedeno stanje mora javiti promjenu). Popravljeno; dodan test da se ta dva gumba
nikad ne vide istovremeno i da je uvijek vidljiv točno jedan.

**Odluka o remove → reapply iste tehnologije:** potvrda se NE poništava. Otisak se vrati na identičnu vrijednost,
dakle iste rupe, isti kerf, isti nalazi — nema što ponovno pregledati. Fingerprint je autoritet; poseban reset
u `RemoveTechnology` se namjerno NE dodaje. Primjena DRUGE tehnologije daje drugi otisak i pita ponovno.

## 8. Reapply / stale upozorenja

**ČISTO** — bez primjedbi.

## 9. Toolpath

### 9.1 `UX` + vjerojatno nedostaje funkcija — stil vanjskog kuta nikad nije bio odluka

Putanja na oštrom vanjskom kutu **zaobljava** umjesto da ide u šiljak. Korisnik pita „kad smo ovo odlučili" —
odgovor: nismo. Kroz cijeli razvoj odlučivali smo o kerfu, leadovima, redoslijedu reza, path rules i pauzama;
stil spoja u kutu nije bio ni na jednom popisu. Dakle na rez utječe **neodlučeni default**.

Otvorena pitanja (NE rješavati u prolazu):

- Je li zaobljenje posljedica join stila u kerf offsetu, ili namjerno?
- Treba li to biti izbor kao u Lanteku (šiljak / zaobljeno / petlja)?
- Ako je izbor — je li svojstvo **stroja** (dinamika, ubrzanje) ili **tehnologije** (materijal, debljina, kvaliteta reza)?
  Korisnikova pretpostavka: svojstvo stroja.
- Mijenja G-kod → traži ADR + `PipelineVersion` bump.

**Smjer koji je korisnik naznačio (nije zaključano):** postavka s odabirom stila kuta, i to **odvojeno za
unutarnje i za vanjske rezove**. Dakle nije jedan globalni prekidač nego najmanje dva izbora.

Otvoreno za odluku: gdje postavka živi (stroj vs. tehnologija), koji su ponuđeni stilovi, i vrijedi li podjela
„unutarnje/vanjsko" ili se veže na `ContourKind` (Rupa / Vanjska / Otvorena) koji već postoji u modelu.



### 9.2 `UX` — prikaz putanje: nedostaje stvarna širina reza

Putanja se crta kao **tanka linija**, pa se ne vidi koliko materijala rez zapravo odnosi. Traži se **dodatni način
prikaza** (ne zamjena): putanja iscrtana u **stvarnoj debljini kerfa**, tako da se odmah vidi ostaje li dovoljno
materijala između bliskih kontura.

Napomena: postoji `ViewportLayers` mehanizam za uključivanje/isključivanje slojeva, pa je ovo vjerojatno još jedan
način prikaza unutar njega, a ne novi panel. Ne provjeravano u prolazu.

---

**RIJEŠENO 2026-09-13.** Odluka korisnika: kao u SheetCAM-u — **toggle**, isključeno = današnji prikaz (tanka
linija sa strelicama), uključeno = **sve što reže u stvarnoj širini kerfa**.

**Ključni nalaz inventara:** putanja koju već crtamo **JEST kerf-kompenzirana središnjica**
(`KerfOffsetService`: Outer +kerf/2 van, Hole −kerf/2 unutra). „Puna širina" je zato doslovno **isti potez
druge debljine** — nula nove geometrije, nula dodira u `Inostvor.Cam`. Kerf je i bio dostupan rendereru:
`Draw` prima `ToolpathProgram`, a on nosi `Technology`.

**Drugi nalaz inventara:** `ViewportLayers` postoji od ADR-023, ali ga **ništa ne pogoni** — `CanvasView`
nikad ne postavlja `_renderer.Layers`, Display Options (Faza C) nisu napravljene. Namjerno NIJE popravljeno
usput; kerf je zasebna property, ne novi bit u nepogonjenom mehanizmu.

Izvedba: `SceneRenderer.ShowKerfWidth` + `_kerfBand` potez, `StrokeWidth = KerfWidth × camera.Scale` (jedina
širina u projektu koja je u svjetskim, a ne ekranskim jedinicama — zato se mijenja sa zoomom). Round cap/join
jer je mlaz okrugao; oštar spoj bi lagao o materijalu u kutu. Crta se ISPOD linije i halo-a pravila.

**Zašto je gumb u `CanvasView`, a ne u alatnoj traci:** `CanvasView` je dijeljeni seam (ADR-035 Inc 2·B),
instanciran dvaput u `MainWindow.xaml` (Job i Single Part), pa se isti gumb pojavljuje u oba moda bez
dupliciranja — i alatna traka (10.7) ostaje netaknuta.

**Stanje je `static`**, i to je bila korisnikova primjedba, ne detalj izvedbe: *„što ako operater odluči
vidjeti širinu u Single Part modu? Morao bi izaći pa se vratiti."* Lokalno polje po instanci značilo bi da
uključen kerf nestane pri prelasku iz Joba u Single Part. Ne persistira se između pokretanja — nije traženo.

**Ispravak nađen u smokeu (isti nalaz, ista sesija):** prva izvedba je statik čitala **samo u konstruktoru** i
kerf i dalje nije prelazio među modovima. Uzrok: obje `CanvasView` instance nastaju ODJEDNOM pri pokretanju
(u `MainWindow.xaml` su obje u stablu, mod mijenja samo `Visibility`), pa prelazak ništa ne konstruira i druga
instanca zauvijek ostaje na vrijednosti zatečenoj pri startu. Zajedničko stanje je postojalo, ali ga nitko
nije javio. Riješeno statičkim eventom `KerfWidthChanged` (odjava u `Unloaded` — statički event drži
referencu). **Šesti put u ovoj sesiji da je uzrok izostala notifikacija, a ne pogrešna logika.**

Obuhvat pojasa: rez, overcut, lead-in i lead-out (sve što reže). Rapidi ne. Otvorene konture nemaju
kompenzaciju (režu se po središnjici, odluka V1), pa je ondje pojas centriran na samu geometriju.

**Otvoreno opažanje:** središnjica je zadržana u pojasu s obrazloženjem „da se vidi točna pozicija baklje",
ali je crvena na crvenoj i praktički se ne razaznaje. Obrazloženje dakle nije ispunjeno. Popravak bi bio
posvijetliti središnjicu dok je kerf uključen — nije napravljeno, korisnik je prikaz prihvatio kakav jest.

### 9.3 `FRICTION` — strelice smjera reza su premale

Smjer reza se očitava iz malih bijelih trokutića; korisnik traži da budu **mrvicu veće**. Sitno, čisto vizualno.

**RIJEŠENO 2026-09-13.** `SceneRenderer.DrawDirectionArrow`: `const float size` 8 → **10**. Korisnik nakon
gledanja: „odlično je, taman".

Dvije stvari koje je inventar utvrdio, a nisu bile očite:

- Veličina je u **ekranskim pikselima** (crta se nakon `WorldToScreen`), pa ne ovisi o zoomu — zato je
  strelica djelovala jednako sitno na svakom mjerilu.
- U `DrawMarkers` postoji **vezani prag**: strelica se crta samo ako je segment ≥ 22 px na ekranu. Ta dva
  broja su povezana, iako to u kodu nigdje ne piše. Prag je **namjerno ostavljen nepromijenjen** — odluka je
  bila napraviti jedan korak pa pogledati, a ne mijenjati oba istovremeno.

Nijedan test ne dira veličinu strelice ni prag, pa promjena ništa ne ruši — ali je ni ništa ne čuva. Dokaz je
isključivo vizualni.

## 10. G-code

### 10.1 `UX` — gumb „G-kod" ne govori što izvozi

Korisnik, doslovno: *„što sad radi naredba g-kod? Nudi mi snimanje 'program' file."* Klik otvara dijalog za
spremanje, ali ne postoji naznaka **opsega**: je li to cijeli posao, odabrana pozicija, ili nešto treće.
Naziv vrste datoteke („program") ne pomaže.

Test „što se upravo dogodilo i zašto" — pao: ni korisnik ni asistent ne mogu odgovoriti bez otvaranja koda.

Za razmisliti (ne rješavati u prolazu):

- Prikazati opseg PRIJE spremanja (npr. „G-kod za: cijeli posao · 3 pozicije · 15 sekvenci").
- Gejtati gumb kad nema valjane putanje, s razlogom — isti obrazac kao „Primijeni" u A-8.3.6a.
- Smisleniji naziv i ekstenzija u dijalogu, umjesto generičkog „program".
- Provjeriti odnos prema izvozu iz Single Part moda — postoje li dva puta do G-koda i rade li isto.

### 10.2 `BUG` (kandidat) — Undo / Redo ne rade

Gumbi za poništi/ponovi u traci postoje, ali korisnik ne vidi da išta rade.

**Sumnja (NEPROVJERENO):** `UndoRedoService` postoji i ima testove (`UndoRedoServiceTests`,
`CompositeCommandTests`), pa je moguć isti obrazac koji je u ovom ciklusu već tri puta nađen — Core logika
napisana i testirana, ali nikad spojena na UI. Druga mogućnost: spojena je, ali nijedna radnja u aplikaciji
se ne registrira kao poništiva.

Razlika je bitna za popravak, ali se **ne provjerava u prolazu**.

#### 10.2a — RIJEŠENO (jezgra Undo/Redo)

**Inventar je razriješio sumnju: prva mogućnost, i to u najčišćem obliku.** `UndoRedoService` je potpun i
ispravan (LinkedList s kapacitetom, redo se čisti na Execute, iznimka u Execute ne kvari povijest), ali
`IUndoService.Execute` **nije bio pozvan nigdje u produkcijskom kodu**, a u cijelom repou nije postojala
nijedna konkretna `IUndoableCommand` osim `CompositeCommand` (spremnik) i `TestCommand` (u testovima).
Dakle nije „nije spojeno" — nije bilo što spojiti. Gumbi su točno prikazivali istinu: `CanUndo` je uvijek
bio `false` jer na stog nikad ništa nije došlo.

Uzrok je arhitektonski, ne propust: Undo je iz RC1 (`PublicAPI.Shipped`), a model je poslije prešao na
`record` + zamjenu dokumenta (ADR-013). Mutacija je od tada `_part with { … }` → `_onEdit` → `Reprocess()`,
pa naredbe nikad nisu ni napisane.

**Odabrana granica — snapshot dokumenta, ne naredba po mutaciji.** Mutacijska površina ima ~18 ulaznih
točaka; naredba po svakoj značila bi da se svaka BUDUĆA mutacija mora „sjetiti" napisati svoju — ista greška
koja nas je ugrizla u 6.2 (`MarkDirty` po pozivnom mjestu), samo osamnaest puta. Sve dokumentarne mutacije
ionako završe u dokumentu preko `ToDocument()`, pa je to jedan seam.

Zaključane odluke:

- **izvan povijesti:** generiranje toolpatha, Layer-2 cache, izvedene statistike — izvedeni rezultati
- **potvrda odstupanja (7.5)** nema svoj korak, ali **putuje s dokumentom**. Isprva je odlučeno da bude
  izuzeta; pokazalo se da se to sa snapshotom ne može izvesti bez special-casea, i da je nošenje
  **ispravnije**: potvrda je fingerprint stanja, pa Undo na stanje A vraća potvrdu koju je operater doista
  dao za A. Suprotan smjer (potvrda iz C u A) bio bi nesiguran i snapshot ga sam sprječava.
- `IsDirty` i rotacija ostaju za 10.2b/c

**Tri stvari koje su se pokazale tek u izvedbi ili smokeu:**

1. **Prvi `Execute` mora biti no-op.** Snapshot se hvata na `Reprocessed`, dakle NAKON mutacije, ali
   `UndoRedoService.Execute(cmd)` po ugovoru zove `cmd.Execute()`. Bez zastavice `alreadyApplied` svaka bi
   izmjena okinula suvišan `LoadDocument`. `Push()` u `IUndoService` nije opcija — zamrznuti ugovor.
2. **Uvoz je bio DVA koraka.** `AddDxfPart` + `ClassifyImportedParts` = dva reprocesa. Jedna gesta mora biti
   jedan korak → `UndoCoordinator.Transaction`.
3. **Čišćenje izvedenog prikaza išlo je NAKON `LoadDocument`**, koji scenu upravo napuni preko
   `Reprocessed → ShowSelectedPart`. Undo je brisao crtež.

**Ispravak vlastite procjene opsega.** Preporučio sam da se vraćanje selekcije izostavi iz 10.2a i nazvao je
„UI kontekstom". Bilo je pogrešno: `PropertiesPanelViewModel` se osvježava samo na `_selection.Changed`, a
nakon restorea `_selection.Current` drži mrtav `Part` record — pa Undo promjene debljine/materijala izgleda
kao da ne radi, iako je dokument uredno vraćen. Bez toga je Undo nevidljiv za **cijelu skupinu A**.
Brisanje dijela je radilo jer mijenja strukturu stabla, što je vidljivo samo po sebi.

**Pouka za rad, ne za kod:** obje regresije prošle su build i 967 testova. Testirao sam sloj na kojem sam
radio (koordinator, sa zamijenjenim `apply`), a ne sloj na kojem korisnik gleda. Zato su dodani testovi kroz
cijeli `MainViewModel`. I dvaput sam zaključio iz koda umjesto iz pokrenute aplikacije — isto na što sam
upozoren kod 7.4.

Usput zatvorena latentna greška: `IUndoService.Clear()` nije se zvao nigdje, pa bi Undo nakon otvaranja
drugog projekta vraćao poteze iz prethodnog.

#### 10.2b — RIJEŠENO (spremljena točka → `IsDirty`)

Model: `IsDirty = HistoryDirty || OutOfHistoryDirty`.

- **`HistoryDirty`** — koordinator vodi `position` (redni broj koraka) i `int? savePoint`. Čisto samo kad se
  poklope. Nova izmjena nakon Undo-a odsijeca granu; ako je spremljena točka bila na njoj, `savePoint = null`
  i projekt ostaje prljav do sljedećeg spremanja.
- **`OutOfHistoryDirty`** — ljepljiva zastavica `ProjectSession.HasChangesOutsideHistory`, koju postavljaju
  rotacija (ADR-035 P2), potvrda odstupanja (7.5) i `StoreToolpath`. Briše je samo `MarkClean()`.

Preduvjet je bio da `Undo`/`Redo` idu kroz koordinator; prije su iz `MainViewModel` išli izravno na servis,
pa je koordinator vidio guranje, ali ne i kretanje po povijesti.

**Rasprava o kapacitetu — vrijedna zabilježbe.** Tvrdio sam da prekoračenje kapaciteta (100) ne može dati
lažno „čisto", i to bez dokaza. Korisnik je s pravom tražio zaštitni `oldestPosition`. Provjerom se pokazalo
da je izvorna tvrdnja točna, ali iz razloga koji nijedan od nas nije bio izgovorio: izbacivanje najstarije
naredbe oduzima mogućnost dolaska do stanja **prije** nje, ne **poslije** nje, pa `position` nikad ne padne
ispod dosega stvarne povijesti. Predloženo pravilo `savePoint >= oldestPosition` bilo je pomaknuto za jedan i
davalo bi lažno „prljavo". Zaključak: bez paralelnog brojača, ali **s dva testa** (`capacity: 5`) koji dokaz
pretvaraju u izvršivu tvrdnju. Pouka nije o modelu nego o postupku — tvrdnja bez provjere je pogreška i kad
je točna.

**Svjesna iznimka:** „Kreiraj putanju" prlja projekt, ali Layer-2 cache nije dio `ProjectDocument` i nema
korak u povijesti. Je li izvedeni cache uopće „nespremljeni rad" — otvoreno pitanje.

#### 10.2c — RIJEŠENO (rotacija u povijesti + prečaci)

**Seam.** Rotacija namjerno ne prolazi kroz `Reprocess()` (ADR-035 P2 — inače bi svaki klik srušio
`SinglePartViewModel` i s njim efemerno „putanja napravljena"), pa je koordinator nije vidio.
`SinglePartPanel` ne smije dobiti referencu na koordinator (`capture`/`apply` su metode `MainViewModela`,
nastala bi kružna ovisnost), ali obje strane imaju `JobViewModel` — odatle
`JobViewModel.EditedWithoutReprocess`. Koordinator ga vodi kroz **isti** `OnReprocessed()`, pa nasljeđuje
guardove `_restoring` i `_batching` i ne može stvoriti korak tijekom restorea.

**Granularnost:** jedan korisnički potez = jedan korak, bez grupiranja po vremenu. Grupiranje bi tražilo
timer i heuristiku; ako se pokaže naporno, to je zaseban UX inkrement.
`PartItemViewModel.SetRotation` vraća `bool` — „Reset rotacije" na dijelu koji je već na 0° ne stvara
prazan korak.

**Ctrl+Z / Ctrl+Y.** Prečaci su bili **obećani u tooltipu, a nisu postojali** — u cijeloj aplikaciji nije
bilo nijednog akceleratora. Uz to je alatna traka skrivena u Single Part modeu, a rotacija se mijenja
isključivo ondje, pa Undo rotacije ne bi imao čime biti pozvan. Riješeno kroz postojeći `OnRootKeyDown`
(ne `KeyboardAccelerator` — WinUI bi crtao KeyTipove preko canvasa), uz preskok kad je fokus u `TextBox`
ili `NumberBox`: ondje Ctrl+Z mora poništiti tekst, ne dokument.

**Posljedica za 10.2b:** rotacija se vratila na obični `MarkDirty()`. Ljepljiva zastavica
`HasChangesOutsideHistory` od sada pokriva samo potvrdu odstupanja i `StoreToolpath`.

**Zaključano testom** (uz ostalo): obavijest okinuta *tijekom* restorea ne stvara korak; Undo rotacije ne
mijenja `Technology`, `TechnologyProvenance`, `Material` ni `ThicknessMm` — rotacija je orijentacija
pripreme, ne CAM ulaz.

Dva testa su u prvom prolazu pala, i **krivi su bili testovi**: `AddDxfPart` sam po sebi stvara korak, a
`DrainDepth()` broji sve korake — `MarkSavePoint()` ne briše povijest, samo je označi. Ispravljeno tako da
`Reset()` dođe nakon uvoza, pa testovi doista mjere samo rotaciju.

**Ostaje poznato, ne dira se:** `SinglePartPanel` se rebuilda **dvaput** po jednom restoreu (sluša i
`Reprocessed` i `selection.Changed`, a `ApplyDocumentCore` okine oba). Oba prolaza su cache-hit. Postoji od
ranije; 10.2c ga je samo učinio uočljivijim. Zaseban nalaz — Undo se ne koristi kao povod za čišćenje
nevezanog lifecyclea.

#### Nalaz iz smokea 10.2 — Properties je držao mrtvi čvor

Dva odvojena uzroka, oba nađena tek u pokrenutoj aplikaciji:

1. `RefreshFromSelection` je imao goli `if (node is not null)`, koji je spajao dva slučaja: „odabir postoji u
   stablu, ali nema Part payload" (klik na sekciju — čvor mora ostati) i „čvor više nije u stablu" (drugi
   projekt, Undo koji je uklonio dio — čvor je mrtav). Guard je pokrivao prvi, a gutao drugi, pa je panel
   nudio uređivanje dijela iz **prethodnog projekta** nad praznim canvasom.
2. Kad je dio obrisan, `MainViewModel` i `JobExplorerProvider` oba slušaju `Parts.CollectionChanged`, a
   MainViewModel je pretplaćen prvi — njegov `SelectItem(null)` odradi **prije** nego `SyncParts` makne čvor.
   Rješenje ne smije ovisiti o redoslijedu, pa stablo sada samo javlja gubitak čvora
   (`Children.CollectionChanged → DropSelectedNodeIfDead`).

**Obrazac koji se u ovom krugu ponovio tri puta: redoslijed, ne logika.** Čišćenje scene nakon što ju je
`LoadDocument` već nacrtao; guard koji je gutao dva slučaja; pretplate na istu kolekciju. Kandidat za pravilo
u `ARCHITECTURE.md`: izvedeno stanje ne smije ovisiti o tome koji se pretplatnik prvi javio.

I treći put zaredom testirao sam sloj na kojem radim umjesto onog koji korisnik gleda — `ISelectionService`
umjesto `PropertiesPanelViewModel`. Novi testovi idu kroz panel.

#### 10.7 — DJELOMIČNO (alatna traka)

Riješeno: razlog blokiranog G-koda preseljen je iz niza gumba u zaseban desni stupac (`*` gumbi / `Auto`
razlog), pa se gumbi više **ne pomiču** kad se razlog pojavi ili nestane. Uz gumb ostaje znak upozorenja s
`Opacity` 0/1 (ne `Visibility`), da se širina ne mijenja. Na uskom prozoru gumbi se više ne režu — traka
vodoravno skrola.

**Otvoreno:** izgled same klizne trake. Nekoliko pokušaja bojanja preko theme-resource ključeva prošlo je
loše (postavljanje tracka na `Transparent` ugasilo je crtu; diranje `ScrollBarSize` razbilo mjere), a
trenutno stanje — narančasta traka koja prekriva dio natpisa na gumbima — prihvaćeno je kao **privremeno**.

**Odluka korisnika:** nijedna komanda ni gumb u traci nisu zacementirani; alatna traka se rješava **na kraju**,
kao cjelina (sastav, grupiranje, ikonografija, ponašanje na uskom prozoru). Dotad se u nju ulaže minimalno —
samo koliko treba da ništa ne bude nedostupno i da se ništa ne pomiče. `ScrollViewer` je izabran umjesto
`CommandBar` overflowa svjesno: kod CAM-a je predvidljiv položaj kontrole važniji od Windows-standardnog
seljenja u „…" izbornik. Ta preferencija vrijedi i za buduće rješenje.

Uz to: korisnik navodi da undo/redo jednog dana idu i u izbornik **EDIT** — veže se na D1 (ljuska aplikacije).

### 10.3 `UX` — scrollbar je pretanak, ne vidi se da ima još sadržaja

Korisnik: *„treba proširit mrvicu scroll sa strane, često ne znam da ima još."* Bočna traka za pomicanje je
preuska da bi se primijetila, pa korisnik ne zna da panel ima sadržaja ispod ruba.

Ovo nije samo estetika: **posljedica je da se sadržaj propušta.** Panel s pravilima i editor tehnologije su
visoki i redovito imaju sadržaja izvan vidljivog dijela.

Napomena: WinUI po zadanom skriva scrollbar dok se ne pomiče miš nad njim (auto-hide). Rješenje je vjerojatno
trajno vidljiv i širi scrollbar u panelima, ne globalna promjena. Ne provjeravano.

---

**RIJEŠENO 2026-09-13 — ali NE onako kako je nalaz bio napisan.**

Inventar je srušio premisu „proširi scrollbar". Tri nalaza iz dokumentacije i koda:

1. **`VerticalScrollBarVisibility` je u zadanom stilu VEĆ `Visible`.** Postavljanje na panelima ne bi
   promijenilo ništa — a to je prvi savjet koji nudi svaka pretraga.
2. **Skrivanje nije svojstvo nego stroj stanja.** Grupa `ScrollingIndicatorStates` traci na izlazak miša
   postavi `IndicatorMode = None`; traka postoji cijelo vrijeme, samo se ne iscrtava. Zato je nema čemu
   „proširiti" — nije stvar debljine.
3. **Microsoftov odgovor na točno ovo pitanje je Windows postavka** „Always show scrollbars", bez ijednog
   podržanog API-ja na razini aplikacije. Korisnik ju je namjerno isključio.

**Odluke (korisnik):** ne diramo OS postavku, ne idemo u retemplate `ScrollViewer`/`ScrollBar` (velika,
verzijski osjetljiva površina s poznatim artefaktom — pomaknut thumb), i cilj nalaza se mijenja iz
„popravi scrollbar" u **„riješi nevidljiv nastavak sadržaja"**.

**Izvedba:** jedan `ScrollOverflowIndicator.Attach(scroller, indicator)`, koji koriste sva tri panela
(`PropertiesView`, `TechnologyLibraryView`, `PathRuleSetLibraryView`). Vidljivost se izvodi iz JAVNIH
svojstava ScrollViewera — da su javna, dokazuje sam zadani `ControlTemplate`, koji ih veže preko
`TemplateBinding`. Nema nove VM ni aplikacijske varijable; ovo je lokalno vizualno stanje panela.

Promatraju se **oba** svojstva: `VerticalOffset` (korisnik skrola) i `ScrollableHeight` (**sadržaj se
promijenio bez skrolanja** — Properties mijenja uređivač preko DataTemplateSelectora). Plus `Loaded`, jer je
`ScrollableHeight` u prvom layout prolazu 0. Da smo slušali samo skrolanje, indikator bi zaostajao — peti put
isti obrazac u ovoj sesiji.

**IZMJERENO u aplikaciji** (build i testovi ovdje dokazuju samo da XAML kompajlira):

| | rezultat |
|---|---|
| A1 čvor bez sadržaja → nema trake | ✓ |
| A2 prelijev → traka se pojavi bez skrolanja | ✓ |
| A3/A4 dno → nestane; natrag gore → vrati se | ✓ |
| **A5 promjena selekcije (dio → Limovi → dio) mijenja stanje bez skrolanja** | ✓ |
| A6 klik prolazi kroz traku (`IsHitTestVisible=False`) | ✓ — „kut centar reset prihvaćen iako viri samo pola gumba" |
| B1 dijalog Tehnologije: traka odmah po otvaranju | ✓ (dokaz da `Loaded` handler radi) |
| B2 dno dijaloga → nestane | ✓ |
| B5 Path Rules → isto ponašanje | ✓ |
| C1 narančasti toolbar track nepromijenjen | ✓ (nije ni diran) |
| C4 Single Part panel BEZ trake (izvan opsega) | ✓ |

**Usputno objašnjenje starog nalaza:** sada je jasno zašto je u 10.7 bojanje tracka djelovalo kao da ne radi
ništa — u mirovanju je `IndicatorMode = None`, pa boja nema što obojiti dok indikator ne oživi na interakciju.
To ne mijenja 10.7, samo ga objašnjava.

**Vizual (dvije mikro-korekcije, obje na temelju gledanja u aplikaciju):** prva verzija (18 px, jedna
strelica 10 px, sekundarna boja) bila je pretiha — „nije jasno naglašena". Završna: traka 20 px, **tri**
strelice `E70D` po 14 px, razmak 40 px, primarna boja. Korisnik: „u redu je sad".

### 10.4 `UX` — izvoz G-koda je jedini korak toka koji NIJE u desnom panelu

Otkriveno usput, pri provjeri ozbiljnosti 7.3b: korisnik je zaboravio da gumb „G-kod" uopće postoji, iako je
peti u gornjoj traci. Razlog nije nepažnja nego raspored — klasifikacija, tehnologija, nul-točka, putanja i
checklist spremnosti su svi u DESNOM panelu, a izvoz je jedini korak koji se traži gore u traci.

Korisnikove riječi: *„gumb je toliko neugledan da sam na njega zaboravio, kad sve radimo na desnom panelu,
očekivao sam i G-kod"*.

Povezano s 10.1 (gumb ne govori što izvozi) — obje su o istom gumbu, ali 10.1 je o tekstu, a ovo o mjestu.

**Napomena o 7.3b:** provjerom je potvrđeno da Job izvoz DOISTA radi (gumb otvara dijalog), pa ozbiljnost
nalaza 7.3b nije bila precijenjena — mogao je izvesti G-kod za staru tehnologiju.

---

### 10.1 + 10.4 — RIJEŠENO zajedno (2026-09-13), 10.4 djelomično

Inventar je pokazao da to nisu dva problema nego **jedan uzrok, dvije posljedice**: G-code komanda bila je
modelirana kao DATOTEČNA operacija nad projektom, a ne kao korak rada nad odabranim dijelom. Odatle sve troje
odjednom — mjesto (uz `Spremi`/`Otvori`), glif (`E74E`, **identičan** onome za `Spremi`; pregled je imao
`E8A5`, identičan onome za `Novi projekt`), i jezik (imenica „G-kod").

**Tooltip je uz to bio i činjenično NETOČAN:** glasio je „Izvezi G-kod za *aktivni stroj*", a od 10.8 stroj
dolazi s `Part.Machine`. 10.8 je projektni stroj maknuo iz logike; tekst je ostao u starom modelu.

Zatečeno u prilog dijagnozi: desni panel **već sadrži izvoz** — „Izvezi DXF s oznakama grešaka" (ADR-029).
Izvoz iz desnog panela dakle nije bio nova ideja nego uspostavljen obrazac, a G-kod je bio iznimka. Single
Part također već ima „Izvezi G-kod" i „Pregledaj G-kod" u desnom panelu, punim glagolom.

**Promijenjeno (samo `MainWindow.xaml`, dva gumba):** `G-kod` → `Izvezi G-kod`, `Pregled` → `Pregledaj G-kod`;
tooltip izvoza → „Izvezi G-kod za odabrani dio"; glifovi → `E898` (izvoz) i `E890` (pregled). Tooltip pregleda
ostao doslovno nepromijenjen jer je već bio točan i kratak.

**Odluke (korisnik):** tekst je STATIČAN — ime dijela u nazivu ili tooltipu tražilo bi novo izvedeno stanje s
vlastitim notification lancem (obrazac koji je u ovoj sesiji četiri puta bio uzrok kvara) i mijenjalo bi
širinu gumba na svaku promjenu selekcije. **Položaj gumba se NE mijenja** — preseljenje u desni panel je
stvarno preslagivanje radnog toka i pripada 10.7 (traka kao cjelina). Zato 10.4 ostaje **djelomičan**: jezik i
prepoznatljivost su riješeni, mjesto nije.

**Izmjereno u pokrenutoj aplikaciji** (build i testovi ovdje ne dokazuju ništa osim da XAML kompajlira):
natpisi novi, glifovi stvarni (ne prazni kvadratići) i više se ne sudaraju sa `Spremi`/`Novi projekt`,
tooltip glasi „Izvezi G-kod za odabrani dio", promjena selekcije ne mijenja širinu ni tekst, gate i prikaz
razloga rade kao prije.

**Opažanje uz put (nije zaseban nalaz):** WinUI ne prikazuje tooltip na zasivljenoj kontroli, pa je
objašnjenje gumba nedostupno baš kad je gumb blokiran. Ovdje to nije rupa jer 7.3b već prikazuje razlog u
traci, ali je isti razred problema i vrijedi da stoji zapisano.

### 10.5 `UX` — Job izvoz predlaže naziv „program", Single Part smisleni naziv

`MainViewModel.cs:437`: `_fileSave.SaveTextAsync("program", result.FileExtension, result.GCode)` — doslovna
konstanta. Single Part koristi `GCodeNaming.Suggest(jobName, partName, technologyName, datum)` i daje npr.
`Beznaziva-DXFPAR0104-Čelik5mmEverlast52i-20260906`.

Dva izvoza istog programa daju bitno različite nazive, a onaj iz Joba ne kaže ništa. Na stroju se datoteke
razlikuju samo po nazivu — „program1.tap" nije dovoljno da se zna što je unutra.

Popravak je vjerojatno jedan redak (`GCodeNaming` već postoji), ali treba provjeriti što je „part name" kad se
izvozi iz Joba — je li to odabrani dio ili cijeli posao. Povezano s 10.1 (gumb ne govori što izvozi): ako Job
izvozi samo odabrani dio, i naziv i tekst gumba to trebaju reći.

---

**RIJEŠENO (2026-09-13). Izmjereno u aplikaciji: pregled i izvoz predlažu isti smisleni naziv, sadržaj
G-koda nepromijenjen (hash jednak onome prije izmjene).**

Otvoreno pitanje iz prolaza („odabrani dio ili cijeli posao?") odgovorilo je 10.8: Job izvozi `ToolpathPart()`,
dakle ODABRANI dio. Time je 10.5 prestao biti neodređen.

**Nije bio jedan redak nego dva.** Uz `SaveTextAsync("program", …)` isti je literal postojao i u
`PreviewGCodeAsync` → `_gcodeViewer.OpenAsync("program", …)`, nastao u 10.6 nakon što je 10.5 zapisan.
Da su se popravljali odvojeno, razišli bi se prvom sljedećom izmjenom — isti obrazac koji je 10.6 riješio za
sadržaj. Zato: **jedan privatni `MainViewModel.SuggestGCodeFileName(Part)`**, koji oba poziva koriste.

Izvori su doslovno simetrični sa Single Partom: `ProjectSession.Document.Name`, `Part.Name`,
`Part.TechnologyProvenance?.ProfileNameAtApply`, `DateTime.UtcNow`. Naziv tehnologije postoji ISKLJUČIVO u
proveniencji — `Part.Technology` je snapshot postavki i ime ne nosi.

**Odluke (korisnik):** `jobName` = `Document.Name`, ne `ProjectDisplayName` (naziv `.ino` datoteke) — hard
symmetry sa Single Partom. Rubni slučaj bez proveniencije šalje `"—"` baš kao Single Part; em-dash prolazi
kroz `Clean` i završi u nazivu, ali se namjerno NE popravlja ovdje jer bi promijenio i postojeće ponašanje
Single Parta. Naziv se računa na mjestu klika, bez bindable svojstva — prikaz opsega prije spremanja je 10.1
i ostaje netaknut, kao i 10.4.

**Što je test zatekao:** Job naziv dosad nije bio pokriven nijednim testom (`SaveTextAsync` je svugdje
stubiran s `Arg.Any<string>()`), pa `"program"` ništa nije držalo. Dodan `JobGCodeNamingTests` — izvoz daje
smislen naziv i ne `"program"`, **pregled i izvoz daju isti naziv**, i sastav naziva. Datum se u usporedbi
ne koristi (proizvodni kod čita `UtcNow`, pa bi točna jednakost bila flaky oko ponoći).

### 10.6 `FEATURE` (zahtjev korisnika) — pregled G-koda prije spremanja

Trenutno se G-kod može vidjeti samo tako da se spremi pa otvori izvana. Traži se gumb koji ga odmah prikaže
(npr. u Notepadu ili u vlastitom prozoru).

Pitanja za inventar: vanjski editor (`Process.Start`) ili prozor u aplikaciji? Prije spremanja ili nakon?
Vlastiti prozor omogućuje kasnije numeriranje redaka i skok na potez pri simulaciji — vanjski Notepad je
trivijalan, ali slijepa ulica. To je odluka o smjeru, ne samo o gumbu.

## 11. Procjena vremena

**ČISTO** — bez primjedbi.

---

---

## Otvorena dizajnerska pitanja (nisu nalazi iz prolaza)

### D1 — Ljuska aplikacije: ribbon?

Korisnik pitao je li ribbon prikladan. Argumenti protiv: WinUI 3 **nema** Ribbon kontrolu (WPF je imao);
INOSTVOR ima ~10 naredbi, ribbon rješava problem stotina; ribbon je vizualni jezik složenog alata, a sjeverna
zvijezda je „jednostavniji od SheetCama".

Protuprijedlog: naredbena traka koja se mijenja **s modom i selekcijom**, po uzoru na Fusion 360 workspaces.
`WorkspaceMode` (Job ↔ Single Part) već postoji kao osnova. **Neodlučeno.**

### D2 — CAD modul: `ZAKLJUČANO` — meta je AutoCAD 2000 LT

Korisnikova odluka, doslovno: *„CAD će morati sličiti na AutoCAD 2000 LT i točka."*

Posljedice koje iz toga izravno slijede:

- **Komandna linija je obavezna**, ne opcija — s aliasima (`L`, `C`, `O`, `TR`, `F`…) i poviješću.
  (Asistent je prethodno preporučio protiv nje; korisnikov argument — operateri to poznaju — je jači.)
- **Unos koordinata** u sva tri oblika: apsolutni `x,y`, relativni `@dx,dy`, polarni `@d<kut`.
- **Osnap** (endpoint, midpoint, center, intersection, perpendicular, tangent), ortho/polar, grid+snap.
- **Grips** i window/crossing selekcija.
- Modify skup: move, copy, rotate, mirror, offset, trim, extend, fillet, chamfer, array, scale.
- Slojevi, undo po naredbi.
- AutoCAD 2000 LT je **pre-ribbon** → u CAD modu izbornici + toolbari + komandna linija, **ne** ribbon.
  Time D1 dobiva dio odgovora: barem u CAD modu ribbon otpada.
- LT znači **2D, bez 3D i bez LISP-a** — to je korisna granica opsega, ne nedostatak.

**Opseg:** ovo je najveća stavka o kojoj se dosad razgovaralo — veća od nestinga, troškovnika i micro-jointa
zajedno. Najteži dio nisu naredbe nego **osnap, grips i trim/extend**, jer traže robusne geometrijske upite.
Olakšavajuće: kernel već postoji (`Inostvor.Kernel`, `Inostvor.Geometry` s AabbTree i presjecištima), pa se ne
kreće od nule.

**Za razjasniti prije zamrzavanja pojmova:** ADR-039 govori o „Geometry Sources — CAD · TEXT · TEMPLATE";
ondje „TEXT" vjerojatno znači tekst kao geometriju (graviranje), a ne komandnu liniju. Preklapanje naziva.

#### D2.0 — Opseg: „većina LT naredbi, ne sve"

Korisnik: *„sve naredbe LT-a nećemo trebati, ali većinu da, kao i osnap, F8, F3, … 100@200, …"*

Dakle **ne** slijepa potpunost, nego pokrivenost onoga što se koristi. Konkretno traženo:

- **Osnap** — hvatanje karakterističnih točaka.
- **Funkcijske tipke** kao u LT-u: F3 (osnap on/off), F8 (ortho), plus očekivano F7 (grid), F9 (snap),
  F10 (polar tracking). Tipke su dio muscle memoryja, ne kozmetika.
- **Unos koordinata s tipkovnice** — relativni i polarni.

**`ZAKLJUČANO` — sintaksa koordinata je AutoCAD sintaksa, doslovno:**

| Oblik | Značenje |
|---|---|
| `100,200` | apsolutno kartezijski |
| `@100,200` | relativno kartezijski (od zadnje točke) |
| `@100<30` | relativno polarno (duljina < kut) |
| `100<30` | apsolutno polarno |

Bez „poboljšanja" i bez vlastite varijante. Odstupanje bi poništilo upravo onu prednost zbog koje je LT
izabran kao meta — da prsti rade bez razmišljanja.

**Za kasnije:** popisati konkretno KOJE naredbe ulaze u prvi krug, umjesto „većina". Kandidati po učestalosti
u pripremi reza: LINE, PLINE, CIRCLE, ARC, RECTANG, OFFSET, TRIM, EXTEND, FILLET, CHAMFER, MOVE, COPY,
ROTATE, MIRROR, ARRAY, SCALE, ERASE, EXPLODE, JOIN.

#### D2.1 — Negativna referenca: constraint sketcher

Korisnik je pokazao 2D CAD s constraint-solver pristupom i ocijenio ga krajnje loše. Konkretno što ga
diskvalificira kao uzor:

- **Kriva paradigma.** `DOF: 0`, Coincident / Tangent / Equal Radius — SolidWorks/Fusion škola: nacrtaj
  otprilike pa veži ograničenjima. AutoCAD LT je obrnut: crtaj **odmah točno**, koordinatama i osnapom.
  Za pripremu reza je druga ispravna — dimenzije su poznate unaprijed.
- **Svaka naredba je gumb** (~40 gumba u zidu), bez komandne linije.
- **Curi unutarnje nazivlje** — `PointFixedVisualConstraint` prikazano korisniku.
- **Sivi gumbi bez objašnjenja** — isti kvar koji je u INOSTVOR-u popravljen u A-8.3.6a.

Pouka za INOSTVOR CAD: **drafting, ne sketching.** Bez solvera ograničenja; preciznost dolazi iz unosa
koordinata i osnapa, a ne iz naknadnog rješavanja sustava.

**Domenski razlog (korisnikove riječi):** *„radim u CATIA-i, constraints su zakon. Ali u garaži 100 % vremena
mi treba eksplicitna pločica ili rebro, u mm."* Ograničenja služe **istraživanju** oblika; ovdje se oblik ne
istražuje nego izvodi poznata dimenzija.

#### D2.2 — `ODGOVORENO`: katalog NE zamjenjuje CAD

Pitanje je bilo pokriva li postojeći `IShapeTemplate` katalog (zadatak #20) dovoljan dio posla da CAD postane
manje hitan. Korisnikov odgovor: *„svaki dan ima nešto novo za nacrtat, nije sve idealno po templatima."*

Zaključak: katalog i CAD rješavaju **različite** probleme i oba ostaju.

- **Katalog** = ponavljajuće, poznato unaprijed, parametrizirano. Brže od crtanja kad oblik postoji.
- **CAD** = jednokratno i nepredviđeno. Po definiciji se ne može unaprijed staviti u katalog.

Dodavanje oblika u katalog **ne smanjuje** potrebu za CAD-om — samo pomiče granicu. „Nešto novo svaki dan"
je upravo ono što predložak ne može pokriti.

Praktična posljedica: CAD ostaje velika stavka, ali s jasnim ciljem — **brzo nacrtati jednokratni komad s
točnim mjerama**, a ne biti opći CAD. To dodatno opravdava AutoCAD LT metu (drafting) i isključenje solvera.

#### D2.3 — `IZVAN OPSEGA`: parametarsko modeliranje

Korisnik: *„parametarsko modeliranje ostavimo za verziju 2030."* Dakle **ne** povijest značajki, **ne**
naknadna izmjena kote koja regenerira geometriju, **ne** roditelj/dijete ovisnosti među entitetima.

Nacrtano je nacrtano; izmjena znači uređivanje geometrije, ne ponovno rješavanje modela. Time je isključen
cijeli sloj koji nose CATIA i Fusion, a koji je najveći izvor složenosti u CAD alatima.

Napomena o granici: `IShapeTemplate` katalog **jest** parametarski (upišeš dimenzije → geometrija), ali je to
jednosmjerna generacija bez povijesti — geometrija se stvori i dalje živi samostalno. To ostaje kako jest i
nije u sukobu s ovom odlukom.

---

## Sažetak nakon prolaza

**PROLAZ ZAVRŠEN.** Koraci 1, 2, 4, 5, 8 i 11 prošli su bez ijedne primjedbe. Jedan pad aplikacije (popravljen
tijekom prolaza), ostatak su nalazi vidljivosti i jedan izostavljeni ulaz za uređivanje.

| # | Korak | Oznaka | Nalaz | Status |
|---|---|---|---|---|
| 3.1 | Tehnologija | `BUG` | pad pri spremanju (NaN iz `NumberBox`) | **RIJEŠENO** |
| 3.2 | Tehnologija | `BUG` | nema globalnog handlera iznimaka — svaka greška repozitorija ubija app | **riješeno** (RELEASE grana = hipoteza) |
| 6.1 | Single Part | `UX` | Materijal i Debljina nisu uređivi | **riješeno** |
| 7.1 | Izmjena tehn. | `UX` | zastarjela putanja ostaje nacrtana; checklist si proturječi; tekst odrezan | **zatvoreno** (već riješeno M1/M2/M4) |
| 7.2 | Izmjena tehn. | `UX` | „Primijeni profil" zasivljen bez objašnjenja → slijepa ulica | **zatvoreno** (runtime potvrđeno) |
| 9.1 | Toolpath | `UX` | stil vanjskog kuta nikad nije bio odluka; treba postavka (unutarnji/vanjski) | otvoreno |
| 9.2 | Toolpath | `UX` | nema prikaza putanje u stvarnoj širini kerfa | **riješeno** (toggle, potvrđeno na ekranu) |
| 9.3 | Toolpath | `FRICTION` | strelice smjera premale | **riješeno** (8 → 10 px, potvrđeno na ekranu) |
| 10.1 | G-code | `UX` | gumb „G-kod" ne govori što izvozi | **riješeno** (s 10.4, izmjereno u app) |
| 10.4 | G-code | `UX` | izvoz G-koda je jedini korak toka koji NIJE u desnom panelu | **djelomično** — tekst/ikona/tooltip riješeni; mjesto ostaje za 10.7 |
| 10.2 | G-code | `BUG` | Undo/Redo ne rade (motor ispravan, nijedna naredba nije postojala) | **riješeno** (a + b + c) |
| 10.7 | Toolbar | `UX` | gumbi se pomiču kad se pojavi razlog blokade; na uskom prozoru se režu | djelomično — vidi niže |
| 10.3 | UI | `UX` | scrollbar pretanak, propušta se sadržaj | **riješeno** (drugim putem — vidi niže) |
| 10.5 | G-code | `UX` | Job izvoz predlaže naziv „program", Single Part smisleni naziv | **riješeno** (izmjereno u oba toka) |
| 11.1 | Performanse | `OPAŽANJE` | promjena debljine strelicama na složenom dijelu dugo traje | otvoreno, nemjereno |
| 10.10 | G-code | `NALAZ` | Job i Single Part daju ±0.001 mm razlike kad transformacija NIJE identiteta | **otvoreno** (izmjereno) |
| 10.6 | G-code | `UX` | nema pregleda G-koda prije izvoza | **riješeno** (izmjereno u oba moda) |
| 10.8 | G-code | `BUG` | izvoz iz Joba koristi stroj PROJEKTA, Single Part stroj DIJELA — različit G-kod | **riješeno** (bajt-identično izmjereno) |
| 10.9 | Klasifikacija | `NALAZ` | stroj se dijelu ne može ukloniti; gate za `Machine == null` nedostupan iz UI-a | otvoreno |

### 10.6 `UX` — RIJEŠENO (pregled G-koda prije izvoza)

Pregled u vanjskom editoru, u Jobu i u Single Partu. Ključna odluka: **jedan generator**. Izdvojen je
`TryGenerateGCode()` u oba ViewModela; izvoz i pregled ga dijele, pa se ne mogu razići. Upit o pauzi
(ADR-027) ostao je IZVAN te metode jer mijenja postavke projekta — pregled ne mijenja ništa.

Seam je `IGCodeViewer` (naziv + ekstenzija + sadržaj → putanja), namjerno uzak da ne postane generički
pokretač procesa. Datoteke idu u `%TEMP%\Inostvor\preview\` i **ne brišu se tijekom sesije** (usporedba dvaju
programa je stvarni radni tok); mapa se čisti pri pokretanju.

Usput zatvorena asimetrija iz inventara: `result.Warnings` su se u Single Partu **tiho gubili**. Tvornica
sada prima logger i VM-u daje `Action<string>`, pa VM i dalje ne ovisi o loggeru.

**IZMJERENO U OBA MODA.** Pregled i izvoz daju **bajt-identičan** G-kod — svih 29 redaka, uključujući
zaglavlje, koordinate i statistiku:

- **Single Part:** `UC300ETH Plasma`, `G00 Z30`, bez `M31`
- **Job:** `UC300ETH / UCCNC Plasma (floating head)`, `G00 Z10`, s `M31`

(Razlika između modova je nalaz 10.8, ne 10.6.)

**Bug nađen pri toj provjeri:** gumb „Pregled" u Job traci bio je **trajno zasivljen**.
`OnLastToolpathChanged` osvježavao je `CanExecute` samo za `ExportGCodeCommand`; novi
`PreviewGCodeCommand` dijeli isti gate, ali nije bio na popisu — `CanExecute` je bio točan, samo ga nitko
nije ponovno pitao. U Single Partu se nije pojavio jer se ondje cijeli VM gradi nanovo na svaki `Refresh`.

Četvrti put u ovom ciklusu da problem nije u logici nego u **obavijesti** (prije: 7.5 potvrda odstupanja,
`SelectedProperties` nakon brisanja, redoslijed pretplata kod Undo restorea).

### 10.8 `BUG` — izvoz iz Joba koristi stroj PROJEKTA, a ne stroj DIJELA

Nađeno pri mjerenju 10.6, nema veze s njim.

`MainViewModel.ExportGCodeAsync` uzima `ActiveMachine` (stroj projekta). `SinglePartViewModel` uzima
`_part.Machine` (stroj dijela), kako propisuje ADR-033 korak 5 — klasifikacija je na `Partu`.

Isti dio izvezen iz dva moda daje G-kod za **različite strojeve**:

| | Single Part | Job |
|---|---|---|
| zaglavlje | `UC300ETH Plasma` | `UC300ETH / UCCNC Plasma (floating head)` |
| sigurna visina | `G00 Z30` | `G00 Z10` |
| proba visine | — | **`M31`** |

Koordinate reza su iste; razlikuje se ono što stroj **fizički izvodi**. Po težini je to isti razred kao
7.3b (krivi G-kod iz Job trake), samo drugi uzrok.

**INVARIJANTA koju ovo krši (odluka korisnika):** za isto stanje projekta generirani G-kod mora biti
**identičan bez obzira na to kojim je putem generiran**. Dva različita programa za isti dio nisu opravdana
ni u jednom slučaju. `M31` na stroju bez floating heada je greška kontrolera; izostanak `M31` na stroju koji
ga treba znači da baklja kreće s krivom referencom.

**DVIJE ZAKLJUČANE ODLUKE (korisnik, 2026-09-11):**

1. **Nesting NE SMIJE miješati dijelove s različitih strojeva.** Lim ima jedan stroj.
2. **G-kod je uvijek isti za dio koji ima definiran stroj i tehnologiju** — bez obzira na put generiranja.

Time je smjer popravka određen, a ne otvoren. Pravilo (formulacija korisnika):

> `Part.Machine` je autoritet. `ActiveMachine` smije postojati kao UI/session koncept, ali **ne smije
> uzrokovati drugačiji G-kod za isti `Part`**.

Dakle ne traži se uklanjanje `ActiveMachine`, nego da nikad ne uđe u put generiranja programa. Ranija ograda
„možda je nesting razlog za razliku" **otpada** — odluka 1 je upravo isključuje.

**Što inventar 10.8 još mora utvrditi** (smjer je jasan, opseg nije):

- sva mjesta koja čitaju `ActiveMachine` i je li ijedno od njih legitimno projektne razine
- što kad odabrani dio **nema** stroj (`Part.Machine is null`) — blokada izvoza ili fallback
- kako se odluka 1 provodi: sprječava li se miješanje pri nestingu ili se samo prijavljuje
- odnos prema `SinglePartFingerprint.GCode`, koji `machineId` već uključuje u otisak — moguće je da je
  nedosljednost već vidljiva u cacheu

**IZMJERENO (2026-09-13):** isti dio (`100x100_20xHF`, Aluminij 2 mm, Everlast 52i) izvezen iz Joba i iz
Single Parta — **BAJT-IDENTIČAN**: `Get-FileHash` jednak, obje datoteke 4346 B. Prethodno i pregled linija
po liniju bez razlike; `M31` nema nigdje, `G00 Z30` u oba, statistika `1882.3 mm | 142.5 s`.

Invarijanta koju je korisnik postavio — „G-kod mora biti identičan ako nije bilo promjena, bez obzira na put
generiranja" — time je zadovoljena i izmjerena, a ne samo implementirana.

> **NAKNADNO OGRANIČENJE (vidi 10.10):** ovo mjerenje je napravljeno na dijelu s nul-točkom u ishodištu i bez
> rotacije, dakle uz **identitetnu** transformaciju postavljanja. Na dijelu s pomaknutom nul-točkom dva puta
> daju razliku u zadnjoj znamenki (±0.001 mm na četiri luka od 17896 redaka). Ono što 10.8 doista rješava —
> da oba puta koriste **stroj dijela** — stoji i dalje; ali tvrdnja o bajt-identičnosti vrijedi samo za
> identitetnu transformaciju i tako je treba čitati.

**Implementirano (opseg koji je korisnik odobrio):**

- `MainViewModel.ToolpathPart()` razrješava dio kojem pripada `LastToolpath`; `CanExportGCode` i
  `TryGenerateGCode()` iz njega uzimaju `Part.Machine`. `ActiveMachine` više nije izvor stroja za
  proizvodnju G-koda.
- Bez stroja dijela: izvoz i pregled su ugašeni, a `ExportGCodeBlockedReason` to imenuje.
- Stroj NIJE u `PartProcessingFingerprint`, pa promjena stroja daje cache-hit i ISTU instancu programa —
  `LastToolpath` zato ne bi javio promjenu. `ShowSelectedPart` bezuvjetno notificira obje komande
  (peti slučaj istog obrasca; pravilo „izvedeno stanje mora biti vidljivo kad se promijeni").
- Jednostrojnost nestinga (odluka 1) **nije** dio ovog opsega — zaseban nalaz.

**Promjena ugovora u postojećim testovima (nije tiha izmjena):** šest testova u `MainViewModelTests`
modeliralo je dijelove BEZ `Part.Machine` i oslanjalo se na to da izvoz svejedno radi — upravo ono što 10.8
zabranjuje. Dobili su stroj, uz komentar koji imenuje 10.8 kao uzrok.

### 10.9 `NALAZ` — stroj se dijelu ne može ukloniti, pa je gate iz 10.8 iz UI-a nedostupan

Nađeno pri pokušaju smoke-a za 10.8, nije regresija od njega.

- `PartItemViewModel.MachineId` setter **namjerno odbija null upis** — ComboBox nema „prazno" stavku, pa je
  null tretiran kao spurious (WinUI null-out pri recycle/load). Bez toga bi binding brisao već postavljen stroj.
- `ImportClassificationViewModel` uzima `machines[0]` kad nema defaulta, pa uvoz uvijek dodijeli stroj.

Posljedica: stanje `Part.Machine is null` u današnjem UI-u nastaje samo ako je biblioteka strojeva prazna
ili ako je projekt spremljen prije ADR-033. Gate koji 10.8 dodaje (izvoz i pregled ugašeni + imenovan razlog)
zato je za sada **obrana u dubini**, a ne živi korisnički put — i tako ga treba zvati dok se ne izmjeri na
stvarnom starom `.ino`.

**Odluka korisnika (2026-09-13):** ne uvodi se „Bez stroja" opcija u Properties samo da bi se proizveo testni
slučaj, i ne izrađuje se umjetni `.ino` radi testa. Ako se ovo ikad bude mijenjalo, traži vlastiti inventar —
prvo pitanje je zašto je null upis dosad odbijan.

**Status mjerenja: NEMJERENO u stvarnom toku.** Starog `.ino` od prije ADR-033 nema, pa put do
`Part.Machine is null` nije reproduciran. Gate je zelen samo na unit razini
(`JobMachineSourceTests.JobIzvoz_BezStrojaDijela_NijeDostupan` i `UklanjanjeStroja_OdmahGasiGumbe`) — dakle
provjeren je sloj na kojem se radilo, ne sloj koji korisnik vidi. Razlog („dio nema definiran stroj") nitko
još nije vidio na ekranu i ne smije se tvrditi da je vidljiv.

### 10.10 `NALAZ` — dva puta do postavljene putanje nisu bit-identična

Nađeno 2026-09-13, kao protuprimjer tvrdnji iz 10.8.

**Scenarij (korisnik):** putanja napravljena u Jobu → Single Part → **pomak nul-točke** → izvoz iz Single Parta →
povratak u Job → izvoz iz Joba.

**Mjereno:** `grunf_hajduk_800x1000_greske_popravljeno_2`, Aluminij 5 mm, Everlast52i.

```
redaka: JOB 17896 / SP 17896        (hash različit, 349573 vs 349578 B)
4747:  JOB [G02 X221     Y-279.715 …] | SP [G02 X221.001 Y-279.715 …]
7412:  JOB [G02 X507.227 Y-208.892 …] | SP [G02 X507.227 Y-208.891 …]
7929:  JOB [G02 X239.43  Y-98.741  …] | SP [G02 X239.431 Y-98.741  …]
10625: JOB [G02 X479.175 Y128.656  …] | SP [G02 X479.175 Y128.655  …]
```

**Četiri razlike na 17896 redaka, sve ±0.001 mm na krajnjoj točki luka.** Kerf je 1.5 mm — fizički to ne
postoji. Praktične posljedice za rez nema.

**Što je mjerenjem POBIJENO:** početna hipoteza bila je da Job izvozi zastarjelu putanju (stara nul-točka),
dakle isti razred kao 7.3b. Da je tako, razlikovale bi se SVE koordinate, a ne četiri. Pomak nul-točke
**jest** stigao do Joba — lanac osvježavanja radi. Zapisano jer smo oboje bili spremni povjerovati u suprotno.

**Ispravak tvrdnje iz 10.8.** Ranije je zapisano „bajt-identično, invarijanta izmjerena". To je bilo izmjereno
na dijelu s nul-točkom u ishodištu i bez rotacije — dakle na slučaju gdje je transformacija **identiteta**, pa
se razilaženje nije imalo gdje pojaviti. Invarijanta kako je bila formulirana je **pretvrda**:

> `Part + Technology + Machine → G-kod` vrijedi bajt-točno **dok je transformacija postavljanja identiteta**.
> Čim se nul-točka pomakne (ili dio rotira), dva puta daju razliku u zadnjoj znamenki.

**Hipoteza o uzroku (NIJE provjerena u kodu):** Single Part ide kroz `SheetProgramComposer` +
`ToolpathTransformService`, a Job uzima `result.Toolpaths[0].Program` iz `IPartProcessor`-a. Ako se
transformacija primjenjuje drugim redoslijedom ili jedan put ima korak viška, zadnji bit se razilazi na
šačici točaka koje padnu na granicu zaokruživanja. Treba provjeriti prije nego što itko tvrdi uzrok.

**Zašto ipak stoji kao nalaz, a ne kao trivijalnost:** 10.6 je uspostavio pravilo da isti izlaz smije imati
samo jedan generator. Ovdje generator G-koda JEST jedan — ali korak **postavljanja putanje** prije njega nije,
i to se vidi tek kad transformacija prestane biti trivijalna.

## 11. Performanse

### 11.1 `OPAŽANJE` — promjena debljine strelicama na složenom dijelu dugo traje

Zabilježeno 2026-09-13 tijekom smokea 10.1/10.4, nema veze s njim.

Korisnikove riječi: *„kod promjene debljine za grunfa (složen part) na strelice gore-dolje, puno vremena
treba dok se prihvati nova debljina, kao da u pozadini nešto preračunava za cijeli dxf."*

Kontekst: `grunf_hajduk_800x1000_greske_popravljeno_2`, 800.6 × 972 mm, vrlo gusta geometrija (silueta s
tisućama segmenata). Klik na strelicu `NumberBox`-a osjetno kasni prije nego polje prihvati novu vrijednost.

**Status: NEMJERENO.** Nema brojke — ni koliko traje, ni koliko klikova, ni koliko je isti dio spor pri
drugim izmjenama (npr. materijal ili količina). Bez toga se ne zna ni je li uzrok u reobradi ni je li
specifičan za strelice.

**Hipoteze koje inventar mora provjeriti, ne tvrdnje:**

- `PartItemViewModel.OnThicknessMmChanged` → `Edit()` → `JobViewModel.Reprocess()` na SVAKI klik strelice,
  bez debouncea. Deset klikova = deset punih reobrada.
- Debljina JEST u `PartProcessingFingerprint` (ADR-014), pa je svaka promjena nužno cache-miss — za razliku
  od stroja, koji daje cache-hit (vidi 10.8).
- `LeadPlacer` je već jednom bio mjereni usko grlo (~35 s na grunfu, vidi zadatke 82–88). Moguće je da je ovo
  isti trošak, samo pokrenut iz drugog smjera.
- Traje li kašnjenje i pri unosu broja tipkovnicom, ili samo na strelicama — to razlikuje „reobrada je skupa"
  od „strelice okidaju previše reobrada".

Prije bilo kakvog zahvata treba izmjeriti trajanje jedne promjene debljine na ovom dijelu. Povezano s
parkiranom stavkom „Faza 3 (performanse) — NAKON stvarnog korištenja RC1".

### Što prolaz zapravo pokazuje

Domenska logika je zdrava. **Devet od jedanaest nalaza nije o tome ŠTO aplikacija radi, nego o tome što
korisnik može zaključiti iz onoga što vidi.** Pravila (kompatibilnost tehnologije, blokada G-koda, ponuda po
materijalu+debljini) izvršavaju se ispravno i tiho; korisnik zna DA je nešto blokirano, ali ne uvijek ZAŠTO i
što učiniti.

To se ponavlja u tri različita panela (biblioteka tehnologija, Single Part, checklist spremnosti), pa nije
slučaj nego obrazac. Nalaz 3.1 je već pokazao rješenje koje radi: razlog blokade stoji **uz** zasivljeni gumb.

Druga skupina (7.1) je uža i tehnički jasna: nakon promjene klasifikacije crtež, legenda i simulacija ne slušaju
isti signal kao gumb i statistika. Nalaz 7.2 dokazuje da mehanizam postoji i radi — nedostaje samo žica.

### Stanje na kraju 2026-09-06

**Zatvoreno:** 3.1 · 7.1 (M1–M4) · C1 · 7.3a/b · 7.4 · 6.2 (+ ispravak) · 7.5

Dva su bila kritična i uhvaćena prije nego što su otišla dalje: stvarni put prema **gubitku rada** (6.2) i
stvarni put prema **pogrešnom G-kodu** (7.3b — Job je mogao izvesti program za staru tehnologiju).

**Zaključan redoslijed za nastavak:**

1. „Poništi potvrdu" — potvrda odstupanja se trenutno ne može povući (zaostatak iz 7.5)
2. 6.4 — indikator nespremljenih promjena (zvjezdica)
3. 6.1 — uređiva klasifikacija u Single modu
4. 10.2 — Undo/Redo
5. 3.2 — globalni handler iznimaka
6. ostali UX nalazi: 7.3c · 9.1 · 9.2 · 9.3 · 10.1 · 10.3 · 10.4 · 10.5 · 10.6 · 6.3 (prati se)

**Odluka o sljedećem inkrementu** (tek nakon prioritizacije s korisnikom):
7.1 + 7.2 (usklađen prikaz i vidljivi razlozi) · 6.1 (uređiva klasifikacija u Single modu) · 10.2 (Undo/Redo) ·
3.2 (globalni handler) · pa tek onda parkirano: `ARC_EQUAL_ANGLES` · ADR-038 troškovnik · micro-jointi
