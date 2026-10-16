# Changelog

## Neobjavljeno

### Periodični SPLINE u DXF uvozu (R3 P-C, docs/design/R3-DWG-PLAN.md §12.16–12.17)

- Periodični (zatvoreni, „glatko spojeni") SPLINE iz AutoCAD-a sada se uvozi iz **izvornih podataka datoteke**. Biblioteka
  netDxf neke takve splineove (npr. nacrtane fit metodom) pri učitavanju preoblikuje u pogrešnu krivulju; dosad su se
  zato odbijali. Ispravnost je provjerena prema AutoCAD-u (`LIST`: površina i opseg) i neovisnom evaluatoru.
- Neispravan ili nejednoznačan periodični zapis odbija se s jasnim razlogom (`DEGENERATE_ENTITY`, „Periodični SPLINE: …"),
  bez zamjene drugom geometrijom; ostali splineovi u istoj datoteci uvoze se normalno.
- Verzija pravila uvoza 4 → 5, identitet `import=DXF:netDxf@r5+3.0.1`: **putanje svih DXF dijelova jednom se
  preračunaju**, a **G7 potvrde odstupanja na DXF dijelovima treba ponovno dati**. Zlatna baza R0 je nepromijenjena
  (nijedan R0 crtež nema periodični SPLINE); zaglavlje `baseline.tsv` i dalje navodi verziju 4 iz trenutka blagoslova.

### Vlastiti evaluator splinea u DXF uvozu (R2, docs/design/R2-TESELACIJA-PLAN.md)

- SPLINE se više ne uzorkuje evaluatorom biblioteke netDxf, nego zajedničkim evaluatorom INOSTVOR-a (isti kod će
  koristiti i DWG uvoz). Na svih 3078 splineova iz testnih crteža rezultat se od dosadašnjeg razlikuje najviše
  ~1e-12 mm, uz isti broj segmenata — geometrija reza je praktički ista.
- Verzija pravila uvoza 3 → 4, identitet `import=DXF:netDxf@r4+3.0.1`: **putanje svih DXF dijelova jednom se
  preračunaju**, a **G7 potvrde odstupanja na DXF dijelovima treba ponovno dati**.
- Spline s neispravnim podacima (čvorovi, težine) prijavljuje se kao `DEGENERATE_ENTITY` i preskače.

### Uvoz DXF entiteta REGION (RG, docs/design/RG-REGION-PLAN.md)

- `REGION` (ACIS, SAT 400 — DXF 2000) uvozi se kao zatvorena, ulančana kontura: jedna ploha s jednom petljom, rubovi
  dužina, kružni luk i spline. Sve ostalo (rupe u REGION-u, više ploha, eliptični lukovi, druge SAT verzije, binarni
  ACIS) **odbija se cijelo** uz upozorenje `REGION_UNSUPPORTED` s razlogom — nikad djelomična kontura.
- `3DSOLID` i `BODY` (u crtežu i u blokovima) javljaju se kao `UNSUPPORTED_ENTITY`; REGION u bloku kao
  `REGION_UNSUPPORTED [U_BLOKU]` — jednom po izvornom entitetu, bez obzira na broj umetanja. Sažetak: `REGION_IMPORTED`.
- Verzija pravila uvoza 2 → 3, identitet `import=DXF:netDxf@r3+3.0.1`: **putanje svih DXF dijelova jednom se
  preračunaju**, a **G7 potvrde odstupanja na DXF dijelovima treba ponovno dati**.
- Ograničenje: ContourBuilder i dalje spaja segmente po sloju; za REGION-e koji se dodiruju u vrhu jamstvo jedne konture
  po petlji provjereno je samo na uzorku (zasebna faza). Kodna stranica: ne-ASCII ime sloja u DXF-u prije 2007 može se
  ne pronaći — tada se REGION tretira kao vidljiv (navedeno u sažetku).

### Ispravak eliptičnih lukova u DXF uvozu (E1, ADR-047 §9)

- Krajevi eliptičnog luka bili su na pogrešnom mjestu (do ~2,9 mm): polarni kut iz netDxf-a koristio se kao parametar
  elipse. Lukovi sada počinju i završavaju točno gdje ih je crtač nacrtao, pa se konture koje su do sada ostajale
  otvorene zatvaraju (npr. `sub_93x51`: 16 otvorenih → 0, 4 nove rupe). Pune elipse i lukovi na osima nisu pogođeni.
- Verzija pravila uvoza 1 → 2, identitet `import=DXF:netDxf@r2+3.0.1`: **putanje svih DXF dijelova jednom se preračunaju**,
  a **G7 potvrde odstupanja na DXF dijelovima treba ponovno dati**.
- Poznato ograničenje (zatvoreno fazom RG): DXF entiteti `REGION` (ACIS) se nisu uvozili i gubili su se bez upozorenja.

### Identitet importera u otisku CAD dijela (F0, ADR-047 §5.4)

- Otisak DXF dijela i ključ projektnog cachea sada sadrže identitet uvoza: format, importer, verziju naših pravila
  pretvorbe i verziju paketa (netDxf, čita se iz assemblyja). Nadogradnja biblioteke ili promjena pravila uvoza
  automatski poništava spremljene putanje tog dijela; dijelovi iz kataloga oblika nisu pogođeni.
- **Posljedica pri prvom otvaranju starijih projekata:** putanje DXF dijelova jednom se preračunaju (oblici se
  uzimaju iz cachea). Izvori, tehnologija i dijelovi ostaju netaknuti.
- **G7 potvrde odstupanja na DXF dijelovima prestaju vrijediti** — operater mora ponovno pregledati rezultat i
  potvrditi odstupanje u Single Partu prije izvoza G-koda. Potvrde se namjerno ne prenose: vrijede samo za točno
  onaj rezultat koji je pregledan.

## v1.0.0-rc1 — Release Candidate 1

Prva zamrznuta baseline. Fokus RC1: kvaliteta, stabilnost i pouzdanost — bez novih
mogućnosti. Jezgra (M0–M8) je terenski provjerena na stvarnim proizvodnim DXF-ovima;
javna površina je zamrznuta i zaštićena analyzerom.

### Stabilnost i arhitektura

- **Zamrznut javni API** (Microsoft.CodeAnalysis.PublicApiAnalyzers): 764 javna
  člana u `PublicAPI.Shipped.txt` po biblioteci; svaka buduća promjena javne
  površine ruši build dok se svjesno ne deklarira. `Unshipped` prazan.
- **Strogi analyzer režim** trajno uključen (`StrictAnalysis`): 0 upozorenja,
  warninzi su greške. CA1848 svjesno suzbijen (obrazloženo).
- **Moduli skrivaju implementacije**: `AddInostvorX()` registracijske ekstenzije;
  26 tipova prebačeno na `internal`. Kompozicijski korijen ne vidi konkretne
  tipove modula.
- **Arhitektonsko čišćenje (ADR-008)**: uklonjena mrtva `Cam→Geometry` referenca;
  point-in-polygon konsolidiran u Kernel; simulacijski podatkovni model premješten
  Cam→Core (renderer više ne ovisi o CAM-u). Graf ovisnosti acikličan.

### Ispravci (test-first, sa stvarnih DXF-ova)

- Arc fitting: sagitta provjera — luk kroz rijetke točke više se ne izbočuje.
- Leadovi režu ISKLJUČIVO otpad (kerf-svjesni containment, even-odd preko svih
  prstenova konture); prije su ulazili u zdravi materijal.
- Kerf-offset pravokutnik više nije izobličen (verifikacija skraćenog prozora).
- Neuspio DXF import / oporavak autosavea više ne ruše aplikaciju.
- Točna dijagnoza za R12 i DXF bez HEADER sekcije.

### Novo u RC1 (dijagnostika i sigurnost, ne nove značajke)

- **Manufacturing Review (ADR-007)**: detekcija topoloških promjena kerfa
  (`KERF_SPLITS_CONTOUR`, `KERF_REMOVES_CONTOUR`) i leadova (`LEAD_OMITTED`,
  `LEAD_SHORTENED`) — dijagnoza + prijedlozi popravka, klik-zoom na problem.
- **REZATI / NE REZATI po konturi**: pomoćne linije (savijanje) operater
  isključuje iz reza; undoable, sprema se u projekt.
- Mikro-razmaci pri uvozu agregirani u jednu poruku (bez floodanja).
- Default stroj: UC300ETH / UCCNC Plasma (floating head, M31 touch-off).

### Stroj i procesi

- UC300ETH/UCCNC (Mach3 dijalekt) i EC300 postprocesori; profili strojeva.
- Puni lanac: DXF → konture → validacija → kerf → leadovi → putanja → simulacija
  → G-kod.

### Poznata ograničenja (planirano za V2 — vidi `docs/ROADMAP-V2.md`)

- Bez UI editora tehnologije/strojeva/postprocesora (aktivna tehnologija je default).
- Bez rotacije/skaliranja/nestinga; bez kataloga parametarskih oblika.
- R12/R13/R14 i entities-only DXF traže konverziju u DXF 2000+.
- Automatska primjena prijedloga popravka (Apply) dolazi u V2.
