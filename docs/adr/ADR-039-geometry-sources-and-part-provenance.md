# ADR-039 — Geometry Sources & Part Provenance (CAD · TEXT · TEMPLATE)

**Status:** PRIJEDLOG (PROPOSED — BUDUĆI) — samo arhitektonska evidencija da sadašnje odluke ne zatvore vrata trima novim izvorima geometrije. NE implementira se sada; ostajemo na ADR-035 Inc 2.
**Datum:** 2026-08-20
**Kontekst:** Uz DXF import želimo još tri načina stvaranja Partova: interaktivni **CAD** (mini 2D), **TEXT** (natpisi rezani/gravirani, sa stencil-mostićima) i **TEMPLATE** (parametarski Partovi: pločice, prstenovi, rebra…). Ideja potekla iz razgovora (Ivan + „Chad"), 2026-08-20.
**Načelo (INVARIJANTA):** DXF, CAD, TEXT i TEMPLATE **nisu četiri vrste proizvodnih objekata — oni su četiri IZVORA geometrije.** Svaki na kraju proizvodi **običan, ravnopravan `Part`**, identičan onome iz DXF-a. Nijedan izvor NEMA svoj CAM pipeline.

---

## 1. Krovna invarijanta (glavna odluka — zaključati kad ADR postane aktivan)

```
        ┌── DXF ──┐
        ├── CAD ──┤
        ├── TEXT ─┤
        └─TEMPLATE┘
             ↓
         Geometry
             ↓
           Part  ← ravnopravan, bez obzira na izvor
             ↓
       PartProcessor (isti postojeći pipeline)
             ↓
         Toolpath → Nesting → G-code
```

**Posljedice invarijante:**

- **I1 — Jedan Part model, jedan CAM pipeline.** Izvor NE dobiva poseban tretman nizvodno. Nema „TEXT toolpath generatora" ni „CAD nestinga".
- **I2 — Svaki Part je izvoziv u DXF** bez obzira kako je nastao (`Part → Export → DXF`). Izvoznik već postoji (netDxf, ADR-029) → per-Part export je dohvatljiv.
- **I3 — Part čuva provenance (izvorni opis), ali geometrija je normalan Part** (hibrid). Provenance omogućuje „Uredi" (re-generaciju iz parametara); ne mijenja ravnopravnost Parta.
- **I4 — G-code NIKAD nije izvor istine.** Izvor su geometrija + tehnologija + nesting; G-code je zadnji izvedeni artefakt.
- **I5 — Dirty-chain propagira PREMA GORE** (vidi §5).

---

## 2. Provenance model (`Part.Source`)

Part dobiva opcioni **source descriptor** = izvorni parametri po kojima je geometrija nastala:

```
Part.Source (jedan od):
  · DxfSource      { path/contentHash }              → Uredi: CAD editor
  · CadSource      { sirovi CAD entiteti / crtež }    → Uredi: CAD editor
  · TextSource     { text, font, height, scale,       → Uredi: Edit Text
                     charSpacing, mode(normal|stencil),
                     bridges(auto|manual list), bridgeWidth }
  · TemplateSource { templateId, parametri }          → Uredi: Edit Template
```

- Descriptor je čist podatak (serijalizabilan, u projektu uz Part). Nadovezuje se na postojeći `PartSource`/fingerprint mehanizam iz ADR-017.
- **„Uredi" (ADR-037 ruter) grana po tipu source-a**: DXF/CAD → CAD editor; TEXT → Edit Text; TEMPLATE → Edit Template. Part bez prepoznatljivog source-a → CAD editor nad sirovom geometrijom.
- Odsutan source je valjano stanje (npr. Part nastao Explode-om); tada „Uredi" nudi samo CAD nad geometrijom.

---

## 3. CAD modul (mini 2D za CNC plazmu)

Cilj: **operatorski minimum, ne kopija AutoCAD-a.** Prilagođeno plazmi.

- **Crtanje:** Line · Polyline · Arc · Circle · Rectangle · Polygon · (Ellipse kasnije)
- **Uređivanje:** Move · Copy · Rotate · Mirror · Scale · Trim · Extend · Offset · Fillet · Chamfer · Join · Explode · Delete · Undo/Redo
- **Snapping:** endpoint · midpoint · center · intersection · perpendicular · tangent
- **Numerički unos koordinata**; layeri eventualno kasnije.
- **CAD nema svoj CAM pipeline** — samo je drugi način stvaranja `Geometry` → `Part`.
- „Uredi" nad bilo kojim Partom (i DXF-nastalim) otvara ovaj isti CAD.

Napomena o renderingu: CAD workspace se prirodno naslanja na **reusable canvas seam iz ADR-035 Inc 2·B** (isti Skia/SceneRenderer/Viewport), pa je Inc 2·B preduvjet i za ovaj modul.

### 3.1 Zabilježeno 2026-09-14 (Ivan) — opseg i HEALING

**Opseg nije zamrznut.** Gornji popis komandi je **polazni minimum**, a ne konačan skup: komande se dodaju
dok se CAD modul usavršava, na temelju stvarnog rada uz stroj. Ne planira se „potpun CAD" unaprijed.

**HEALING — automatsko popravljanje nesavršenih kontura** (gap, preklopi krajeva, duple linije…).
Otvoreno pitanje: živi li u CAD modulu ili se izvodi **pri uvozu dijela**, prije nego ga korisnik uopće vidi
u Jobu.

Zatečeno stanje (da se ne planira ono što postoji): healing pri gradnji kontura **već radi**, konzervativno i
**uz evidenciju** — `ContourBuildSettings.JoinTolerance` (lančanje), `CloseGapTolerance` (ADR-026, zatvaranje
skoro-zatvorene konture uz sliver zaštitu), `MinimumSegmentLength` (odbacivanje artefakata). Svako premoštenje
bilježi `ContourJoin`. Preklopi krajeva, duple linije i samopresjeci se danas **prijavljuju** (Manufacturing
Review + ADR-029 gap-report), ne popravljaju.

Predložena granica za kad se ADR aktivira — **nije „uvoz ili CAD" nego „jednoznačno ili dvosmisleno":**

- **Jednoznačno** (duple linije, preklop krajeva) → smije automatski, pri uvozu, po pravilu koje već vrijedi:
  popravi **i zapiši da si popravio**.
- **Dvosmisleno** (koja je od dvije preklopljene linije prava; je li rupa od 5 mm greška ili namjeran otvor)
  → nikad tiho; to je interaktivni posao u CAD-u.

Razlog za ogradu: ako aplikacija tiho sanira svaki loš DXF, korisnik nikad ne sazna da je **izvor** loš i isti
crtež mu se vraća zauvijek. Zato gap-report postoji i ne smije ga zamijeniti tihi healing.

---

## 4. TEXT modul (natpisi + Stencil/Bridge)

Zaseban generator: `text · font · visina · scale · razmak znakova · način obrade → Geometry → Part`. Rezultat je **potpuno normalan Part** (Job, Properties, Single Part, Nesting, Kalkulacija, DXF export).

**Ključni problem — otoci slova (O, A, B, D, P, R, 6, 8, 9):**

- **Način A — Graviranje / marking:** nema problema s otocima (nije prorez kroz materijal).
- **Način B — Rezanje konture (Stencil / povezani tekst):** unutarnji otoci moraju ostati povezani mostićima s okolnim limom da natpis bude JEDAN fizički komad.

**Pristup mostićima (oba, ne samo jedno):**

- **Auto Bridge** — funkcija, ne ručni posao: `geometrija slova → detekcija otoka → detekcija unutarnjih kontura → provjera debljine → automatski mostići → rezivi Part`.
- **Manual Bridge** — „Add Bridge": korisnik klikne mjesto mostića (algoritam ne zna uvijek namjeru).

**Font nije ograničen na jedan** — dopušten bilo koji font koji se pretvara u geometriju, ALI program provjerava je li rezultat reziv (upozori ako nije).

**Bridge nije samo vizualna crta — mostić je transformacija GEOMETRIJE prije `ToolpathGenerator`-a**, tako da nizvodno (`Contour`, lead-in, toolpath, nesting) razumije spoj/namjerno neotvaranje konture. Osnovni `Part` koncept se NE dira više nego što treba.

**Bridge parametri idu u tehnologiju, ne tvrdo u TEXT modul** — „Text/Stencil Technology Settings": `Bridge width [Auto]` · `Auto bridge factor [0.6 × thickness]` · `Minimum bridge [1.5 mm]` · `Maximum bridge [4.0 mm]`. Operater kasnije podešava.

---

## 5. TEMPLATE modul (parametarski Part generator)

`templateId + parametri → Geometry → Part`. Npr. Pločica `{ width, height, cornerR, holes, holeØ }`, Prsten `{ outerØ, innerØ }`, Rebro `{ width, height, holes… }` → „Create Part" → običan Part.

**Bitno:** ovo se najvećim dijelom **već poklapa s postojećim „Katalogom oblika" (ADR-017: `ShapeParameterSet` / `IShapeTemplate` / dinamički editor).** TEMPLATE modul = to + provenance („Edit Template") + dirty-chain hook. Pri aktivaciji NE dupliciramo ADR-017 nego ga proširujemo.

---

## 6. Dirty-chain (Edit → regeneracija → propagacija prema gore)

Kad se preko „Uredi" promijeni source (npr. Edit Text `"NOSAČ 125"` → `"NOSAČ 150"`):

```
Source changed
   ↓
Geometry regenerated
   ↓
Part geometry changed
   ↓
PartProcessingFingerprint invalidated   (postojeći mehanizam, ADR-035 Inc 1)
   ↓
Toolpath invalidated
   ↓
Nesting/placement invalidated PO POTREBI (promjena gabarita!)
   ↓
G-code = DIRTY
```

- **Tehnologija ostaje valjana → NE tražimo korisnika ponovno da „napravi putanju".** Nova putanja se regenerira; UI pokazuje **🟠 „Putanja promijenjena — G-kod treba ponovno izvesti"**, NE ❌ „Nema putanje".
- **Gabarit-osjetljivost:** promjena teksta/templatea može promijeniti vanjski footprint → nesting placement se NE smije tiho zadržati; dirty mora propagirati i na nesting. (Za razliku od promjena koje ne diraju gabarit.)
- Ovo se prirodno naslanja na fingerprint dirty-chain već izgrađen u ADR-035 Inc 1.

---

## 7. Zašto vrata OSTAJU otvorena (provjera sadašnje arhitekture)

- **Part + PartProcessor + fingerprint** su izvor-neutralni → novi izvori se ulijevaju bez posebnog pipelinea. ✓
- **ADR-037 ruter** je otvoren skup modula; „Uredi" već predviđen (zasad disabled „uskoro") → grananje po source-u je prirodno proširenje. ✓
- **ADR-017** već ima parametarski shape → geometry → Part (temelj za TEMPLATE). ✓
- **netDxf izvoznik (ADR-029)** postoji → per-Part DXF export (I2) je dohvatljiv. ✓
- **Fingerprint dirty-chain (ADR-035 Inc 1)** postoji → §6 propagacija se naslanja na već izgrađeno. ✓
- **Reusable canvas seam (ADR-035 Inc 2·B)** je preduvjet za CAD/TEXT interaktivni workspace.

---

## 8. Granice (što ADR-039 NE radi sada)

Ništa se ne implementira. Ne dizajniraju se CAD command loop, font→geometry pipeline, bridge algoritam ni Template editor. Bilježe se samo: **krovna invarijanta (I1–I5), provenance model (§2) i dirty-chain (§6)** — da buduće odluke ostanu usklađene. Pri aktivaciji se svaki modul cijepa u vlastiti ADR (npr. ADR-040 CAD, ADR-041 TEXT/Stencil, ADR-042 TEMPLATE) i ide test-first, inkrementalno, uz zaseban build-gate. Redoslijed i opseg biraju se tek tada.
