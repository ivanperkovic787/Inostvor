# ADR-035 — Single Part Workspace + persistent toolpath

**Status:** PRIHVAĆENO (ACCEPTED) — 5 odluka zaključano co-designom (Odluke 1–5). Implementacija test-first, redoslijedom iz §7 (Inc 1 → Inc 2). Ne uvodi nove CAM mogućnosti; organizira i vizualizira POSTOJEĆI proizvodni model.
**Datum:** 2026-08-16
**Kontekst:** Trenutni Single Part panel (ADR-032 MVP) prerastao je svoju ulogu (canvas već prikazuje geometriju, placement, torch start, lead-in, toolpath, pierceove, simulaciju). Istovremeno se pokazalo (ADR-032 §10-F) da toolpath NIJE reproduktivan nakon `Save → Open`: prije spremanja korisniku je prikazano 🟢 „Spremno za G-kod", a nakon učitavanja isti Part više nije u istom proizvodnom stanju jer izvedeni artefakti (putanja) nisu spremljeni.
**Načelo:** izvor istine su DXF + odluke (ADR-005); putanja je IZVEDENI artefakt (ADR-016 „na zahtjev"). Workspace prikazuje ono što će stroj stvarno napraviti, ali operater u ovom MVP-u ne mijenja ručno elemente koje pipeline sam određuje.

---

## 1. Problem (precizno)

Nije problem što se putanja NE generira automatski nakon otvaranja — to je ispravno (auto-računanje bi pokrenulo 30–40 s bez korisničke odluke). **Problem je da smo prikazali „Spremno", a nakon `Save/Load` to stanje ne postoji** — perzistencija nije reproduktivna za downstream artefakte. Uz to, sadašnji Single Part je „panel koji nešto dodatno crta", a ne pravi proizvodni radni prostor.

---

## 2. Pet zaključanih odluka

### Odluka 1 — Dedicated Single Part Workspace mode
Klik na Single Part ne mijenja samo desni panel nego ulazi u poseban radni kontekst s vlastitim canvasom, jasnim „← Natrag" na Job:
```
MAIN / JOB WORKSPACE
        │ odaberi Part
        ▼
SINGLE PART WORKSPACE
   ├── vlastiti canvas          ├── lead-in / lead-out
   ├── jedan Part               ├── pierce točke
   ├── placement                ├── toolpath
   ├── nul-točka                ├── simulacija
   ├── torch start              └── G-code export
        │ ← Natrag
        ▼
MAIN / JOB WORKSPACE
```
Odbijeno: (2) preuzimanje Job canvasa — dugoročno miješa „više Partova/layout" i „pregled jednog Parta"; (3) panel + canvas layer — ostaje puki patch. **Ključno: novi workspace, NE novi renderer.** Zajednički rendering/geometry engine granaju oba workspacea:
```
              zajednički rendering/geometry engine
                          │
          ┌───────────────┴───────────────┐
    Job Workspace                  Single Part Workspace
    više Partova / layout / lim    jedan Part / placement / toolpath / simulacija
```
Priprema teren za `Job Workspace → { Single Part Workspace, Nesting Workspace }`.

### Odluka 2 — Per-part `ToolpathCache` + fingerprint (NE `Part.Toolpath`)
Toolpath je IZVEDENI artefakt i NE sprema se u `Part` domenski model. `Part` ostaje čista definicija; izvedeni rezultat živi izvan njega:
```
Part                              ToolpathCache
├── Geometry                        PartId → { SheetProgram, SinglePartFingerprint }
├── Machine
├── Material          Part ─► Pipeline ─► SheetProgram/Toolpath ─┬─► Canvas
├── Thickness                                                    ├─► Simulation
├── Quantity                                                     ├─► G-code / Export
└── TechnologySnapshot                                           └─► Ready
```
**Valjanost pri učitavanju:** `spremljeni fingerprint == trenutni SinglePartFingerprint` → VALID (postojeći toolpath se koristi; **Ready smije ostati ✓**). Nepodudarnost → **odbaci cache** → „Potrebno ponovno izračunati".

**NEMA auto-regeneracije pri učitavanju.** Regeneracija se događa TEK eksplicitnim „Kreiraj putanju" (ADR-016, ADR-032 §10-F). Cache je samo ubrzanje/perzistencija izvedenog; brisanje cachea nikad ne mijenja projektne odluke (ADR-005/006). Zapisuje se u postojeći `.ino` cache mehanizam (`cache/toolpath.json`, prošireno na per-part).

### Odluka 3 — Samo današnje manipulacije (bez nove CAM slobode)
Dopušteno (kao danas): **nul-točka** `Kut/Centar/Reset` (ADR-021) · **rotacija** kvantizirano `90°/180°/270°` · **pozicija** iz `SinglePartLayoutFactory` (bez draganja) · **torch/pierce/lead/toolpath** samo PRIKAZ izračunatih vrijednosti · **mirror** nije izložen.
Odgođeno (budući ADR-ovi, traže proširenje CAM modela): slobodna rotacija · slobodno pozicioniranje · ručni pomak start/pierce · ručni lead-in/out · ručni redoslijed rezanja · mirror. Izbjegavamo UI koji nudi kontrolu koju generator ne podržava.

### Odluka 4 — Simulacija (postojeći engine, samo vizualizacija)
Koristi postojeći simulation engine/slider; animira STVARNI, aktualni Toolpath/SheetProgram (faze rapid/pierce/cut, brzina). Dostupna SAMO ako je Toolpath prisutan i fingerprint-validan; dirty/nepostojeći → disabled. Sim pozicija/vrijeme/brzina = efemerno UI stanje; NE uvodimo per-part sim-checkpoint; postojeći `ProjectDocument` simulation state ostaje netaknut.

### Odluka 5 — Redoslijed: Inc 1 persistence → Inc 2 workspace
Prvo perzistencija (rješava „crveno nakon reloada" bez UX promjene, i temelj je za canvas), pa tek onda workspace mode. Detalji u §7.

---

## 3. Dirty-chain i fingerprint

### Ugovor `SinglePartFingerprint` (Inc 1) — jednoznačno, prije koda

Fingerprint valjanosti toolpatha sastoji se TOČNO od sljedećeg i ničeg više:
```
SinglePartFingerprint =
    GeometryHash            (geometrija Parta nakon isključenja/nul-točke)
  + PlacementHash           (pozicija + rotacija + mirror; NE dimenzije lima — ADR-032 §10-D)
  + Material
  + Thickness
  + TechnologySnapshotHash  (primijenjeni TechnologySettings snapshot)
  + PipelineVersion
```
Namjerno IZVAN fingerprinta: **`Machine`** (ADR-034 — mijenja samo G-code), dimenzije referentnog lima (placement invariant), naziv datoteke/Parta, količina, boja, sim pozicija/brzina. Material i Thickness su unutra jer ADR-034 definira `Technology lookup = Material + Thickness` — promjena bilo kojeg ruši valjanost toolpatha.

**Implementacijska refinacija (6b-2):** za Single Part je PlacementHash **samo rotacija** (kanonski placement, Position 0,0). Pozicija je IZVEDENA iz geometrije (rotirani bbox + margina) i već je pokrivena GeometryHash-om (`ppf`); k tome varira float-om pri re-importu složene geometrije, pa bi njezino uključivanje lažno invalidiralo Layer-2 cache nakon reloada iako je `ppf` (dxfSha) stabilan. Rotacija je jedina stvarna placement-odluka Single Parta. (Nesting Workspace, gdje je pozicija stvarna odluka, uključit će je u vlastiti fingerprint.)

Ovime opisano, fingerprint pokriva sve što utječe na geometriju/proizvodni rezultat putanje. **`Machine` NIJE u fingerprintu** (ADR-034):
```
Machine promjena:                 Material/Thickness/Technology/Geometry/Placement promjena:
  Technology ✓                      Technology ⚠ / izbor
  Toolpath   ✓ (valjan)             Toolpath   ✗ (invalidacija)
  G-code     ✗ (dirty)              G-code     ✗ (dirty)
```

---

## 4. Invarijante (zaključane)

- **I1 — Jedan izvor istine za izlaz:** Canvas, simulacija i G-code export koriste ISTI aktualni `SheetProgram`. Nema mogućnosti da simulacija pokazuje jedno, a export radi drugo.
- **I2 — Toolpath je izveden, ne definicija:** ne živi u `Part`; briše se/regenerira slobodno; brisanje cachea ne mijenja odluke.
- **I3 — Nema auto-računanja:** validan cache se koristi; nevaljan se odbacuje; nova putanja nastaje samo eksplicitnim „Kreiraj putanju".
- **I4 — Machine ne invalidira toolpath:** samo G-code (ADR-034).
- **I5 — Ready znači aktualni downstream:** Ready ostaje nakon Save/Load samo ako je cache prisutan I fingerprint odgovara.
- **I6 — Bez nove CAM slobode:** workspace prikazuje, ne uređuje ono što pipeline određuje (Odluka 3).
- **I7 — Novi workspace, ne novi engine:** zajednički rendering/geometry/simulation engine (Odluka 1).

---

## 5. Granice (što ADR-035 NE radi)

Ne uvodi: nove CAM mogućnosti · novi renderer/simulation sustav · novi izračun putanje · slobodnu rotaciju/pozicioniranje · ručno uređivanje start/pierce/lead/redoslijeda · mirror · per-part sim-checkpoint · auto-generiranje toolpatha pri učitavanju. Sve to su eventualni budući ADR-ovi.

---

## 6. Odnos prema Nesting Workspaceu

Isti pipeline i engine; Single Part je prvorazredni **1-part / 1-placement / 1-toolpath** tok, Nesting kasnije koristi isti temelj:
```
Job Workspace
   ├── Single Part Workspace   (1 part, 1 placement, 1 toolpath)
   └── Nesting Workspace        (više partova, više placementa, zajednički toolpath)
```

### Odluka 6 (Inc 2·C-3b1a) — `Part.RotationDegrees` = orijentacija pripreme (persistirana, P2)

Rotacija 90° u Single Partu je **postojeća** manipulacija (Odluka 3), ne nova CAM sloboda — §5 „slobodna rotacija" znači proizvoljni kut/pozicija, što OVO nije. Do sada je bila samo efemerno UI-stanje pa je nestajala pri izlasku/reloadu, a `SinglePartFingerprint.ToolpathValidity` je već ključan na rotaciji → nakon reloada rotacija 0° nije odgovarala putanji napravljenoj pod 90°. Zato se persistira.

- **Mjesto:** novo polje `Part.RotationDegrees` (double, default 0), semantički **orijentacija pripreme za Single Part rez**. NIJE isto što i `Placement.RotationDegrees` (rotacija na limu pri nestingu; apsolutna, vlasnik = nester).
- **Rotacija se primjenjuje TOČNO JEDNOM:** Single Part layout čita `Part.RotationDegrees`; nester čita `Placement.RotationDegrees` (može biti *seedan* iz Parta, ali ga onda posjeduje). Bez kompozicije/dvostruke rotacije.
- **P2 (lagana persistencija):** `Rotate()` piše novu (normaliziranu `[0,360)`) vrijednost u živi `Part` BEZ reobrade posla (rotacija je placement-invariant za Job pipeline) + `ProjectSession.MarkDirty()`. Nema `Reprocess`/`DocumentChanged`/VM-rebuild/selection-churn. `Refresh()` seeda `RotationDegrees` iz Parta.
- **Fingerprint:** `PartFingerprintService` NE uključuje rotaciju (svježina preko `_freshRotation`, toolpath-validnost preko placementa). Nema promjene fingerprint lanca.
- **Persistencija:** kroz postojeći JSON (`ProjectDocument`→`Part`); default 0 = kompatibilnost sa starim `.ino` (bez migracije/format-bumpa).

### Odluka 7 (Inc 2·C-3b1d) — Nul-točka (ADR-021) uređiva u Single Partu: 9 pozicija + koordinate

Nul-točka (`Part.OriginOffset`) uređuje se i u Single Partu, preko **9 standardnih pozicija** (kutovi, sredine bridova, centar) na **rotiranom** okviru — kako se dio vidi na zaslonu — plus ručnih koordinata i reseta.

- **Geometrija (Core, test-first):** `OriginAnchorService.FromAnchor/FromDelta`. Nul-točka je pivot rotacije, `OriginOffset` se primjenjuje PRIJE rotacije, pa se odabrano sidro rotiranog okvira vraća u source frame: `OriginOffset_new = OriginOffset_current + R(−θ)·A`. Pri θ=0 to je klasični „kut = min, središte = centar".
- **Za razliku od rotacije (P2):** `OriginOffset` JEST u part-fingerprintu (mijenja geometriju), pa persist ide UZ reobradu (`item.SetOrigin → onEdit → Reprocess → panel rebuild`); putanja/Ready padaju dok se ne izradi ponovno — isto kao u Properties.
- **Reset:** `OriginOffset = (0,0)` (izvorna part-nul-točka). Ručne koordinate: pomak `(X,Y)` u prikazanom (rotiranom) frameu od trenutne nul-točke (`FromDelta`).
- **Vizualno:** dio ostaje na istom mjestu na limu (layout uvijek u kut `margina,margina`); marker „0,0" se pomakne na novu nul-točku.

---

## 7. Implementacijski gateovi (test-first)

### Inc 1 — Toolpath persistence/cache (bez promjene UX-a)
- per-part `ToolpathCache`: `PartId → { SheetProgram, SinglePartFingerprint }`, zapis u postojeći `.ino` cache.
- „Kreiraj putanju" → izračun → upis u cache.
- Save/Load → validacija fingerprinta za svaki Part: validan → `Ready` ostaje zelen; nevaljan → odbaci → „Potrebno ponovno izračunati". Bez auto-generiranja. Machine nije u fingerprintu; geometrija/placement/material/thickness/technology/pipeline/`PipelineVersion` jesu.
- **Mora raditi u SADAŠNJEM Single Part panelu, prije nego ga počnemo mijenjati.**

**Obavezni testovi (Inc 1):**
1. validan Toolpath → Save/Load → ostaje Ready
2. nevaljan Toolpath → Save/Load → mora ponovno računati
3. promjena Machine → Toolpath ostaje valjan
4. promjena geometrije → invalidacija
5. promjena placementa → invalidacija
6. promjena tehnologije → invalidacija
7. promjena Material → invalidacija
8. promjena Thickness → invalidacija

### Inc 2 — Single Part Workspace (tek nakon zelenog Inc 1)

**Layout odluka: 2b — REUSABLE RENDERING SEAM.** `SkiaCanvas + SceneRenderer + Viewport + Simulation` postaju DIJELJENA infrastruktura koju hostaju Job / Single Part / budući Nesting. **Ograničenje: NE veliki refaktor i NE mijenjati postojeće rendering ponašanje Job Workspacea** (SceneRenderer/Viewport/Simulation klase ostaju nepromijenjene — mijenja se samo TKO ih hosta).

**Ulaz (ADR-037):** context-menu ruter — desni klik na Part → „Single Part" (uz „Uredi"/„Nesting" disabled). Right-click čini Part `Current` bez poništavanja Selection; Single Part ulazi nad `Current`. „← Natrag" vraća u Job. (Odluka 1 „zaseban mode" ostaje; mijenja se KAKO se ulazi.)

**Mini-plan (test-first, po pod-inkrementima):**
- **Inc 2·A — ADR-037 context-menu infra** (VM-testabilno, prvo): right-click → `Current` = kliknuti Part, `SelectedItems` NEPROMIJENJENI (O2). Stavke: Single Part (aktivna) · Uredi/Nesting (disabled „uskoro"). Testovi: klik na člana Selection → Current se mijenja, Selection isti; klik izvan Selection → Current=kliknuti, Selection isti.
- **Inc 2·B — ekstrakcija reusable canvas seama** (behavior-preserving): izdvoji `SkiaCanvas` + PaintSurface wiring + Viewport + Simulation host u dijeljeni `WorkspaceCanvasView`, koji `MainWindow` hosta IDENTIČNO. **Klase SceneRenderer/Viewport/Simulation se NE diraju.** **GATE: cijeli test suite zelen + ručno — Job canvas render/pan/zoom/HUD/simulacija IDENTIČNI kao prije (nula promjene ponašanja).**
- **Inc 2·C — Single Part Workspace mode**: `WorkspaceMode` (Job/SinglePart) na MainViewModel; ulaz iz konteksta nad `Current`; „← Natrag". U SinglePart modu layout se preslaže (sakriven Explorer + Gallery), dijeljeni canvas prikazuje jedan Part (već preko scene), Single Part kontrole naprijed. Reuse seam iz 2·B; bez novog renderera.

- Postojeći rendering/geometry engine · postojeći simulation engine · postojeći `SheetProgram` · bez novog CAM/rendering sustava. Poštuje invarijante I1–I7.

Svaki inkrement zatvara se build-gateom na Windowsu (`dotnet test`/`dotnet build`) — Claude ne gradi WinUI u sandboxu.

---

## 8. Redoslijed od sada

Ne pisati kod dok Inc 1 nije test-first razrađen. Redoslijed: **Inc 1 (persistence, 8 obaveznih testova, radi u sadašnjem panelu) → Inc 2 (workspace mode)**. Do dovršetka Inc 1, sadašnji Single Part panel ostaje MVP; ADR-032 §10-F ograničenje vrijedi dok Inc 1 ne postane zeleno.
