# Inostvor — V2: pregled funkcionalnosti i stanja proizvoda

Revizija: **2026-10-11 (d)** — dopuna (c): uređivanje verzionirane kopije u JOB-u, značenje spremanja, G5, dva kolosijeka. Ovaj dokument je **pregled
stanja proizvoda**; plan implementacije, odluke, kriteriji prihvaćanja i testovi su u `ROADMAP-FAZE.md`. Oba dokumenta
koriste iste oznake statusa i iste nazive faza: **G** (vlasništvo i identitet geometrije u JOB-u), **B** (nesting),
**C0–C8, C10** (CAD), **F2–F6** (formati), **T** (TEXT), **R** (proizvodna pravila), **D** (demo).

## Sažetak

- **Pravilo (doneseno):** DXF/DWG = gola geometrija; `.ino`/JOB = proizvodni dio (geometrija + tehnologija i ostali
  proizvodni podaci). JOB ima **vlastitu kopiju** geometrije; izvorna datoteka se nikad ne mijenja automatski.
- **Spremanje geometrije iz JOB-a (doneseno):** Spremi u JOB (zadano) · Spremi u izvornu DXF/DWG datoteku · Spremi
  geometriju kao…; spremanje JOB-a i vanjske datoteke su odvojene radnje; izvana izmijenjen izvor → upozorenje, nikad
  tiho prepisivanje. Datoteka spremljena iz INOSTVOR-a uvozi se u bilo koji JOB kao novi `Part`; tehnologija po
  postojećim pravilima (DXF/DWG je ne nosi). Status: ⬜ — plan G, C5.
- **INOSTVOR CAD (doneseno):** funkcionalna i vizualna kopija AutoCAD LT 2000/2002 (izbornici i trake gore, alati
  lijevo, tamni model-space, svojstva desno, naredbeni redak dolje, SNAP/GRID/ORTHO/OSNAP), gumb CAD. Dva konteksta:
  samostalni dokument (Novi/Otvori/Spremi/Spremi kao, bez JOB-a) i „Uredi" dio iz JOB-a. Status: 📝 — plan C0–C10.
- **Nalaz iz koda (P7, ❔):** do prvog spremanja projekta JOB gradi geometriju iz **izvorne datoteke na disku**, a
  spremanje kopira njezin trenutni sadržaj; izvorna putanja se pri spremanju ne čuva. To se rješava prije CAD-a (G2, G3).
- **DWG:** čitanje planirano (F2, ACadSharp MIT, 🔬); spremanje u DWG **nije obećano** bez testa kompatibilnosti
  (F3, O13) — do tada Spremi kao DXF. **SVG:** uvoz/izvoz kao razmjena, nije nativni format.
- Jezgra (dio → tehnologija → putanja → G-kod), Single Part i Nesting (N5, N6.0, N6.1) su ✅.

## Oznake statusa (iste u `ROADMAP-FAZE.md` §1.1)

✅ Potvrđeno (kod u toku aplikacije + automatizirani test + zabilježen gate) · 🟢 Implementirano, slabije provjereno ·
🟡 Djelomično · 📝 Predloženo (samo ADR/roadmap) · ⬜ Nije implementirano · ⚖️ Odluka vlasnika · 🔬 Istraživanje ·
❔ Nije potvrđeno. Zadnji zabilježeni gate: 2586 prolaznih, 0 grešaka (2026-10-10). Ova revizija nastala je čitanjem
koda i testova; build, testovi i Git nisu pokretani.

## Stanje po područjima

| Područje | Status | Dokaz (putanja · klasa/metoda · test) | Faza |
|---|---|---|---|
| Model dijela i izvori | ✅ | `Core/Model/Project/Part.cs` — `PartSourceKind { Dxf, Shape }` | — |
| Gradnja geometrije DXF dijela | ✅ (iz datoteke svaki put, uz cache po fingerprintu) | `Core/Services/PartGeometryResolver.ResolveDxf` → `IDxfImporter.Import(SourcePath)`; `CachingPartProcessor` | — |
| Kopija DXF bajtova u `.ino` | ✅ uz rizike P5, P7 | `Data/Project/ProjectStore.cs`; `ProjectStoreTests.RoundTrip_DokumentIDxfBajtoviOcuvani` | G1, G2 |
| JOB neovisan o izvornoj datoteci prije prvog spremanja | ✅ G2 | `AddDxfPartCore` postavlja `SourcePath` = izvorna putanja; resolver čita s nje | G2 |
| Izvorna putanja / provenance nakon spremanja | ✅ G3 | `ProjectStore.SaveAsync` zamjenjuje `SourcePath` imenom unosa | G3 |
| Identitet izvora (isto ime, različit sadržaj) | ✅ G1 | Unos `dxf/<FileName>`, raspakiranje s `overwrite: true`; nema testa | G1 |
| Oznaka „izvor promijenjen" i ponovni uvoz | ✅ oznaka (G4); ponovni uvoz ⬜ (O3) | — | G4 |
| Uređivanje geometrije dijela u JOB-u neovisno o izvoru | ⬜ | Mijenjaju se samo nul-točka, rotacija pripreme, izostavljene konture | C5a |
| Verzije geometrije dijela u JOB-u (zamjena, Undo, čišćenje pri spremanju) | ✅ (zamjena, Undo) | `JobViewModel.ReplacePartGeometry` (commit `f7b53c3`, 17 testova u gateu), provjereno u kodu 2026-10-23. Nema UI poziva (C5); sudar s drugim komadom i mjerenje brzine pisanja nisu pokriveni; čišćenje starih verzija pri spremanju nije provjereno | G5 |
| Spremi u JOB / u izvornu / geometriju kao… (neovisne radnje, FAZE §2.5) | ⬜ | — | C5a, C5b |
| Fingerprint i cache | ✅ | `PartFingerprintService.Compute`; `PartFingerprintTests`, `Adr035ToolpathFingerprintTests` | — |
| Undo/Redo JOB-a | ✅ | `UndoCoordinator`; `UndoCoordinatorTests`, `NestingUndoTests` | — |
| Nespremljene izmjene (projekt) | ✅ | `ProjectSession.IsDirty`, `UnsavedChangesChoice` | — |
| JOB uvoz DXF-a | ✅ | `MainViewModel.OpenDxfAsync` → `JobViewModel.AddDxfPart` + klasifikacija (ADR-033) | F5 proširuje |
| DXF uvoz 2000+ | ✅ | `NetDxfImporter`; `Import.NetDxf.Tests`, `ByVendorRegressionTests` | — |
| DXF R12/R13/R14, „entities-only" | ⬜ | Odbija se; `NetDxfImporterCurveAndInvalidTests.R12_JasnaGreskaBezIznimke` | F6 |
| DXF zapis geometrije | 🟡 | Samo `NetDxfMarkerExporter` (ADR-029) | C1 |
| DWG čitanje | ⬜ | — | F2 (🔬) |
| DWG pisanje | ⬜ / ⚖️ | — | F3 (O13) |
| SVG uvoz / izvoz | ⬜ | — | F4 / F4b |
| Objedinjeni „Uvezi DXF/DWG/SVG…" | ⬜ | Danas samo DXF | F5 |
| Samostalni CAD dokumenti | ⬜ | Aplikacija zna samo za `.ino` (`ProjectSession`) | C1, C2 |
| Pošalji u aktualni JOB | ⬜ | — | C5c |
| Izostavljanje kontura | ✅ | `Part.ExcludedContourIds`; `ContourSelection`; `ContourSelectionTests`, `SinglePartPanelViewModelTests` | (O17 nakon izmjene geometrije) |
| Redoslijed rezanja — dio / lim | ✅ | `CutOrderStrategyTests`; `SheetCutOrderStrategyTests`, `ProjectStoreTests.RoundTrip_CutOrderStrategyId_IRedPrezive` | — |
| Zadana strategija lima u profilu | ⬜ | `NestingProfile` nema to svojstvo | R2 |
| Redoslijed na stvarnom stroju | ❔ | Nema zapisnika | R1 |
| Kolizija leadova sa susjednim komadima | ❔ / ⬜ | Kod nije pronađen | R3 |
| Postprocesori Mach3, EC300 | ✅ | `Mach3PostPlugin`, `Ec300PostPlugin`; golden `mach3_*.tap`, `ec300_basic.tap` | — |
| Postprocesor UCCNC | 🟢 | `UccncPostPlugin`; bez golden datoteke; ručni izvoz 2026-10-10 | — |
| Nesting | ✅ | N5, N6.0, N6.1; `NestingFillGroupTests`, `SheetFillPlannerTests` | — |
| G-kod lima i razlozi blokade | ✅ | `SheetGCodeReadinessEvaluator`; `SheetGCodeReadinessTests`, `NestingGCodeExportTests` | — |
| Nesting i izostavljene rupe (ručno) | ⚖️ | `PlacedMetal.From` ne poznaje `ExcludedContourIds` | B2 (O7) |
| Naslov grupe / stari naziv stroja | ⚖️ | `ManufacturingGrouping.DisplayName` nad snimkom | B1 (O8) |
| N6.2 dijalog | ⬜ | — | B3 |
| Traka limova | 🟡 | VM postoji; XAML ruši XamlCompiler | B4 |
| Radni prostori, canvas, odabir | ✅ | `WorkspaceMode`; `CanvasView`; `ContourSelection`; `SceneRenderer`; `MainViewModelTests` | C2 ponovno koristi |
| ADR-037 „Uredi" | 🟡 | `PartModuleContextMenu.cs`: `IsEnabled = false` | C5a |
| INOSTVOR CAD (AutoCAD LT 2000/2002) | 📝 | ADR-039 §3 (PROPOSED); nema koda | C0–C10 |
| TEXT, fontovi | 📝 | ADR-039 §4; nema koda; SkiaSharp 3.119 u `Rendering`/`App` | T1–T4 |
| Stencil / Auto Bridge | 📝 | ADR-039 §4; `RepairKind.BridgeIslands` je samo prijedlog Reviewa | T5 |
| Mikro-spojevi / kalkulacija / mm–inch | 📝 | ADR-044 (#95) / ADR-038 / ADR-041 | — |

## Otvorene odluke vlasnika
O1–O19 s opcijama i preporukama su u `ROADMAP-FAZE.md` §3.2; što se predlaže zaključati sada, a što ostaje otvoreno,
u §3.2a. Ključne: O1 oblik JOB-ove kopije (smjer: verzionirani DXF, potvrda nakon G5), O3 ažuriranje iz izmijenjenog
izvora, O13 DWG spremanje, O17 izostavljene konture nakon izmjene (preporuka: preslikavanje po geometrijskom potpisu),
O18 oznaka „izvor promijenjen", O19 tri radnje spremanja su neovisne; „Spremi kao" ne mijenja vezu dijela.

---

# Povijesni backlog (izvorni tekst, s oznakama statusa)

Tekst ispod je izvorni V2 backlog; ništa nije obrisano. Uz provjerene stavke dodan je redak „Status" s dokazom.

Zabilježene ideje i odgođene stavke za nakon RC1. **RC1 se ne proširuje ovime** —
fokus RC1 je kvaliteta, stabilnost i pouzdanost (vidi RC1 plan). Stavke se ovamo
upisuju čim se pojave da se ne izgube; redoslijed nije konačan.

## Tema: Sheet & Placement (postavljanje na lim)

Temelj za nesting; rotacija i skaliranje dijele isti mehanizam "transform dokumenta
→ regeneracija cjevovoda s istim tehnološkim parametrima".

- **Extents okvir + dimenzije lima.** Pri učitanju ocrtati pravokutnik oko crteža
  (minimalni potreban lim) i ispisati: dimenzije lima i udaljenost nul-točke od
  donjeg lijevog kuta. Čisti prikaz — `RenderScene.Bounds` već postoji, ne dira
  geometriju. NAJJEFTINIJA stavka; kandidat za prvi V2 inkrement.
  **[Status 2026-10-10: ✅ ADR-020 — `SceneRenderer.DrawReference`; `SceneRendererReferenceTests`.]**
- **Rotacija crteža.** Zakretanje radi povoljnijeg smještaja na lim. Transform
  dokumenta → undoable (`IUndoableCommand`) → regeneracija putanje. Persistira se
  u projekt.
  **[Status 2026-10-10: 🟡 rotacija postoji kao ORIJENTACIJA, ne kao transform dokumenta: Single Part
  `Part.RotationDegrees` (`ProjectStoreTests.RoundTrip_PartRotationDegrees_Ocuvana`) i rotacije komada na limu
  (Nesting, kontekstni izbornik).]**
- **Skaliranje (%).** Skaliranje geometrije prije ili nakon izračuna putanje;
  rekalkulacija s ISTIM tehnološkim parametrima (cjevovod to već radi na promjenu
  ulaza). Undoable, persistira se.
  **[Status 2026-10-10: ⬜ nije pronađeno — `Part` nema svojstvo skale.]**
- **Pozicija/offset nul-točke** na limu (ide uz gornje).
  **[Status 2026-10-10: ✅ ADR-021 nul-točka dijela (`PartOriginCommandsTests`) i nul-točka lima
  (`SheetWorkOriginAnchorTests`, `ProjectStoreTests.RoundTrip_WorkOrigin_Prezivi`).]**

Napomena: rotacija+skaliranje+pozicija = "placement transform" po dijelu — izravan
prethodnik automatskog nestinga i višestrukih limova.

## Tema: Katalog oblika (rezanje bez CAD-a)

Korisnik odabere PARAMETARSKI oblik iz kataloga i zada dimenzije — bez DXF-a.
Arhitektonski: template generira `Contour`(e) izravno i uvodi ih u POSTOJEĆI
cjevovod (kerf, leadovi, Manufacturing Review, G-kod), zaobilazeći import.
Katalog je otvoren skup (novi oblici bez izmjene jezgre — isti obrazac kao
`ICutOrderStrategy`/`ILeadStrategy`).

Početni oblici: krug, kružni prsten, pravokutnik sa zaobljenim kutovima
(r=0 → oštri kut), … (proširivo: elipsa, poligon, utor/slot, prirubnica s
rupama). Svaki oblik = `IShapeTemplate` s parametrima + validacijom (npr.
unutarnji promjer prstena < vanjski).

**Referenca — Burny 25 (53 standardnih oblika, ugrađeni katalog starog kontrolera).**
Zadržati kao inspiraciju za skup oblika, ALI s ključnom razlikom u dizajnu: Burny u
svaki oblik gura i lead-in/out, kerf, smjer reza i scrap (razmak). Inostvor to čisto
razdvaja — **template daje SAMO dimenzije/geometriju**, a lead, kerf, smjer i razmak
dolaze iz tehnologije + pipelinea. Zato naši parametri oblika ostaju minimalni.
- Kandidatski oblici (biramo, NE svih 53): pravokutnik (sa/bez zaobljenja), krug,
  prsten, **prirubnica** (Burny Shape 8: vanjski ⌀ + opcionalna centralna rupa +
  N vijaka na bolt-krugu, broj 0–99 → generalizacija "pločice s rupama"), obround,
  trokut/gusset, C-prsten (split ring). "Broj rupa" = cijeli parametar (`IsInteger`).
- NE kloniramo Burnyjevu desnu stranu (repeat/chain/rip/plate-side = brzi nesting na
  stroju) — to kod nas radi zaseban nesting engine, ne oblik.

## Tema: Editori (uređivanje podataka, ne geometrije)

- **Editor Technology Libraryja** — PRVA V2 stavka (dogovoreno): kerf, feed, pierce,
  lead stilovi (Line/Arc/…) + duljine, overcut, strategija redoslijeda. Sva
  infrastruktura (`TechnologySettings`, `ITechnologyRepository`, persistencija)
  već postoji; fali samo XAML panel + izmjene kroz `IUndoableCommand`. Preduvjet
  za rad na više debljina lima.
  **[Status 2026-10-10: ✅ `TechnologyLibraryView.xaml` + `TechnologyLibraryViewModelTests`.]**
- **Editor Machine Profilea** — radno područje, visine (SafeZ/Pierce/Cut),
  postprocesor, ProbeMacro. `MachineProfileManagerViewModel` već postoji.
  **[Status 2026-10-10: ✅ `MachineProfileEditorViewModel` + predložak u `PropertiesView.xaml`;
  `MachineProfileEditorTests`, `MachineProfileEditorFieldsTests`.]**
- **Grafički editor postprocesora** — uređivanje `GCodeDialect` (deklarativni
  record je namjerno projektiran za ovo).
- **About dijalog** — `AboutInfo` model gotov, fali XAML.
  **[Status 2026-10-10: 🟡 i dalje: `ViewModels/AboutInfo.cs` postoji, XAML nije pronađen.]**

## Tema: CAM asistent (Apply popravaka — ADR-007 V2 dio)

RC1 daje dijagnostiku i prijedloge; V2 daje interaktivnu primjenu kao
`IUndoableCommand` po svakom `RepairKind`:

- **BridgeIslands** — spoji otoke jednim rezom kroz kanal (jedan pierce).
- **MergeIslands**, **WidenChannelToKerf**, **RemoveTinyHole**, **ReplaceWithSingleSlot**.
- **ExcludeFromCutting Apply** — puni per-contour override (RC1 već ima osnovni
  REZATI/NE REZATI; V2 širi na sve prijedloge i UI).
  **[Status 2026-10-10: 🟡 izostavljanje kontura je potpuno (Validation panel + grafički odabir u Single
  Partu, `ContourSelectionTests`, `SinglePartPanelViewModelTests`); primjena OSTALIH prijedloga nije.]**
- **Prepoznavanje pomoćnih linija** heuristikom (layer, duljina preko dijela,
  otvorenost) → automatski prijedlog "ne reži".

## Tema: Simulacija i vizualizacija

- **Vizualna simulacija rezanja** + **prikaz konačnog proizvoda**: obojati
  unutrašnjost izreska i originala radi usporedbe (preklop), da operater vidi što
  stvarno ostaje nakon reza vs DXF.
- **Live Machine Monitor** — telemetrija stroja (pozicija, faza) hrani isti
  `SimulationState` (M6 arhitektura to predviđa).

## Tema: Nesting i materijal

- **Automatski nesting** (KD/R-Tree dolaze ovdje — `ISpatialIndex` postoji).
  **[Status 2026-10-10: ✅ `RowSheetArrangeStrategy` i `NfpSheetArrangeStrategy`; `RowSheetArrangeStrategyTests`,
  `NfpSheetArrangeStrategyTests`, `NfpArrangeContractTests`.]**
- **Tabs / micro-joints** (mostići da dio ne ispadne).
- **Ostatci limova (Remnants).**
- **Višestruki limovi u projektu.**
  **[Status 2026-10-10: ✅ N6.0/N6.1 — `SheetFillPlanner`, Popuni; `SheetFillPlannerTests`, `NestingFillGroupTests`.]**
- **Napredne strategije rezanja** (Left-to-Right, Grid, Minimal-Rapids/TSP,
  Custom-User-Order — `ICutOrderStrategy` otvoren skup).
  **[Status 2026-10-10: 🟡 na razini dijela: `DefaultCutOrderStrategy`, `NearestNeighborCutOrderStrategy`
  (`CutOrderStrategyTests`); na razini lima: Manual, RowByRow, ZigZag, NearestNeighbor (`SheetCutOrderStrategyTests`,
  `ProjectStoreTests.RoundTrip_CutOrderStrategyId_IRedPrezive`). TSP/Minimal-Rapids nije pronađen.]**

## Tema: Import / Post / Plugini

- **R12/R13/R14 importer plugin** — stari "entities-only" i R12 DXF-ovi (netDxf ih
  ne čita; kontrakt `IImportPlugin` spreman). Otkriveno na New.dxf, DXFPAR10.DXF.
  **[Status 2026-10-10: ⬜ i dalje: `NetDxfImporter` odbija < AutoCad2000 jasnom porukom
  (`NetDxfImporterCurveAndInvalidTests.R12_JasnaGreskaBezIznimke`). Vidi `ROADMAP-FAZE.md` faza F6.]**
- **Dodatni postprocesori** — LinuxCNC, GRBL, Fanuc, Haas, Mach4, Siemens…
  (svi kao ravnopravni `IPostProcessorPlugin`).
  **[Status 2026-10-10: 🟡 uz Mach3 postoje UCCNC i EC300 (`inostvor.post.uccnc`, `inostvor.post.ec300`);
  golden datoteke postoje za Mach3 i EC300, za UCCNC ne (2026-10-11).]**
- **Plugin loader** (AssemblyLoadContext, izolacija, manifest — V3 po arhitekturi,
  ali kontrakti dokazani od RC1).

## Sitnije (otkriveno tijekom RC1 Faze 4)

- ~~Izvještaj o skraćenim/izostavljenim leadovima~~ — RIJEŠENO u RC1
  (`ILeadDiagnostics`, kodovi `LEAD_OMITTED`/`LEAD_SHORTENED`).
- **Kolizija leadova sa SUSJEDNIM konturama** — RC1 garancija je po konturi
  (even-odd preko svih prstenova te konture); `AabbTree` postoji za provjeru
  leada protiv OKOLNIH kontura (susjedne rupe/dijelovi).
  **[Status 2026-10-10: ❔ unutar dijela nije potvrđeno; između komada na limu kod nije pronađen — otvoreno
  (`ROADMAP-FAZE.md`, faza R3).]**
- **Bolje mjesto pierca kad lead ne stane** — umjesto pierce-na-rezu, probati
  najširu točku slug-a; sad je fallback pierce na početku putanje.

## Zahtjev (zabilježeno 2026-10-04): batch dodjela tehnologije

- **Što:** u Properties nad VIŠESTRUKOM selekcijom (npr. „Odabrano: 59") ponuditi izbor tehnologije koji se
  primjenjuje na sve odabrane dijelove. Danas se tehnologija bira dio po dio.
- **Granice (ADR-034 / ADR-036):** to je IZRIČITA operaterova radnja (eksplicitan izbor), ne automatika — batch
  promjena materijala / debljine i dalje nikad sama ne mijenja tehnologiju. Ponuda = tehnologije kompatibilne sa
  SVIM odabranima (isti materijal + debljina); kod miješane klasifikacije naredba nije dostupna ili nudi samo
  zajedničko, uz jasan razlog. Jedna radnja = jedan korak povijesti; reprocess po dijelu kao kod pojedinačne
  dodjele.
- **Status:** zabilježeno, nije u N6.1; inventar + mini-plan kad dođe na red.
- **[Status 2026-10-10: ✅ implementirano (isti materijal i debljina, jedan Undo korak) —
  `JobViewModel.BatchSetTechnology`, `SelectionPropertiesViewModel.TechnologyId`; testovi `JobViewModelTests.Selection_Tehnologija_*`;
  gate 2554 + ručni smoke.]**

## Zahtjev (zabilježeno 2026-10-04): početni lim / redoslijed za Popuni

- **Što:** operater želi odabrati lim (npr. upravo dodani 2000 × 1000) od kojeg `Popuni` počinje, a ostatak ide na
  druge. Danas `Popuni` ide strogo O1 (redoslijed zaliha u dokumentu) — zaključano u N6.1.
- **Mogućnosti za kasniju odluku:** „Popuni od ovog lima" (otvoreni / odabrani lim prvi, zatim O1) ili ručni
  redoslijed zaliha u grupi (pomakni gore / dolje). Uz to: navigacija sljedeći / prethodni lim izravno s platna.
- **Prijedlog korisnika (2026-10-04):** nakon klika na Popuni dijalog s raspoloživim zalihama grupe; redoslijed se
  slaže strelicama gore / dolje (kao boot order u BIOS-u), početno O1. Kandidat za N6.2.
- **Status:** zabilježeno, nije u N6.1.

## Poznat problem (zabilježeno 2026-10-09): ručno postavljanje u izostavljenu rupu

Ručno postavljanje/pomicanje komada u Nestingu provjerava sudar preko `PlacedMetal.From`, koji SVE rupe tretira kao
slobodan prostor — i one izostavljene iz rezanja (`Part.ExcludedContourIds`). Komad se tako može ručno staviti u rupu
koja se neće izrezati. Automatski raspored (NFP) nije pogođen (radi s vanjskim obrisom). Popravak je zasebna odluka o
pravilima nestinga (npr. proslijediti izostavljene Id-ove u `PlacedMetal.From`), NIJE dio grafičkog izostavljanja kontura.
