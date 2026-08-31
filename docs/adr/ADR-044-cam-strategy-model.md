# ADR-044 — INOSTVOR CAM Technology/Strategy model (inventar nakon Lantek analize)

**Status:** ZAKLJUČANO (smjer) — NE uvodi kod. Okvir koji upravlja budućim ADR-ima. Nastalo iz analize `docs/research/fastcam-lantek-analiza.md` + razgovora o smjeru.

**Zaključane odluke (Ivan):**
1. Cilj = plosnati `WHEN → THEN` rule model (ADR-045). Ne širimo `PathRuleKind`. Bez DSL-a i bez „programiranja pravila".
2. A-7.2c = SAMO proširenje `ContourClass` (okrugla/poligonalna + geom. karakteristike). Bez novog pravila, bez UI-ja. To postaje temeljni jezik koji kasnije koriste feed, leadovi, cut order.
3. Quality = `Draft / Standard / Fine` (tri razine).
4. Redoslijed: **A-7.2c → ADR-045 → ADR-043 → ADR-046**.

**Dopunska arhitektonska direktiva (Ivan):** ADR-045 NIJE „novi PathRule model" nego **opći uvjetni engine** — princip koji se kasnije može koristiti gdje ima smisla, ALI bez spajanja različitih odgovornosti:
> `ContourClass` kaže **što je** geometrija. Rule engine kaže **što s njom napraviti**. Path Rules mijenjaju **feed**. ADR-043 mijenja **geometriju ulaza/izlaza**. Quality bira **koliko agresivno/precizno** režemo.

Ne želimo INOSTVOR kao zbirku `SmallCircleRule/SmallHoleRule/TinySegmentRule/WhateverRule` klasa. Uzimamo dobru ideju (CAM razumije kontekst geometrije) i gradimo NAŠ jednostavniji model.

---

## 0. Sjeverna zvijezda (filter za SVAKU buduću funkciju)

> **INOSTVOR treba biti jednostavniji od SheetCAM-a, ali dovoljno pametan da operater ne mora ručno rješavati ono što CAM može zaključiti iz geometrije.**

Odluka o svakoj novoj funkciji prolazi kroz tri pitanja:
1. **Može li CAM pouzdano zaključiti iz geometrije?** → radi automatski (bez postavke).
2. **Mora li operater odlučiti nešto što CAM ne može znati?** → ponudi JEDNU jednostavnu postavku.
3. **Postavka samo komplicira UI bez CAM vrijednosti?** → ne uvodimo je.

Lantek nam NIJE specifikacija za kopiranje — on je *provjera da rješavamo prave probleme*. Ne kopiramo ekrane, nazive ni workflow; uzimamo problem, razumijemo zašto ga rješavaju tako, i radimo INOSTVOR način.

---

## 1. Što VEĆ imamo (trenutno stanje, po slojevima)

**Ulaz / geometrija**
- `ContourClassifier` → `Contour.Kind ∈ {Outer, Hole, Open, Unclassified}`, `Bounds`, `Length`, `SegmentCount`, `IsClosed`, `SignedArea`.
- `ISegment`/`LineSeg`/`ArcSeg` — first-class linija/luk; `PointAt` (arc-length), `Center/Radius/Sweep`.

**Tehnologija / stroj / materijal**
- `MachineProfile` (capabilities, stol, post-id, built-in profili).
- `TechnologySettings` (kerf, feed, rapid, pierce, visine, THC, gas/amp, arc-fitting, overcut, cut-order-id, `PathRules`). **Snapshot** (ADR-031) — Library→Technology→Part, bez live-linka.
- Materijal+debljina → tehnologija lookup (ADR-034); import klasifikacija (ADR-033); `Part.Material` (string), `Part.ThicknessMm`.

**Strategije (djelomično)**
- **Feed / Path Rules (ADR-040):** `PathRuleSet` u `TechnologySettings`; `PathRuleDef(Kind, Threshold, FeedFactor){DistanceBeforeMm, DistanceAfterMm, AppliesTo}`; `PathRuleKind{SmallCircle, SharpCorner, SmallHole}`; motor = `IPathRule.Contribute → FeedZone`; `PathRuleProcessor` (komadni feed-profil + MIN + sub-segment split, A-7.1); `ContourClass(Kind, MinSize, MaxSize, Shape, Width, Height, Length, SegmentCount)` — konturni vokabular (A-7.2a/c + A-8.1); `ScopedPathRule`+`RuleScope` (A-7.2b, ukida se u ADR-045); `PathRuleTag` (A-6 preview).
- **Lead policy (ADR-043 refaktor):** `ILeadPolicy` odvojen; `LeadPlacer` (pretraga), `LeadEvaluator` (izbjegava rupe), line/arc lead. **Auto-only** — nema izbora tipa po klasi konture, nema D/A/R/S parametara.
- **Cut order:** `ICutOrderStrategy` (Default, NearestNeighbor).

**Izlaz / infrastruktura**
- `ToolpathProgram/CutSequence/CutMove(+Rule tag)`; `MoveKind{LeadIn,Cut,LeadOut,Overcut}`.
- Fingerprint/cache: `CacheKey.CanonicalTechnology` + `PipelineVersion`; `PartProcessingFingerprint`; base-toolpath cache. Simulacija; postprocesor (Mach3/UCCNC); pause policy.

**Zaključak:** temelji su tu. Ne krećemo ispočetka — samo pazimo da svaki novi komad sjedne na pravo mjesto.

---

## 2. Ciljni model (formaliziran)

```
                    MACHINE
                       │
                       ▼
             MATERIAL + THICKNESS        ← operater bira, CAM nudi odgovarajuću tehnologiju
                       │
                       ▼
                  TECHNOLOGY  (snapshot)
                       │
                  [ QUALITY ]            ← varijanta: Draft / Standard / Fine
                       │
        ┌──────────────┼───────────────────────────────┐
        ▼              ▼              ▼          ▼        ▼
   FEED RULES     LEAD POLICY     CUT ORDER  MICRO-JOINT  HEAT
   (Path Rules)   (ADR-043)                  (workhold)   (order)
        │              │              │          │        │
        ▼              ▼              ▼          ▼        ▼
   FEED PROFILE   TOOLPATH GEOM.   sekvenca   mostići   raspored
        └──────────────┴───────────────┬───────┴────────┘
                                       ▼
                                   TOOLPATH → Preview / Simulation / G-code
```

**Iznad svega — zajednički jezik:**
```
ProcessingContext
├── Machine, Material, Thickness, Quality
├── Contour  (ContourClass)
│   ├── Kind:  Outer / Hole / Open
│   ├── Shape: Circular / Polygonal          ← A-7.2c (NOVO)
│   ├── Width, Height, MinDimension, Area
│   ├── Length, SegmentCount
│   └── …
└── Segment
    ├── Length, Angle-do-susjeda, …
```
`ContourClass` (i širi `ProcessingContext`) postaje **zajednički jezik cijelog CAM-a**: Path Rules ga koriste za feed, Lead Policy za leadove, Cut Order za redoslijed, Micro-joint za držanje, Quality za strategiju. **Ne gradimo novu klasifikaciju po svakoj funkciji.**

---

## 3. Rule engine: `WHEN → THEN` umjesto beskonačnog `PathRuleKind`

**Problem:** trenutni model dodaje pravila kao enum vrijednosti (`SmallCircle`, `SharpCorner`, `SmallHole`, …). To ne skalira — ne želimo 30–50 `PathRuleKind`.

**Cilj (operaterov mentalni model):**
```
KADA:  kontura = Rupa · oblik = Okrugla · promjer ≤ 20 mm
TADA:  brzina = 60 %
```

**Preporučena izvedba — PLOSNAT skup uvjeta (NE stablo/DSL):** `PathRuleDef` evoluira iz „Kind+prag" u skup OPCIJSKIH uvjeta + jedne akcije. `null` = „nije bitno":
```
Rule
├── WHEN  (svi ne-null uvjeti moraju vrijediti)
│   ├── ContourKind?    (Hole/Outer/Open)      ← danas AppliesTo
│   ├── ContourShape?   (Circular/Polygonal)   ← A-7.2c
│   ├── MaxSize?        (dimenzija ≤)           ← danas SmallCircle/SmallHole Threshold
│   ├── MaxAngleDeg?    (oštar kut ≤)           ← danas SharpCorner Threshold
│   ├── CornerDistance? (mm oko vrha)           ← danas A-7.1 Distance
│   ├── MaxSegmentLen?  (kratki segment)        ← budući
│   └── (Material/Thickness su iz konteksta, ne iz pravila)
└── THEN
    └── FeedFactor       ← akcija (za Path Rules)
```

Time se SVE današnje `Kind` vrijednosti + `AppliesTo` + `Distance` **kolabiraju u jedan opći, plosnat, serijalizabilan i fingerprint-friendly model**:
- `SmallCircle` = `{Shape=Circular, MaxSize=T}`
- `SmallHole` = `{Kind=Hole, MaxSize=T}`
- `SharpCorner` = `{MaxAngleDeg=T}`
- `SharpCornerDistance` = `{MaxAngleDeg=T, CornerDistance=d}`
- `RuleScope=Hole` = `{Kind=Hole}`

**Motor ostaje isti** (feed-profil + MIN + sub-segment split iz A-7.1). Mijenja se samo DEFINICIJA (uvjeti umjesto enum-a). Ostaje jednostavno (plosnato, bez ugniježđene logike) — vjerni smo sjevernoj zvijezdi.

**Zašto plosnato, a ne pravi DSL:** puni condition-DSL (I/ILI/grupe) je moćan ali je „SheetCAM+". Plosnati „svi uvjeti I" pokriva sve realne plazma slučajeve, trivijalno se serijalizira i fingerprinta, i operateru je čitljiv kao jedan redak „KADA … TADA …".

Ovo je zaseban ADR (radni naziv **ADR-045 „Unified Rule Model"**), NE mali inkrement, jer mijenja `PathRuleDef` oblik → migracija starih `.ino`, fingerprint, `PipelineVersion`, editor. **Posljedica:** ne ulagati više u `PathRuleKind`-editor UI prije ADR-045 (bio bi throwaway).

---

## 4. Dvije vrste akcija OSTAJU odvojene (zaključano)

Isti `ProcessingContext`, ali NIKAD jedan algoritam:

| Strategija | Akcija | Sloj | Status |
|---|---|---|---|
| **Path/Feed policy** | feed factor, usporavanje, distance-around-corner, mali otvor, kratki segment | Path Rules (ADR-040) | djelomično (A-1..A-7.2b) |
| **Lead/Geometry policy** | tip leada (tangent/perp/arc), lead in≠out, D/A/R/S, izbor po klasi konture, fallback lanac | ADR-043 | refaktor gotov, model TODO |
| **Cut order** | redoslijed, smjer, rupe-prije-vanjske, heat-aware | ICutOrderStrategy | osnovno |
| **Micro-joint** | mostići za držanje (min/max broj, spacing, po površini) | budući | parkirano #95 |
| **Corner geometry** | loop / round-angle (geometrijska transformacija) | ADR-043 obitelj | budući |

Lantek sve zove „Technology" i miješa; naša prednost je čista podjela. **Feed = koliko brzo; Lead/Corner = kako uči/izlazi/zaobljava (geometrija); Cut Order = kojim redom; Micro-joint = kako drži.**

---

## 5. Tehnologija: Machine → Material → Thickness → Technology → Quality

**Cilj:** operater ne slaže „Aluminij 2 mm Everlast52i" kao slučajnu tehnologiju; aplikacija zna `Everlast52i / Aluminij / 2 mm` i nudi odgovarajuću.
```
Everlast 52i
 ├─ Mild Steel → {1.5, 2.0, 3.0, 5.0} mm
 ├─ Stainless  → {2.0, 3.0} mm
 └─ Aluminium  → {2.0, 3.0} mm
```
**Quality kao varijanta tehnologije (NE 12 razina — samo `Draft / Standard / Fine`):** rješava „zašto za isti Al 2 mm nekad želim 1000, nekad 700 mm/min" bez nove tehnologije:
```
Aluminium 2 mm
  Standard → {feed, pierce, kerf, rules, leads}
  Fine     → {feed, pierce, kerf, rules, leads}
```
**Snapshot ostaje svetinja (ADR-031):** machine-default se razriješi U snapshot pri dodjeli dijelu; kasnija promjena machine-defaulta NE mijenja postojeći `Part.Technology` ni stari `.ino`. Ovo je zaseban ADR (radni naziv **ADR-046 „Technology resolution + Quality"**).

Automatsko dodjeljivanje tehnologije iz geometrije (part size → quality) = KASNIJI sloj, tek kad postoji dobar `Machine→Material→Thickness→Technology→Rule engine`.

---

## 6. Što treba PREIMENOVATI / GENERALIZIRATI vs OSTAVITI vs NOVO

**Generalizirati:**
- `ContourClass` (danas interno u Cam, `Kind+MinBound+Length`) → **promaknuti u zajednički CAM tip** (Core ili Sdk), proširen `Shape/Width/Height/Area/SegmentCount`. Koristi ga Path Rules I Lead Policy I Cut Order. *(A-7.2c = SAMO ovo proširenje konteksta — NIJE novi `PathRuleKind`, NEMA UI.)*
- `PathRuleContext` → generalizirati u `ProcessingContext` (dodati Material/Thickness/Machine/Quality uz Contour/Segment).
- `PathRuleDef(Kind,…)` → plosnati `WHEN→THEN` (ADR-045).

**Ostaviti (dobro je):**
- Feed-profil + MIN + sub-segment split motor (A-7.1) — arhitektonski ispravan, ostaje.
- Snapshot/fingerprint/PipelineVersion mehanika — ostaje svetinja.
- `PathRuleTag`/A-6 preview — ostaje (tag postaje „koje pravilo", neovisno o definiciji).
- Razdvojenost leadova od feeda (ADR-043) — potvrđeno ispravno.

**Novo (budući ADR-i):**
- ADR-045 Unified Rule Model (WHEN→THEN).
- ADR-046 Technology resolution + Quality.
- ADR-043 dovršetak: lead selektor po klasi konture + D/A/R/S + fallback lanac + placement constraints (min duljina/radijus, poželjna zona).
- Kasnije: Micro-joint strategy, Heat-aware cut order, Corner loop/round geometrija.

---

## 7. Što NAMJERNO NE preuzimamo iz Lanteka

Velik broj konfig-ekrana; 12 cutting-qualities; njihova terminologija; tehnološke tablice kao crne kutije; stotine machine-parametara; database-heavy konfiguracija; ručno podešavanje onoga što engine može izračunati; deset mjesta gdje se ista postavka overrida; punch/turret/nibble; multitorch; bevel 5-osi.

---

## 8. Predloženi redoslijed (svaki uz zaseban GO, standardni ritam)

1. **A-7.2c — proširenje `ContourClass`** (Shape: Circular/Polygonal + Width/Height/Area/SegmentCount). Reframe: obogaćivanje ZAJEDNIČKOG konteksta, ne novi rule-kind, bez UI. Jeftino, additivno, odmah korisno svima. **Sigurno napraviti prije velikog pivota.**
2. **ADR-045 — Unified Rule Model (WHEN→THEN)** — kolaps `PathRuleKind`+`AppliesTo`+`Distance` u plosnate uvjete; migracija `.ino`; fingerprint/PipelineVersion; editor „KADA/TADA". Motor ostaje.
3. **ADR-043 — Lead model** (`LeadSpec` D/A/R/S, in≠out, selektor po `ContourClass`, fallback lanac, placement constraints). Konzumira isti `ProcessingContext`.
4. **ADR-046 — Technology resolution + Quality** (Machine→Material→Thickness→Technology→Quality, snapshot očuvan).
5. Kasnije: corner loop/round (geometrija), micro-joints, heat-aware cut order, auto-tech-assignment.

**Napomena o riziku:** ako idemo na ADR-045 (WHEN→THEN) uskoro, NE ulagati u daljnje `PathRuleKind` vrijednosti ni njihov editor — bili bi throwaway. Zato A-7.2c radimo kao ČISTO context-proširenje (bez novog kinda/UI-ja), a rule-model mijenjamo odjednom u ADR-045.

---

## 9. Otvorene odluke — ZAKLJUČANO

Sve 4 potvrđene: (1) plosnati `WHEN→THEN` je cilj ADR-045; (2) A-7.2c = samo `ContourClass` proširenje; (3) Quality = `Draft/Standard/Fine`; (4) redoslijed A-7.2c → ADR-045 → ADR-043 → ADR-046. Direktiva: ADR-045 = opći uvjetni engine, BEZ spajanja odgovornosti (v. zaglavlje).

---

## 10. Geometrijski vokabular v1 (ZAKLJUČANO — FACT → CONDITION → ACTION)

Zajednički vokabular koji `WHEN→THEN` (i budući leadovi/cut-order) SAMO konzumiraju. Rule engine ne izračunava geometriju — samo `FACT ≤ THRESHOLD`.

**ČINJENICE (facts):**
```
ContourClass:  Kind · Shape · Width · Height · MinSize=min(W,H) · MaxSize=max(W,H) · Length · SegmentCount
CutMove:       GeometryKind(Line/Arc) · ArcDiameter=2R · MoveLength
CornerGeometry:InteriorCornerAngle (start/end spoj)
```
**v1 UVJETI (WHEN; samo `≤`; svi ne-null AND):** `Kind? · Shape? · MinSize? · MaxSize? · ArcDiameter? · CornerAngle?`
**v1 AKCIJA (THEN):** `FeedFactor · DistanceBeforeMm · DistanceAfterMm` (udaljenost oko kuta = doseg akcije, NE uvjet).

**Zaključane odluke:**
1. v1 uvjeti = gornji skup (bez `MaxSegmentLength`, `Area`, `Orientation`, `MoveDirection`, pojedinačni `Width/Height` kao uvjeti).
2. Material/Thickness/Quality NISU per-rule uvjeti — oni određuju Technology kontekst u kojem ruleset postoji (ADR-046).
3. `ContourClass.MinBoundMm → MinSize` + dodan `MaxSize`. Semantika: `SmallHole ≡ {Kind=Hole, MinSize ≤ T}` (min-semantika A-7.2a OČUVANA).
4. Odgođene činjenice/uvjeti dodaju se SVJESNO tek kad konkretna funkcija zatraži.
5. Komparatori v1 = samo `≤`.

**Preslikavanje starih pravila (za ADR-045 migraciju):**
```
SmallCircle(T,f)        → {ArcDiameter ≤ T}            · Feed=f
SharpCorner(T,f)        → {CornerAngle ≤ T}            · Feed=f
SharpCornerDist(T,dB,dA,f)→ {CornerAngle ≤ T} · Feed=f · DistBefore=dB · DistAfter=dA
SmallHole(T,f)          → {Kind=Hole, MinSize ≤ T}     · Feed=f     (NE MaxSize!)
AppliesTo=Hole          → {Kind=Hole}
```
