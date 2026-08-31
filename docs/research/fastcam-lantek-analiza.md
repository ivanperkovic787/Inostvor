# Analiza FastCAM/Lantek (fcam2000.chm) → primjenjivo na INOSTVOR

Izvor: `fcam2000.chm` (Lantek Expert / FastCAM-obitelj help, 2008). Sadrži DVA svijeta: **probijanje** (punch/nibble/turret/stroke/clamps — NIJE naša domena) i **rezanje** (plasma/laser/waterjet/oxy). Ova analiza gleda SAMO rezni dio i mapira ideje na INOSTVOR arhitekturu. **Ne kopiramo ni Lantek ni SheetCAM** — uzimamo koncepte i slažemo ih u naš model (Geometry → CAM → Path Rules → ToolpathProgram → Postprocessor).

Napomena: tijelo tema je LZX-komprimirano; zaključci su izvedeni iz strukture tema/slika (imena datoteka su vrlo opisna), ne iz doslovnog teksta.

---

## 1. Središnji koncept koji vrijedi posuditi: „QUALITY" (imenovani recept reza)

Lantek se vrti oko pojma **Quality** — imenovani skup parametara reza (brzina/struja/visina/lead/kompenzacija) koji se **dodjeljuje PO KONTURI**. Vidljivo kroz `Qualitydependent`, `allonequality`, `examplesqualities`, kriteriji `crittool`/`critmatr` (po alatu/materijalu), tehnologijski izbornici.

Kako se to preslikava na INOSTVOR (bez kopiranja):
- Već imamo `TechnologySettings` (po materijalu+debljini+stroju, ADR-034) i `PathRules` (feed policy). „Quality" bi bio **imenovani recept iznad toga**, dodjeljiv po konturi/klasi konture.
- Poklapa se s tvojom idejom „default pravila po stroju, editabilna": Quality = default recept; korisnik ga overrida po dijelu/konturi.
- **Naša izvedba:** ne novi paralelni sustav — `TechnologySettings` + `PathRuleSet` VEĆ su recept; treba samo (a) više recepata po tehnologiji i (b) dodjelu recepta po klasi konture (rupa/vanjska — A-7.2b `RuleScope` je već pola puta).

**Vrijednost: VISOKA. Trošak: srednji.** Prirodni nasljednik A-7.2b i „machine-default rules" (A-7.5).

---

## 2. Leadovi — najbogatiji dio, ide u ADR-043 (geometrija, NE feed)

Teme: `entrsal` (entradas/salidas = ulazi/izlazi = leadovi), `leadtypes`, `leads`, `entrsalmanual`, `semiautled` (poluautomatski lead), `movelead`/`moveleadmj`, `changeinipoint` (promjena početne točke), `Modifyin-outs`, `avoidholes`/`partsholes`/`destroysheetholes` (lead izbjegava rupe), `cyclesonleads`, `automaticcyclelead`.

Za INOSTVOR (ADR-043 lead policy krak):
- **Tipovi leada** (`leadtypes`): tangentni luk / okomiti / ravni / bez leada. INOSTVOR ima line/arc lead; formalizirati IZBOR tipa.
- **Lead po klasi konture:** rupa dobiva drukčiji lead od vanjske (Lantek to radi kroz Quality). INOSTVOR: `ILeadPolicy` bira tip po `ContourClass` (A-7.2a groundwork postoji).
- **Ručni/pomakni lead** (`entrsalmanual`, `movelead`, `changeinipoint`): korisnik ručno postavi/pomakne točku proboda. INOSTVOR nema; vrijedan UX (posebno kod tankih mostova gdje auto-lead griješi).
- **Lead izbjegava rupe** (`avoidholes`): INOSTVOR VEĆ ima (LeadEvaluator provjerava sve prstenove). ✅ paritet.

**Vrijednost: VISOKA. Trošak: srednji–visok.** Sve pripada ADR-043, NE Path Rules (leadovi = geometrija).

---

## 3. Kutovi — loop/finish corners (dio geometrija, dio feed)

Teme/slike: `finishcorners`, `crcorner` (corner radius), `cornerdirection`, `Menus/grids - four corners`, `Chamferedsheetcorner`.

Za INOSTVOR:
- **Corner loop / finish corner:** kod debljih ploča, na oštrom kutu se ubaci mala petlja (loop) da baklja zaokruži kut bez zaostajanja — GEOMETRIJSKA izmjena putanje. INOSTVOR: A-7.1 već rješava FEED oko kuta; loop je komplementaran GEOMETRIJSKI zahvat (ADR-043 ili zaseban).
- **Corner radius:** zaobljavanje oštrih kutova radijusom (kvaliteta reza). Geometrija.

**Vrijednost: srednja–visoka (deblje ploče). Trošak: srednji.** Geometrija → ADR-043 obitelj, ne Path Rules.

---

## 4. Pierce cikli — višestepeni proboj za debele ploče

Teme: `automaticcyclelead` → `deepmore`, `drillcyclebreakingmore`, `simpledrillmore`, `specialprecutmore` (precut/pilot), `center`.

Za INOSTVOR:
- **Precut / pilot pierce:** kod debele ploče proboj se radi u više koraka ili s pilot-lukom prije punog reza. INOSTVOR ima `PierceTime` ali ne i višestepeni pierce.
- **Pierce off-part (proboj izvan komada):** proboj na otpadnom dijelu pa ulazak — smanjuje oštećenje ruba. Povezano s lead-in izborom.

**Vrijednost: srednja (samo deblje ploče, plazma > 8–10 mm). Trošak: srednji.** Ide u tehnologiju + postprocesor (ADR-042).

---

## 5. Kerf kompenzacija — softverska vs strojna (G41/G42)

Teme/slike: `compensation`/`compenst`, `cncompensation` (CNC/strojna), `systemcompensation` (softverska), `compensationcommoncut`.

Za INOSTVOR:
- INOSTVOR radi **softverski kerf offset** (Clipper2, M5). Lantek nudi IZBOR: softverski offset ILI strojni G41/G42 (kontroler kompenzira).
- **Naša izvedba:** ovo je opcija POSTPROCESORA (ADR-042) — „emitiraj G41/G42 umjesto offseta". Korisno za korisnike čiji kontroler to voli; rizično (kontroler-ovisno). Niži prioritet.

**Vrijednost: niska–srednja. Trošak: srednji.** ADR-042 postprocesor opcija.

---

## 6. Cut order / sekvenca — više strategija

Teme/slike: `ordercontours`, `changezigzag`, `cutsense` (smjer reza), `contincutsem` (kontinuirani rez), `commoncutorder`, `Orderwindow`.

Za INOSTVOR:
- INOSTVOR ima `ICutOrderStrategy` (Default + NearestNeighbor). Lantek nudi: zigzag, rupe-prije-vanjske (već imamo implicitno), smjer reza (CW/CCW izbor), ručno preuređivanje redoslijeda.
- **Rupe prije vanjskog obrisa** je KRITIČNO pravilo (već ga poštujemo). Formalizirati kao eksplicitnu strategiju + dati korisniku ručno preuređivanje.

**Vrijednost: srednja. Trošak: nizak–srednji.** Proširenje postojećeg `ICutOrderStrategy`.

---

## 7. Marking / scribe pass — zaseban prolaz označavanja

Slike: `allmarks`, `markers`, `text`/`movetext`.

Za INOSTVOR:
- Odvojeni prolaz niske snage za označavanje (linije savijanja, oznake, tekst) prije/nakon reza. Plazma to radi „marker" načinom (niska struja).
- INOSTVOR nema koncept ne-reznog prolaza. Novi `MoveKind.Mark` + gejtanje po `MachineCapability.Marker` (već postoji capability!).

**Vrijednost: srednja (ovisi traži li Ivan označavanje). Trošak: srednji.** Model + postprocesor.

---

## 8. Cost & time — konfiguracija procjene

Teme: `cfgcoste` (trošak), `cfgtiemcorte`/`cfgtiemp` (vrijeme reza), `calctiempos` (Circular/Linear cut time).

Za INOSTVOR: već parkirano kao **ADR-038 (Calculation & Cost Report)**. Lantek potvrđuje smjer: vrijeme reza po tipu (linearni vs kružni), pierce vrijeme, rapid, + cijena po satu/materijalu. INOSTVOR već ima `ToolpathStatistics` (cut/rapid/pierce time) — ADR-038 samo dodaje cijenu.

**Vrijednost: srednja–visoka (ponude kupcima). Trošak: nizak (temelj postoji).**

---

## 9. Već parkirano u INOSTVOR — Lantek potvrđuje vrijednost

- **Micro-joints / tabs** (`Rounded or chamfered micro-joints`, `microjointgeometry`, `mjlead`) → INOSTVOR task #95. Lantek ima rounded/chamfered mikro-spojeve + mj-na-lead.
- **Common cut / zajednički rez** (`commoncut`, `commoncutgrid`, `compensationcommoncut`) → INOSTVOR task #96.
- **Remnant / ostatak lima** (`dtsretal`, `offsetdestroyremnant`, `remnantline`) → INOSTVOR task #97.

Sve tri su realne, provjerene funkcije — potvrda da parkirane ideje vrijede.

---

## 10. Nesting — ideje za kasnije

Teme: `trueshapenestingex` (true-shape), `Sheetturnover` (okretanje lima), `Partlisttable`/`Orderwindow` (lista dijelova/narudžbi), `minspace`/`tolerance`/`protruding` (razmaci), `avoidholes` (umetanje u rupe većih dijelova).

Za INOSTVOR: imamo shelf nesting (pravokutni). Lantek: true-shape (obris-uz-obris), umetanje malih dijelova u rupe velikih, okretanje lima. Sve VISOK trošak. Za daleko kasnije.

---

## 11. Što NAMJERNO IGNORIRAMO (nije naša domena)

- **Punch/turret/nibble/stroke** (`punch*`, `nibble*`, `turret`, `stroke*`, `amarres`/clamps, `estacang`) — probijanje, ne rezanje.
- **Multitorch** (`multitorch`, `Commoncutmultitorch`, `2torch`) — više baklji; INOSTVOR je jedno-baklja.
- **Bevel/chamfer 5-osi** (`chaflans`, `Chamferedsheetcorner`) — zakošeni rez, izvan opsega.
- **Image vectorization** — CAD import tema (djelomično ADR-039), ne CAM.

---

## 12. Preporučeni redoslijed za INOSTVOR (svaki uz zaseban GO)

Rangirano po CAM vrijednosti za JEDNO-baklja plazmu + uklopivosti u postojeću arhitekturu:

1. **A-7.2c — Contour shape (okrugla/poligonalna rupa)** — jeftino proširenje `ContourClass`; hrani i Path Rules i buduće leadove. (Već dogovoreno kao sljedeći mali korak.)
2. **ADR-043 lead-tipovi po klasi konture** — tip leada (tangent/perpendikular/ravni) ovisno o rupa/vanjska; ručni pomak leada. Najveći praktični dobitak kvalitete; geometrija, odvojeno od feeda.
3. **„Quality" recepti + machine-default rules (A-7.5)** — imenovani recept (Technology+PathRules) dodjeljiv po konturi, s default po stroju. Uklapa Lantek-stil bez kopiranja.
4. **ADR-038 Cost/time report** — temelj (`ToolpathStatistics`) postoji; dodati cijenu.
5. **Corner loop (deblje ploče)** — geometrijski loop na oštrom kutu; komplementaran A-7.1 feedu.
6. **Marking pass** — ako Ivan koristi označavanje; `MachineCapability.Marker` već postoji.
7. Parkirano (micro-joints / common cut / remnant) — kad dođe njihov red.

**Ključna arhitektonska granica koju čuvamo:** Path Rules = FEED policy; leadovi/loop/geometrija = ADR-043; recepti/quality = Technology sloj; kerf-comp/pierce-cikli/marking = postprocesor (ADR-042). Ne miješati odgovornosti — to je ono što Lantek NE radi čisto (sve mu je „Technology"), a mi možemo bolje.

---

# Dio 2 — Detaljni parametarski nalazi (iz `lantek.pdf`, 666 str., čitljiv tekst)

PDF je pun Lantek Expert help s čitljivim tekstom (za razliku od CHM-a). Potvrđuje i konkretizira gornje. Najvažniji nalaz je **struktura podataka**, ne pojedine funkcije.

## D2.1 Središnja struktura: „Machine → Material/Thickness dependent data"

Lantek stroj drži TABLICE ovisne o **materijalu + debljini**, i u svakoj tablici DEFAULT vrijednosti za SVE:
- **Cutting Parameters:** cutter radius (=kerf/2), **piercing radius** (sigurnosni radijus oko proboja za overlap-provjeru), cut speed, chamfered speed, **corrector za rupe** i **corrector za vanjske** (CNC D-broj za G41/G42, različit za unutarnje/vanjske), „offset by minimum heat" (dodatni razmak protiv pregrijavanja), **„Compensation by quality"** (kompenzacija ovisi o kvaliteti + tipu reza).
- **Lead-in/Lead-out Values:** parametri **D** (duljina), **A** (kut), **R** (radijus luka leada), **S** (mali overlap/preklop lead-outa); **odvojeno za lead-in i lead-out**; ručno postavljanje s „circle angles" snapom (kvadrant 90°/30°).
- **Loop Values:** loop/„round angle" na kutovima za kvalitetu; gejtano „Maximum angle" (npr. 135°) + tip konture + kvaliteta.
- **Micro-joint / Bridge / Chamfer Values:** duljina, max broj, min/max površina dijela za auto, „on corners".

**Zaključak za INOSTVOR:** ovo je točno „**default pravila po stroju, editabilna**" koje je Ivan tražio. Kod Lanteka je SVE (cut params, lead, loop, mj, bridge, chamfer) tablica po materijalu/debljini na STROJU, a bira se automatski i overrida po kvaliteti/konturi.
- INOSTVOR već ima pola: `TechnologySettings` (po materijalu+debljini+stroju, ADR-034) + `PathRuleSet`. Nedostaje: **lead/loop/mj/bridge vrijednosti kao dio te iste tablice** i **„quality" sloj** iznad.
- **Naša izvedba (bolja odgovornost):** ne trpati sve u jedan „Technology" objekt kao Lantek. Zadržati razdvajanje: feed→PathRules, lead/loop→ADR-043 lead/geometry policy, ali **grupirati ih pod imenovani „Quality" recept** koji stroj nudi kao default (A-7.5). Quality = {TechnologySettings + PathRuleSet + LeadPolicy + (kasnije) loop/mj}.

## D2.2 Leadovi — konkretan model za ADR-043

Lantek lead = **D/A/R/S** parametri, **lead-in ≠ lead-out**, tip ovisan o konturi/kvaliteti, ručno postavljanje sa snapom. INOSTVOR trenutno auto-postavlja line/arc lead bez eksplicitnih parametara po tipu.
- **Za ADR-043:** `LeadSpec { LeadType (None/Straight/Arc/Perpendicular), D, A, R, S }`, zasebno in/out, biran po `ContourClass` (rupa vs vanjska). Ručni override + snap je P2 UX.
- **Piercing radius** kao sigurnosni margin oko proboja — INOSTVOR LeadEvaluator provjerava rupe, ali dodati eksplicitni pierce-radius margin je jeftino poboljšanje.

## D2.3 Kutovi — loop / round-angle je GEOMETRIJA (komplement A-7.1)

Lantek „round angle": mekano zaobljavanje kuta radijusom R, gejtano max-kutom (npr. 135°) + tipom konture + kvalitetom → bolji rez bez naglih promjena smjera. „Loop" = petlja na oštrom kutu (deblje ploče) da baklja ne zaostaje.
- A-7.1 (naš) usporava FEED oko kuta; Lantek dodatno mijenja GEOMETRIJU (round/loop). Komplementarno.
- **Za INOSTVOR:** `CornerLoopPolicy` / `CornerRoundPolicy` u ADR-043 obitelji (geometrija), gejtano istim kut-pragom kao A-7.1. Path Rules i dalje samo feed.

## D2.4 „Compensation by quality" i correctori — potvrda za ADR-042

Lantek bira softverski offset ILI CNC corrector (G41/G42), **različit broj za rupe vs vanjske**, ovisno o kvaliteti. INOSTVOR radi softverski kerf; opcija strojnog G41/G42 (s D-brojem po unutarnje/vanjske) je čista **postprocesor (ADR-042)** stvar, gejtana po kvaliteti/konturi. Nizak prioritet, ali potvrđen realan zahtjev.

## D2.5 Ostalo potvrđeno (bez promjene ranga)

- **Bridges** (`a distance`, max length, max number, part area min/max, on corners) → task #96, sada s konkretnim parametrima.
- **Micro-joints** (values + circular/rectangular hole with mj) → task #95.
- **Stop/trap** kod rupa (`Rectangular/Circular hole with stop/trap`) — lead-out „trap" (dwell/overrun) za trosku na rupama; jeftin dodatak lead-out logici.
- **Marks / Marked / All marks** — marking pass (niska snaga), `MachineCapability.Marker` već postoji.
- **Change cutting direction**, **Contour ordering**, **Avoid holes already cut** → cut-order proširenja.
- **Time calculations** (per Circular/Linear cut) → ADR-038.

## D2.6 Revidirana preporuka nakon PDF-a

Nalaz PDF-a NE mijenja rang bitno, ali **pojačava argument za „Quality" sloj** kao okvir koji povezuje sve ostalo. Predloženi redoslijed ostaje:
1. **A-7.2c** (okrugla/poligonalna rupa) — brzi korak, širi `ContourClass`.
2. **ADR-043 lead model** (`LeadSpec` D/A/R/S, in≠out, po klasi konture) — najveći dobitak kvalitete; sada imamo konkretan parametarski model iz Lanteka.
3. **A-7.5 „Quality" recepti + machine-default** — imenovani recept {Technology+PathRules+LeadPolicy} kao default stroja, override po konturi/kvaliteti. Ovo je „Lantek-stil" bez kopiranja i bez miješanja odgovornosti.
4. **Corner loop/round** (ADR-043 geometrija) — komplement A-7.1.
5. **ADR-038** cost/time; **ADR-042** correctori/kerf-comp opcije; marking pass; parkirano (mj/common-cut/remnant).

Ostaje granica: Lantek sve zove „Technology"; mi držimo feed / lead-geometriju / recept / postprocesor odvojeno — to je naša prednost.
