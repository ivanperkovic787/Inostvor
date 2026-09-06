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

## 2. Klasifikacija kontura (otvorena · vanjska · rupa · oblik)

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

**Zatvoreno kao:** svi trenutno poznati UI ulazi za Debljinu/Tehnologiju su zaštićeni.
`MachineProfileRepository` serijalizira doubles istim putem, ali njegova polja nisu vezana na `NumberBox`, pa
nema poznatog ulaza za NaN.

### 3.2 `BUG` (odgođeno, izvan opsega popravka 3.1) — aplikacija umire na svaku iznimku iz repozitorija

Nema `Application.UnhandledException` handlera niti `try/catch` u ijednoj `Save` komandi. NaN je bio samo prvi
pronađeni okidač; SQLite locked, pun disk ili bilo koja druga iznimka ubija aplikaciju jednako.
Odluka korisnika: zaseban problem, ne ulazi u ovaj increment.

## 4. Path rules (kreiranje · validacija · spremanje · primjena · stale)

## 5. Job canvas / legenda

## 6. Single Part

## 7. Ponovna izmjena tehnologije / ruleseta

## 8. Reapply / stale upozorenja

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

### 9.3 `FRICTION` — strelice smjera reza su premale

Smjer reza se očitava iz malih bijelih trokutića; korisnik traži da budu **mrvicu veće**. Sitno, čisto vizualno.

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

Uz to: korisnik navodi da undo/redo jednog dana idu i u izbornik **EDIT** — veže se na D1 (ljuska aplikacije).

### 10.3 `UX` — scrollbar je pretanak, ne vidi se da ima još sadržaja

Korisnik: *„treba proširit mrvicu scroll sa strane, često ne znam da ima još."* Bočna traka za pomicanje je
preuska da bi se primijetila, pa korisnik ne zna da panel ima sadržaja ispod ruba.

Ovo nije samo estetika: **posljedica je da se sadržaj propušta.** Panel s pravilima i editor tehnologije su
visoki i redovito imaju sadržaja izvan vidljivog dijela.

Napomena: WinUI po zadanom skriva scrollbar dok se ne pomiče miš nad njim (auto-hide). Rješenje je vjerojatno
trajno vidljiv i širi scrollbar u panelima, ne globalna promjena. Ne provjeravano.

## 11. Procjena vremena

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

| # | Korak | Oznaka | Nalaz |
|---|---|---|---|
|   |       |        |       |

**Odluka o sljedećem inkrementu** (tek nakon prolaza):
`ARC_EQUAL_ANGLES` · ADR-038 troškovnik · micro-jointi
