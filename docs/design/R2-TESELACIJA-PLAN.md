# R2 — zajednička teselacija krivulja (prijedlog za pregled)

**Status:** PRIJEDLOG — bez GO-a; nijedan kod nije pisan.
**Odnos:**
- ADR-047 §4.2 i §4.5 (R2);
- R1 (D-R1-2: evaluator splinea ostao je netDxf-ov);
- E1 (elipsa);
- RG (`AcisBSpline`);
- F0 (identitet uvoza);
- R0 (zlatna baza).

## 1. Svrha i zašto sada
- Danas SPLINE uzorkuje **netDxf** (`Spline.PolygonalVertexes(n)`). U `Import.Common` je samo adaptivna petlja (32 → 256 točaka do konvergencije duljine).
- R3 (DWG preko ACadSharp) bez R2 bi isti spline uzorkovao **drugom** bibliotekom: isti crtež u DXF-u i DWG-u dao bi različite segmente (C0.1 §11).
- R2 zato uvodi **jedan vlastiti evaluator u `Import.Common`** za oba formata. To je preduvjet za R3, a ne poboljšanje samo po sebi.
- **Elipsa nije u opsegu.** Njezino uzorkovanje je u Common od R1, a semantika granica ispravljena je u E1. ADR-ova „NURBS/elipsa" je u tom dijelu već ispunjena.

## 2. Što je izmjereno (skeniranje sirovog DXF teksta 153 datoteke R0, sve sekcije)
| Činjenica | Vrijednost |
|---|---|
| Datoteke sa SPLINE | 8 (grunf_hajduk 1526, grunf_boljenesto 1517, hajduk_210x210 63, LUBANJA_sub 48, LUBANJA_VW 48, sub_93x51 24, spline_wave 1, spline_closed 1) |
| Ukupno SPLINE zapisa | 3228 (uključujući BLOCKS; koliko ih se stvarno uvozi mjeri korak A) |
| Stupanj | svi 3 |
| Racionalni (težine, kod 41 / zastavica 4) | **0** |
| Periodični (zastavica 2) | **0** |
| Samo fit točke (bez kontrolnih) | **0** (netDxf ih ionako ne učitava) |
| Zastavica „planar" | 3226 da, 2 ne |
| netDxf API (provjereno nad assemblyjem) | `Degree`, `ControlPoints`, `Weights`, `Knots`, `IsClosed`, `IsClosedPeriodic`, `FitPoints`, `CreationMethod`, `PolygonalVertexes` |

**Iz RG-a:** na 24 neracionalna kubna splinea u `LUBANJA_sub` naš de Boor i netDxf dali su konture s Hausdorffom 0 (ispis do 1e-9 mm) i jednakim brojem segmenata. To upućuje na istu raspodjelu parametra, ali **nije dokaz bit-identičnosti**. R0 uspoređuje zadnji bit, pa se razlika očekuje u svih 8 datoteka; to se mjeri, ne pretpostavlja.

## 3. Opseg (prijedlog)
**U opsegu:**
1. **Neutralni model:** `CadSpline` nosi sirove podatke umjesto netDxf-ova uzorkovača: stupanj, čvorovi, kontrolne točke, težine (prazno = neracionalno), `IsClosed`, `IsPeriodic` i broj fit točaka (samo informativno). Adapter samo kopira vrijednosti.
2. **Evaluator u Common:** jedan NURBS evaluator (de Boor, homogene koordinate za težine) s domenom `[k_p, k_n]` i jednolikim parametrom. To je ista raspodjela kao danas, da se razlika svede na aritmetiku.
3. **Petlja ostaje ista:** adaptivna petlja (`SampleAdaptive`, 32 → 256, konvergencija 1e-3), poruka i kod `SPLINE_TESSELLATED` ostaju **nepromijenjeni**. Mijenja se samo izvor točaka.
4. **Zajednički evaluator za REGION:** RG-ov `AcisBSpline` postaje omotač istog evaluatora (jedan matematički kod). Ako to promijeni bitove `LUBANJA_sub`, ulazi u istu mjerenu razliku.

**Izvan opsega:**
- elipsa;
- SPLINE samo s fit točkama (ograničenje netDxf-a ostaje);
- `ContourBuilder` i `PipelineVersion`;
- R3 / ACadSharp;
- promjena tolerancija ili broja točaka adaptivne petlje;
- REGION varijante iz RG-a.

## 4. Arhitekturne granice
| Sloj | Smije | Ne smije |
|---|---|---|
| `Import.NetDxf` | kopirati `Degree/Knots/ControlPoints/Weights/IsClosed/IsClosedPeriodic` u `CadSpline` | zvati `PolygonalVertexes` (arhitekturni test: nijedna referenca na `Spline::PolygonalVertexes` u adapteru) |
| `Import.Common` | evaluator, provjera valjanosti podataka (broj čvorova = n + p + 1, neopadajući, težine > 0), adaptivna petlja, upozorenja | ovisiti o vanjskom paketu (postojeći test) |
| Testovi | netDxf `PolygonalVertexes` koristiti kao **neovisno proročanstvo** u diferencijalnim testovima | — |

**Neispravni podaci splinea** (npr. pogrešan broj čvorova): danas ih rješava netDxf. Prijedlog je da ih Common prijavi postojećim `DEGENERATE_ENTITY` (bez novog koda u javnom API-ju) i preskoči. Je li to promjena ponašanja, mjeri se u A (očekivano 0 slučajeva u R0).

## 5. Verzioniranje (treba odluku)
- **F0 pravilo:** promjena pretvorbe CAD krivulja diže `CadConversionRules.Version` i `ConversionRulesVersion` (**3 → 4**, identitet `r4`), a **ne** `PipelineVersion`.
- **ADR-047 §4.5** kaže „`PipelineVersion` +1". To je napisano prije F0 i u sukobu je s F0 planom (§135–138).
- **Prijedlog R2-D1:** samo verzija pravila 3 → 4, uz ispravak teksta ADR §4.5. Posljedica je jednokratni preračun DXF dijelova i ponovne G7 potvrde. Oblici nisu pogođeni.

## 6. Koraci (svaki sa svojim vratima i zasebnim GO-om)
| Korak | Sadržaj | Vrata |
|---|---|---|
| **A — mjerenje (samo testovi)** | Za svaki SPLINE koji se stvarno uvozi u R0: testni referentni evaluator (neovisan, Cox–de Boor) uspoređuje se s netDxf `PolygonalVertexes(n)` za n = 32, 64, 128, 256. Mjeri se najveće odstupanje točke, Hausdorff i hoće li adaptivna petlja stati na istom n. Izvještaj po datoteci. | izmjereni brojevi tebi na uvid; **pragovi za C i D određuju se tek tada** |
| **B — evaluator u Common** | NURBS evaluator + sintetski testovi: prema Cox–de Booru, racionalna kružnica točna, zatvoreni i periodični slučaj, neispravni podaci. `AcisBSpline` na istom evaluatoru, uz RG testove zelene. | zeleno; izlaz uvoza nepromijenjen |
| **C — adapter + pravila v4** | `CadSpline` sa sirovim podacima; adapter bez `PolygonalVertexes`; verzije 4/4, `r4`; diferencijalni test protiv netDxf-a na svih 8 datoteka unutar pragova iz A | zeleno osim R0 razlike, i to **samo** u datotekama sa SPLINE |
| **D — R0** | izvještaj razlike po datoteci (Hausdorff, broj segmenata, klase kontura); selektivni blagoslov **samo** za odobrene datoteke; provjera veličine baze | dvostruko zeleno, pa commit C + D zajedno (kao RG D + E) |

## 7. Rizici
| Rizik | Mjera |
|---|---|
| **R0 je 14,82 / 15 MB.** Ponovno zapisivanje grunf datoteka (≈ 3000 splineova) može promijeniti veličinu zapisa. | Prije D izmjeriti veličinu novih zapisa. Ako se granica prelazi: STOP i tvoja odluka (granica ili način zapisa), ne blagoslov. |
| Promjena broja segmenata na granici konvergencije (jedan n više ili manje) | A mjeri koliko se splineova nalazi blizu praga 1e-3; odstupanje broja segmenata prijavljuje se po datoteci |
| Racionalni i periodični splineovi nisu u R0 | B ih pokriva sintetski i diferencijalno protiv netDxf-a. Bez stvarnog uzorka ne proglašavam ih „dokazanima"; za njih vrijedi samo da odgovaraju netDxf-u. |
| Trajanje testova (Integration ≈ 32–39 s) | A dodaje diferencijalni test nad ≈ 3000 splineova. Ako traje više od nekoliko sekundi, premješta se u kategoriju `Mjerenje`. |

## 8. Kriteriji zatvaranja R2
1. Adapter ne zove `PolygonalVertexes` (arhitekturni test). Evaluator je jedan, u Common, i koriste ga SPLINE i REGION.
2. Diferencijalni test protiv netDxf-a prolazi na svim SPLINE-ovima iz R0, unutar pragova iz A.
3. R0 razlika postoji samo u datotekama sa SPLINE-om. Klase i broj kontura su nepromijenjeni, osim ako ih ti izričito odobriš po datoteci.
4. Verzije 4/4, `r4`, test ključa cachea (r4 ≠ r3). `PipelineVersion` 11.
5. R0 ostaje ispod granice veličine ili postoji tvoja odluka o granici.
6. Dvostruki zeleni gate, CHANGELOG (preračun i G7) i ispravak ADR §4.5.

## 8a. Rezultat koraka A (mjerni test `R2SplineMeasurementTests`, kategorija `Mjerenje`, ≈ 3,6 s)
- **Pokrivenost:**
  - 3228 SPLINE-ova u tekstu i u netDxf dokumentu, od toga 3078 stvarno uvezenih; svi izmjereni.
  - 150 isključenih su svi u blokovima koji se ne razvijaju (LUBANJA_VW i LUBANJA_sub po 48, hajduk_210x210 54).
  - Neočekivanih podataka nema.
- **Podudaranje 3077 od 3078:** referenca (Cox–de Boor iz definicije) i netDxf daju do 5,1e-13 mm po točki, isti završni n (64; spline_wave 128) i isti broj segmenata. Oba grunf crteža (1517 i 1526) podudaraju se u potpunosti.
- **Jedina iznimka je `Decorative/spline_closed.dxf`** (sintetska):
  - DXF zastavica 70 = 0, ali prva i zadnja kontrolna točka su jednake, pa netDxf `IsClosed` = true;
  - netDxf tada uzorkuje **n točaka korakom (b−a)/n, bez ponovljene krajnje točke**;
  - s tim pravilom referenca se podudara do 7,3e-15 mm, uz isti završni n (256) i isti broj segmenata (256). Hipoteza je potvrđena mjerenjem.
- **„Blizu praga":** samo spline_wave (faktor 1,52) i spline_closed. Razlike reda 1e-13 ne mogu promijeniti odluku petlje.
- **Predloženi pragovi za B i C:**
  - po točki ≤ 1e-9 mm, uz isti n;
  - završni n i broj segmenata jednaki za svih 3078 splineova;
  - pravilo za geometrijski zatvoren spline prema R2-D6.

## 8b. Korak B — izvedba (GO vlasnika; odluke D1, D2, D3, D4 i D6 zaključane)
- **`Import.Common/NurbsCurve`** (internal) radi sljedeće:
  - provjerava podatke (`TryCreate` vraća razlog i nikad ne baca; namijenjeno za `DEGENERATE_ENTITY` u C);
  - računa de Boor: neracionalna grana je doslovno dosadašnji `AcisBSpline` (bit-identično), a racionalna radi u homogenim koordinatama;
  - uzorkuje: otvoreno s obje krajnje točke, zatvoreno korakom (b−a)/n bez krajnje točke (R2-D6).
- `AcisBSpline` je tanki omotač nad `NurbsCurve` (R2-D2).
- Adapter, verzije, identitet i R0 nisu dirani; izlaz uvoza mora ostati bajt-identičan (R0 u gateu).
- **Testovi** (`NurbsCurveTests`) uspoređuju s neovisnom definicijom Cox–de Boor:
  - nejednoliki čvorovi, stupnjevi 1–3;
  - težine 1 bit-identične kao bez težina; `AcisBSpline` bit-identičan zajedničkom evaluatoru;
  - racionalna četvrtina i puna kružnica (radijus 1 ± 1e-12);
  - otvoreno i zatvoreno uzorkovanje;
  - periodični (omotani) spline: samo evaluacija nad zadanim čvorovima i zatvorenost, bez tvrdnje o DXF semantici;
  - 10 vrsta neispravnih podataka.

## 8c. Korak C — prijedlog za pregled (bez GO-a)
**Opseg:**
1. **`CadSpline`** nosi sirove podatke umjesto netDxf-ova uzorkovača (`Func<int, List<Point2>>`): `Degree`, `Knots`, `ControlPoints`, `Weights` (prazno = neracionalno) i `IsClosed`.
   - Adapter **kopira** vrijednost netDxf `IsClosed`, kao i danas, bez vlastite odluke.
   - Pravilo R2-D6 primjenjuje Common na tu oznaku.
2. **Adapter** više ne zove `PolygonalVertexes`. Arhitekturni test zabranjuje i referencu `Spline::PolygonalVertexes` i delegat uzorkovanja u adapteru.
3. **Pretvorba:**
   - `NurbsCurve.TryCreate`; za neispravne podatke `DEGENERATE_ENTITY` s postojećom porukom „SPLINE bez upotrebljive geometrije preskočen." i preskok (R2-D3);
   - uzorkovanje `NurbsCurve.Sample(n, IsClosed)` kroz **istu** adaptivnu petlju i isti `MapSampledCurve` (segment zatvaranja za zatvorene);
   - `SPLINE_TESSELLATED` nepromijenjen.
4. **Verzije:** pravila 3 → 4, identitet `r4`, test ključa cachea (r4 ≠ r3), `PipelineVersion` 11. ADR-047 §4.5 se ispravlja prema F0 pravilu.

**Diferencijalni test (obvezujući pragovi R2-D4):**
- **Skup:** isti kao u koraku A, tj. svi SPLINE-ovi koji se stvarno uvoze iz R0. Izvor istine su entiteti uvoza tipa …SPLINE po handleu.
  - Očekuje se točno 3078 splineova, a test tvrdi broj.
  - Ako se skup promijeni (više ili manje splineova), test **pada**; ništa se tiho ne isključuje.
- **Isto uzorkovanje na obje strane:**
  - produkcijski uzorkovač iz Common (`NurbsCurve.Sample` s istim `IsClosed` i R2-D6) protiv netDxf `PolygonalVertexes(n)`, za n = 32, 64, 128, 256;
  - zatim produkcijska adaptivna petlja (`CadConversion.SampleAdaptive`, postaje `internal`) s oba izvora točaka.
  - Test ne prepisuje petlju; koristi produkcijsku funkciju.
- **Pragovi po splineu, za svih 3078:**
  - najveće odstupanje točke ≤ 1e-9 mm, uz isti broj točaka;
  - jednak završni n;
  - jednak broj segmenata (pravilo `MapSampledCurve`).
- **Izvještaj bez prikrivanja:** u svakom prolazu zapisuje se najveće odstupanje, broj splineova po završnom n i popis svih koji krše prag.
  - Pragovi se **ne smiju** mijenjati da bi test prošao. Pad = STOP i nalaz tebi.
- **Smještaj:** `Inostvor.Import.Common.Tests`, jer ima pristup Common i adapteru. Test je u gateu (procjena ≈ 2 s). Ako bude sporiji od 5 s, javljam prije premještanja.

**Očekivani učinak na R0 (mjeri se u D):** promjena bitova samo u 6 datoteka sa stvarno uvezenim SPLINE-ovima (oba grunf, hajduk_210x210, sub_93x51, spline_wave, spline_closed). U A je odstupanje bilo ≤ 5,1e-13 mm, uz iste n i iste segmente.
- LUBANJA_sub i LUBANJA_VW nemaju uvezenih SPLINE-ova, a REGION splineovi su već na zajedničkom evaluatoru (B, bit-identično).
- **Rizik veličine:** grunf zapisi se prepisuju, a R0 ima 14,82 / 15 MB. Prije blagoslova u D mjerim novu veličinu; ako prelazi granicu, STOP i tvoja odluka (R2-D5).

**Vrata C:** gate zelen osim R0 razlike, i to **samo** u tih 6 datoteka; diferencijalni test zelen; arhitekturni testovi zeleni. Commit tek zajedno s D (kao RG D + E).

**C — izvedba (GO vlasnika, uvjeti 1–7):**
- **Model i adapter:** `CadSpline` sa sirovim podacima; adapter bez `PolygonalVertexes` (`Arhitektura_AdapterBezNetDxfEvaluatoraSplinea`).
- **Pretvorba (`CadConversion`):**
  - `TryCreateCurve`; neispravni podaci → `DEGENERATE_ENTITY`;
  - `SampleSpline` = `SampleAdaptive(NurbsCurve.Sample(n, IsClosed))`;
  - `SampleAdaptive` i `BuildSampledSegments` (doslovno izdvojeno iz `MapSampledCurve`) su `internal`, pa ih test koristi bez prepisivanja.
- **Verzije:** 4/4, `r4`, `Verzija_TrenutnaNeDijeliKljucCacheaSPrethodnom` (r4 ≠ r3).
- **Dokumenti:** ADR-047 §4.5 i §10 ispravljeni (R2-D1); CHANGELOG.
- **Diferencijalni test** `R2DifferentialTests` (Common.Tests, u gateu): točno 3078, pragovi R2-D4, izvještaj `r2-korak-c-diferencijal.txt`.
- **Izmjene B:** `Verzija_ParFiksiran` (4, 4, r4); test ključa cachea uspoređuje trenutnu s prethodnom verzijom.

## 8d. Korak D — analiza prije blagoslova (`R2StepDAnalysisTests`, kategorija `Mjerenje`)
- **Usporedba po datoteci:** svih 6 datoteka uspoređeno je sa spremljenim zapisom, sve razlike.
  - Sažetak je isti u svih 6 (entiteti, segmenti, upozorenja, vanjske/rupe/otvorene).
  - Nema viška ni manjka zapisa, nema promjene poretka ni klase konture.
- **Vrste razlika:** samo koordinate segmenata (`seg`/`cseg` x1, y1, x2, y2) te `finding.x`/`finding.y` u oba grunf crteža (položaj nalaza na tim koordinatama).
- **Najveće |Δ|:** 5,7e-13 mm (prag 1e-9).
- **Veličina R0:** 14,820 → 14,821 MB (granica 15 MB).
- **Blagoslov:** samo 6 datoteka, `-ExpectedCommit 639112b` (commit koraka B).

## 9. Odluke za tebe
| # | Pitanje | Prijedlog |
|---|---|---|
| R2-D1 | Verzija: pravila 3 → 4 ili `PipelineVersion` + 1 | pravila 3 → 4, uz ispravak ADR §4.5 |
| R2-D2 | `AcisBSpline` na zajedničkom evaluatoru u R2 | da (jedan matematički kod), uz mjerenje utjecaja na `LUBANJA_sub` |
| R2-D3 | Neispravni podaci splinea | `DEGENERATE_ENTITY` i preskok, bez novog javnog koda; A mjeri da ih u R0 nema |
| R2-D4 | Pragovi diferencijalnog testa | odrediti nakon A, na izmjerenim brojevima |
| R2-D5 | Granica R0 od 15 MB | odluka tek ako D pokaže prekoračenje |
| R2-D6 | Spline s jednakom prvom i zadnjom kontrolnom točkom (netDxf `IsClosed`) | (a) isto pravilo kao netDxf: korak (b−a)/n, bez krajnje točke, plus segment zatvaranja. R0 tada ostaje praktički nepromijenjen. |

## Naknadni nalaz (2026-10-14)

Periodični SPLINE iz AutoCAD-a (`S1_Closed.dxf`, izvan R0): od koraka C/D (`8415fae`) odbija se kao `DEGENERATE_ENTITY`; prije se
uvozio, ali s geometrijom koja odstupa do 285 mm (netDxf preoblikuje periodične podatke pri učitavanju). Mjerenje i
zaključak: `docs/design/R3-DWG-PLAN.md` §11. Popravak nije odobren.
