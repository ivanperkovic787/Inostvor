# Inostvor — V2 Backlog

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
- **Rotacija crteža.** Zakretanje radi povoljnijeg smještaja na lim. Transform
  dokumenta → undoable (`IUndoableCommand`) → regeneracija putanje. Persistira se
  u projekt.
- **Skaliranje (%).** Skaliranje geometrije prije ili nakon izračuna putanje;
  rekalkulacija s ISTIM tehnološkim parametrima (cjevovod to već radi na promjenu
  ulaza). Undoable, persistira se.
- **Pozicija/offset nul-točke** na limu (ide uz gornje).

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
- **Editor Machine Profilea** — radno područje, visine (SafeZ/Pierce/Cut),
  postprocesor, ProbeMacro. `MachineProfileManagerViewModel` već postoji.
- **Grafički editor postprocesora** — uređivanje `GCodeDialect` (deklarativni
  record je namjerno projektiran za ovo).
- **About dijalog** — `AboutInfo` model gotov, fali XAML.

## Tema: CAM asistent (Apply popravaka — ADR-007 V2 dio)

RC1 daje dijagnostiku i prijedloge; V2 daje interaktivnu primjenu kao
`IUndoableCommand` po svakom `RepairKind`:

- **BridgeIslands** — spoji otoke jednim rezom kroz kanal (jedan pierce).
- **MergeIslands**, **WidenChannelToKerf**, **RemoveTinyHole**, **ReplaceWithSingleSlot**.
- **ExcludeFromCutting Apply** — puni per-contour override (RC1 već ima osnovni
  REZATI/NE REZATI; V2 širi na sve prijedloge i UI).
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
- **Tabs / micro-joints** (mostići da dio ne ispadne).
- **Ostatci limova (Remnants).**
- **Višestruki limovi u projektu.**
- **Napredne strategije rezanja** (Left-to-Right, Grid, Minimal-Rapids/TSP,
  Custom-User-Order — `ICutOrderStrategy` otvoren skup).

## Tema: Import / Post / Plugini

- **R12/R13/R14 importer plugin** — stari "entities-only" i R12 DXF-ovi (netDxf ih
  ne čita; kontrakt `IImportPlugin` spreman). Otkriveno na New.dxf, DXFPAR10.DXF.
- **Dodatni postprocesori** — LinuxCNC, GRBL, Fanuc, Haas, Mach4, Siemens…
  (svi kao ravnopravni `IPostProcessorPlugin`).
- **Plugin loader** (AssemblyLoadContext, izolacija, manifest — V3 po arhitekturi,
  ali kontrakti dokazani od RC1).

## Sitnije (otkriveno tijekom RC1 Faze 4)

- ~~Izvještaj o skraćenim/izostavljenim leadovima~~ — RIJEŠENO u RC1
  (`ILeadDiagnostics`, kodovi `LEAD_OMITTED`/`LEAD_SHORTENED`).
- **Kolizija leadova sa SUSJEDNIM konturama** — RC1 garancija je po konturi
  (even-odd preko svih prstenova te konture); `AabbTree` postoji za provjeru
  leada protiv OKOLNIH kontura (susjedne rupe/dijelovi).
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
