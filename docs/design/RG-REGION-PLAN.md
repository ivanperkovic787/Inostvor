# RG — uvoz DXF entiteta REGION (inventura i mini-plan, revizija 2)

**Status:** PLAN, revizija 2 — čeka GO za implementaciju.
- 2026-10-12: vlasnik je dao GO za inventuru.
- 2026-10-13: vlasnik je načelno prihvatio RG-D1 do RG-D5. GO za implementaciju još nije izdan.

**Odnos:**
- E1 (zatvoren);
- R0 (zlatna baza);
- R1 (granica adapter ↔ `Import.Common`);
- F0 (identitet uvoza);
- ADR-047 D5 („nepodržano nikad tiho").

**Načelo:**
- REGION se uvozi kao zatvorene, ulančane petlje, nikad kao nepovezana hrpa segmenata.
- Ako ijedan dio nije vjerno protumačen, cijeli REGION se odbija uz upozorenje.
- Podržava se samo ono što je dokazano stvarnim uzorkom. Sve ostalo se izričito odbija.

**Revizija 2 — što je dodano:**
- skeniranje BLOCKS (§4);
- ugovor upozorenja (§5);
- granica podrške (jedna ploha, jedna petlja) (§2);
- rizik ContourBuilder-a, izmjeren na uzorku (§3.3);
- precizan RG-3 (§7).

## 0. Problem
- netDxf entitete `REGION`, `3DSOLID` i `BODY` ne učitava, a naš uvoz ih ne vidi → **tihi gubitak** (protivno D5).
- **Izmjereno** skeniranjem svih git-praćenih DXF-ova u `tests/TestData`, sekcije ENTITIES i BLOCKS:
  - jedina pogođena datoteka je `ByVendor/LUBANJA_sub_200x190.dxf`, s 14 REGION-a u ENTITIES;
  - REGION, 3DSOLID, BODY i SURFACE ne postoje u BLOCKS nijedne datoteke;
  - 3DSOLID, BODY i SURFACE ne postoje ni u ENTITIES;
  - posljedica: promjena R0 smije pogoditi **samo** tu datoteku.

## 1. Format (izmjereno na `LUBANJA_sub`)

| Što | Nalaz |
|---|---|
| DXF | `AC1015` (R2000) |
| Zapis | `REGION`: 5 handle, 8 sloj, 100 `AcDbModelerGeometry`, 70 = 1; **ACIS u kodu 1**, jedan redak SAT-a po kodu. Kod 3 (nastavak) predviđen specifikacijom, ovdje ga nema. |
| Dekodiranje | (1) DXF caret: `^ ` → `^`, `^X` → znak X−64; (2) svaki znak osim razmaka c → chr(159 − c) |
| SAT zaglavlje | `400 …` (SAT 400, ACIS 4.0.2 NT); redak tolerancija `-1 1e-06 1e-10` |
| Zapisi | tekst, završava s `#`; `$n` = indeks zapisa, `$-1` = nema |
| Topologija (svih 14) | `body → lump → shell → face → loop → coedge → edge → vertex → point`; **točno 1 lump, 1 shell, 1 face, 1 loop** po REGION-u |
| Plohe | samo `plane-surface`; normale 10× −Z, 4× +Z |
| Krivulje (1566 rubova) | `straight-curve` 1517; `ellipse-curve` 25 (svi s omjerom 1 = kružni lukovi, nijedan pun); `intcurve-curve` 24 (`exactcur nubs 3 open`, neracionalno) |
| Smjer | rubovi: svih 1566 `forward`; coedge-ovi: 1461 `forward`, 105 `reversed`. SAT 400 rub nema raspon parametara: krajevi su vrhovi. |
| Z | sve točke z = 0 |

**Proročanstvo:** `dwg dopuna/LUBANJA_sub_200x190_no_regions.dxf` (vlasnik je REGION-e razložio u AutoCAD-u).
- **Izmjereno:** LINE 2466 = 949 + 1517, ARC 43 = 18 + 25, SPLINE 24 (= 24 intcurve), ELLIPSE 8 (identični, razlika ≤ 1e-15).
- Jedina razlika osim REGION-a je **artefakt**: `CIRCLE` r = 0,75 na (−9,0133; −57,5985), sloj 0. Postoji samo u `LUBANJA_sub` (vlasnik: višak geometrije).

## 2. Podržani podskup u prvoj iteraciji (strogo dokazano)

| Element | Prihvaća se | Sve drugo → `REGION_UNSUPPORTED` s razlogom (§5) |
|---|---|---|
| Kodiranje | tekstualni SAT, prvi redak verzija **400** | druga verzija `SAT_VERZIJA`; binarni SAB `SAB_BINARNO` |
| Topologija | **1 body, 1 lump, 1 shell, 1 face, 1 loop** | više petlji `VISE_PETLJI`; više ploha, shellova ili lumpova `VISE_PLOHA` |
| Ploha | `plane-surface`, normala ±Z (\|nz\| = 1 ± 1e-9) | `PLOHA_NEPODRZANA`, `RAVNINA_NIJE_XY` |
| `straight-curve` | → linija vrh–vrh | — |
| `ellipse-curve` | samo **omjer 1** (± 1e-9), normala ±Z → kružni luk | omjer ≠ 1 `ELIPSA_NIJE_KRUZNICA` (RG-D8); pun krug na jednom rubu `KRUG_NA_RUBU` |
| `intcurve-curve` | samo `exactcur nubs`, `open`, neracionalno; stupanj iz zapisa | ostali podtipovi, racionalno ili periodično `KRIVULJA_NEPODRZANA` |
| `attrib*` i ostali zapisi izvan topološkog puta | preskaču se | nepoznat zapis **na** topološkom putu `SAT_NEISPRAVAN` |
| `3DSOLID`, `BODY` | ne | `UNSUPPORTED_ENTITY` (§5) |

**Rupe i više ploha:**
- U prvoj iteraciji **nisu podržane**, nego se odbijaju (`VISE_PETLJI` / `VISE_PLOHA`).
- Sintetski SAT koji bih sam napisao ne dokazuje kako AutoCAD zapisuje rupe, pa podršku ne deklariram.
- Proširenje = zasebna odluka, uz stvarni AutoCAD uzorak (REGION s rupom, `SUBTRACT`).

## 3. Topologija, orijentacija, tolerancije, redoslijed

### 3.1 Petlja → jedan `ImportedEntity`
- Coedge-ovi se obilaze po `next` od prvog coedge-a petlje (deterministički), do povratka na prvi.
  - Ciklus duži od broja coedge-ova ili prekid lanca → `SAT_NEISPRAVAN`.
- Smjer segmenta: `sense(coedge) ⊕ sense(edge)`. Segment ide od vrha do vrha, a obrnuti segment se okreće cijeli.
- Provjere:
  - vrh leži na krivulji: `VRH_NIJE_NA_KRIVULJI`;
  - kraj segmenta i = početak segmenta i+1, tolerancija `Tolerance.Geometric`;
  - zatvaranje petlje: `PETLJA_NIJE_ZATVORENA`.
- Izlaz:
  - `ImportedEntity(Segments, Layer = kod 8, SourceType = "REGION", Handle = handle REGION-a)`;
  - segmenti su redom obilaska.
- Normala ravnine −Z ne mijenja točke jer su već u WCS-u, nego samo smjer obilaska. Vanjsku konturu i rupe određuje klasifikator, ne smjer.

### 3.2 Krivulje kroz zajedničku pretvorbu
`Acis` ne proizvodi segmente izravno, nego neutralne primitive koji prolaze **postojećom** `CadConversion` putanjom (jedinice, matrica, teselacija, upozorenja):

| Krivulja | Neutralni primitiv |
|---|---|
| `straight-curve` | `CadLine` |
| `ellipse-curve` (omjer 1) | `CadArc` (centar, polumjer, kutovi iz vrhova; za normalu −Z luk se zapisuje CCW pa obrće) |
| `intcurve-curve` | `CadSpline` s `SamplePolygon` delegatom = NURBS evaluator iz `Import.Common/Acis` (de Boor) |

Teselacija splinea koristi ista pravila i upozorenje (`SPLINE_TESSELLATED`) kao netDxf splineovi.
- **E1 semantika:** omjer ≠ 1 se u prvoj iteraciji odbija (RG-D8), pa `CadEllipse(ParameterRadians)` iz SAT-a još nema stvarni put.
  - Kad se otvori, ide isključivo preko `CadEllipse` s `CadEllipseBounds.ParameterRadians` (E1).

### 3.3 Rizik: ContourBuilder ne poštuje granice entiteta (izmjereno)
- `ContourBuilder` spaja segmente **svih** entiteta jednog sloja pohlepnim lančanjem (tolerancija spajanja 0,05 mm).
  - Petlja predana kao jedan entitet zato sama ne jamči istu konturu nizvodno.
  - Ako bi se dvije petlje ili neka petlja i drugi entitet dodirivali u vrhu, lančanje se može granati.
- **`LUBANJA_sub`** (mjereno na proročanstvu, isti rubovi):
  - nijedna točka nema više od 2 krajnje točke na udaljenosti 0;
  - 38 točaka ima unutar 0,05 mm još jedan par krajeva. To su mikrosegmenti unutar iste petlje (0,028–0,048 mm), a lančanje prvo bira razmak 0, pa nema grananja.
- **Odluka RG-D9:**
  - u RG se ContourBuilder **ne mijenja**, jer bi promjena bila nizvodna (`PipelineVersion` 11 → 12) i utjecala bi na sve datoteke;
  - RG dodaje test sljedivosti (RG-3b): svaka REGION petlja daje točno jednu konturu sa svim svojim segmentima;
  - opće jamstvo („ContourBuilder poštuje zatvorene entitete") je zasebna, kasnija faza.

### 3.4 Koordinate, tolerancije, redoslijed
- Koordinate:
  - SAT točke su u WCS-u, a REGION nema 210/OCS;
  - z ≠ 0 → `RAVNINA_NIJE_XY` (bez tihog spljoštavanja);
  - `$INSUNITS` i matrica se primjenjuju kroz istu pretvorbu.
- Tolerancije:
  - provjere vrhova i zatvaranja: `Tolerance.Geometric`;
  - teselacija: postojeća pravila;
  - SAT `resabs` se ne koristi za odluke.
- Redoslijed:
  - REGION entiteti se dodaju **nakon** svih netDxf entiteta, redom pojavljivanja u ENTITIES;
  - unutar REGION-a red je: petlja → coedge redom obilaska;
  - upozorenja REGION-a dolaze nakon netDxf upozorenja, istim redom.
- Sloj i vidljivost:
  - sloj iz koda 8, a stanje sloja iz netDxf tablice slojeva;
  - na skrivenom ili zamrznutom sloju → postojeće `HIDDEN_LAYER_SKIPPED`, **bez** parsiranja SAT-a (isto kao za ostale entitete).
- Paper space: REGION s kodom 67 = 1 u ENTITIES ne uvozi se, isto kao ostali entiteti, jer netDxf `Entities.All` daje model space. Test RG-11.

## 4. Opseg skeniranja: ENTITIES **i** BLOCKS
Adapter sirovo čita DXF parove samo za tipove `REGION`, `3DSOLID` i `BODY`, u obje sekcije:

| Sekcija | Što adapter predaje |
|---|---|
| `ENTITIES` | REGION → `CadRegion(handle, sloj, stanje sloja, paperSpace, kodirani SAT retci)`; 3DSOLID/BODY → `CadUnsupported(tip, handle, sloj)` |
| `BLOCKS` | po bloku (ime iz koda 2): popis `(tip, handle, sloj)` pronađenih REGION/3DSOLID/BODY; **SAT se ne predaje** jer se u ovoj fazi ne uvozi |

- Pretvorba pri razvoju bloka (INSERT, i ugniježđeno) prijavljuje te entitete prema §5, **jednom po izvornom entitetu**.
- Blokovi do kojih se iz model spacea ne dolazi nijednim INSERT-om (nekorišteni, `*Paper_Space*`) ne prijavljuju se, dosljedno tome da se ni ostali njihovi entiteti ne uvoze.
- Sirovo čitanje je samo tokenizacija parova (kod, vrijednost) uz praćenje sekcije i bloka. Ne čitaju se drugi tipovi, a netDxf ostaje jedini izvor za sve ostalo.

## 5. Ugovor upozorenja

| Kod | Kada | Učestalost | Handle | Poruka (oblik; token razloga je stabilan i testira se) |
|---|---|---|---|---|
| `REGION_UNSUPPORTED` | REGION u model spaceu odbijen | **jednom po REGION-u** | handle REGION-a | `REGION {h} (sloj {L}) nije uvezen [{RAZLOG}]: {detalj}` |
| `REGION_UNSUPPORTED` | REGION u bloku koji se razvija | **jednom po izvornom entitetu** (blok + handle), neovisno o broju INSERT-a | handle REGION-a u bloku | `REGION {h} u bloku {B} nije uvezen [U_BLOKU]` |
| `UNSUPPORTED_ENTITY` | 3DSOLID / BODY u model spaceu | jednom po entitetu | handle | postojeći oblik, tip `3DSOLID` / `BODY` |
| `UNSUPPORTED_ENTITY` | 3DSOLID / BODY u bloku koji se razvija | jednom po izvornom entitetu (blok + handle) | handle u bloku | postojeći oblik + `u bloku {B}` |
| `REGION_IMPORTED` | uvezen je ≥ 1 REGION | **najviše jednom po uvozu datoteke** | — | `Uvezeno {n} REGION-a ({k} petlji); odbijeno {m}.` |

**Razlozi (zatvoren popis):**
- `SAT_VERZIJA`, `SAB_BINARNO`;
- `VISE_PETLJI`, `VISE_PLOHA`;
- `PLOHA_NEPODRZANA`, `RAVNINA_NIJE_XY`;
- `KRIVULJA_NEPODRZANA`, `ELIPSA_NIJE_KRUZNICA`, `KRUG_NA_RUBU`;
- `VRH_NIJE_NA_KRIVULJI`, `PETLJA_NIJE_ZATVORENA`;
- `SAT_NEISPRAVAN`, `U_BLOKU`.

Svaki razlog je konstanta u `Import.Common` i ima vlastiti test.

**Pravila:**
- Odbijeni REGION ne daje nijedan segment. Uvoz ostalih entiteta se nastavlja.
- Sva upozorenja idu kroz postojeći `WarningCollector`, pa vrijedi i njegova granica: preko nje se bilježi `WARNING_LIMIT_REACHED`, što nije tiho.
- Deduplikacija „jednom po izvornom entitetu" vrijedi **samo** za nove kodove i nove tipove (REGION, 3DSOLID, BODY). Postojeće ponašanje ostalih entiteta u blokovima se ne dira.
- **Javni API (Core):** `ImportWarningCodes.RegionUnsupported = "REGION_UNSUPPORTED"` i `RegionImported = "REGION_IMPORTED"` → `PublicAPI.Unshipped.txt`.

## 6. Arhitektura (granica R1 ostaje)

| Sloj | Smije | Ne smije |
|---|---|---|
| `Import.NetDxf` (adapter) | sirovo čitanje parova za REGION/3DSOLID/BODY (ENTITIES i BLOCKS); handle, sloj, kod 67, DXF caret-unescape kodova 1/3; predaja `CadRegion` / popisa za blokove | dešifrirati 159 − c, parsirati SAT, računati geometriju |
| `Import.Common/Acis` (novo, internal) | dešifriranje 159 − c (dijeli se s budućim DWG-om), SAT tokenizer, zapisi, topologija, provjere i razlozi, NURBS evaluator, izlaz u neutralne `Cad*` primitive | stvarati `ISegment` mimo `CadConversion` |
| `CadConversion` | `CadRegion` → `Acis` → primitivi → postojeća pravila → jedan `ImportedEntity` po petlji; upozorenja §5 | — |

- Arhitekturni test RG-9: IL adaptera ne referencira tipove iz `Inostvor.Import.Common.Acis` osim modela `CadRegion`.

## 7. Testovi (prvo reproduciraju, zatim potvrđuju)

| # | Test | Dokazuje |
|---|---|---|
| RG-1 | dešifriranje stvarnih redaka `LUBANJA_sub` → `400`, `ACIS 4.0.2 NT`; sintetski caret slučajevi `^ ` i `^J` | format |
| RG-2 | parser na `LUBANJA_sub`: 14 REGION-a, 14 petlji, 1566 rubova (1517 / 25 / 24), 105 obrnutih coedge-ova | potpunost čitanja |
| **RG-3** | **proročanstvo** (detalj ispod) | geometrija + topologija |
| RG-3b | sljedivost: svaka od 14 petlji → točno 1 kontura sa svim segmentima te petlje (broj, ukupna duljina ± 1e-9) | §3.3 |
| RG-4 | klasifikacija `LUBANJA_sub` nakon RG = klasifikacija proročanstva; prsten (8 ELLIPSE lukova iz E1) završava kao **rupe** u masci, a ne kao samostalne vanjske konture — izmjereno, ne pretpostavljeno | namjera crteža |
| RG-5 | sintetski SAT s 2 petlje → `VISE_PETLJI`, 0 segmenata; s 2 plohe → `VISE_PLOHA` | granica podrške |
| RG-6 | sintetski: coedge `reversed`, normala −Z, luk po `sense` → ulančano i zatvoreno | orijentacija |
| RG-7 | negativni, po jedan za svaki razlog iz §5: točno jedno `REGION_UNSUPPORTED` s točnim tokenom, 0 segmenata tog REGION-a, ostali entiteti netaknuti | „nikad tiho, nikad djelomično" |
| RG-8 | 3DSOLID / BODY u ENTITIES i u bloku → `UNSUPPORTED_ENTITY` | D5 |
| RG-9 | arhitektura (§6) | granica R1 |
| RG-10 | R0: razlika **samo** za `LUBANJA_sub` | izolacija |
| RG-11 | REGION u paper spaceu (67 = 1) → ne uvozi se, bez upozorenja; REGION na skrivenom sloju → `HIDDEN_LAYER_SKIPPED`, bez parsiranja | dosljednost |
| RG-12 | REGION u bloku, blok umetnut 3× → **jedno** `REGION_UNSUPPORTED [U_BLOKU]`; neumetnut blok → 0 | §4/§5 |
| RG-13 | identitet i verzije (§8) | F0 |

### RG-3 — usporedba s proročanstvom (po konturama, ne po skupu točaka)
- Obje datoteke prolaze isti put kao R0 L2: uvoz → ContourBuilder → klasifikacija.
- **Očekivano:** konture(`LUBANJA_sub` uz RG) = konture(proročanstvo) + **točno jedna** dodatna kontura = artefakt CIRCLE (identificiran handleom, r = 0,75).
- Uparivanje 1:1 (bijekcija):
  - kandidat ima isti sloj, istu klasu (vanjska / rupa / otvorena) i gabarit unutar 0,01 mm;
  - nejednoznačnost ili nespareno = pad.
- Za svaki par: dvosmjerni Hausdorff na gustom uzorkovanju segmenata (korak ≤ 0,05 mm):
  - ≤ **0,01 mm** ako kontura nema spline;
  - ≤ **0,05 mm** ako ima spline (različite teselacije: SAT evaluator i netDxf);
  - površina unutar relativnih 1e-4.
- Dodatno:
  - 0 otvorenih kontura u oba;
  - broj vanjskih kontura i rupa jednak (artefakt uračunat);
  - upozorenja: multiskup kodova = proročanstvo + `REGION_IMPORTED`×1, bez ijednog `REGION_UNSUPPORTED`.
- Točne očekivane brojeve (vanjske, rupe, kodovi upozorenja) **ne pogađam**: mjere se u koraku A, upisuju u test i u ovaj dokument, a svaka neobjašnjena razlika znači STOP.

## 8. Verzioniranje i identitet
| Što | Promjena | Obrazloženje |
|---|---|---|
| `CadConversionRules.Version` | 2 → 3 | `ImportedEntity` se mijenja (novi entiteti, nova upozorenja) |
| `NetDxfImporter.ConversionRulesVersion` | 2 → 3 | par se diže zajedno (test `Verzija_ParFiksiran`, izmjena B) |
| Identitet | `import=DXF:netDxf@r3+3.0.1` | jednokratni preračun DXF dijelova + ponovne G7 potvrde |
| `PipelineVersion` | ostaje 11 | ništa nakon `ImportedEntity` se ne mijenja (ContourBuilder netaknut, §3.3) |
| Core PublicAPI | +2 konstante | §5 |
| Format projekta / `.ino` | bez promjene | — |
| Zasebna „verzija ACIS podskupa" | ne | parser je dio pravila pretvorbe, pa njegova promjena diže `CadConversionRules.Version` |

Sve stavke potvrđuju testovi (RG-13, postojeći F0 testovi).

**R0:**
- selektivni blagoslov **samo** `ByVendor/LUBANJA_sub_200x190.dxf`;
- `$ApprovedOnly` u `tools/bless-r0.ps1` mijenja se na tu jednu datoteku (izmjena C);
- svaka druga razlika = STOP.

## 9. Koraci implementacije (svaki s vratima build/test)
| Korak | Sadržaj | Vrata |
|---|---|---|
| A | testovi RG-1, RG-2 i mjerni dio RG-3/RG-4 (proročanstvo samo uvozom, bez RG) → upis očekivanih brojeva | zeleno + izmjereni brojevi tebi na uvid |

**Korak A — izvedba (GO vlasnika 2026-10-13, samo testovi):**
- Novi su samo testovi u `tests/Inostvor.Integration.Tests/RG/`. Produkcijski kod, zlatna baza, verzije i identitet su nepromijenjeni.
- RG-1/RG-2 provjeravaju **neovisnu testnu referencu** SAT formata (`RgSatReference`). U koraku B produkcijski parser mora dati iste činjenice, pa postoje dvije neovisne implementacije.
- RG-3 u koraku A uparuje trenutne konture `LUBANJA_sub` (bez artefakta) s proročanstvom, kontura po konturu. Puni RG-3, s konturama petlji iz RG-a, dolazi u koraku D.
- RG-3b prati svaku SAT petlju do konture proročanstva:
  - vrhovi i njihov ciklički redoslijed;
  - broj segmenata po rubu i tipu krivulje;
  - pokrivenost: proročanstvo = uparene konture + konture petlji.
- RG-4 potvrđuje ciljno stanje u proročanstvu: prsten je rupa u masci.
- Mjerenje se zapisuje u `rg-korak-a-mjerenje.txt` u izlaznoj mapi testova.
- Proročanstvo (`dwg dopuna/LUBANJA_sub_200x190_no_regions.dxf`) mora ući u git zajedno s korakom A. Mapa je isključena iz R0, pa se manifest ne mijenja.
- **Rezultat A (commit `b045b34`, gate 2872/0 dvaput):**
  - proročanstvo ima 19 kontura (1 vanjska, 18 rupa, 0 otvorenih) = 5 uparenih + 14 petlji;
  - Hausdorff svih 5 parova je 0;
  - RG-3b: svih 14 petlji → po 1 kontura;
  - RG-4: prsten (4 konture) je u proročanstvu rupa.

**Korak B — izvedba (GO vlasnika, samo `Import.Common/Acis` + testovi):**
- `AcisRegionReader.Read(retci)` prima retke **bez** caret-escapea (posao adaptera) i dešifrira ih. Vraća `AcisRegionResult`: ILI točno jednu zatvorenu, ulančanu `AcisLoop`, ILI razlog iz `AcisRejectReason` bez ijedne petlje. Nikad ne baca zbog sadržaja ulaza.
- Izlaz su vlastiti neutralni rubovi (`AcisLine`, `AcisArc` sa središtem, polumjerom, početnim kutom i sweepom s predznakom, `AcisSpline` s de Boor evaluatorom). Preslikavanje u `Cad*` / `CadConversion` (uključujući jedinice, teselaciju i upozorenja) dolazi u koraku D. U B se ništa ne spaja na pipeline.
- **Dodatne provjere** (strože od §2, ništa šire):
  - broj zapisa iz zaglavlja mora odgovarati stvarnom;
  - zaglavlje mora najaviti 1 tijelo;
  - zapis mora biti zaključen s `#`;
  - prev/next coedge-ova moraju biti usklađeni;
  - povratne reference petlja→ploha i coedge→petlja moraju biti ispravne;
  - coedge ne smije imati partnera;
  - shell i body ne smiju imati wire, a body ne smije imati transformaciju;
  - rub s `sense reversed` se odbija (`KRIVULJA_NEPODRZANA`), jer na uzorku nema takvog (svih 1566 je `forward`);
  - intcurve smije imati samo `forward`.
- **Smjer lukova** je provjeren na stvarnim podacima: svih 25 lukova pokriva isti dio kružnice kao pripadni ARC u proročanstvu.
- **Rezultat B:** commit `8a816f1`, gate 2913/0 dvaput.

**Korak C podijeljen (vlasnik): C-a sada, RG-8 / RG-11 / RG-12 prelaze u D.**
- **Nalaz koji je doveo do podjele:**
  - upozorenja smije stvarati samo `CadConversion` (test `Arhitektura_AdapterBezPravila`);
  - parser ne smije zvati adapter (RG-9);
  - svako novo upozorenje mijenja izlaz uvoza, pa traži podizanje verzija i identiteta (D).
- **Opseg C-a:**
  - `DxfSolidScanner` (adapter) izravno čita REGION / 3DSOLID / BODY iz ENTITIES i BLOCKS:
    - handle, sloj (stanje iz netDxf tablice slojeva), kod 67;
    - ime bloka;
    - za REGION u ENTITIES kodove 1/3 s uklonjenim caret-escapeom.
  - Model je neutralan (`CadRegion`, `CadSolidEntity`, `CadBlockSolid`, `CadSolids`) i priložen je kao `CadDocument.Solids`. `CadConversion` ga **ne koristi**, pa je izlaz uvoza bajt-identičan.
  - Čitanje nikad ne prekida uvoz; kod binarnog DXF-a i grešaka vraća `ScanError`.
- **Otvoreno za D:**
  - Sloj REGION-a traži se u netDxf tablici po imenu. Za DXF prije 2007 datoteka se dekodira bajt-u-znak, pa bi se ne-ASCII ime sloja moglo ne podudarati s netDxf-ovim. Tada vrijedi „sloj nije nađen" (vidljiv, nezamrznut), kao za entitet bez sloja.
  - Pravilo za taj slučaj odlučuje se u D.
- **Rezultat C-a:** commit `30ccbc1`, gate 2920/0 dvaput.

**Korak D — izvedba (GO vlasnika; sloj koji se ne nađe = opcija 1a):**
- `CadConversion` (pravila v3) radi sljedeće:
  - REGION-e obrađuje nakon svih entiteta parsera, redom datoteke.
  - Paper space preskače bez upozorenja (RG-11).
  - REGION na skrivenom ili zamrznutom sloju javlja kao `HIDDEN_LAYER_SKIPPED`, bez čitanja SAT-a (RG-11).
  - Inače poziva `AcisRegionReader`. Ishod je jedan `ImportedEntity` (`REGION`, handle) po petlji ili `REGION_UNSUPPORTED [razlog]`.
  - Lukovi idu kroz `SegmentTransform`, a spline kroz istu adaptivnu petlju kao netDxf SPLINE (`SPLINE_TESSELLATED` po rubu).
  - 3DSOLID/BODY javlja kao `UNSUPPORTED_ENTITY` (RG-8).
  - Tijela u bloku javlja pri razvoju INSERT-a, jednom po (blok, handle) (RG-12 / RG-D10).
  - Na kraju dodaje najviše jedan `REGION_IMPORTED`. Sloj koji nije nađen samo se navodi u tom sažetku i u poruci odbijanja, bez novog upozorenja.
- Ako se ACIS tijela uopće ne mogu pročitati (`ScanError`, npr. binarni DXF), ne javlja se ništa, jer nema dokaza da tijela postoje.
- Core javni API dobiva `RegionUnsupported` i `RegionImported`. Verzije 3/3, identitet `r3`.
- Ključ cachea s r3 različit je od onog s r2 (test).
- **Testovi:**
  - Common: `RgConversionTests` (RG-8, RG-11, RG-12, sve ili ništa, jedinice, sloj koji nije nađen).
  - Integration: `RgStepDTests`. RG-3 uparuje konture po sloju i gabaritu, provjerava klasu, Hausdorff i površinu, a jedina dodatna kontura je artefakt. Upozorenja = proročanstvo + 1 sažetak. RG-3b i RG-4 se provjeravaju s REGION-ima.
- **Izmjene B:**
  - `Verzija_ParFiksiran`: (3, 3, r3).
  - `RgScannerTests` (C-a bajt-identičnost → importer koristi tijela; datoteka bez tijela i dalje identična, netDxf entiteti identični i istim redom).
  - `RgMeasurement`: korak A mjeri stanje bez REGION entiteta.
- **R0:** u D očekivano pada točno jedan test, `Datoteka_IdenticnaBazi(ByVendor/LUBANJA_sub_200x190.dxf)`. Blagoslov je u E.
- **Gate D:** 2936 testova, 2935 prolazi, a pada samo očekivani R0 test. Dokazi su sačuvani prije blagoslova.

**Korak E (GO vlasnika; D i E se commitaju zajedno nakon potpuno zelenog gatea):**
- `$ApprovedOnly` sadrži samo `ByVendor/LUBANJA_sub_200x190.dxf`.
- Zaglavlje baze nosi oznaku „RG".
- **Nalaz pri prvom pokušaju:** zaštita je ispravno stala jer je git (od koraka A) pratio i `dwg dopuna/LUBANJA_sub_200x190_no_regions.dxf`, a ta je mapa isključena iz R0.
- **Rješenje (vlasnik, opcija a):** skup ulaza provjerava test, nad SKUPOM R0, nakon isključenja (`R0Baseline.CompareManifests`, testovi `R0ManifestTests`).
  - Razlika u skupu R0 = STOP prije zapisivanja.
  - Sirova razlika se ispisuje i bilježi u zaglavlje `baseline.tsv` („manifest izvan R0").
  - `manifest.txt` se ne mijenja.
| B | `Import.Common/Acis`: dešifriranje, parser, topologija, provjere, NURBS + RG-5/6/7 sintetski | zeleno |
| C | adapter: sirovo skeniranje ENTITIES i BLOCKS, `CadRegion` + RG-8/9/11/12 | zeleno |
| D | `CadConversion` + upozorenja + Core konstante + verzije 3/r3 + RG-3/3b/4/13 | zeleno; R0 crveno **samo** na `LUBANJA_sub` |
| E | selektivni blagoslov, CHANGELOG, ADR-047 (REGION), SVG prije/poslije | dvostruka vrata zeleno, zatim commit |

## 10. Odluke
| # | Pitanje | Status |
|---|---|---|
| RG-D1 | samo SAT 400 | **prihvaćeno** (vlasnik) |
| RG-D2 | sve ili ništa po REGION-u | **prihvaćeno** |
| RG-D3 | REGION-i na kraju, deterministički red | **prihvaćeno** |
| RG-D4 | REGION u blokovima: upozorenje, bez uvoza; skenira se BLOCKS | **prihvaćeno**, razrađeno u §4 |
| RG-D5 | `REGION_UNSUPPORTED`, `REGION_IMPORTED`, `UNSUPPORTED_ENTITY` za 3DSOLID/BODY | **prihvaćeno**, ugovor u §5 |
| RG-D6 | uzorci 2004/2007/2010 | nisu potrebni za ovu iteraciju; obvezni tek za proširenje |
| RG-D7 | rupe i više ploha | **prijedlog:** odbijati (`VISE_PETLJI` / `VISE_PLOHA`) dok ne stigne stvarni AutoCAD uzorak |
| RG-D8 | `ellipse-curve` s omjerom ≠ 1 | **prijedlog:** odbijati (`ELIPSA_NIJE_KRUZNICA`), jer nije dokazano uzorkom |
| RG-D9 | ContourBuilder i granice entiteta | **prijedlog:** ne mijenjati u RG; test RG-3b; opće jamstvo kao zasebna faza |
| RG-D10 | deduplikacija samo za nove kodove i tipove | **prijedlog:** da; postojeće ponašanje blokova netaknuto |
