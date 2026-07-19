# Razvojni dnevnik — put do v1.0.0-rc1

Zapis rada na stabilizaciji: što je otkriveno, zašto je popravljeno baš tako, i
koje su odluke svjesno donesene. ADR-ovi bilježe *odluke*, commitovi *promjene* —
ovaj dnevnik bilježi **kontekst i obrazloženja**, uključujući slijepe ulice.

Metoda kroz cijelu fazu: **svaki bug prvo dobiva regresijski test, pa popravak.**
Svi bugovi ispod otkriveni su na STVARNIM proizvodnim DXF-ovima, ne sintetički.

---

## 1. Arc fitting: izbočeni rubovi (nastavak ranijeg fixa)

**Simptom:** kerf-offsetirani pravokutnik izlazio je izobličen; regresijski test
`KerfPravokutnik_PutanjaNePresijecaKonturu` javljao je max X = 105.88 umjesto 100.75.

**Prva (nepotpuna) dijagnoza** bila je već u repozitoriju: prozor pretrage u
`FitClosedRing` skraćivao se na šav bez ponovne verifikacije linije. To je bilo
točno, ali **nedovoljno**.

**Pravi uzrok:** verifikacija luka bila je isključivo **točkovna** — provjeravala je
da sve ulazne točke leže unutar tolerancije od luka, ali ne i što luk radi *između*
točaka. Kod offsetiranog pravokutnika točke su zgusnute na zaobljenim kutovima, a
dugi ravni rub ima samo krajnje točke. Veliki LSQ krug prolazi kroz sve točke, a na
rubu od 100 mm izboči se ~5 mm.

**Popravak:** sagitta provjera — luk između *susjednih* ulaznih točaka ne smije
odstupati od njihove tetive više od 2× tolerancije (`R·(1−cos(Δθ/2))`). Budžet je
2×, a ne 1×, jer tessellacija sije točke sa sagittom točno = tolerancija, pa bi
stroga granica nasumično odbacivala ispravne lukove; bug ima red veličine
milimetara, pa margina ne umanjuje zaštitu. `PipelineVersion` 1 → 2 (ADR-006).

**Pouka:** točkovna verifikacija krivulje je nedovoljna kad su ulazne točke rijetke.
Isti obrazac se kasnije ponovio kod leadova (v. §4).

---

## 2. Padovi aplikacije (dva, oba "tiha")

**Fantomski DXF izvor.** `AddDxf` se pozivao PRIJE importa, pa je neuspješan import
ostavljao pokvarenu datoteku kao izvor projekta (i markirao ga dirty) — spremila bi
se u `.ino`. Popravak: izvor se dodaje tek nakon uspješnog importa. Usput uveden
`IFileHashService` seam jer je ViewModel direktno čitao disk (testovi su padali na
izmišljenim putanjama).

**Pad na oporavku autosavea.** Aplikacija se rušila pri pokretanju: prozor bljesne i
nestane, log staje odmah nakon registracije plugina. Uzrok: `OnFirstActivation` je
`async void`; ako učitavanje autosavea baci (a ono ponovno importira DXF izvore),
neuhvaćena iznimka u `async void` tvrdo ruši proces. Popravak: oporavak u try/catch,
pokvareni autosave se odbacuje, aplikacija nastavlja prazna.

**Pouka:** `async void` event handleri su rušitelji procesa. Isti oprez primijenjen
je kasnije na regeneraciju kod REZATI/NE REZATI (fire-and-forget s hvatanjem).

---

## 3. Manufacturing Review (ADR-007) — od anomalije do sustava

Na `LUBANJA_VW_200x190.dxf` uočeno je 22 sekvence za 21 konturu. Istraga: kerf
offset jedne konture **raspada se na 2 prstena** — dva probijanja, a dio proreza
užeg od kerfa ostaje NEIZREZAN (na dijelu ostaje most materijala kojeg u DXF-u
nema).

Vlasnik je odlučio da to ne bude tek upozorenje nego **početak sustava**: detekcija
svih situacija gdje kerf mijenja topologiju geometrije, s prijedlozima popravka
(`GeometryRepairSuggestion`) koji se u RC1 samo prikazuju, a u V2 dobivaju "Apply"
kao `IUndoableCommand`. Ključna projektna odluka: `RepairKind` je **enum, ne tekst**
— da V2 Apply ima stabilno sidro.

Implementacija namjerno koristi ISTI `IKerfOffsetService` kao generator putanje, pa
je nalaz po definiciji konzistentan sa stvarnim rezom.

---

## 4. Leadovi su rezali zdravi materijal (dva odvojena uzroka)

**Uzrok A — nikakva provjera.** Default lead 4 mm na rupi ⌀6 nužno izlazi iz rupe u
materijal dijela. Nije postojala provjera stane li lead u otpad.

Prvi popravak bio je **preblag**: provjeravao je da lead ostane unutar *originalne*
konture. Ali lead ima vlastiti kerf — centerline 0.1 mm od ruba rupe pali 0.65 mm u
zdravi zid. Ispravan kriterij je **offset prsten** (centerline zona), ne originalna
kontura.

**Uzrok B — samo svoj prsten.** Kad se offset raspadne (§3), lead jednog otoka koji
je "izvan svog prstena" može biti u materijalu *drugog* otoka. Popravak: even-odd
pravilo preko SVIH prstenova konture.

**Garancija je u servisu, ne u strategiji:** `LeadGeneratorService` verificira
geometriju koju strategija predloži; ne stane → duljina se prepolavlja; ispod 0.5 mm
lead se izostavlja (pierce na putanji je manja šteta od rezanja dijela). Time
garancija vrijedi i za buduće plugin strategije.

**Posljedica koju je trebalo učiniti vidljivom:** na lubanji je nakon popravka
nestalo više leadova (tanki detalji). Operater nije mogao znati je li to namjerno.
Zato `ILeadDiagnostics` — izvodi `LEAD_OMITTED`/`LEAD_SHORTENED` iz GOTOVE putanje
(bez diranja generatora), pa se pierce-na-rezu vidi prije stroja.

---

## 5. Import: poruke koje govore istinu

- **R12 (`New.dxf`)**: netDxf ne podržava < AutoCad2000 — uredan `ImportResult.Fail`
  s uputom, nikad iznimka.
- **`DXFPAR10.DXF`**: valjan minimalni DXF **bez HEADER sekcije** (stari
  "entities-only" izvoz; AutoCAD ga čita). Poruka je tvrdila "nije prepoznata kao
  DXF" — što je neistina. Dodan jeftini sniff (SECTION+ENTITIES bez `$ACADVER`) pa
  poruka sad kaže što datoteka JEST i kako je popraviti.
- **Mikro-razmaci**: konvertirani fajlovi davali su 29 poruka "premošten razmak od
  0 mm" — numerička preciznost zapisa koordinata, ne greška crteža. Uveden prag
  `Tolerance.NoticeableGap`; zamjetni razmaci ostaju pojedinačni (sa zoomom), mikro
  se agregiraju u jednu poruku. **Isti obrazac kasnije NIJE primijenjen na
  lead-nalaze** — svjesna odluka vlasnika, jer je svaki lead-nalaz akcijski
  (klik → zoom → REZATI/NE REZATI).

---

## 6. REZATI / NE REZATI — svjesna iznimka od RC1 discipline

Proizvodni fajlovi sadrže **pomoćne linije** (savijanje, oznake) koje se uvoze kao
otvorene konture i u V1 se REŽU po središnjici — plamen bi prerezao komad.

Vlasnik je tražio da odluka pripada operateru u aplikaciji, bez brisanja u CAD-u.
Ocijenjeno je da to **nije popravak geometrije** (geometrija ostaje netaknuta) nego
**odluka o rezanju**, srodna tehnologiji — pa je minimalni oblik ušao u RC1 iako je
RC1 inače zamrznut za nove mogućnosti.

Izvedba oslanja se na postojeće mehanizme: `IUndoableCommand` (pravilo #5),
persistencija kroz `Extensions` kanal projekta (ADR-005) — **bez promjene formata**,
oslonjeno na deterministički `Contour.Id`.

---

## 7. Arhitektura: modul skriva svoje implementacije

Polazna primjedba: "sve što nije SDK → internal" nije bilo izvedivo doslovno, jer
kompozicijski korijen mora vidjeti konkretne tipove da ih registrira.

Rješenje: svaki modul izlaže **jednu** javnu ulaznu točku (`AddInostvorCam()`,
`AddInostvorGeometry()`, …) koja registrira vlastite implementacije iznutra. Nakon
toga 26 tipova je postalo `internal`, a `App.xaml.cs` je pao s ~45 registracija na
5 poziva modula. `InternalsVisibleTo` samo za testove, Benchmarks i alat
`GoldenBless` (koji instancira pluginove direktno — uhvaćeno prije nego je puklo).

**Završni pregled (ADR-008)** dodatno je našao: mrtvu `Cam→Geometry` referencu,
point-in-polygon dupliciran na tri mjesta (konsolidiran u `MathUtil`), i miris
slojevitosti — `SceneRenderer` je ovisio o CIJELOM CAM assemblyju zbog jednog
podatkovnog tipa. Simulacijski **model** premješten u Core (logika ostala u Cam),
pa `Rendering → Cam` više ne postoji. Namjerno odrađeno PRIJE zamrzavanja API-ja.

---

## 8. Zamrzavanje javnog API-ja

Odabrana stroga varijanta: `Microsoft.CodeAnalysis.PublicApiAnalyzers`, 764 javna
člana u `PublicAPI.Shipped.txt`, `Unshipped` prazan. Uključuje se automatski za
svaki projekt koji ima te datoteke (App/testovi/benchmarks ih nemaju).

Praktična bilješka: `dotnet format analyzers` **nije uspio** popuniti baseline —
WinUI App projekt se ne učitava u njegov MSBuild workspace, pa alat odustane prije
biblioteka. Baseline je generiran kroz Visual Studio ("Fix all occurrences in
Solution"); preostalih 13 članova iz `CamOperations.cs` dopisano je ručno.

---

## Odluke o opsegu (što NIJE ušlo u RC1 i zašto)

| Odluka | Obrazloženje |
|---|---|
| Editor tehnologije → V2 | Nova mogućnost; RC1 je stabilizacija. Ali je **prva** V2 stavka jer bez nje si zaključan na jednu debljinu lima. |
| Rotacija / skaliranje / nesting → V2 | Transform dokumenta; temelj za nesting, prevelik zahvat za RC1. |
| Katalog parametarskih oblika → V2 | Nova mogućnost; arhitektonski se lijepo uklapa (generira konture u postojeći cjevovod). |
| Apply prijedloga popravka → V2 | RC1 = dijagnostika i objašnjenje; V2 = interaktivni asistent. |
| R12 importer → V2 | Rijedak slučaj kod ovog korisnika; konverzija u DXF 2000+ je dovoljna. |
| Faza 3 (performanse) → nakon stvarnog korištenja | **Optimizacija na temelju mjerenja, ne pretpostavki.** Svjesno odgođena i nakon Faze 5, da se ne optimizira kod koji se možda pojednostavljuje. |

---

## Što slijedi

Korištenje RC1 na stvarnim projektima i skupljanje bugova; tek onda benchmarkovi
(Faza 3) i V2. Backlog: `docs/ROADMAP-V2.md`.
