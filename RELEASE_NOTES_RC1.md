# Inostvor — Release Notes RC1 (v1.0.0-rc1)

**Inostvor** je offline (bez interneta) desktop CAM aplikacija za CNC plazma
rezanje limova. Učitava DXF crtež, gradi i klasificira konture, računa putanju
(kerf, leadovi, redoslijed rezanja), provodi provjeru izvedivosti i emitira
G-kod za kontroler. Cijeli tok radi lokalno na Windows računalu.

Platforma: Windows, WinUI 3, .NET 9. Arhitektura je slojevita s acikličkim
grafom modula (Kernel → Core → Sdk → {Geometry, Cam, Import, Post, Data} →
Rendering/ViewModels → App), zamrznutim javnim API-jem (PublicApiAnalyzers) i
`TreatWarningsAsErrors`. RC1 je pokriven s 375+ automatiziranih testova
(jedinični, integracijski nad stvarnim proizvodnim DXF-ovima, i benchmarci).

---

## Dovršeni skup značajki

**Uvoz i geometrija**
- Uvoz DXF-a (netDxf), jedinice u milimetrima i inčima.
- Gradnja kontura iz raspršenih segmenata (spajanje krajeva uz toleranciju).
- Klasifikacija kontura: vanjska, rupa, otvorena — even-odd ugniježđenje.
- Validacija: otvorene konture, spojeni razmaci, samopresijecanje, duplikati,
  segmenti nulte duljine.

**Izračun putanje (CAM)**
- Kerf offset (Clipper2) — po vanjskoj konturi prema van, po rupi prema unutra.
- Arc fitting — pretvorba tesselacije u lukove (najmanji kvadrati + provjera
  sagitte), kraći i točniji G-kod.
- Postavljanje leadova pretragom kandidata (novo u RC1): lučni i linijski stil,
  geometrijska evaluacija (sadržanost u otpadu, razmak piercea od reza,
  presijecanja), automatsko skraćivanje ili izostavljanje prema stvarno
  raspoloživom otpadu — bez heuristika veličine, deterministički i neovisno o
  rotaciji.
- Overcut (preklop na zatvaranju konture).
- Strategije redoslijeda rezanja: zadana i najbliži-susjed (otvoren skup preko
  `ICutOrderStrategy`).

**Provjera izvedivosti (Manufacturing Review, ADR-007)**
- `KERF_SPLITS_CONTOUR` — kerf razdvaja kanal na dva reza (most materijala kojeg
  u DXF-u nema).
- `KERF_REMOVES_CONTOUR` — rupa nestane jer je uža od kerfa.
- `LEAD_OMITTED` / `LEAD_SHORTENED` — lead izostavljen ili skraćen jer je otpad
  preuzak; anomalija postaje vidljiva operateru umjesto da tiho prođe.
- Prijedlozi popravaka (RepairKind) uz svaki nalaz.

**Odluke operatera i izlaz**
- Po-konturni izbor REZATI / NE REZATI (npr. pomoćne linije za savijanje).
- Neutralni međuizlaz (`ToolpathProgram`) neovisan o kontroleru; postprocesori
  iz njega emitiraju G-kod.
- Postprocesori: **Mach3** i **EC300 (Mach3 dijalekt)**, izlaz `.tap`.
- Profil stroja **UC300ETH / UCCNC** (plazma, plutajuća glava): touch-off preko
  ProbeMacroa (`M31` → G31), reset feeda nakon probinga, podesive visine
  SafeZ / Pierce / Cut.
- Simulacija/pregled putanje s reprodukcijom (brzi hodovi, rezovi, pierce).
- Zadane vrijednosti: kerf 1.5 mm, feed 750 mm/min.

---

## Podržani DXF entiteti

- `LINE`
- `ARC`
- `CIRCLE`
- `LWPOLYLINE` / `POLYLINE` (2D)
- `POLYLINE` (3D)
- `SPLINE` (tesselira se u segmente)
- `ELLIPSE` (tesselira se u segmente)

Jedinice: milimetri i inči.

---

## Podržani postprocesori

| Postprocesor | Dijalekt | Ekstenzija | Namjena |
|---|---|---|---|
| Mach3 | Mach3 | `.tap` | Generički Mach3 kontroleri |
| EC300 | Mach3 | `.tap` | EC300 firmware (touch-off preko ProbeMacroa; nema pouzdan G31) |

Profil stroja: **UC300ETH / UCCNC** (plazma, plutajuća glava).

---

## Poznata ograničenja (RC1)

- Otvorene konture režu se po središnjici bez leadova.
- Stilovi leada ograničeni na lučni i linijski.
- Bez nestinga, rotacije, skaliranja i pozicioniranja dijela na limu (planirano
  za V2).
- Bez kataloga parametarskih oblika — rezanje zahtijeva DXF.
- Manufacturing Review daje dijagnostiku i prijedloge, ali ih ne primjenjuje
  automatski (interaktivna primjena je V2).
- Jedan lim i jedan crtež po projektu.
- Uređivanje tehnologije, profila stroja i postprocesora ide kroz konfiguraciju;
  puni grafički editori dolaze u V2.

---

## Plan za V2

Detaljan backlog: `docs/ROADMAP-V2.md`. Glavne teme:

- **Postavljanje na lim** — extents okvir i dimenzije lima, rotacija i skaliranje
  crteža, pozicija/offset nul-točke (temelj za nesting).
- **Katalog oblika** — parametarski oblici (krug, prsten, pravokutnik sa
  zaobljenjem, …) izravno u cjevovod, bez DXF-a.
- **Editori** — Technology Library (prva V2 stavka), profil stroja, grafički
  editor postprocesora, About dijalog.
- **CAM asistent** — interaktivna primjena popravaka (BridgeIslands, MergeIslands,
  WidenChannelToKerf, RemoveTinyHole, …) kao poništive naredbe; prepoznavanje
  pomoćnih linija.
- **Simulacija i vizualizacija** — vizualna simulacija reza, prikaz konačnog
  proizvoda (preklop izreska i originala), live monitor stroja.
- **Nesting i materijal** — automatski nesting, mostići (tabs), ostatci limova,
  višestruki limovi, napredne strategije rezanja.
