# ADR-048 — INOSTVOR CAD: arhitektura, granice i spremanje (C0)

**Status:** PRIHVAĆEN (ACCEPTED) 2026-10-23 — osnova za C1, uz zaštite izvornih datoteka iz §1a.
**Datum:** 2026-10-23
**Faza:** C0 iz `docs/ROADMAP-FAZE.md` (ADR + izolirani spike R-4). Otključava C1 (CAD jezgra bez UI-ja).
**Odnosi:** `ROADMAP-FAZE.md` §2 (model gole geometrije), §3 (odluke), §6 (faze); ADR-039 §3 (CAD kao izvor geometrije);
ADR-037 (ruter „Uredi"); ADR-047 (DWG uvoz); ADR-029 (netDxf izvoznik); ADR-035 Inc 2·B (reusable canvas).

Ovaj dokument **ne zamjenjuje** `ROADMAP-FAZE.md`. On ga razrađuje samo ondje gdje C0 traži ADR, a oznake
(§, O-brojevi) preuzima iz njega. Gdje se nešto tvrdi „iz koda", to je provjereno čitanjem 2026-10-23; ostalo je prijedlog.

---

## 1. Odluke vlasnika uz ovaj ADR (2026-10-23)

| # | Odluka |
|---|---|
| D1 | **Spremanje u JOB ostaje izričit korak.** CAD se koristi i uređuje samostalno; tek „Spremi u JOB" unosi izmijenjenu geometriju u proizvodni tijek. Nema automatskog CAM-a nakon svake izmjene. (Potvrđuje §2.2 t. 2 i §2.5.) |
| D2 | **Stanje G5 se provjerava u kodu**, ne preuzima iz dokumenta (rezultat u §2). |
| D3 | **Kote ostaju u C10.** Funkcionalno crtanje i uređivanje ne čekaju kotiranje. |
| D4 | **C0–C4 ostaju odvojeni od JOB-a.** Prva uporabna verzija = crtanje i uređivanje samostalnog crteža; povezivanje s dijelom u JOB-u je C5. |

## 1a. Odluke nakon spikea R-4 i zaštite izvornih datoteka (vlasnik, 2026-10-23)

| # | Odluka |
|---|---|
| D5 | ADR-048 prihvaćen kao osnova za C1. |
| D6 | **O15 = opcija (a), uz strožu zaštitu** (niže). |
| D7 | **Zadana verzija spremanja DXF-a: R2004.** |
| D8 | `ROADMAP-V2.md` usklađen s `ROADMAP-FAZE.md` samo za red G5; statusi drugih stavki nisu mijenjani. |

**Pravila zaštite od gubitka podataka (obvezna u C1 i dalje):**

1. Izvorni DXF/DWG ostaje netaknut dok korisnik izričito ne odabere drugačije; **u C1 prepisivanje izvora nije dopušteno** (nema „Spremi u izvornu").
2. Ako CAD naiđe na entitete koje ne može vjerno modelirati (REGION, 3DSOLID, zatvoreni/periodički SPLINE, ostali nepodržani), prikazuje upozorenje s **popisom tipova i brojem po tipu**. Svaki takav entitet evidentira se u dokumentu (`UnsupportedEntities`), nikad se ne odbacuje tiho.
3. Uvoz/uređivanje odvojeni su od izvoza. Izvoz u **novu** DXF datoteku dopušten je tek uz izričito upozorenje o nepodržanim entitetima koji u njoj neće postojati; zadano odredište nikad nije putanja izvora.
4. Za zatvorene/periodičke SPLINE-ove ne tvrdi se očuvanje geometrije dok to ne dokaže test; do tada se tretiraju kao nepodržani.
5. Crtanje i uređivanje LINE, ARC, CIRCLE i LWPOLYLINE nije blokirano prisutnošću nepodržanih entiteta.
6. Razlika opsega elipse od ~1e-3 u spikeu **ostaje nepotvrđena hipoteza** (uzorkovanje ezdxf-a); ne koristi se kao dokaz problema ni ispravnosti.

---

## 2. Preduvjet G5 — stvarno stanje (provjereno 2026-10-23)

| Tvrdnja iz roadmapa | Nalaz u kodu / testovima |
|---|---|
| G5 ✅ zatvoren (`ROADMAP-FAZE.md`, O1) | **Potvrđeno.** `JobViewModel.ReplacePartGeometry(PartItemViewModel, string, ReadOnlySpan<byte>)` postoji (`JobViewModel.cs`, commit `f7b53c3`); piše novu verziju u radno spremište (`IDxfWorkingCopyStore.Write`), nova `ProjectDxfSource`, mijenja samo `DxfSourceId`, briše `ExcludedContourIds` (D1), jedna reobrada = jedan korak povijesti, atomarnost (zapis i hash prije izmjene; pad obrade vraća stanje). |
| G5 ⬜ (`ROADMAP-V2.md` red „Verzije geometrije dijela u JOB-u") | **Zastarjelo.** `ROADMAP-V2.md` treba uskladiti s `ROADMAP-FAZE.md` (promjena dokumenta traži zaseban GO). |
| 17 testova | `ViewModels.Tests/JobGeometryVersionTests.cs`: zamjena (identitet i odluke ostaju), Undo/Redo više ciklusa, dva dijela, O17 slučajevi, fingerprint (promašaj cachea), atomarnost (3 načina pada), bez radnog spremišta, samodostatan `.ino`, brisanje dijela nakon zamjene, migracija starog projekta, **D3: placement ostaje, okvir iz nove geometrije, `IsOutsideSheet`/`HasProblem`**. Svi ulaze u gate (3357 prolaznih na dan 2026-10-23). |
| Provjera sudara novog obrisa s drugim komadom (KP u planu G5) | **Nije pokrivena testom** — D3 test pokriva samo izlazak izvan lima. Posljedica za C5, ne blokira C1–C4. |
| 🔬 veličina radne mape i brzina pisanja | **Nije mjereno.** |
| UI poziv | `ReplacePartGeometry` nema pozivatelja u `src/` osim samog sebe — očekivano („nema UI-a do C5"). |
| Ograničenje | Zamjena radi samo za `PartSourceKind.Dxf`. Dijelovi iz oblika/predloška nemaju DXF izvor i izvan su G5. DWG izvori: izmjena geometrije stvara DXF verziju (O16, ADR-047 §10.2) — provjeriti u C5 da to pokriva i DWG-uvezene dijelove. |

**Zaključak:** preduvjet G5 za C5 je ispunjen u kodu. Preostale rupe (sudar, mjerenje, dokumenti) nisu blokada za C1–C4.

---

## 3. Granice (što CAD jest i nije)

- **CAD je izvor geometrije, ne CAM.** Rezultat je običan `Part` (ADR-039 I1). CAD nema vlastiti toolpath, nesting ni G-kod.
- **Izvornu datoteku kupca CAD ne mijenja** osim izričitim „Spremi u izvornu datoteku" uz provjeru hasha (§2.2 t. 4).
- **Samostalni dokument ne dodiruje JOB** (C0–C4). Jedini put u JOB je „Pošalji u JOB" (C5), a za dio u JOB-u „Spremi u JOB" (G5 API).
- **2D, plazma/lim.** Bez 3D, bez ACIS-a (REGION/3DSOLID se ne modeliraju u CAD-u; vidi §6, rizik R5).
- **DWG pisanje nije u opsegu** (O13/F3; vlasnik 2026-10-23). DWG se čita (ADR-047); iz CAD-a se sprema DXF.

## 4. Interni CAD model (prijedlog ⚖️)

- **Entiteti (modelirani):** LINE, ARC, CIRCLE, LWPOLYLINE (zatvorena/otvorena, s bulgeom) i ELLIPSE (prava elipsa/eliptični luk; od izreza ELLIPSE, D9). Svaki ima stabilan interni `EntityId` (ne DXF handle) i `LayerId`.
- **Slojevi:** naziv, boja (ACI), vidljiv, zaključan, zamrznut. Isključen sloj se ne šalje u JOB (C6).
- **Dokument:** entiteti, slojevi, jedinice izvora (`$INSUNITS` se čita pri otvaranju i samo prikazuje uz upozorenje kad nisu mm — E1a; CAD ne skalira geometriju; E1b: spremanje čuva deklarirane jedinice — `CadDxfWriter` piše izvorni numerički kod `CadDocument.SourceUnitsCode` (poznate jedinice 1/2/4/5/6, `Other` vjerno npr. 99), bez ikakve promjene koordinata. **Ograničenje:** `Undeclared` (varijable nema u izvoru) i dokument bez podatka o jedinicama zapisuju se kao `$INSUNITS=0`, jer netDxf 3.0.1 ne može izostaviti varijablu (provjereno: `Save` uvijek piše broj, a `Load` ne razlikuje izostavljeno od 0); pri ponovnom otvaranju to je `Unitless`, uz isto upozorenje), ciljna DXF verzija pri spremanju, `Dirty`, povijest.
- **Neovisan o knjižnici:** model ne ovisi o netDxf-u. Čitanje/pisanje su adapteri na rubu (kao `Import.Common` ↔ čitači).
- **Nemodelirani entiteti (O15):** prijedlog je *prenositi neizmijenjene* pri spremanju, nikad tiho izgubiti. Izvedivost ovisi o spikeu R-4 (§8, dio C).

## 5. Dva konteksta i spremanje (preuzeto iz §2.5, bez izmjene)

Samostalni dokument: Spremi / Spremi kao / **Pošalji u JOB**. Dio iz JOB-a: **Spremi u JOB** (zadano), **Spremi u izvornu**, **Spremi geometriju kao…**; stanja „nije spremljeno u JOB" i „nije spremljeno u datoteku" su neovisna (O19).
Matrica formata je ona iz `ROADMAP-FAZE.md` §C0 (DXF 2000–2018: C1/C5; R12: F6; DWG: samo čitanje, spremanje kao DXF; SVG: uvoz).

## 6. Ključne odluke za C1 (prijedlozi ⚖️)

| # | Pitanje | Prijedlog |
|---|---|---|
| O10 | Undo | Samostalni dokument: vlastita povijest; dio iz JOB-a: povijest CAD sesije, a „Spremi u JOB" = jedan korak JOB-a. Mehanizam (naredbe s inverzom ili snimke) odlučuje se mjerenjem u C1 (R-1). |
| O15 | Nemodelirani entiteti | Prenositi neizmijenjene; ako knjižnica to ne može (spike C), upozoriti **prije** spremanja s popisom. |
| O17 | Izostavljene konture nakon izmjene | Preslikavanje po geometrijskom potpisu (b); G5 danas sigurno briše sve (D1). Implementacija u C5a. |
| O9 | Desni klik | Enter/kontekst; pan srednjom tipkom (C2). |
| — | Zadana DXF verzija spremanja | Prijedlog AutoCAD 2000 ili 2004; odluka nakon spikea (A, C). |
| — | Elipsa/spline pri otvaranju u CAD-u | **Otvoreno, sužena spikeom (§8):** ELLIPSE se čuva (centar, osi, omjer bitovno/≤3e-15), SPLINE se čuva osim zatvorenog/periodičkog (S1_Closed mijenja geometriju) i mijenja zastavice/težine, REGION se gubi. Odluka: modelirati, pretvoriti u polilinije (gubi se točnost) ili otvarati s izričitim upozorenjem bez „Spremi u izvornu” za takve entitete. |

## 7. Prijedlog strukture projekata (⚖️, ne zaključava imena)

`Inostvor.Cad.Core` (model, naredbe, povijest; bez UI-ja i bez netDxf-a) · adapter za DXF (čitanje/pisanje, netDxf) · `App` (radni prostor, naredbeni redak, trake).
Canvas se naslanja na `CanvasView`/`SceneRenderer` (ADR-035 Inc 2·B). Naredbe testabilne bez UI-ja (isti obrazac kao `JobViewModel`).

## 8. Spike R-4 (izolirani, bez dodira solutiona) — REZULTATI 2026-10-23

`artifacts/c0/r4/` — harness `CadSpikeR4` (netDxf 3.0.1) + usporedba nezavisnim čitačem ezdxf 1.4.4; izvještaji `r4-rezultat.md` i `r4-detalj.txt`.
Pokretanje na korisnikovom računalu (build 0, run 0, `.sln` i lock hash nepromijenjeni). **Dokazuje samo kompatibilnost s nezavisnim čitačem, ne s AutoCAD-om.**

| Dio | Što je mjereno | Rezultat |
|---|---|---|
| A, B | Sintetički model (LINE, ARC, CIRCLE, LWPOLYLINE s bulgeom zatvoren/otvoren, 4 sloja) zapisan u R2000, R2004, R2007, R2010, R2013, R2018; čitanje ezdxf-om i netDxf-om | **Svih 6 verzija:** 7 entiteta, slojevi (boja, vidljivost, zaključanost, zamrznutost) identični, audit 0 grešaka. Najveća razlika vrijednosti **3,55e-13** — netDxf piše **15 značajnih znamenki**, pa round-trip nije bitovno jednak (testovi trebaju toleranciju). |
| C | 132 DXF iz `tests/TestData`, Load → Save R2004 i R2018 → Load (netDxf pogled) | 264 uspješna; **55 datoteka se ne učita — sve DXF R12** (`DxfVersionNotSupportedException`: "Unknown" 53, "AutoCad12" 2; cijela mapa `inch/`). Uspješne: nema razlike u broju entiteta u netDxf pogledu (slabo jamstvo: broji samo što netDxf učita). |
| D | Isto, ezdxf: broj entiteta po tipu i opseg crteža, zatim po-entitetna usporedba za sve datoteke s razlikom | 121 od 132 bez razlike (≤1e-9); **11 s razlikom**, protumačenih ispod. |

**Nalazi dijela D (11 datoteka s razlikom):**

| Nalaz | Podaci | Težina |
|---|---|---|
| **REGION se gubi** | `LUBANJA_sub_200x190.dxf`: 14 REGION → 0 | **Stvaran gubitak.** Tiho bi nestali da CAD spremi taj DXF kroz netDxf. |
| **Zatvoreni/periodički SPLINE mijenja geometriju** | `S1_Closed.dxf`: zastavice 3339→2306, `closed` False, kontrolne točke se razlikuju do 1087 jedinica, opseg se pomakne ~181 | **Stvarna promjena geometrije** (poklapa se s razlogom `DxfPeriodicSplineReader`-a u uvozu). |
| SPLINE: zastavice i težine | Svi SPLINE-ovi (1526 + 1517 u `grunf_*`, te `spline_closed`, `spline_wave`, `S1_Coincident_open`): zastavice se mijenjaju, netDxf upisuje težine; **kontrolne točke i čvorovi ≤ 5,1e-13** | Geometrija ista, ali ne i zapis; značenje promjene zastavica nije analizirano. |
| ELLIPSE | Centar, osi i omjer ≤ 3,1e-15; završni parametar 2π → 6,28318530717959 (15 znamenki). Razlika opsega ~1e-3 je **vjerojatno** artefakt ezdxf-ova uzorkovanja, ne geometrije (izvedeno, nije izmjereno) | Čuva se. |
| POLYLINE → LWPOLYLINE | `grunf_boljenesto`: 13 POLYLINE → 13 LWPOLYLINE dodatno (6→19); skup vrhova (broj i suma X) isti | Čuva se; promjena tipa. |
| DIMENSION | `N2_mjesovito`: opseg kote se razlikuje 0,0917 (netDxf ponovno generira blok kote); LWPOLYLINE, CIRCLE, HATCH, MTEXT jednaki | Nije geometrija rezanja. |

**Ograničenja spikea (ne tvrdi se više od izmjerenog):** D je tipovi + opseg, a po-entitetna usporedba samo za SPLINE, ELLIPSE i POLYLINE u 11 datoteka; samo R2004 u D (R2018 spremljen, nije uspoređen); R12 se uopće ne čita; ostali tipovi (HATCH, MTEXT, INSERT) uspoređeni samo brojem i opsegom; nije provjerena kompatibilnost s AutoCAD-om.

**Posljedice za odluke:**
- **O15 (nemodelirani entiteti):** "prenositi neizmijenjeno" kroz netDxf **nije izvedivo** za REGION (gubi se) i **nije sigurno** za zatvoreni/periodički SPLINE. Opcije: (a) CAD pri otvaranju datoteke s takvim entitetom izričito upozori i za njih ne dopusti „Spremi u izvornu”, (b) vlastiti zapis DXF-a za te entitete (zasebno istraživanje). **Preporuka za C1: (a).**
- **R12 (F6):** CAD ne može otvoriti R12 kroz netDxf; 55 testnih datoteka je R12. Potvrđuje da je F6 zasebna faza, ne dio C1.
- **Zadana verzija spremanja:** svih 6 verzija prolazi sintetički test; prijedlog **R2004** (odluka vlasnika).

## 9. Rizici

| # | Rizik | Ublažavanje |
|---|---|---|
| R1 | Trošak Undo snimki na velikim crtežima (R-1) | Mjerenje u C1 prije odabira mehanizma. |
| R2 | Velik CAD XAML i XamlCompiler (R-2/P4) | Radni prostor u zasebnim kontrolama; rano provjeriti build. |
| R3 | DXF R12 (R-3) | F6, izvan C0–C4. |
| R4 | netDxf ne čuva sve (R-4) — **potvrđeno spikeom:** REGION 14→0, zatvoreni/periodički SPLINE mijenja geometriju, R12 se ne čita, DIMENSION se ponovno generira | Preporuka O15 (a); takvi entiteti samo uz upozorenje; testovi s tolerancijom 1e-9 zbog 15 znamenki. |
| R5 | REGION/3DSOLID: uvoz u JOB ih čita vlastitim ACIS čitačem (RG), a CAD ih ne bi modelirao | Odluka u C1: CAD otvara samo ono što modelira + jasan popis; REGION se ne sprema natrag. |
| R6 | Točnost: brojevi u DXF tekstu, bulge/luk round-trip, mjerilo (INSUNITS) | Izmjereno: 15 značajnih znamenki, max razlika 3,55e-13 na sintetičkom modelu; tolerancija u C1 testovima (npr. 1e-9). |
| R7 | CAD i uvoz imaju dvije putanje čitanja istog DXF-a | CAD gradi svoj model; konture za CAM uvijek kroz postojeći `ContourBuilder` nakon „Spremi u JOB" (C5). |

## 10. Što ovaj ADR NE radi

Ne mijenja kod, `Part`, JOB, `ProjectStore`, uvoz ni CAM. Ne uvodi nove pakete u solution. Ne obećava DWG pisanje, kote, TEXT ni SVG. Ne zatvara O3, O10 (mehanizam), O15 (konačno) ni O17 (implementacija).

## 11. Kriterij prihvaćanja (iz C0)

ADR prihvaćen; izvještaj spikea (§1.3 po knjižnici i verziji); O1, O3, O10, O12, O13, O15, O17, O19 donesene ili izričito odgođene s posljedicom.
**Do prihvaćanja:** O1 ✅, O19 ✅, O13 odgođen (nema DWG pisanja), O12 djelomično (ADR-047 za čitanje; netDxf za DXF — čeka spike), O3/O10/O15/O17 prema §6.

## 12. C1 — stanje implementacije (izrez 1: jezgra bez UI-ja)

Stanje: **2026-10-23, izrez 1 prihvaćen (odluka vlasnika) i commitan.** Rezultat gatea ispod.

**Rezultat gatea** (`tools\build.ps1`, 2026-10-23): build 0 upozorenja, 0 grešaka; exit code 0; ispis `SVE PROSLO`. `Inostvor.Cad.Tests`: 53/53 prolazi. **3410** je zbroj prolazaka po projektima iz ispisa (146 + 752 + 45 + 80 + 100 + 42 + 53 + 218 + 100 + 1039 + 77 + 293 + 465), a ne ukupni broj koji bi gate ispisao završnim retkom (taj redak ne postoji). `Inostvor.sln`: 21 dodani redak, 0 obrisanih (tri projekta i njihove x64 konfiguracije).

**Mjerenja na stvarnim crtežima** (bez pragova): LUBANJA_sub_200x190 (790 KB): čitanje 79 ms, pisanje 28 ms, 968 entiteta, nepodržano ELLIPSE×8 i REGION×14, 0 upozorenja. grunf_boljenesto_700x850 (1,4 MB): 82 / 20 ms, 1481 entiteta, nepodržano SPLINE×1517. grid_2000_circles (210 KB): 20 / 15 ms, 2001 entitet. Datoteka od 21 MB nije mjerena. Dvostruko čitanje na ovim crtežima nije problem.

**Posljedica:** dok ELLIPSE i SPLINE nisu modelirani, CAD ne može vjerno urediti dio stvarnih crteža; čuvanje je zaštićeno (upozorenje + potvrda), ali ne i uređivanje.

**Odluke vlasnika nakon izreza 1 (2026-10-23):**

- D9: **ELLIPSE se modelira prije izreza 2** kao prava elipsa u modelu (središte, glavna os, omjer osi, početni i završni parametar) — ne kao segmenti; DXF čitanje/pisanje, testovi i stvarni crtež (LUBANJA, 8 elipsi) kao regresijski slučaj.
- D10: **SPLINE ostaje nepodržan** uz izričito upozorenje i zaštitu od tihog gubitka; zasebna funkcionalna faza nakon prvog radnog CAD prostora. Bez aproksimacije koja mijenja proizvodnu geometriju.
- D11: **REGION ostaje nepodržan** uz izričito upozorenje i zaštitu od gubitka podataka.
- Redoslijed: ELLIPSE izrez → pregled i GO → izrez 2 (CanvasView/SceneRenderer/Camera2D) → SPLINE faza.

**Projekti** (u `Inostvor.sln` samo tri nova projekta i njihove x64 konfiguracije; ništa postojeće nije mijenjano):

- `src/Inostvor.Cad` — model (`CadLine/Arc/Circle/Polyline`, nepromjenjivi; polilinija kopira vrhove), `CadLayer`, `CadDocument` (kolekcije samo za čitanje), `CadSelection`, `CadHitTester`, `UnsupportedEntity`, `CadExportPolicy`. Bez ikakvih referenci (ni projektnih ni paketnih). Nijedan postojeći projekt ne referencira CAD.
- `src/Inostvor.Cad.Dxf` — `CadDxfReader` (sirovo skeniranje ENTITIES + netDxf; sve izvan LINE/ARC/CIRCLE/LWPOLYLINE/2D POLYLINE s OCS +Z i Z = 0 evidentira se kao nepodržano; nesklad brojeva daje upozorenje) i `CadDxfWriter` (nova datoteka, zadano R2004, jedinstvena privremena datoteka u istoj mapi pa premještanje; postojeći crtež na odredištu ostaje netaknut do uspjeha). Ovisi o `Inostvor.Cad` i netDxf-u; netDxf tipovi ne izlaze kroz javnu površinu.
- `tests/Inostvor.Cad.Tests` — geometrija, dokument, odabir, politika izvoza, round-trip uz toleranciju 1e-9, zaštita izvora (hash), nepromjenjivost, privremena datoteka, OCS/Z i klasifikacija POLYLINE oznaka, stvarni crteži (LUBANJA s 14 REGION-a, `grid_2000_circles`, `grunf_boljenesto`) uz mjerenje trajanja u izlazu testa.

**Javna sučelja su privremena (odluka vlasnika 2026-10-23).** Novi projekti namjerno nemaju `PublicAPI.Shipped.txt`; zamrzavanje javne površine se odgađa, a površina se stabilizira prije šire uporabe CAD-a. Do tada se nijedan drugi projekt ne smije osloniti na javne tipove CAD-a.

Zaštite §1a ostvarene u kodu: nema API-ja za prepisivanje izvora; izvoz u izvornu putanju je odbijen; nepodržani entiteti traže izričitu potvrdu uz popis „tip × broj". Svaki SPLINE je u C1 nepodržan.

**Poznata ograničenja izreza 1:** čitač čita datoteku dvaput (sirovo skeniranje + netDxf) — utjecaj se mjeri na stvarnim crtežima prije bilo kakve promjene; `CadExportPolicy` obavlja provjeru datoteke (I/O) u jezgri; stari 2D POLYLINE s oznakama krivuljnog ugađanja netDxf ne razlikuje od običnog pa se prijavljuje kao upozorenje neskladom brojeva.

**Nije u izrezu 1:** most prema `CanvasView`/`SceneRenderer`/`Camera2D`, UI upozorenja i otvaranje datoteke u aplikaciji, Undo (R-1 mjerenje). To je izrez 2 i traži App/WinUI izmjene.

## 13. C1 — izrez ELLIPSE (D9)

Napisano i testirano 2026-10-23 (još nije commitano; čeka pregled vlasnika).

- `Inostvor.Cad/CadEllipse.cs`: prava elipsa u DXF obliku (središte, vektor velike osi, omjer osi, parametri t u radijanima), okvir iz ekstrema unutar raspona, numerička udaljenost točke za odabir (180 uzoraka + ternarno traženje). Elipsa se ne pretvara u segmente.
- `CadDxfReader`: netDxf polarne granice luka → parametri t (formula t = atan2(a·sin θ, b·cos θ), kao u uvozu, test T-E1); elipsa s normalom ≠ +Z, Z ≠ 0 ili neispravnim osima evidentira se kao nepodržana. `CadDxfWriter`: parametri → polarni kutovi; puna elipsa bez granica.
- Testovi (`CadEllipseTests`, 10): poravnata, zakrenuta 90° i 45°, luk prvog kvadranta, luk preko nule, omjer 1, odabir, round-trip (puna zakrenuta, luk, luk preko nule; 1e-9), normala −Z, LUBANJA (8 elipsi modelirano, REGION×14 i dalje nepodržan, round-trip 1e-6).
- **Rezultat gatea:** build 0 upozorenja, 0 grešaka; exit code 0; `SVE PROSLO`; `Inostvor.Cad.Tests` 63/63; zbroj prolazaka po projektima iz ispisa 3420 (146 + 752 + 80 + 45 + 100 + 42 + 218 + 77 + 1039 + 100 + 63 + 293 + 465) — zbroj, ne ispisan završni ukupni broj.
- Nepodržano i dalje: SPLINE (D10), REGION (D11), HATCH, TEXT, DIMENSION, INSERT i ostalo.

## 14. C1 — izrez 2: CAD pregled u prozoru (samo čitanje)

Napisano i testirano 2026-10-23 (nije commitano; čeka ručni smoke test i pregled vlasnika).

- **Mod:** `WorkspaceMode.Cad` u postojećem prozoru; vlastiti Grid u `MainWindow.xaml` (zaglavlje Natrag / Otvori DXF / Uklopi, područje za grešku i obavijesti, `CanvasView` s `ShowReference=False`, traka odabira). Gumbi se spajaju iz code-behinda, ne preko `x:Bind` (ranija NRE u `CanvasView.Attach`).
- **Domena:** `CadViewerViewModel` (ViewModels) implementira `ICanvasHost` i `ICanvasPointerHandler`; učitava kroz `ICadDocumentLoader` (Inostvor.Cad), implementacija `DxfCadDocumentLoader` (Inostvor.Cad.Dxf) registrirana u `App.xaml.cs`. **ViewModels referencira `Inostvor.Cad`, NE `Inostvor.Cad.Dxf` ni netDxf**; testni projekt ViewModels referencira `Cad.Dxf` samo za stvarni DXF.
- **Scena:** `CadSceneBuilder` (internal) → `RenderScene`; svaki entitet je jedna kontura s `Id` = `CadEntity.Id`, `ContourKind.Unclassified` (siva, bez ispune). Skriveni/zamrznuti slojevi se ne crtaju; zaključani se crtaju, ali se ne odabiru. Degenerirani entiteti se preskaču i broje (ne ruše).
- **Elipsa:** model ostaje `CadEllipse`; samo prikaz je lomljena linija. Tolerancija tetive 0,005 mm (mjereno u mm, dakle neovisno o zoomu), gornja granica 4096 segmenata po elipsi; ako tolerancija ne stane, elipsa se crta ograničeno i **prijavljuje u upozorenjima** (`EllipsesOverCap`). Granica segmenata iz ocjene `a³·dt²/(8·b²)`; odstupanje mjereno testom prema numeričkoj udaljenosti modela.
- **Odabir:** klik i Ctrl+klik (`CadHitTester.Pick`, tolerancija 6 px / mjerilo kamere); klik u prazno briše odabir, Ctrl+klik u prazno ga ne dira. **Shift+klik = cijela kontura** (`CadChains.ConnectedIds`, graf spojenosti po krajevima, tolerancija 0,05 mm, samo odabirljivi slojevi; lanac staje na SPLINE-u jer se ne crta); Shift+Ctrl+klik prebacuje cijeli lanac. Shift se prosljeđuje preko nove zadane metode `ICanvasPointerHandler.PointerPressed(world, ctrl, shift)` i jedne linije u `CanvasView`. Nema box-odabira (AutoCAD window/crossing: sljedeća faza; `CadHitTester.PickWindow` već postoji).
- **Nepodržani entiteti:** uvijek vidljiva obavijest „NIJE prikazano (nepodržani entiteti): REGION × 14, …". Greška čitanja = jasna poruka + prazna scena, dokument se ne zadržava.
- **Zaštita JOB-a:** `MainViewModel.IsCadMode`, `EnterCadMode`/`BackFromCad` mijenjaju samo mod; `CanUndo`/`CanRedo` su false u CAD-u, a `Undo()`/`Redo()` imaju i ulazni guard; `OnRootKeyDown` u CAD modu guta Ctrl+Z/Y; Delete radi samo u Job/Nesting modu pa ne dolazi do JOB-a.
- **Poznati rizici:** čitanje DXF-a ide sinkrono na UI niti (zamrzavanje na vrlo velikim datotekama; nije mjereno u prozoru); `RenderScene` se gradi iznova pri svakoj promjeni odabira (kao Single Part; nije mjereno na velikim crtežima); `ShowReference=False` nije vizualno provjeren.
- **Nije u izrezu 2:** crtanje, uređivanje, spremanje/izvoz, box-odabir, SPLINE, boje slojeva, JOB poveznica, AutoCAD-sličan prozor (alatne palete, naredbeni redak, statusna traka — cilj kasnije faze).
- **Rezultat gatea:** build 0 upozorenja, 0 grešaka; `SVE PROSLO`; `Inostvor.ViewModels.Tests` 1062/1062 (CAD filter: 26/26), `Inostvor.Cad.Tests` 63/63; zbroj prolazaka po projektima iz ispisa 3450 (146 + 80 + 45 + 752 + 100 + 42 + 218 + 1063 + 100 + 69 + 77 + 293 + 465; nakon dodanog Shift+klika, `Inostvor.Cad.Tests` 69/69, `ViewModels.Tests` 1063/1063) — zbroj, ne ispisan završni ukupni broj. Ručni smoke test u prozoru (vlasnik, LUBANJA i sub_93x51): prikaz, obavijest o nepodržanom (REGION × 14, SPLINE × 24), Ctrl+klik, Shift+klik i poruka za R12 potvrđeni; Ctrl+Z/Natrag i ponovljeni Ctrl+klik isključivanje nisu izričito potvrđeni.
- **Mjereno (LUBANJA, test):** 976 entiteta, nacrtano 975, 1 degenerirani preskočen i prijavljen, REGION × 14 navedeno, 8 elipsi, nijedna preko granice segmenata; otvaranje + izgradnja scene 155–223 ms (test, ne prozor). Odstupanje lomljene linije elipse mjereno neovisnim gustim uzorkovanjem: ≤ 0,0050 mm za sve ispitane (najgore 0,0049975).
- **Nalaz (izvan opsega izreza 2; riješen u izrezu 3, vidi §15):** `CadEllipse.DistanceTo` je za točku uz sam šav pune elipse (t = 0 ≡ 2π) vraćao 0,0088 mm umjesto 0,0000125 mm. Posljedica je mogući promašaj klika na elipsu.

## 15. C1 — izrez 3: popravak `CadEllipse.DistanceTo`

Napisano i testirano 2026-10-24 (nije commitano; čeka pregled vlasnika).

- **Uzrok (izmjeren, Python replika starog algoritma = 0,008828 mm kao u testu):** traženje najbliže točke bilo je ograničeno na prozor `[i−1, i+1]` oko JEDNOG najboljeg od 180 uzoraka. Na šavu pune elipse (t = 0 ≡ 2π) za i = 0 prozor je bio `[0, 1]` i nikad nije obuhvaćao `[179, 180]`, gdje je ležalo pravo najbliže mjesto (indeks ≈ 179,5). Tankoća elipse samo pojačava posljedicu (veća zakrivljenost); nije izvor greške. Raniji zapis „precjenjuje za tanku elipsu" bio je preširok.
- **Popravak (samo `Inostvor.Cad/CadEllipse.cs`):** račun u koordinatama elipse; stacionarne točke kvadrata udaljenosti su nultočke f(t) = (b² − a²)·sin t·cos t + a·u·sin t − b·v·cos t. Raspon se uzorkuje (do 720 uzoraka), u svakom intervalu s promjenom predznaka f nultočka se nalazi raspolavljanjem (60 koraka), a rezultat je minimum po nultočkama i svim uzorcima (uključujući krajeve luka). Rezultat je uvijek stvarna udaljenost do točke elipse. Nulta velika os → udaljenost do središta; nenumerički ulaz → NaN.
- **Testovi (`CadEllipseDistanceTests`, 12 metoda / 23 slučaja):** regresija s točno onim slučajem iz izreza 2, točke na elipsi uz šav, slučajne točke prema neovisnoj referenci (tanke, vrlo tanke i obične elipse, više orijentacija), lukovi, kružnica (točno), stare vrijednosti iz `CadEllipseTests`, degenerirani ulazi, NaN, trošak.
- **Rezultat gatea:** build 0 upozorenja, 0 grešaka; `SVE PROSLO`; `Inostvor.Cad.Tests` 92/92; zbroj prolazaka po projektima iz ispisa 3473 (146 + 80 + 752 + 100 + 45 + 42 + 218 + 100 + 1063 + 77 + 92 + 293 + 465) — zbroj, ne ispisan završni ukupni broj.
- **Trošak (izmjereno):** 2000 poziva `DistanceTo` (mješavina tanke i obične elipse) 127,8 ms, prosjek 63,9 µs po pozivu. Hit-test zove `DistanceTo` jednom po entitetu po kliku (LUBANJA: 8 elipsi ≈ 0,5 ms po kliku, procjena, ne mjerenje `Pick`-a).
- **Ne mijenja se:** DXF adapter, `CadSceneBuilder`, sučelja, SPLINE, cache.

## 16. C1 — izrez 6a: SPLINE (neperiodicni) i nova ovisnost `Cad.Dxf -> Import.Common`

Napisano 2026-10-24 (nije commitano; čeka rezultate gatea i pregled vlasnika).

- **Dodatak ADR-u (najmanja korekcija):** §4 i §15 navode da `Inostvor.Cad.Dxf` ovisi samo o `Inostvor.Cad` i netDxf-u. Provjereno prije izmjene: nijedan ADR-048 odlomak ni arhitektonski test ne brani brid `Cad.Dxf -> Import.Common` (`Import.Common.Tests/ArchitectureTests` ograničava samo ŠTO Common smije referencirati: Core, Kernel, BCL; `R3cIdentityAndArchitectureTests` ograničava tko smije referencirati DWG adapter). Novi brid je dopušten **samo za jednu svrhu**: uzorkovanje neperiodičnog SPLINE-a istim evaluatorom i istom ogradom zakrivljenosti kao uvoz POSLA. Ostalo u `Import.Common` CAD ne smije koristiti.
- **Ulazna točka:** jedna javna statička klasa `Inostvor.Import.Common.SplineSampler` (`TrySample`, `MaxChords` = 4096, `ChordTolerance` = 0,005). Prima ravne nizove brojeva (nema internal tipova u potpisu), vraća ravni niz x,y ili razlog; ne baca zbog podataka. `NurbsCurve` i `SplineTessellation` ostaju internal. Jedina izmjena postojećeg koda: `CadConversion.TrySampleSpline` iz `private` u `internal` (algoritam, verzija pravila r7, R0/zlatne reference i cache nepromijenjeni).
- **Model:** `CadSpline` (Inostvor.Cad) čuva izvorne podatke (stupanj, čvorove, kontrolne točke, težine, oznaku zatvorenosti) i IZVEDENU aproksimaciju s tolerancijom; aproksimacija služi samo za granice, udaljenost (odabir) i prikaz. `CadChains` povezuje otvoreni spline na krajevima.
- **Čitač:** `DxfEntityScanner` sada bilježi kod 70 i za SPLINE. Periodičnost se uzima iz SIROVOG zapisa (bit 2), ne iz netDxf-a (nalaz S1: netDxf periodični zapis može preoblikovati). Periodički spline, spline bez para u sirovom zapisu u crtežu s periodičkim, fit-točke bez kontrolnih, Z ≠ 0, normala ≠ +Z, neispravni podaci i spline koji traži više od 4096 tetiva ostaju NEPODRŽANI s konkretnim razlogom; nikad se ne crtaju skraćeno. Periodični SPLINE čitanje je izrez 6b (bez GO).
- **Izvoz:** `CadExportPolicy.Assess` i `CadDxfWriter` IZRIJEKOM odbijaju izvoz dokumenta koji sadrži `CadSpline` (poruka navodi broj); ništa se ne izostavlja ni ne pretvara u polilinije. Razlog: zapis SPLINE-a nije dokazan (spike R-4).
- **Obavijest:** „NIJE prikazano (nepodržani entiteti): SPLINE × n [razlog (×k); ...]" — tip, broj i razlog; degenerirani entiteti ostaju zasebno upozorenje.
- **Mjerenja i rezultat gatea:** upisuje se nakon pokretanja (vidi izvješće izreza 6a).

## 17. C1 — izrez 6b: periodički SPLINE

Napisano 2026-10-24 (nije commitano; čeka rezultate gatea i pregled vlasnika).

- **Izvor istine:** periodičnost (kod 70 bit 2) i podaci krivulje čitaju se iz SIROVOG teksta (`DxfEntityScanner` → `RawSplineData`: stupanj 71, čvorovi 40, težine 41, točke 10/20/30). netDxf geometrija periodičnog zapisa se nikad ne koristi (nalaz S1). Pravila valjanosti V-DXF 2–7 jednaka su uvozu POSLA (zatvoren bit, stupanj 1…10, brojevi 72/73, trojke, težine).
- **Geometrija:** DXF periodički zapis je STANDARDNI NURBS (n + p + 1 čvorova, prva = zadnja točka) sa zastavicom periodičan; JOB ga evaluira standardnim `NurbsCurve.TryCreate` (`PeriodicSplineResolver` P3), pa isto radi i CAD: `SplineSampler.TrySample(..., closed: true)` → `TrySampleSpline(closed: true)` (isti evaluator, ograda zakrivljenosti, tolerancija 0,005, granica 4096 tetiva), izlaz je zatvorena lomljena linija (prva točka dodana na kraj). Oblik „jedan period" (`TryCreatePeriodic`) koristi samo DWG put i nije u opsegu CAD-a. Algoritam i JOB nisu mijenjani. `CadSpline.Periodic` čuva izvorne čvorove, točke i težine kako su zapisani.
- **Povezivanje:** netDxf spline ↔ sirovi zapis po jedinstvenom handleu; stupanj i sloj moraju se podudarati. Sirovi periodični zapis s handleom koji netDxf nije dao kao entitet evidentira se kao nepodržan s razlogom (ne nestaje). Sve nejednoznačno (bez para, dvostruki handle, proturječje, nevaljani sirovi podaci, matematički nevaljan, Z ≠ 0, normala ≠ +Z, > 4096 tetiva) ostaje nepodržano s konkretnim razlogom.
- **Izvoz:** i dalje izričito odbijen za svaki `CadSpline` (6a).
