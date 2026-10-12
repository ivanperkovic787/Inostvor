# ADR-047 — DWG uvoz (ACadSharp) i zajednička pretvorba CAD entiteta u reznu geometriju

**Status:** PRIJEDLOG (PROPOSED), revizija 3 (2026-10-12: dodani rezultati C0.2, §3) — vlasnik 2026-10-11: prihvaćeni D1, D2, D4, D5, D6, D8; D3 u načelu
(granice §4); D7 u načelu (model izvora §5 otvoren); T7 i T8 otvoreni. **NO-GO** za produkcijski kod,
`Inostvor.Import.Common` i ACadSharp u produkcijskom rješenju. **DWG pisanje: NO-GO** (O13 otvoren).
**Datum:** 2026-10-11
**Dokazi:** `docs/design/C0-DWG-SPIKE.md` (istraživanje), `docs/design/C0-1-ACADSHARP-READ-SPIKE.md` (§11: 18 crteža,
17 PROLAZ, 1 NEPOTVRĐENO, 0 NE PROLAZI; put „ACadSharp DXF → netDxf" odbačen).
**Odnos:** plugin kontrakt `IImportPlugin` (Inostvor.Sdk); G1–G5 i O1(a) (JOB-ova kopija, podrijetlo, verzije);
O13 (DWG spremanje), O15 (nemodelirani entiteti); ADR-030 (normalizacija ulazne geometrije); ADR-039 (izvori).

---

## 1. Kontekst

- Danas INOSTVOR uvozi samo DXF (`Inostvor.Import.NetDxf`, netDxf 3.0.1, AutoCAD 2000+). Pravila pretvorbe
  CAD entiteta u `ImportedEntity` (lukovi, OCS, polilinije s bulgeom, blokovi, splineovi, elipse, jedinice,
  skriveni slojevi, degenerirani entiteti) žive **unutar** `NetDxfImporter` i vezana su uz netDxf tipove.
- Spike C0.1b pokazao je da ACadSharp 2.3.1-beta čita DWG R14/2000/2007/2013 tako da **izravna** pretvorba
  njegovih entiteta daje iste konture kao izravni DXF istog crteža (Hausdorff 0 mm za lučno-linijske konture,
  0,001 mm za splineove). Spike je pritom **ponovno napisao** dio pravila iz `NetDxfImporter` — to je
  prihvatljivo u spikeu, a neprihvatljivo u proizvodu.
- Put „ACadSharp zapiše DXF → postojeći uvoz" **ne radi**: za 2007/2013 netDxf odbija datoteku, za R14/2000 je
  prihvaća i vraća **0 entiteta** bez greške (opasno: prazan dio bez upozorenja).

## 2. Odluke koje se predlažu SADA

| # | Odluka | Obrazloženje |
|---|---|---|
| D1 | DWG uvoz je **zaseban importer plugin** (`Inostvor.Import.AcadSharp`) kroz postojeći `IImportPlugin` (`FileExtensions = [".dwg"]`). DXF ostaje na netDxf. | Izolacija ovisnosti (ADR o adapterima: jedina datoteka koja dodiruje biblioteku); zamjenjivo bez diranja ostatka. |
| D2 | **Izravna pretvorba** ACadSharp entiteta u geometriju; **nikad** preko ACadSharpovog DXF izlaza. | §11.2 spikea: 0 entiteta bez greške. |
| D3 | **Zajednička pretvorba** (§4): oba adaptera (netDxf, ACadSharp) samo prevode bibliotečne tipove u **neutralne CAD primitive**; sva pravila (OCS, blokovi, jedinice, teselacija, degenerirani slučajevi, skriveni slojevi, upozorenja) žive na **jednom** mjestu. Spike kod se ne prenosi u proizvod. | Isti CAM rezultat za oba formata po konstrukciji, ne po disciplini. |
| D4 | ACadSharp se **fiksira na točnu verziju** u `Directory.Packages.props`; nadogradnja = zasebna promjena koja mora proći regresijski skup (§6) bez promjene kontura. Bez „floating" verzija i bez prerelease raspona. | Beta biblioteka; API se već razlikovao između izdanja i master grane (DxfWriter.Write, Spline). |
| D5 | **Nepodržani entiteti nikad tiho**: svaki preskočeni entitet → upozorenje `UNSUPPORTED_ENTITY` s tipom i brojem (agregirano), vidljivo u Issues/Validation; notifikacije ACadSharpa o ne-geometrijskim objektima (stilovi, viewporti, rječnici) bilježe se u log, ne korisniku. | O15; §10.2/§11.3 spikea — notifikacije su same po sebi loš signal. |
| D6 | **Odbijanje uvoza** kad nakon pretvorbe nema nijednog segmenta rezne geometrije (`ImportResult.Fail` s porukom i popisom preskočenih tipova). Isto pravilo vrijedi i za DXF (danas prazan DXF prolazi kao prazan dio — provjeriti). | Prazno ≠ uspjeh (lažni PROLAZ i „0 entiteta" iz §11.2). |
| D7 | **Izvornik se samo čita**: DWG ulazi kroz G2 radno spremište (kopija prije čitanja), podrijetlo G3 s `Format = "DWG"`, detekcija promjene G4 bez izmjena. | Pravila G1–G5 vrijede za sve formate. |
| D8 | **Regresijski testovi uspoređuju konačne konture**, ne broj entiteta (§6). | Spike je pokazao da brojanje entiteta ne dokazuje geometriju. |

## 3. Odluke koje ovise o dopunskim testovima (NE donose se sada)

| # | Pitanje | Ovisi o |
|---|---|---|
| T1 | Podrška za INSERT (blokovi, transformacije, ugniježđeni, zrcaljeni) u DWG putu — ili izričito ograničenje. | Plan dopune, skupine B1–B4. |
| T2 | Podrška za ELLIPSE (puna i djelomična) — ili ograničenje. | Skupina E1–E2. |
| T3 | Jedinice: koje `$INSUNITS` vrijednosti ACadSharp vjerno prenosi; ponašanje za Unitless. | Skupina U1–U3. |
| T4 | Zrcaljeni entiteti (normala −Z) i proizvoljne 3D normale. | Skupina M1–M2. |
| T5 | Ponašanje na proxy objektima / nepodržanim entitetima / crtežu bez rezne geometrije (upozorenje vs odbijanje). | Skupina N1–N3. |
| T6 | Minimalna podržana DWG verzija (R14? 2000?) i 2010/2018+. | Skupina V1–V2. |
| T7 | **Što je JOB-ova kopija za DWG dio** (vidi §5). | Vlasnik + rezultat T1–T6. |
| T8 | Gdje točno žive neutralni primitivi i zajednički mapper (§4.3) — konačno ime/projekt. | Pregled ovog ADR-a. |

**Rezultati C0.2 (2026-10-12, `C0-2-PLAN-DOPUNE-UZORKA.md` §7):** 33 crteža, 32 PROLAZ, 1 NEPOTVRĐENO, 0 NE PROLAZI.
- **T1 (INSERT):** izmjereno — skala, rotacija, 3 razine, nasljeđivanje sloja 0, zrcaljenje; Hausdorff 0. Neuniformna
  skala daje isti teselirani rezultat kao DXF; odluka B2 (i)/(ii) ostaje vlasniku.
- **T2 (ELLIPSE):** izmjereno — puna i djelomična; Hausdorff 0.
- **T3 (jedinice):** Inches apsolutno 101,6 mm; Unitless → mm (upozorenje mora emitirati importer).
- **T4:** zrcaljenje (−Z) izmjereno; proizvoljne 3D normale nepokrivene.
- **T5:** N1 bez rezne geometrije, N2 nepodržano prebrojano po tipu; proxy (N3) nepokriven.
- **T6:** izmjereno R14, 2000, 2004, 2007, 2010, 2013, 2018. **Ograničenje ACadSharpa za R13/R14:** `Layer.IsOn`
  nepouzdan (uključen sloj javljen kao isključen) — budući importer za te verzije ne smije koristiti `IsOn`;
  isključeni slojevi u R13/R14 nisu pokriveni.
- T7, T8 i B2 ostaju otvoreni (odluke vlasnika).

## 4. Zajednička pretvorba — gdje smjestiti pravila

### 4.1 Problem
Pravila koja određuju CAM geometriju (npr. „ARC s jednakim kutovima = puni krug", OCS −Z = zrcaljenje po X,
blok: `p' = Insert + Rot·Scale·(p − BasePoint)`, sloj „0" u bloku nasljeđuje sloj INSERT-a, duplicirani vrh polyline
se preskače, adaptivna teselacija splinea 32→256 uz konvergenciju 1e-3, teselacija elipse po tetivi, skriveni
slojevi, jedinice) danas su u `NetDxfImporter` i pišu se nad netDxf tipovima. Drugi format ih ne smije
reimplementirati.

### 4.2 Predloženi model
```
  netDxf entiteti ──NetDxfAdapter──┐                         ┌─► ImportedEntity + ImportWarning
                                   ├─► neutralni CAD primitivi ─► CadToCutGeometry (JEDINA pravila)
  ACadSharp entiteti ─AcadAdapter──┘
```
- **Neutralni primitivi** (bez ovisnosti o biblioteci): Line, Arc (centar, r, kutovi u radijanima, normala),
  Circle, Polyline (vrhovi + bulge, zatvorena, normala, elevacija), Spline (stupanj, kontrolne točke, čvorovi,
  težine, fit točke), Ellipse (centar, glavna os, omjer, parametri, normala), Insert (referenca na blok, točka,
  skala XYZ, rotacija, normala), Block (bazna točka, entiteti), te Unsupported (tip + handle) — svaki s handleom,
  slojem i vidljivošću sloja.
- **Adapteri** su tanki i 1:1 (mapiranje polja, pretvorba stupnjeva u radijane gdje biblioteka to traži); ne
  donose nijednu geometrijsku odluku. Testiraju se zasebno na malim primjerima.
- **`CadToCutGeometry`** sadrži SVA pravila iz §4.1. Teselacija krivulja: u R1 splineove i dalje uzorkuje
  adapter (netDxf), da DXF izlaz ostane identičan; **cilj** (R2, zasebna odluka) je vlastita teselacija u mapperu
  za oba formata, jer dvije različite teselacije iste krivulje daju različit broj segmenata (C0.1 §11).

### 4.3 Granice zajedničke pretvorbe (pojašnjenje D3)

- **U zajednički mapper ulazi** samo ono što određuje reznu geometriju: OCS, jedinice, INSERT transformacije i
  nasljeđivanje sloja, skriveni/zamrznuti slojevi, ADR-029 slojevi oznaka, degenerirani entiteti, puni krug kod
  jednakih kutova, bulge, teselacija krivulja, kodovi upozorenja.
- **Ne ulazi:** otvaranje datoteke, provjera verzije/strukture (EOF, timeout), parsiranje i greške biblioteke —
  to ostaje u adapteru jer je specifično za format.
- **Adapter ne smije** donijeti nijednu geometrijsku odluku (nema „popravaka" koordinata, nema vlastitog
  preskakanja osim prijave `Unsupported`).

### 4.4 Smještaj (prijedlog, T8)
- Novi projekt **`Inostvor.Import.Common`** (bez vanjskih paketa; ovisi o Core + Kernel), referenciraju ga oba
  importer plugina. Ne u Kernel (Kernel ostaje čista geometrija bez pojma „CAD entitet") i ne u Core (Core ne smije
  znati pravila uvoza).
- Konačna odluka o projektu tek nakon pregleda ovisnosti (T8) — projekt se **ne stvara** u ovoj fazi.

### 4.5 Odvojene faze (refaktor ≠ promjena ponašanja)

| Faza | Sadržaj | Dokaz | Dopuštena promjena izlaza |
|---|---|---|---|
| **R0 — zlatna baza** | Prije ikakve izmjene: test koji za svaki DXF iz `tests/TestData` (danas 151 datoteka) zapisuje izlaz `IDxfImporter` (entiteti, segmenti s koordinatama, sloj, tip izvora, kodovi upozorenja) i iz njega konture. | Baza je zapisana i zelena na postojećem kodu. | — |
| **R1 — behavior-preserving refaktor DXF uvoza** | Pravila iz `NetDxfImporter` → zajednički mapper; netDxf adapter → neutralni primitivi. **Teselacija splinea i dalje netDxf-ova** (`PolygonalVertexes`), predana mapperu kao uzorkovač adaptera; elipsa ostaje postojeći kod 1:1. | R0 baza **identična** (koordinate egzaktno, ne unutar tolerancije); svi postojeći testovi zeleni; `PipelineVersion` se ne mijenja. | **Nikakva.** |
| **R2 — zajednička teselacija krivulja** (zasebna odluka) | Vlastiti NURBS/elipsa u mapperu za oba formata. | Izvještaj razlika na svim DXF-ovima sa SPLINE/ELLIPSE (Hausdorff, broj segmenata); `PipelineVersion` +1. | Samo izmjerena i odobrena razlika teselacije. |
| **R3 — ACadSharp adapter** (nakon R1, uz C0.2 rezultate) | `Inostvor.Import.AcadSharp`, router po formatu, model izvora (§5). | Regresijski parovi DWG/DXF (§6). | — (DXF izlaz nepromijenjen) |

Napomena za R1: postojeći kod tretira `Ellipse.StartAngle/EndAngle` iz netDxf-a kao **parametre** elipse. Ako je
to u netDxf-u kut, djelomične elipse danas mogu biti netočne. R1 to **čuva** (behavior-preserving); provjera i
eventualni ispravak su zaseban zadatak s vlastitim testom (E1 iz C0.2 to može otkriti).

## 5. JOB-ova kopija za DWG dio (T7 — otvoreno, odluka vlasnika)

### 5.1 Postojeći model (pregledano, bez izmjena)
- `ProjectDxfSource(Guid Id, string FileName, string SourcePath, string Sha256)` — pozicijski record; JSON bez
  naming policyja (ključevi `Id`, `FileName`, `SourcePath`, `Sha256`), lista pod ključem `DxfSources`.
- `.ino`: unos `dxf/<id:N>/<ime>` (G1), `SourcePath` u `project.json` je ime unosa; raspakiravanje u radno
  spremište (G2). Format projekta v3.
- Fingerprint: `dxf=<DxfSourceId>:<Sha256>` (`PartFingerprintService`) — **ne sadrži** identitet ni verziju
  importera.
- G5: nova verzija = novi `ProjectDxfSource` (novi Id i Sha); Undo/Redo kroz snimku dokumenta; `ToDocument` piše samo
  referencirane izvore.
- Resolver: jedan `IDxfImporter` (DI), poziva `Import(SourcePath)`.

### 5.2 Opcije

| | a) **DWG bajtovi** kao JOB-ova kopija | b) **DXF izveden** iz DWG-a pri uvozu |
|---|---|---|
| Model | `ProjectDxfSource` + polje **`Format`** (`Dxf` zadano, `Dwg`) | bez promjene modela |
| Serijalizacija | Novo svojstvo s početnom vrijednošću `Dxf` → stari `.ino` se čita bez migracije podataka. | Bez promjene. |
| Migracija / verzija formata | Stari Inostvor bi DWG bajtove dao netDxf-u → greška obrade dijela (ne rušenje). Preporuka: **v3 → v4** s praznom migracijom, da stara verzija čisto odbije („ažuriraj Inostvor"). | Nije potrebna. |
| Naziv klase / ključ | Klasa se **ne preimenuje** u ovoj fazi; ključ `DxfSources` ostaje (preimenovanje = migracija JSON-a, bez koristi). | — |
| Resolver | Treba **router po `Format`** (DXF → netDxf, DWG → ACadSharp). | Bez promjene. |
| Fingerprint | Format je implicitan u nepromjenjivom Id-u; dodati **identitet + verziju importera** (vidi 5.3). | Isto (5.3) — ali za DXF pisač. |
| Undo/Redo, G5 | Bez promjene mehanizma; CAD izmjena DWG dijela stvara **DXF** verziju (`Format = Dxf`), Undo vraća DWG verziju (datoteka u radnoj mapi). | Bez promjene. |
| G2 / G3 / G4 | Kopija bajtova ista; podrijetlo `Format = "DWG"` (danas `AddDxfPartCore` piše fiksno „DXF" → parametar); G4 hash izvorne DWG datoteke = hash kopije. | Podrijetlo i kopija imaju **različit** hash (DWG ≠ izvedeni DXF) — G4 radi, ali „izvor nepromijenjen" više ne znači „kopija = izvor". |
| Vjernost | Ponovna obrada uvijek iz originala; nadogradnja importera može popraviti stari dio. | Izvedeni DXF zamrzava jednu pretvorbu; blokovi spljošteni, krivulje teselirane. DXF pisač za to postoji samo kao netDxf izvoznik oznaka (ADR-029) — ACadSharpov DXF izlaz je neupotrebljiv (C0.1 §11.2). |
| `.ino` veličina | DWG obično manji od DXF-a. | Veći. |

**Preporuka: (a)**, uz uvjete iz 5.3. (c) interni zapis kontura ostaje odbačen (O1).

### 5.3 Fingerprint i cache — rizik koji vrijedi za oba formata
`PipelineVersion` je globalan, a fingerprint ne sadrži verziju importera. Nadogradnja netDxf-a ili ACadSharpa koja
promijeni geometriju ostavila bi **valjan** base-toolpath cache spremljen u `.ino` (stara putanja za novu
geometriju). Prijedlog: fingerprint dobiva član `importer=<ime>@<verzija paketa>` za DXF i DWG; jednokratno
poništava postojeće cacheve (prihvatljivo, mjeri se). Uvodi se u fazi R1 ili zasebno — **ne** tiho uz R3.

## 6. Regresijski testovi (obavezni prije GO-a za integraciju)

- **Zlatni skup parova** DWG + DXF izvezen iz istog crteža (samo datoteke s dopuštenjem za repozitorij; kupčeve
  datoteke izvan gita, kao u spikeu).
- **Mjera je kontura:** broj, vrsta (vanjska/rupa/otvorena), smjer, broj lukova gdje nema teselacije, gabarit,
  duljina, površina, dvosmjerni Hausdorff. Pragovi postavljeni **prije** mjerenja: 0,01 mm (lučno-linijske),
  0,05 mm (teselirane); s zajedničkom teselacijom (§4.2) cilj za teselirane postaje također 0,01 mm.
- **Presuda:** prazno, neuspjelo ili neusporedivo nikad nije prolaz.
- **Negativni testovi:** crtež bez rezne geometrije → odbijanje (D6); proxy/nepodržano → upozorenje s tipom i
  brojem (D5); oštećen DWG → kontrolirana greška, bez rušenja i bez djelomičnog dijela.
- **Zaštita izvornika:** hash izvornog DWG-a prije = poslije u svakom testu.
- **Nadogradnja ACadSharpa** (D4) = isti skup mora ostati zelen bez promjene kontura.

## 7. Što ovaj ADR NE odlučuje

DWG pisanje (O13 — NO-GO); CAD uređivanje DWG dijelova (C5); podršku za R12/R13 DXF (zaseban problem netDxf
uvoza: `DXFPART0.dxf` R12 se danas ne može uvesti); komercijalne biblioteke (ODA/CadLib — samo ako ACadSharp
padne na dopunskim testovima).

## 8. Uvjeti za konačni GO implementacije

1. Pregled i prihvaćanje ovog ADR-a (D1–D8, T7, T8).
2. ✅ (2026-10-12, uz ograničenja u §3) Dopunski skup (`C0-2-PLAN-DOPUNE-UZORKA.md`) izmjeren; svaka značajka ili PROLAZ ili izričito dokumentirano
   ograničenje (nikad tiho preskakanje).
3. Odluka o modelu izvora (T7, §5) i fingerprintu (§5.3).
4. Plan implementacije po fazama §4.5: R0 (zlatna baza) → R1 (refaktor bez promjene izlaza) → [R2 po odluci] →
   R3 (ACadSharp adapter + router + model izvora); svaka faza zaseban GO.

## 9. Pregled postojećeg koda (bez izmjena) — nalazi važni za implementaciju

1. **DI zamka:** `AddInostvorImport` registrira `IDxfImporter` kao `GetRequiredService<IImportPlugin>().CreateImporter()`.
   Drugi registrirani `IImportPlugin` bi postao „zadnji registrirani" → **DXF bi tiho otišao u DWG importer**.
   Router po formatu/ekstenziji je preduvjet, ne poboljšanje.
2. `IImportPlugin.CreateImporter()` vraća `IDxfImporter` — ime je DXF-specifično, ugovor (`Import(path) → ImportResult`)
   je format-neutralan; dovoljan za DWG bez promjene Sdk-a (preimenovanje = zasebna odluka).
3. `IDxfImporter` koriste `PartGeometryResolver` i `MainViewModel` (predprovjera uvoza u `ProcessDxfAsync`); oba moraju ići kroz router.
4. Odabir datoteka: `MainViewModel` (`[".dxf"]`) i `ExplorerProviders.DxfExtensions` — DWG ekstenzija tek u R3.
5. `JobViewModel.AddDxfPartCore` piše `Format = "DXF"` u podrijetlo fiksno; G2 kopija i G4 detektor su neovisni o formatu.
6. G5 `ReplacePartGeometry` stvara izvor preko `ProjectDxfSource.Create` → uz (a) nova verzija mora izričito biti `Dxf`.
7. Postojeći DXF korpus za R0: 151 datoteka u `tests/TestData` (uklj. `Nested/*` blokove, `Decorative/ellipse_*`,
   `Decorative/spline_*`, `Simple/units_*`, `Simple/rectangle_lines_R2000…R2018`).
