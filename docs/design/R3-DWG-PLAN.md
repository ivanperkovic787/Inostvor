# R3 — DWG uvoz preko ACadSharpa (prijedlog za pregled)

**Status:** PRIJEDLOG — **bez GO-a**; nijedan kod nije pisan.
**Podloge:**
- ADR-047 (D1–D8, §4–§6, §9, §10: B2 = (i), T7 = (a), T8 = Common);
- `C0-DWG-SPIKE.md`, `C0-1-ACADSHARP-READ-SPIKE.md`, `C0-2-PLAN-DOPUNE-UZORKA.md` §7;
- F0 (identitet), R0/R1 (zajednička pretvorba), E1 (elipsa), RG (REGION), R2 (evaluator splinea).

## 1. Inventar: što je dokazano, što nije

### 1.1 Dokazano mjerenjem (spike izvan rješenja, ACadSharp **2.3.1-beta**)
| Područje | Dokaz | Izvor |
|---|---|---|
| Čitanje DWG **R14, 2000, 2004, 2007, 2010, 2013, 2018** (AC1014–AC1032) | 33 crteža: 32 PROLAZ, 1 NEPOTVRĐENO (referenca R12), 0 NE PROLAZI; izvornici nepromijenjeni (SHA prije = poslije) | C0.2 §7 |
| LINE, ARC, CIRCLE, LWPOLYLINE (s bulgeom i bez), SPLINE | konture = referentni DXF; Hausdorff 0 za lučno-linijske, ≤ 0,0011 mm za splineove (tada dva različita evaluatora) | C0.1b §11 |
| INSERT: skala, rotacija, 3 razine, sloj „0" naslijeđen, zrcaljenje; neuniformna skala (B2) | Hausdorff 0 | C0.2 B1–B4, M |
| ELLIPSE puna i djelomična | Hausdorff 0 (ACadSharp daje **parametre** `StartParameter/EndParameter`) | C0.2 E1/E2 |
| Jedinice: inči apsolutno (101,6 mm), Unitless → mm | izmjereno | C0.2 U |
| Rupe i više kontura (do 46), otvorene konture | izmjereno | C0.1b |
| Nepodržano (MTEXT, DIMENSION, HATCH) prebrojano po tipu; crtež bez reza ima 0 rezne geometrije | izmjereno | C0.2 N1/N2 |

### 1.2 Poznata ograničenja ACadSharpa (izmjerena)
- **R13/R14 `Layer.IsOn` nepouzdan:** uključen sloj se javlja kao isključen.
  - Pravilo kompatibilnosti (ADR §10.3) je za te verzije ne koristiti `IsOn`.
  - Isključeni slojevi u R13/R14 nisu pokriveni.
- **R13 (AC1012) i stariji se ne čitaju.**
- **Spline u 2.3.1-beta nema `IsClosed` ni `PolygonalVertexes`** (postoje tek na master grani).
  - Zatvorenost se mora odrediti format-neutralno u Common (vidi R3-D3). Danas je pravilo R2-D6 vezano uz netDxf-ov `IsClosed`.
- **ACadSharp je beta.** API se mijenjao između izdanja (`DxfWriter.Write`, Spline).
- **Put „ACadSharp piše DXF → netDxf"** daje 0 entiteta bez greške i trajno je odbačen (ADR D2).

### 1.3 Nepoznato (❔ — ne smije se proglasiti podržanim)
| Područje | Stanje |
|---|---|
| REGION / 3DSOLID / BODY u DWG-u | ❔ izlaže li ACadSharp ACIS podatke (SAT u R2000, SAB od 2007) i u kojem obliku |
| Stari POLYLINE (2D „heavy" i 3D) | nepokriven uzorkom |
| Proxy objekti, dinamički blokovi | nepokriveni |
| Proizvoljne 3D normale (osim −Z) | nepokrivene |
| Isključeni slojevi u R13/R14 | nepokriveni |
| Racionalni / periodični splineovi u DWG-u | nema stvarnog uzorka |
| Kodna stranica (ne-ASCII imena slojeva) | ❔ |
| Oštećen ili skraćen DWG | ❔ ponašanje ACadSharpa (iznimka, beskonačna petlja?) |
| Trenutna izdana verzija ACadSharpa i razlike prema 2.3.1-beta | ❔ provjeriti prije fiksiranja (D4) |
| Kupčevi DWG-ovi iz spikea (fi55, DXFPAR*, GROBNICA…) | izvan gita; u repozitoriju je samo 13 parova u `dwg dopuna/` |

## 2. Arhitektura (bez zaobilaženja zajedničke pretvorbe)
```
DWG ──ACadSharp──► AcadSharpCadReader (adapter: samo kopira vrijednosti) ──► CadDocument (neutralni primitivi)
                                                                              │
DXF ──netDxf────► NetDxfCadReader  ───────────────────────────────────────────┘
                                                                              ▼
                                               CadConversion (JEDINA pravila: OCS, INSERT, slojevi, jedinice,
                                               degeneracije, teselacija, NurbsCurve iz R2, ACIS iz RG, upozorenja)
                                                                              ▼
                                                                       ImportResult / ImportedEntity
```
- **Novi projekt `Inostvor.Import.AcadSharp`** (D1): `IImportPlugin` s `[".dwg"]`; jedina datoteka koja dodiruje ACadSharp je adapter.
- **Adapter radi samo ovo:**
  - otvaranje i provjeru verzije (R13 i stariji → kontrolirano odbijanje s porukom);
  - try/catch → `ImportResult.Fail`;
  - preslikavanje polja u `Cad*` primitive.
  - Nema aritmetike ni odluka. Isti arhitekturni testovi kao za netDxf adapter: zabranjeni tipovi i članovi pravila, obavezan `CadConversion.Convert`, bez ACIS-a i bez evaluatora.
- **Gdje se ACadSharp razlikuje od netDxf-a, neutralni model dobiva izričitu semantiku** (obrazac iz E1), a ne pretvorbu u adapteru:
  - kutovi luka: netDxf daje stupnjeve, ACadSharp radijane → `CadArc` dobiva oznaku jedinice kuta;
  - INSERT rotacija u radijanima, isto;
  - elipsa: `CadEllipseBounds.ParameterRadians` (već postoji iz E1).
- **SPLINE:** sirovi podaci u `CadSpline` (R2), evaluator `NurbsCurve`. Zatvorenost određuje Common (R3-D3), ne biblioteka.
- **Slojevi:** adapter predaje sirove atribute (`IsOn`, `IsFrozen`). ~~Pravilo „R13/R14: `IsOn` se ne koristi"~~ otpada: ACadSharp 3.8.0 čita `IsOn` točno (§9.4); isključen sloj na R14 potvrđuje uzorak S7 (§10.3).
- **REGION/3DSOLID/BODY:** u R3 samo `UNSUPPORTED_ENTITY` / `REGION_UNSUPPORTED [SAT_VERZIJA ili SAB_BINARNO]` prema onome što ACadSharp izloži. Uvoz REGION-a iz DWG-a je zaseban korak tek nakon mjerenja (1.3).
- **Router po formatu (T7, ADR §9.1):**
  - `ProjectDxfSource.Format` (zadano DXF); `PartGeometryResolver` i predprovjera u `MainViewModel` idu kroz router.
  - DI se popravlja tako da drugi `IImportPlugin` **nikad** ne preuzme DXF.
  - Format projekta v3 → v4, pa stara verzija INOSTVOR-a kontrolirano odbija novi projekt.

## 3. Podržano / nepodržano u prvoj iteraciji (prijedlog)
| Entitet / slučaj | R3 |
|---|---|
| LINE, ARC, CIRCLE, LWPOLYLINE (bulge), SPLINE (neracionalni, otvoreni/zatvoreni), ELLIPSE (puna, luk), INSERT (skala, rotacija, ugniježđeni, zrcaljeni, neuniformna skala po B2 (i)) | **podržano** (izmjereno u C0.2) |
| Jedinice mm, inči, Unitless (→ mm + upozorenje) | **podržano**; cm i m uz test na sintetskom paru ili ❔ do uzorka |
| DWG R14, 2000, 2004, 2007, 2010, 2013, 2018 | **podržano** (izmjereno) |
| DWG R13 i stariji | **odbijanje** uz poruku |
| R13/R14 isključeni slojevi | **ograničenje**: `IsOn` se ne koristi, uz upozorenje da se isključenost ne provjerava |
| HATCH, TEXT, MTEXT, DIMENSION, POINT i ostalo bez rezne geometrije | `UNSUPPORTED_ENTITY` po tipu i broju (D5) |
| REGION, 3DSOLID, BODY, proxy, stari POLYLINE, 3D normale, racionalni/periodični splineovi | **nepodržano ili neprovjereno**: upozorenje (D5) ili `UNSUPPORTED_NORMAL`; nikad tiho; podrška tek uz uzorak |
| Crtež bez rezne geometrije | **odbijanje uvoza** (D6), bez praznog ili djelomičnog dijela |
| Oštećen DWG | kontrolirana greška (Fail), bez rušenja i bez djelomičnog dijela; ponašanje se mjeri u R3-A |

## 4. Izvoz
**DWG pisanje je izvan opsega (O13 NO-GO).** Izmjena geometrije DWG dijela stvara **DXF** verziju (T7 (a)); Undo vraća DWG verziju.

## 5. Testiranje
- **Regresijski parovi DWG ↔ DXF:**
  - 13 parova iz `dwg dopuna/` koji su u gitu (B1–B4, M, E1/E2, U, N1, N2, verzije 2004–2018);
  - mjera su konture (ADR §6): broj, vrsta, smjer, lukovi, gabarit, duljina, površina, Hausdorff;
  - prag **0,01 mm i za teselirano** (oba formata sada dijele `NurbsCurve` i petlju);
  - prazno, neuspjelo ili neusporedivo nikad nije PROLAZ.
- **Zlatna baza za DWG (R0-DWG):** kanonski L1/L2 zapisi za DWG parove, isti format i isti alat kao R0. Prvi zapis tek uz tvoj GO.
  - Mora stati u R0 granicu ili ide u zasebnu mapu i zasebnu granicu; to je **odluka R3-D5**, jer je R0 na 14,82 / 15 MB.
- **Negativni testovi:** N1 (bez reza) odbijen bez `Part`-a; R13 odbijen; oštećen ili skraćen DWG daje Fail bez rušenja i bez djelomičnog dijela; nepodržano prebrojano po tipu.
- **Zaštita izvornika:** SHA izvornog DWG-a prije = poslije u svakom testu; G2 kopija; G4 detekcija promjene.
- **Životni ciklus (ADR §10.2):** serijalizacija `Format`, `.ino` v4, stari `.ino` čitljiv bez migracije podataka, otisak po formatu (F0 T4), G5 Undo/Redo DWG → DXF → DWG, neuspjeh pri spremanju ne ostavlja projekt djelomično izmijenjen.
- **DXF mora ostati nepromijenjen:** R0 153/153 bit-identičan kroz cijeli R3.
  - Iznimka je samo ako R3-D3 promijeni pravilo zatvorenosti; tada vrijedi isti postupak kao u R2 (mjerenje, diferencijalni test, selektivni blagoslov).
- **Kupčev korpus iz spikea** (izvan gita): opcionalni test kategorije `Mjerenje`, s putanjom iz varijable okoline. Ne ulazi u gate.

## 6. Verzije i cache (obrazloženo, ništa se ne diže unaprijed)
| Što | Prijedlog | Zašto |
|---|---|---|
| DWG identitet | `import=DWG:acadsharp@r<CadConversionRules.Version>+<verzija paketa>` | F0-b: DWG i DXF nikad isti pečat (T4), nadogradnja ACadSharpa automatski poništava cache |
| DWG `ConversionRulesVersion` | jednak `CadConversionRules.Version`, uz test para (kao netDxf) | ista zajednička pravila |
| DXF identitet `r4` | **nepromijenjen**, osim ako R3-B promijeni semantiku zajedničkih pravila | promjena samo oblika modela (oznaka jedinice kuta) ne mijenja izlaz, a R0 to dokazuje bit-identičnošću |
| `CadConversionRules.Version` | **4 → 5 samo ako** R3-B mijenja semantiku (npr. R3-D3 pravilo zatvorenosti); inače ostaje 4 | F0: diže se kad se `ImportedEntity` može promijeniti |
| `PipelineVersion` | 11 (nepromijenjen) | ništa nakon `ImportedEntity` se ne mijenja |
| Format projekta | v3 → v4 (T7) | stara verzija kontrolirano odbija novi projekt |

## 7. Koraci i vrata (svaki zaseban GO)
| Korak | Sadržaj | Artefakti | Vrata | STOP |
|---|---|---|---|---|
| **R3-A — mjerenje (bez produkcije)** | U spikeu ili mjernom testu: <br>• trenutna izdana verzija ACadSharpa prema 2.3.1-beta (API: Spline, Arc, Insert, Layer, Region); <br>• ponovni prolaz C0.2 korpusa s kandidatom za fiksiranje; <br>• što ACadSharp izlaže za REGION/3DSOLID; <br>• ponašanje na oštećenom DWG-u; <br>• netDxf `IsClosed` pravilo (prag) izmjereno na svih 3078 splineova | izvještaj | izvještaj tebi; odluke R3-D1…D5 | bilo koja regresija kontura prema C0.2 rezultatu; neobjašnjen gubitak geometrije |
| **R3-B — Common, priprema bez promjene DXF izlaza** | izričite jedinice kuta u `CadArc`/`CadInsert`; pravilo zatvorenosti splinea ako se tako odluči (R3-D3); pravilo slojeva po verziji (R13/R14) | kod + sintetski testovi | R0 153/153 bit-identičan (ili R2-postupak ako R3-D3 mijenja semantiku) | bilo koja R0 razlika koja nije odobrena |
| **R3-C — adapter `Inostvor.Import.AcadSharp`** | paket fiksiran (D4); `AcadSharpCadReader`; identitet; arhitekturni testovi; **nije spojen u aplikaciju** | projekt + testovi + regresijski parovi (13) | svi parovi PROLAZ s 0,01 mm; negativni testovi; izvornik nepromijenjen | ijedan par NE PROLAZI ili tiha razlika |
| **R3-D — model izvora i router** | `ProjectDxfSource.Format`, `.ino` v4, router, popravak DI zamke, otisak po formatu, G2–G5 testovi | kod + testovi | DXF ponašanje i R0 nepromijenjeni; testovi životnog ciklusa zeleni | DXF ikad stigne u DWG importer ili obrnuto; djelomično izmijenjen projekt |
| **R3-E — omogućavanje u aplikaciji** | `.dwg` u odabiru datoteka i Exploreru; podrijetlo `Format = "DWG"`; CHANGELOG; ADR-047 status | kod + ručni smoke (uvoz, spremanje, otvaranje, Undo, G-kod) | dvostruki gate + smoke prema popisu | bilo koji pad smokea |

## 8. Odluke za tebe (prije R3-A ili nakon njega, kako je navedeno)
| # | Pitanje | Prijedlog |
|---|---|---|
| R3-D1 | Verzija ACadSharpa za fiksiranje | odluka nakon R3-A: 2.3.1-beta (izmjerena) ili novije izdanje, samo ako ponovi C0.2 bez razlike |
| R3-D2 | REGION/3DSOLID u DWG-u u prvoj iteraciji | samo upozorenje; uvoz tek kao zaseban korak uz uzorak |
| R3-D3 | Zatvorenost splinea (ACadSharp nema `IsClosed`) | pravilo u Common: prva = zadnja kontrolna točka unutar praga koji R3-A izmjeri kao netDxf-ov. Ako je na svih 3078 isto kao danas, DXF izlaz se ne mijenja, ali pravila mijenjaju izvor istine → po F0 pravilu 4 → 5 |
| R3-D4 | Jedinice cm/m bez stvarnog DWG uzorka | sintetski par (LT 2013 može spremiti) ili izričito ❔ |
| R3-D5 | R0-DWG zlatna baza i granica 15 MB | zasebna mapa i zasebna granica za DWG |

## 9. R3-A — međunalazi (mjerenje u tijeku, ništa produkcijsko nije mijenjano)

### 9.1 Verzije paketa

| | 2.3.1-beta (osnovica C0.1/C0.2) | 3.8.0 (trenutna stabilna) |
|---|---|---|
| Izvor | spike `C0-1-DwgReadSpike` | nuget.org, 2026-09-21, MIT; SHA-256 nupkg `3B7D0E46…D705` |
| Ciljevi | — | net8/net9/net10, netstandard2.0/2.1, net48; za net9 bez ovisnosti |
| Čitanje DWG | AC1014…AC1032 (izmjereno C0.2) | AC1014…AC1032 (dokumentirano); AC1012 samo DXF |
| Napomena | — | 3.6.29 povučen zbog kritičnih grešaka → ne fiksirati „bilo koju 3.x" |

### 9.2 API — razlike važne za R3 (iz `ACadSharp.xml`/DLL obje verzije)

| Područje | 2.3.1-beta | 3.8.0 |
|---|---|---|
| `Spline` | `Flags`, `Degree`, `Knots`, `Weights`, `ControlPoints` | + `IsClosed`, `IsPeriodic`, `Flags1`, `HasValidKnotCount`, `PolygonalVertexes`, `PointOnSpline`, `UpdateFromFitPoints` |
| `Ellipse` glavna os | `EndPoint` | `MajorAxisEndPoint`; `StartParameter`/`EndParameter`, `IsFullEllipse` |
| REGION | nema tipa | `Region` |
| 3DSOLID | `Solid3D` | `Solid3D`; zajednička osnova `ModelerGeometry` (`AcisData`, `IsBinaryAcisData`, `ModelerFormatVersion`, `GetAcisText()`) |
| Proxy / nepoznato | — | `ProxyEntity`, `UnknownEntity` |
| Čitač | `DwgReader.Read(path, notifikacije)` | isto + `DwgReaderConfiguration` (`CrcCheck`, `IgnoreProxyGraphics`, `ReadSummaryInfo`) |
| `Insert` | — | + `HasDynamicSubclass`, `GetTransform`, `Explode` |
| `Layer` | `IsOn`, `Flags` (R13/R14 `IsOn` netočan — C0.2) | `IsOn`, `Flags` — popravak se mjeri (spike 3.8.0) |

Zaključak: 3.8.0 **nije** binarno ni izvorno jednak 2.3.1-beta (preimenovanje glavne osi elipse, novi tipovi). Spike za
3.8.0 je zasebna kopija (`spikes/R3A-DwgReadSpike380`); osnovica je nepromijenjena.

### 9.3 Zatvorenost splinea (R3-D3) — izmjereno

Pravila izvora (provjereno u izvornom kodu, grana master):

- **netDxf** `Spline.IsClosed` = prva kontrolna točka `Equals` zadnjoj; `Vector3.Equals` = po komponenti
  `|Δ| ≤ MathHelper.Epsilon`, zadano **1e-12** (apsolutno, globalno promjenjivo; INOSTVOR ga ne mijenja). Zastavica 70 se ne gleda.
- **ACadSharp** `Spline.IsClosed` = samo zastavica `SplineFlags.Closed`; geometrija se ne gleda.

Mjerenje na svih 3078 R0 splineova (`R3SplineClosureMeasurementTests`, kategorija Mjerenje):

| netDxf IsClosed | DXF 70 bit 1 (zatvoren) | DXF 70 bit 2 (periodičan) | broj | |P0−Pn| raspon |
|---|---|---|---|---|
| False | False | False | 3077 | 3,257e-3 … 1,155e+2 |
| True | False | False | 1 (`Decorative/spline_closed.dxf`, 8A) | 2,961e-16 |

- Nijedan R0 spline nema postavljenu zastavicu zatvoren/periodičan → **ACadSharpov `IsClosed` bi `spline_closed` proglasio
  otvorenim** i promijenio uzorkovanje prema R2-D6. Zastavica zato ne može biti izvor istine.
- Geometrijsko pravilo razdvaja podatke za 13 redova veličine (2,96e-16 prema ≥ 3,26e-3): svaki prag u [1e-15, 1e-3]
  daje isti rezultat na R0. Prijedlog za R3-B (odluka vlasnika, ne sada): zatvorenost u Common iz kontrolnih točaka,
  po komponenti ≤ 1e-12 (netDxf-ov prag) — DXF izlaz ostaje bit-identičan, R2-D6 netaknut.
- Neprovjereno: spline sa zastavicom zatvoren a P0 ≠ Pn (periodični, iz drugih CAD-ova) — nema ga u R0 ni u C0.2;
  netDxf bi ga uzorkovao kao otvoren. Ostaje na popisu dvosmislenih slučajeva.

### 9.4 C0.2 korpus: 2.3.1-beta prema 3.8.0 (izmjereno 2026-10-14)

Isti korpus (33 DWG + referentni DXF, 60 datoteka uz `fi55`), isti put B (vlastita pretvorba spikea, isto uzorkovanje).
Izvještaji: `spikes/C0-1-DwgReadSpike/izlaz/20261014-215437/`, `spikes/R3A-DwgReadSpike380/izlaz/20261014-215445/` (u `.gitignore`).

| Mjera | 2.3.1-beta | 3.8.0 |
|---|---|---|
| Presude (33 crteža) | 32 PROLAZ, 1 NEPOTVRĐENO (DXFPART0) | **identično** |
| Konture, vrste, smjer, lukovi, ΔDuljina, ΔPovršina, Hausdorff | — | **identično** (diff izvještaja prazan); Hausdorff 0 mm na 29, 0,001055 mm na GROBNICA_15 (teselirani spline) — isto u obje |
| Razina 1 (tipovi/broj entiteta prema ref. DXF) | N1 i N1_2018 „≠" (kota čitana kao `DimensionLinear`), DXFPART0 „—" (R12 ref. nečitljiv) | sve ✔ (kota `DimensionAligned` kao u DXF-u; R12 ref. čitljiv) |
| R13/R14 `Layer.IsOn` | netočan (zaobilaženje u spikeu nužno; kontrolni put C: 0 entiteta) | **točan**: zaobilaženje isključeno, 0 razlika slojeva prema DXF-u na svih 33; put C vraća entitete |
| Kontrolni put C (ACadSharp → DXF → netDxf) | 3 crteža odbijena | svi prihvaćeni |
| Notifikacije čitača | više „NotImplemented" | manje, većinom „Warning … UnknownNonGraphicalObject" |
| SHA-256 izvornika prije = poslije | 33/33 DWG i DXF | 33/33; dodatno PowerShell: 60 stavki ISTO |

DXFPART0 ostaje NEPOTVRĐEN u obje verzije: referenca je R12 DXF koji netDxf ne čita (strana A = 0 kontura). To nije
razlika verzija.

### 9.5 Dodatna mjerenja (3.8.0, cijeli korpus)

| Slučaj | Izmjereno | Status |
|---|---|---|
| REGION / 3DSOLID / BODY (`ModelerGeometry`) | 0 u korpusu | **neprovjereno** (API postoji; ponašanje na stvarnim podacima nepoznato) |
| Proxy / nepoznati entiteti | 0 | **neprovjereno** |
| Stari POLYLINE (2D/3D, mreže) | 0 | **neprovjereno** |
| Normale ≠ +Z | 0 (uključujući definicije blokova) | **neprovjereno** za DWG (DXF put pokriven u R0) |
| SPLINE | 18, svi u GROBNICA_15: stupanj 3, 4 cp, nisu racionalni, otvoreni (|P0−Pn| 2,5…45,6) | otvoreni ✔; **racionalni, zatvoreni i periodični u DWG-u neprovjereni** |
| SPLINE zastavice DWG prema DXF-u | ACadSharp `Flags=None`, referentni DXF 70=8 (planaran) za svih 18 | **razlika**: ACadSharp iz DWG-a ne rekonstruira sve zastavice → dodatni razlog da zatvorenost ne ovisi o zastavici (R3-D3) |
| Jedinice | DWG `InsUnits` = DXF `$INSUNITS` na svih 32 para (Unitless 16, Millimeters 10, Inches 6) | mm/in ✔; **cm/m neprovjereno** (sintetički, R3-D4) |
| Slojevi uključen/zamrznut | 0 razlika prema DXF-u (33 crteža) | ✔ (isključeni ili zamrznuti slojevi u korpusu se ne pojavljuju → stanje OFF/FROZEN samo kroz tablicu, ne kroz entitete) |

### 9.6 Oštećeni DWG (kopije u `izlaz/`, 33 × 3 varijante × CrcCheck false/true)

| Varijanta | Ishod (isti uz CrcCheck=false i true) |
|---|---|
| odrezan na 256 B | 33/33 `EndOfStreamException` |
| odrezan na pola | 19 `EndOfStreamException`; **14 pročitano bez greške** (svi R14), isti broj entiteta |
| 64 B invertirano u sredini | 10 `ArgumentOutOfRangeException`; **23 pročitano bez greške**, isti broj entiteta |
| zastoj > 30 s | 0 |

Zaključci za R3-B (ne sada):

- ACadSharp ne javlja oštećenje dosljedno. `CrcCheck=true` nije promijenio nijedan ishod i nije dao nijednu `Error` notifikaciju.
- Iznimke su različitih tipova, pa adapter mora hvatati sve iznimke → `ImportResult.Fail`. Isto pravilo već vrijedi za netDxf (CA1031).
- U 37 tihih čitanja broj entiteta jednak je izvorniku. Geometrija tih čitanja nije uspoređena, pa je **tiho oštećenje neprovjereno**.
- Taj rizik ostaje prihvaćen i dokumentiran: INOSTVOR ne može dokazati ispravnost DWG-a koji čitač prihvati.

### 9.7 Preporuka R3-D1

Preporuka je fiksirati **točno ACadSharp 3.8.0**, ne raspon verzija. Paket se provjerava SHA-256 sažetkom nupkg-a iz §9.1.

- Na C0.2 korpusu geometrija i presude su identične osnovici.
- Čitanje je strogo bolje: R13/R14 slojevi, tip kote i R12 reference.
- 3.8.0 je stabilno izdanje, a 2.3.1-beta je beta.
- Uvjet: adapter u R3-B ne smije koristiti `Spline.IsClosed` ni `PolygonalVertexes` ACadSharpa; vrijede R2 `NurbsCurve` i R2-D6.
- Ograničenje: ACadSharpov evaluator splinea nije uspoređen jer ga INOSTVOR neće koristiti.

### 9.8 Zatvaranje R3-A

- Izvornici: SHA prije = poslije (60 stavki + `fi55.dwg`).
- DXF R0 bit-identičan: gate 2961/0 dva puta, uključujući R0 testove.
- Produkcijski kod, pravila, cache identitet i format projekta nisu mijenjani.
- Otvoreno (neprovjereno, ne smije se proglasiti podržanim):
  - REGION/3DSOLID i proxy;
  - stari POLYLINE;
  - normale ≠ +Z u DWG-u;
  - racionalni, zatvoreni i periodični splineovi u DWG-u;
  - cm/m jedinice;
  - tiho oštećen DWG;
  - spline sa zastavicom zatvoren a P0 ≠ Pn.
- Za uzorke: vlasnik crta u LT 2013 ili se rade sintetički i označavaju kao sintetički. DWG koji je napisao ACadSharp, a zatim ga ACadSharp čita, je kružni dokaz i ne vrijedi kao potvrda.

## 10. R3-B — prijedlog nakon odluka vlasnika (2026-10-14; čeka pregled, nema GO)

Odluke vlasnika nakon R3-A:

- **R3-D1:** uvjetni GO za točno 3.8.0, uz provjeru identiteta i reproducibilni restore.
- **R3-D3:** pravilo „prva = zadnja kontrolna točka ≤ 1e-12" **odbijeno** kao opće pravilo. Traži se izričita semantika
  zatvorenosti sa stanjem „nepoznato" i zasebno definiranim pravilom zaključivanja.
- **Uzorci:** neprovjereno ostaje neprovjereno. Prioritet uzoraka određen je u §10.4.

### 10.1 Paket (R3-D1) — identitet provjeren

| Stavka | Vrijednost | Kako je provjereno |
|---|---|---|
| Paket | `ACadSharp` **3.8.0** (točno, bez raspona; `[3.8.0]` u `Directory.Packages.props`) | — |
| Izvor | nuget.org; catalog `2026.09.21.13.36.31/acadsharp.3.8.0.json`; repozitorij `github.com/DomCR/ACadSharp`, commit `3a1c66b9932f9e2dbfbbf3f03660c97d52e49b02` | catalog API nuget.org |
| Veličina | 3 867 881 B | lokalna datoteka = `packageSize` u catalogu |
| SHA-512 (base64) | `UTVXEbBMJO4mgeaA9DSC9rH/Fv92QvxL4TU8sBaFMUt60gczfhfdCSpkFTeTEYeos9rXqHAW4I5Z142WvITEIA==` | lokalno izračunato = `packageHash` u catalogu (**podudara se**) |
| SHA-256 | `3B7D0E4643CB1494F3B974E902EC558077FE7242D764D24B03EC7E14CDF5D705` | lokalno izračunato (nuget.org ga ne objavljuje; bilježi se za naš zapis) |
| Potpis | `.signature.p7s` u paketu | provjera u R3-B: `dotnet nuget verify --all` (izvršava vlasnik) |
| Ovisnosti za net9.0 | nema | catalog `dependencyGroups` |

Reproducibilni restore (prijedlog, R3-D6): `RestorePackagesWithLockFile` **samo** za novi projekt
`Inostvor.Import.AcadSharp` (i njegov test projekt). `packages.lock.json` bilježi `contentHash` (SHA-512) pa
`dotnet restore --locked-mode` pada ako se paket razlikuje. Ostali projekti ostaju kako jesu, jer zaključavanje cijelog
rješenja mijenja opseg.

Identitet ≠ ispravnost: ispravnost 3.8.0 dokazana je samo na C0.2 korpusu (§9.4) i na uzorcima iz §10.4.

### 10.2 Neutralni model zatvorenosti splinea (R3-D3, nova verzija)

`CadSpline.IsClosed` (bool) zamjenjuje se izričitom semantikom (obrazac E1):

```
enum CadClosure { Open, Closed, Unknown }
enum CadClosureSource { ParserRule, SourceFlag, None }
// CadSpline(..., CadClosure Closure, CadClosureSource ClosureSource)
```

| Adapter | Što predaje | Zašto |
|---|---|---|
| netDxf (DXF) | `Closed`/`Open` iz netDxf `IsClosed`, izvor `ParserRule` | **isti bool kao danas** → isto uzorkovanje (R2-D6) → DXF bit-identičan. Pravilo parsera dokumentira se kakvo jest (P0 = Pn, |Δ| ≤ 1e-12 po komponenti, `MathHelper.Epsilon`), ne proglašava se općim |
| ACadSharp (DWG) | `Closed` (izvor `SourceFlag`) samo ako je zastavica Closed ili Periodic postavljena **i** uzorak S1 (§10.4) pokaže da ACadSharp tu zastavicu čita iz DWG-a; inače `Unknown` (izvor `None`) | R3-A: ACadSharp iz DWG-a ne vraća sve zastavice (planarnost 18/18 izgubljena) → odsutnost zastavice ne dokazuje otvorenost |

**Pravilo zaključivanja za `Unknown` (odluka R3-D7, prijedlog U1):**

- Common uzorkuje krivulju kao **otvorenu**: cijela domena s krajnjom točkom, bez pretpostavke zatvaranja. Geometrija je
  ono što krivulja jest; ako se krivulja stvarno zatvara, zatvara je postojeći `ContourBuilder` istom tolerancijom spajanja
  kao i svaki drugi entitet.
- Nema geometrijske heuristike na kontrolnim točkama. Nema tihe zamjene.
- Svako `Unknown` se broji, pa se u uvoz upisuje jedna informativna napomena (novi kod `SPLINE_CLOSURE_UNKNOWN`, Core `ImportWarning` + PublicAPI). DXF put ga nikad ne emitira.
- Razlika prema `Closed`: samo položaj uzoraka (R2-D6 bez krajnje točke prema otvorenom s krajnjom točkom). Mjeri se na
  S1 paru DWG ↔ DXF (Hausdorff ≤ 0,01 mm). Ako prag ne prolazi → STOP i nova odluka.
- Alternativa U2: odbiti `Unknown` spline. Ne preporučujem jer bi to odbilo svih 18 splineova iz GROBNICA_15.

Utjecaj na DXF i verzije:

- DXF adapter predaje isti bool, a grana `Unknown` za DXF je nedostižna. Arhitekturni test dokazuje da `NetDxfCadReader` nikad ne predaje `Unknown`.
- Dokazi da se DXF izlaz ne mijenja: R0 153/153 bit-identičan; R2 diferencijalni test (3078) nepromijenjen.
- `CadConversionRules.Version` **ostaje 4** jer se DXF izlaz ne mijenja, a DWG izlaz još ne postoji. Ako bilo što od navedenog padne → STOP. Tada dizanje 4 → 5 ide samo uz zasebno odobrenje.

### 10.3 Granice podrške u prvoj iteraciji (izričite)

| Slučaj | R3 ponašanje | Uvjet za promjenu statusa |
|---|---|---|
| REGION (DWG) | `REGION_UNSUPPORTED` s oznakom SAT/SAB i `ModelerFormatVersion`; bez geometrije | RG iz DXF-a ne prenosi se automatski; DWG REGION tek uz uzorak S5 i zaseban GO |
| 3DSOLID, BODY | `UNSUPPORTED_ENTITY` po tipu i broju | nema plana u R3 |
| Proxy, `UnknownEntity` | `UNSUPPORTED_ENTITY` (tip `PROXY`/DXF ime); **proxy grafika se ne koristi** (`IgnoreProxyGraphics = true`) | nema plana u R3 |
| Stari POLYLINE 2D (bez bulgea / s bulgeom) | **neprovjereno** → `UNSUPPORTED_ENTITY` dok S3 ne prođe; nakon S3 preslikava se u postojeći `CadPolyline` | S3 PROLAZ |
| POLYLINE 3D, mreže | `UNSUPPORTED_ENTITY` | — |
| Normala = (0,0,−1) | **neprovjereno** → postojeće OCS pravilo iz Commona tek nakon S4 PROLAZ; do tada `UNSUPPORTED_NORMAL` | S4 PROLAZ |
| Normala kosa (nije ±Z) | `UNSUPPORTED_NORMAL` (isto kao DXF) | — |
| Racionalni spline | **neprovjereno** → `NurbsCurve` racionalna grana postoji (R2), ali DWG put tek nakon S2 | S2 PROLAZ |
| Zatvoren / periodičan spline | prema §10.2 | S1 |
| Jedinice cm, m | **neprovjereno** dok S6 ne prođe | S6 PROLAZ |
| Oštećen DWG | iznimka → `ImportResult.Fail`; tiho oštećenje = dokumentiran neprovjeren rizik | — |
| R13/R14 `IsOn` | pravilo „ne koristi `IsOn`" **otpada** (3.8.0 čita točno, §9.4); isključen sloj potvrđuje se uzorkom S7 | S7; bez S7 → upozorenje da isključenost na R14 nije provjerena |

### 10.4 Uzorci (izrađuje vlasnik u LT 2013; svaki kao DWG + DXF istog crteža, poznate dimenzije)

| # | Uzorak | Kako u LT 2013 (provjeriti na licu mjesta) | Očekivano | Prioritet |
|---|---|---|---|---|
| S1 | zatvoren spline | `SPLINE` → opcija **Close**; drugi crtež: otvoren spline kojem je zadnja točka snapom na prvu | DWG zastavica Closed/Periodic čitljiva? Oba crteža: konture DWG = DXF ≤ 0,01 mm | obavezno |
| S2 | racionalni spline | `SPLINE` (metoda CV) + `SPLINEDIT` → uređivanje težine vrha; ako LT ne nudi težine → **neprovjereno**, zapisati ograničenje | težine ≠ 1 vidljive u DXF-u (kod 41); DWG = DXF ≤ 0,01 mm | obavezno ako LT može |
| S3 | stari POLYLINE | `PLINETYPE` = 0, zatim `PLINE` s jednim lukom; ili `CONVERTPOLY` → Heavy | DWG daje `Polyline2D`; konture = DXF | visok |
| S4 | normala −Z | `UCS` → X → 180, zatim `CIRCLE` i `ARC`; `UCS` → World | normala (0,0,−1) u DWG-u i DXF-u; konture = DXF | visok |
| S5 | REGION | `REGION` od zatvorene polilinije (ako LT nudi naredbu) | `Region` + SAT/SAB oznaka; samo upozorenje | srednji |
| S6 | cm i m | dva crteža: `INSUNITS` = 5 (cm) i 6 (m); pravokutnik 10 × 5 jedinica | 100 × 50 mm i 10 000 × 5 000 mm | obavezno |
| S7 | isključen sloj, R14 | sloj OFF i sloj FROZEN s po jednim krugom; `SAVEAS` R14 ako LT 2013 to nudi, inače najstarija dostupna verzija | entiteti na OFF/FROZEN sloju se ne uvoze, uz isto ponašanje kao DXF | srednji |
| — | 3DSOLID, proxy | LT ih ne može izraditi | ostaju izvan iteracije (§10.3) | — |
| — | oštećen DWG | samo kopije, SHA izvornika prije = poslije (već u R3-A) | negativni test u R3-C | postoji |

Uzorci idu u `tests/TestData/ByVendor/DWG/` (nova mapa, R3-D5: zasebna granica). Rezultati vrijede za te uzorke, ne
kao univerzalna kompatibilnost.

### 10.5 Cache identitet DWG-a (bez dizanja DXF pravila i `PipelineVersion`)

- DWG: `import=DWG:ACadSharp@r4+3.8.0`. To je novi pečat (F0 T4: nikad isti kao DXF). Nadogradnja paketa sama mijenja pečat.
- Promjena samo DWG adaptera (preslikavanje), bez promjene Commona → **odluka R3-D8**:
  - **(a, preporuka)** revizija adaptera u `ImporterId`: `ACadSharp.a1` → `import=DWG:ACadSharp.a1@r4+3.8.0`. Dizanje revizije poništava samo DWG cache;
  - (b) dizanje zajedničkog `CadConversionRules.Version`. To bi nepotrebno poništilo i DXF cache, pa ga ne predlažem.
- DXF `import=DXF:netDxf@r4+3.0.1`, `PipelineVersion` 11 i format projekta ostaju nepromijenjeni u R3-B (format v4 je R3-D).

### 10.6 Opseg koraka R3-B (kad dobije GO)

1. `CadClosure`/`CadClosureSource` u `CadSpline`; netDxf adapter predaje `Closed`/`Open` + `ParserRule`; grana `Unknown` (U1) u Commonu.
2. Arhitekturni test: `NetDxfCadReader` nikad ne predaje `Unknown`.
3. Sintetski testovi Commona: `Unknown` uzorkuje se otvoreno. `Closed` i `Open` daju isti rezultat kao danas, bajt po bajt.
4. Brisanje R13/R14 `IsOn` pravila iz plana (§2): u Commonu ga nema, postojalo je samo u spikeu.
5. Nema adaptera, nema paketa u rješenju (paket ulazi u R3-C), nema `ImportWarning` koda dok ne odlučiš R3-D7.

Vrata: R0 153/153 bit-identičan; R2 diferencijalni test 3078 nepromijenjen; gate dva puta.
STOP: bilo koja R0 razlika; potreba za dizanjem pravila 4 → 5.

### 10.7 Odluke za tebe

| # | Pitanje | Prijedlog |
|---|---|---|
| R3-D6 | lock datoteka samo za novi projekt i njegove testove | da |
| R3-D7 | pravilo za `Unknown` zatvorenost | U1 (otvoreno uzorkovanje + napomena `SPLINE_CLOSURE_UNKNOWN`) |
| R3-D8 | identitet promjene samo DWG adaptera | (a) revizija u `ImporterId` |
| R3-D9 | redoslijed | uzorci S1, S6 (obavezni) prije R3-C; R3-B može ići bez njih jer ne dira DWG put |

### 10.8 R3-B — izvedeno (GO 2026-10-14, s ograničenjima vlasnika)

Odluke: R3-D6 GO (lock samo novi projekt), R3-D7 **model prihvaćen, ponašanje `Unknown` NIJE** (čeka S1), R3-D8 GO
(`import=DWG:ACadSharp.a1@r4+3.8.0`), R3-D9 GO.

Pravila revizije adaptera (R3-D8): `a1` je početna semantička revizija; svaka promjena adaptera koja može promijeniti
uvezenu geometriju ili njezinu interpretaciju diže reviziju; čisti refaktor ne; verzija paketa i revizija zajedničkih
pravila ostaju zasebne komponente; DXF `r4` nepromijenjen.

Izvedeno:

- `CadClosure` (`Open`/`Closed`/`Unknown`) i `CadClosureSource` (`ParserRule`/`SourceFlag`/`None`) u `CadSpline`.
- netDxf adapter: `IsClosed` → `Closed`/`Open`, porijeklo `ParserRule`; nikad `Unknown`.
- Common: `Closed` → R2-D6, `Open` → otvoreno (isto kao prije). **`Unknown` → privremeno odbijanje** (fail-closed):
  `UNSUPPORTED_ENTITY` „SPLINE nepoznate zatvorenosti preskočen.", bez geometrije. To nije konačna politika R3-D7, nego
  najsigurnije privremeno ponašanje dok S1 ne odluči. Postojeći kod upozorenja → nema promjene PublicAPI-ja.
- Testovi: novi `R3ClosureTests` (A); `R2DifferentialTests` (B — mehanička prilagodba na novi model + nova provjera da
  adapter na svih 3078 splineova predaje `ParserRule` i istu vrijednost kao netDxf `IsClosed`, nikad `Unknown`).

Nije izvedeno (namjerno):

- projekt `Inostvor.Import.AcadSharp`, paket i `packages.lock.json` — ulaze u R3-C (lock bez projekta nije moguć);
- adapter, router, aplikacija, `ImportWarning` kodovi, verzije pravila, `PipelineVersion`, format projekta.
- Potpis paketa (`dotnet nuget verify --all`, 2026-10-14, izlaz 0): **Repository** potpis
  „NuGet.org Repository by Microsoft", certifikat SHA-256 `1F4B311D9ACC115C8DC8018B5A49E00FCE6DA8E2855F9F014CA6F34570BC482D`,
  vrijedi 2024-02-23 … 2027-05-19. Content hash (SHA-512, bez potpisa):
  `XXyrcCaLvWZbswq8Y5lOobtDPgL1SugD17SzpYqEgwSaePo3yTgovFYkEgz7+cX8LWFqcGfCKpUQL+3n8WPdQA==` — ovu vrijednost
  `packages.lock.json` bilježi kao `contentHash` (R3-C). Catalog `packageHash` (§10.1) je hash cijele datoteke s potpisom.

## 11. Dijagnostika: periodični SPLINE na DXF putu (GO 2026-10-14, samo mjerenje)

Uzorci S1/S2 (LT 2013, `tests/TestData/ByVendor/dwg dopuna/`, izvan R0) pokazali su da se `S1_Closed.dxf` danas
odbacuje. Mjereno testom `R3PeriodicSplineDiagnosticTests` (Mjerenje) i izravno na stanju prije R2: privremeni
worktree na `639112b` (R2 korak B, zadnje stanje s netDxf `PolygonalVertexes` u adapteru), R3-A spike, A put =
produkcijski DXF uvoz te verzije. SHA izvornika prije = poslije.

| Uzorak | Sirovi DXF | netDxf nakon učitavanja | Prije R2 (`639112b`) | Danas (`8415fae`+) | NurbsCurve nad sirovim DXF-om prema netDxf poligonu |
|---|---|---|---|---|---|
| `S1_Closed` | 70=3339 (zatvoren, periodičan); 9 cp, 13 čvorova (= n+p+1, stegnuto); P0 = P8 | **6 cp**, 13 čvorova, `IsClosedPeriodic=True`, `IsClosed=False` | uvezen: 1 entitet, 255 segmenata, bez upozorenja | **odbijen**: `DEGENERATE_ENTITY` (13 ≠ 6+3+1) | prihvaćen; **Hausdorff 285 mm**; netDxf poligon nije zatvoren (prva–zadnja 1031…1158 mm) |
| `S1_Coincident_open` | 70=1065 (zatvoren); 11 cp, 15 čvorova, 9 fit | isto, `IsClosed=True` | uvezen, 256 seg. | uvezen, 256 seg. | 2,2e-14 |
| `S2_rational` | 70=2575 (zatvoren, periodičan, racionalan); 12 cp, 16 čvorova, 12 težina | isto, `IsClosedPeriodic=False`, `IsClosed=True` | uvezen, 256 seg. | uvezen, 256 seg. | 1,8e-14 |

Zaključak (razlikovanje prema uputi vlasnika):

- **Potvrđena promjena ponašanja uvedena u R2** (`8415fae`), izravnom usporedbom: `S1_Closed.dxf` se prije uvozio, a sada se odbija.
  `S1_Coincident_open` i `S2_rational`: bez promjene.
- **Nije potvrđena regresija kvalitete. Vjerojatno je obrnuto:** stari put je za `S1_Closed` tiho davao **pogrešnu geometriju**.
  - netDxf pri učitavanju periodičnog splinea zadrži 6 od 9 kontrolnih točaka, a stegnuti vektor čvorova ostavi;
  - njegov poligon nije zatvoren i od krivulje iz sirovih podataka odstupa do 285 mm.
  - R2 je tihu pogrešnu geometriju pretvorio u izričito odbijanje, ali s pogrešnom porukom („bez upotrebljive geometrije").
- **Uzrok** (potvrđeno podacima, ne izvornim kodom čitača netDxf): adapter prepisuje podatke koje je netDxf već preoblikovao.
  Sirovi DXF podaci su valjan stegnuti NURBS i `NurbsCurve` ih prihvaća.
- **Nepotvrđeno:** da je krivulja iz sirovih podataka ona koju AutoCAD crta. Potvrda: `LIST`/`AREA` u LT-u (duljina, površina) prema izračunu iz sirovih podataka.
  Referentne vrijednosti iz sirovih podataka (neovisni evaluator ezdxf, 200 000 točaka): duljina **4933,775 mm**,
  površina **1 837 048 mm²**, gabarit (1182,589; 151,371) – (2704,597; 1718,704), krivulja zatvorena (9e-13).
  **Potvrđeno (vlasnik, LT 2013 `LIST`, handle 22D):** Area 1837048,3859, Circumference 4933,7743 — podudara se s
  izračunom iz sirovih DXF podataka (površina na 0,02 mm², duljina na 1e-3 mm). AutoCAD: „Planar, Non-Rational,
  Periodic", **6 kontrolnih točaka**, parametarski raspon 0 … 4711,4019. Dakle:
  - krivulja iz sirovih DXF podataka (9 cp, stegnuto) = AutoCAD-ova krivulja → **ispravna referenca**;
  - AutoCAD izvorno drži periodični zapis sa 6 cp (isto što ACadSharp vraća iz DWG-a: 6 cp / 7 čvorova); DXF ga
    zapisuje kao ekvivalentni stegnuti zapis s 9 cp;
  - netDxf uzme 6 periodičnih cp, ali zadrži 13 stegnutih čvorova → pogrešna krivulja (do 285 mm);
  - stari put (prije R2) za ovaj spline je dakle **tiho davao pogrešnu geometriju**; R2 je odbija (sigurno, ali uz pogrešnu poruku).
- Zašto netDxf `S2` (također periodičan) ne preoblikuje — nepoznato; dovoljno je da se ponašanje razlikuje po datoteci.
- Opseg u R0: R0 nema nijedan periodični spline (R2-A: svih 3078 ima 70 bez bita 1/2), pa R0 ostaje bit-identičan kroz
  bilo kakav budući popravak koji dira samo periodične splineove — to se mora dokazati, ne pretpostaviti.

Za DWG (§10) isti nalaz: ACadSharp vraća periodični zapis (S1: 6 cp/7 čvorova; S2: 9 cp/10 čvorova), zastavice ispravno.
Popravak (opseg, kriteriji, verzija pravila) **nije odobren** — zaseban prijedlog.

## 12. Prijedlog: periodični SPLINE (P-koraci; §12.3–12.8 ažurirano nakon P-A2 — čeka pregled, bez implementacije)

### 12.1 Činjenice na kojima prijedlog počiva

| # | Činjenica | Izvor |
|---|---|---|
| F1 | DXF zapisuje periodični spline kao **standardni** NURBS: broj čvorova = n + p + 1, stegnuti krajevi, P0 = Pn; zastavica 70 ima bit 2 (periodičan) | sirovi DXF S1 (9 cp, 13 čv.), S2 (12 cp, 16 čv.) |
| F2 | Krivulja iz sirovih DXF podataka = AutoCAD-ova krivulja | S1: `LIST` površina 1 837 048,3859 / opseg 4933,7743 prema izračunu 1 837 048,3856 / 4933,7754 |
| F3 | DWG (ACadSharp 3.8.0) daje **jedan period**: n cp, n + 1 čvorova (S1: 6 / 7; S2: 9 / 10, 9 težina) | spike §10 |
| F4 | netDxf za S1 preoblikuje podatke (6 cp, 13 čvorova, `IsClosedPeriodic=True`) → pogrešna krivulja; za S2 ne preoblikuje (12 / 16, isto kao sirovo) | `R3PeriodicSplineDiagnosticTests` |
| F5 | `NurbsCurve` računa na domeni [t_p, t_n] (`Start => knots[Degree]`, `End => knots[n]`) — opći de Boor, **ne traži stegnute krajeve** | `NurbsCurve.cs` |
| F6 | R0 nema nijedan spline s bitom 2 u kodu 70 (svih 3078: 70 bez bita 1 i 2) | R3-A §9.3 |

### 12.2 Neutralni model (zahtjev 1)

`CadSpline` dobiva izričiti oblik zapisa (obrazac E1), uz postojeće `Closure`/`ClosureSource`:

```
enum CadSplineForm
{
    Standard,          // broj čvorova = n + p + 1 (DXF, uključujući DXF zapis periodičnog splinea)
    PeriodicOnePeriod, // n jedinstvenih cp, n + 1 čvorova = jedan period [t0, tn], period T = tn − t0 (DWG)
}
```

- Pravila brojanja vrijede **samo unutar svog oblika**; nijedno mjesto u kodu ne tumači brojeve jednog oblika pravilom drugog.
- `PeriodicOnePeriod` implicira `Closure = Closed` (izvor `SourceFlag`). Kombinacija s `Open`/`Unknown` je neispravan ulaz → odbijanje.
- Adapter samo kaže koji je oblik; ne računa ništa.

### 12.3 P-B: zajednički model i evaluator (ažurirano nakon P-A2)

**Model** (`CadModel.cs`): uz postojeće `Closure`/`ClosureSource`, `CadSpline` dobiva izričiti oblik zapisa:

| `CadSplineForm` | Značenje podataka | Tko ga predaje (dokazano) |
|---|---|---|
| `Standard` | broj čvorova = n + p + 1; domena [t_p, t_n]; postojeće značenje | netDxf adapter (svi današnji); DXF periodični iz sirovog čitanja (S1, S2, S3: 70 bit 1+2, čvorova n + p + 1) |
| `PeriodicOnePeriod` | n kontrolnih točaka, n + 1 čvorova t0 … tn, period T = tn − t0; **konvencija AutoCAD/ACadSharp**: proširenje s pomakom s = (n − p) mod n | DWG adapter (R3-C), samo unutar dokazanog opsega (§12.7) |

Invarijante, koje provjerava Common, a ne adapter:

- `PeriodicOnePeriod` zahtijeva `Closure = Closed`, inače se spline odbija;
- n ≥ p + 1;
- točno n + 1 čvorova, svi konačni i neopadajući, T > 0;
- težina 0 ili n, sve konačne i > 0;
- stupanj 1 … 10.

**Evaluator** (`NurbsCurve.cs`): nova tvornička metoda `TryCreatePeriodic(degree, knots, points, weights, …)`.
Ona samo **gradi proširene nizove** i poziva postojeću provjeru i konstruktor:

- kontrolne točke i težine: Q[i] = P[(i + s) mod n], s = (n − p) mod n, za i = 0 … n + p − 1 (P-A2, 3/3 uzorka);
- čvorovi: E[j] = t[(j − p) mod n] + ⌊(j − p)/n⌋ · T, za j = 0 … n + 2p;
- domena [E[p], E[n + p]] = [t0, tn], dakle isti parametar kao u AutoCAD-u i DXF-u.

`Evaluate`, `Sample`, de Boor, racionalna grana i R2 put **ostaju netaknuti**.

U `CadConversion.TryCreateCurve` grana po obliku:

- `Standard` ide kao danas;
- `PeriodicOnePeriod` ide preko `TryCreatePeriodic`.

Uzorkovanje je za oba oblika isto: R2-D6 za `Closed`, adaptivna petlja nepromijenjena.

Zašto proširenje, a ne pretvorba u stegnuti zapis:

- proširenje je egzaktno i ne uvodi novu aritmetiku u evaluator;
- pomak je izmjeren, a ne pretpostavljen;
- Boehmovo umetanje čvorova ostaje neispitana alternativa, ne odbačena.

### 12.4 P-C: DXF put — izvorni periodični podaci bez netDxf preoblikovanja

- **Okidač:** sirovi SPLINE kojem su u kodu 70 postavljeni **bit 1 i bit 2** (zatvoren + periodičan), uparen s netDxf
  entitetom po handleu.
  - Samo bit 2 bez bita 1 nije viđen u uzorcima → odbijanje (neprovjereno).
  - Svi ostali splineovi idu netDxf putem bez promjene (R0, F6).
- **Mjesto:** postojeći prolaz `DxfSolidScanner` (jedno čitanje datoteke, ENTITIES i BLOCKS) dobiva usko čitanje SPLINE kodova
  5, 70, 71, 72, 73, 74, 40, 41, 10/20/30. Nema općeg DXF parsera.
- **Što adapter predaje:** oblik `Standard` (sirovi DXF periodični zapis je standardni, F1), sirove kontrolne točke, čvorove i težine,
  `Closure = Closed`, izvor `SourceFlag`. Sloj, normala, blok i handle dolaze od netDxf entiteta.
- **Validacija prije predaje:**
  - handle jedinstven u datoteci i prisutan u netDxf dokumentu;
  - 72 = broj kodova 40;
  - 73 = broj trojki 10/20/30 (svaka trojka potpuna);
  - 41 izostavljen ili točno 73 vrijednosti;
  - 71 između 1 i 10;
  - sve vrijednosti konačne.
- **Neispravan ulaz:** `DEGENERATE_ENTITY` „Periodični SPLINE: izvorni podaci nečitljivi ili neispravni — preskočen.".
  - Nema povratka na netDxf podatke i nema djelomične geometrije.
  - Kvar čitača ne ruši uvoz.
  - Binarni DXF: periodični splineovi se odbijaju istom porukom (izravno čitanje nije moguće).

### 12.5 Testovi i referentne provjere (ažurirano: odluka vlasnika o opsegu)

**Neovisna referenca** (ne isti kod kao onaj koji se provjerava):

- generator `tools/r3-reference/periodic_refs.py` (ezdxf 1.4.4, verzija se bilježi u izlazu) iz **sirovih DXF** podataka
  S1, S2 i S3 računa:
  - točke C(u) na 257 jednoliko raspoređenih vrijednosti u;
  - tangente na početku i kraju;
  - površinu (Green, Gauss–Legendre po rasponima čvorova);
  - duljinu (Gauss–Legendre);
  - gabarit (gusto uzorkovanje).
- Izlaz je fiksni JSON u testnim podacima, a generator i ulazni SHA-256 zapisuju se u isti JSON.
- DWG periodični nizovi za P-B testove dolaze iz spikea P-A (sirovi ACadSharp ispis) kao fiksni JSON s izvorom i SHA-om DWG-a.
  Test projekt time ne ovisi o ACadSharpu.

| # | Provjera | Kriterij |
|---|---|---|
| T1 | Geometrija: `NurbsCurve` (oba oblika) prema referentnim točkama u istom u | max odstupanje ≤ 1e-9 · dijagonala gabarita |
| T2 | DXF ↔ DWG: `Standard` iz sirovog DXF-a prema `PeriodicOnePeriod` iz DWG nizova, 10 000 u | ≤ 1e-9 · dijagonala |
| T3 | Parametarski raspon | [t0, tn] DWG = [K_p, K_m] DXF = `LIST` raspon (S1: 0 … 4711,4019; S2: 0 … 64,7136; S3: 0 … 7) |
| T4 | Zatvaranje | |C(start) − C(end)| ≤ 1e-9 · dijagonala; smjer tangente na šavu prema referenci ≤ 1e-7 rad (konačne razlike, h = 1e-6 · T) |
| T5 | Gabarit | prema referenci ≤ 1e-6 · dijagonala |
| T6 | Duljina, površina | gusti poligon (2¹⁸ točaka) iz `NurbsCurve` prema kvadraturi: relativno ≤ 1e-8 (površina) i ≤ 1e-7 (duljina) |
| T7 | `LIST` (kontrola) | površina i duljina relativno ≤ 1e-5 (S1, S2, S3) |
| T8 | Racionalnost (S2) | T1 prolazi s težinama; ista krivulja **bez težina** odstupa > 1e-3 · dijagonala (dokaz da se težine koriste) |
| T9 | Uzorkovanje | R2-D6; jedna zatvorena kontura po splineu; broj segmenata = završni n; nema segmenta kraćeg od praga `ContourBuilder`-a; Hausdorff prema referentnom poligonu ≤ tolerancija teselacije |
| T10 | Otvoreni i postojeći | R2 diferencijalni test 3078 nepromijenjen; S1_Coincident_open, S2 i S3 izlaz **bajt-identičan** karakterizaciji `dxf-characterization.json` (P-B0); namjerno se mijenja samo S1 |
| T11 | Neispravni podaci (sintetski) | `PeriodicOnePeriod`: n ≤ p, čvorova ≠ n + 1, T ≤ 0, opadajući čvorovi, krive težine, NaN, `Closure ≠ Closed`. DXF: pogrešan 72/73, nepotpuna trojka, 41 krivog broja, dupli handle, binarni DXF. Svi slučajevi → odbijanje uz poruku, bez rušenja i bez djelomične geometrije |
| T12 | Kompatibilnost | R0 153/153 bit-identičan; svi postojeći testovi zeleni; gate dvaput |

T6 i T7 sami ne dokazuju krivulju (dvije krivulje mogu imati sličnu površinu i duljinu). Odlučuju T1–T4, a T6 i T7 su dodatne provjere.

### 12.6 Verzioniranje i cache

- **P-B** (model i evaluator) ne mijenja DXF izlaz (nijedan DXF ne daje `PeriodicOnePeriod`), pa verzija pravila ostaje **4**.
  Dokaz: R0 bit-identičan, T10.
- **P-C** mijenja DXF izlaz za ulaze koji su se dosad odbijali (S1). Prijedlog:
  - `CadConversionRules.Version` i `NetDxfImporter.ConversionRulesVersion` **4 → 5**;
  - DXF identitet `import=DXF:netDxf@r5+3.0.1`;
  - posljedica: DXF dijelovi se jednom preračunaju, a G7 potvrde treba ponovno dati (CHANGELOG).
- **DWG** (R3-C): `import=DWG:ACadSharp.a1@r5+3.8.0`.
- **`PipelineVersion` 11 nepromijenjen**: ništa nakon `ImportedEntity` se ne mijenja.

### 12.7 Opseg podrške (izričito, nije univerzalno)

Dokazano mjerenjem (S1, S2, S3):

- AutoCAD LT 2013, DWG/DXF AC1027;
- ACadSharp 3.8.0;
- periodični splineovi stupnja **2 i 3**, neracionalni i racionalni;
- kontrolne točke zadane izravno ili iz fit metode, ako je zapisan CV oblik.

| Ulaz | Ponašanje |
|---|---|
| DXF, 70 bit 1 + bit 2, tekstualni | izvorni podaci (§12.4) |
| DXF, samo bit 2; binarni DXF s periodičnim | odbijanje uz poruku |
| DWG periodični, AC1027, stupanj 2–3, n + 1 čvorova | `PeriodicOnePeriod` (R3-C) |
| DWG periodični, druga verzija ili drugi stupanj | **odluka R3-D10**: prijedlog je `UNSUPPORTED_ENTITY` „periodični SPLINE izvan provjerenog opsega (stupanj …, verzija …)" dok se ne izmjeri uzorak |
| DWG samo fit točke (bez cp) | `UNSUPPORTED_ENTITY` |
| DWG standardni CV bez zastavice zatvoren/periodičan | zatvorenost: **R3-D7, i dalje otvoreno**. Dokaz za prijedlog `Open` (`SourceFlag`): 90/90 takvih (GROBNICA 18, LUBANJA 72) ima u DXF-u 70 bez bita 1 i 2, a podaci su isti do 1,1e-13 |

### 12.8 Koraci i datoteke

| Korak | Sadržaj | Datoteke | Vrata |
|---|---|---|---|
| **P-B0** — reference i karakterizacija (bez produkcije) | generator referenci (ezdxf); JSON fiksture (DXF reference, DWG nizovi); karakterizacijski test **današnjeg** izlaza (S1 odbijen, S1_Coincident, S2) | `tools/r3-reference/periodic_refs.py`, `tests/TestData/Generated/R3/periodic-refs.json`, `…/periodic-dwg-raw.json`, `tests/Inostvor.Import.Common.Tests/R3PeriodicCharacterizationTests.cs` (A) | testovi zeleni na današnjem kodu; R0 nepromijenjen |
| **P-B** — model i evaluator | `CadSplineForm`, `TryCreatePeriodic`, grananje u `TryCreateCurve` | `CadModel.cs`, `NurbsCurve.cs`, `CadConversion.cs`, `NetDxfCadReader.cs` (predaje `Standard`); testovi `NurbsCurveTests` (A, T11), novi `R3PeriodicSplineTests` (A, T1–T9 na fiksturama), `R3ClosureTests`/`R2DifferentialTests` (B, mehanička prilagodba) | T1–T9, T11 (model), T12; verzija 4 |
| **P-C** — DXF izvorno čitanje | usko čitanje u `DxfSolidScanner`; adapter za periodične; verzija 5 | `DxfSolidScanner.cs`, `NetDxfCadReader.cs`, `NetDxfImporter.cs`, `CadConversion.cs` (`CadConversionRules.Version`); `ArchitectureTests` (B: par 5/5, r4 prema r5); karakterizacija S1 → uvezen (B, namjerna promjena) | T10, T11 (DXF), T12; CHANGELOG; ADR-047 |
| **R3-C** | DWG adapter (`PeriodicOnePeriod`, opseg §12.7) | novi projekt (zaseban GO) | T2 na pravom DWG putu |

U svakom koraku vrijedi STOP ako:

- se R0 razlikuje i za jedan bajt;
- se R2 diferencijalni test promijeni;
- se S2 ili S1_Coincident izlaz promijeni prije P-C ili u P-C (osim zapisanih);
- bilo koja referentna provjera padne (tolerancije se ne ublažavaju).

### 12.9 Otvoreno

- Zašto netDxf S1 preoblikuje, a S2 ne: nije potrebno za popravak, jer okidač je zastavica, ne ponašanje netDxf-a.
- Spline zadan samo fit točkama iz DWG-a (S1_Coincident_open): ostaje nepodržan (`UNSUPPORTED_ENTITY`), nije dio ovog prijedloga.
- Periodični spline u binarnom DXF-u: odbija se (12.4); bez uzorka.

### 12.10 P-A — rezultat (2026-10-14; spike `spikes/R3PA-PeriodicAlignment`, commit 31b0637)

Metoda (§12.3, vlasnikovi kriteriji):

- svi ciklički pomaci s ∈ 0 … n−1: 6 za S1, 9 za S2, ukupno 15;
- periodično proširenje E[j] = t[(j−p) mod n] + ⌊(j−p)/n⌋·T, Q[i] = P[(i+s) mod n];
- usporedba sa sirovim DXF-om u istom parametru na 10 000 vrijednosti u;
- prag 1e-9 · dijagonala gabarita;
- domena DWG = domena DXF na oba uzorka (|Δ| = 0);
- SHA izvornika prije = poslije.

| Uzorak | n, p | Pomak koji prolazi | Max odstupanje (relativno) | Drugi najbolji pomak | Ostali pomaci |
|---|---|---|---|---|---|
| S1_Closed | 6, 3 | **s = 3** (jedini) | 1,5e-12 mm (7e-16) | s = 2: 909 mm (0,42) | 0,42 … 0,84 |
| S2_rational | 9, 3 | **s = 6** (jedini) | 3,6e-14 in (1,1e-15) | s = 5: 10,5 in (0,33) | 0,33 … 0,83 |

**Presuda po unaprijed zadanom kriteriju: NEODLUČEN.** Svaki uzorak ima točno jedan prolazni pomak, i to s razmakom od
~15 redova veličine, ali **brojčano različit** (3 i 6). Kriterij „isti pomak za oba uzorka" nije ispunjen.

Zapažanje (nije presuda, kriterij se ne mijenja naknadno): u oba uzorka prolazni pomak je s = n − p (6 − 3 = 3; 9 − 3 = 6),
tj. Q[i] = P[(i − p) mod n] — zadnjih p točaka ide na početak. To je ista konvencija koju netDxf `NurbsEvaluator`
koristi za periodične splineove. Kriterij „isti s" bio je loše postavljen za uzorke s različitim n (moja greška u
prijedlogu): apsolutni pomak ne može biti isti kad je n različit, a pravilo poravnanja izraženo preko n i p može.
Prihvaćanje pravila s = n − p traži **novu odluku vlasnika** i, po potrebi, novo unaprijed definirano mjerenje
(npr. dodatni periodični uzorak s drugim n i/ili stupnjem), ne naknadnu reinterpretaciju ovog.

### 12.11 P-A2 — kriterij ZAMRZNUT prije mjerenja (GO 2026-10-14)

- **Kriterij:** za svaki uzorak prolazi **točno jedan** ciklički pomak, i on je jednak **s = (n − p) mod n**
  (n = broj kontrolnih točaka DWG periodičnog zapisa, p = stupanj).
  - Prag ostaje 1e-9 · dijagonala gabarita, uz 10 000 vrijednosti u i usporedbu u istom parametru.
  - Ako bilo koji uzorak ne ispuni kriterij → **NEODLUČEN**; formula se ne mijenja.
- **Uzorci:**
  - S1_Closed i S2_rational;
  - najmanje jedan **novi neovisni** periodični spline: po mogućnosti stupnja 2 i s n različitim od 6 i 9, izrađen u LT 2013, potvrđen `LIST`-om („Periodic"), spremljen kao DWG + DXF istog crteža.
- **Bilježi se po uzorku:**
  - broj ispitanih pomaka;
  - prolazni pomaci i očekivani (n − p) mod n;
  - apsolutno i relativno odstupanje najboljeg pomaka;
  - apsolutno i relativno odstupanje sljedećeg najboljeg pomaka, s omjerom.
- **Opseg:** samo spike `spikes/R3PA-PeriodicAlignment` i ovaj plan.
  - Nema produkcijskog koda, promjene pravila (ostaje 4 / `r4`), promjene R0 ni commita.
  - SHA izvornih uzoraka se provjerava prije i poslije.
- **Ako prođe:** to je dokaz konvencije poravnanja na ispitanim uzorcima, a ne opća potvrda pretvorbe.
- **Ako ne prođe:** R3-C izričito odbija DWG periodične splineove uz upozorenje; DXF popravak se razmatra odvojeno.

#### 12.11a S3 uzorak i provjera DXF strane (prije P-A2 mjerenja)

`S3_periodic_deg2` (LT 2013, vlasnik):

- `LIST`: Order 3, „Planar, Non-Rational, Periodic", 7 cp, raspon 0 … 7, Area 2 803 606,1516, Circumference 6156,3287.
- Sirovi DXF: 70 = 2059 (zatvoren, periodičan, planaran), stupanj 2, 9 cp (= n + p), 12 čvorova 0,0,0,1,…,7,7,7.

Neovisni evaluator (ezdxf, sirovi DXF; duljina Gaussovom kvadraturom po rasponima čvorova):

| Uzorak | Površina: izračun / `LIST` | Rel. razlika | Duljina: izračun / `LIST` | Rel. razlika |
|---|---|---|---|---|
| S1 | 1 837 048,3856 / ,3859 | 2e-10 | 4933,77536 / 4933,7743 | 2,1e-7 |
| S2 (in) | 331,8826 / 331,8825 | 3e-7 (zaokruženje `LIST`-a) | 68,23669 / 68,2368 | 1,6e-6 |
| S3 | 2 803 606,1511 / ,1516 | 2e-10 | 6156,30676 / 6156,3287 | **3,6e-6** |

Nalaz za kriterij 12.5/1 (ne za P-A2):

- površina se s `LIST`-om slaže do ~2e-10, a duljina iz `LIST`-a odstupa i do 3,6e-6. Duljina iz `LIST`-a je
  vjerojatno numerička aproksimacija AutoCAD-a (S1 manja, S3 veća od kvadrature);
- kriterij „opseg relativno ≤ 1e-6 prema `LIST`-u" iz §12.5 zato **ne bi prošao ni za neovisni evaluator**.
  Treba ga revidirati (npr. referenca za duljinu = neovisna kvadratura, a `LIST` samo kontrolno ≤ 1e-5). To je odluka
  vlasnika prije implementacijskog koraka; P-A2 kriterij se ne mijenja.

#### 12.11b P-A2 — rezultat (zamrznuti kriterij, bez naknadnih izmjena)

Spike `spikes/R3PA-PeriodicAlignment` (nepraćen), ACadSharp 3.8.0, 10 000 vrijednosti u, prag 1e-9 · dijagonala gabarita.
Domena DWG = DXF na sva tri uzorka (|Δ| = 0). SHA izvornika prije = poslije.

| Uzorak | n, p | Ispitano pomaka | Prolaze | (n − p) mod n | Najbolji: aps. / rel. | Sljedeći najbolji: aps. / rel. | Omjer |
|---|---|---|---|---|---|---|---|
| S1_Closed | 6, 3 | 6 | {3} | 3 | 1,5e-12 mm / 7,0e-16 | s = 2: 909 mm / 0,42 | 6e14 |
| S2_rational | 9, 3 | 9 | {6} | 6 | 3,6e-14 in / 1,1e-15 | s = 5: 10,5 in / 0,33 | 3e14 |
| S3_periodic_deg2 (neovisni, p = 2) | 7, 2 | 7 | {5} | 5 | 1,8e-12 mm / 6,5e-16 | s = 6: 1052 mm / 0,37 | 6e14 |

**Presuda: PROLAZ.** Za svaki uzorak prolazi točno jedan pomak i on je jednak (n − p) mod n. To uključuje neovisni uzorak
drugog stupnja s drugim n, koji nije sudjelovao u izvođenju pravila.

Opseg zaključka:

- dokazana je **konvencija poravnanja** DWG periodičnog zapisa (ACadSharp 3.8.0, AutoCAD 2013 / AC1027) prema DXF zapisu
  na tri uzorka: stupnjevi 2 i 3, neracionalni i racionalni;
- **nije** dokazana opća ispravnost pretvorbe za sve periodične splineove, npr. neuniformni stupanj 2, stupanj > 3,
  druge verzije DWG-a ili splineove iz drugih CAD-ova;
- dosljedno s konvencijom netDxf `NurbsEvaluator` (zadnjih p točaka na početak), ali to je zapažanje, ne dokaz.

### 12.12 Odluke vlasnika nakon pregleda P-B (2026-10-14)

- **R3-D10 — GO, strogo:** DWG periodični spline podržan je samo za AC1027, ACadSharp 3.8.0, stupanj 2–3, u granicama
  testiranih primjera.
  - Izvan toga: izričito nepodržan uz razlog. Nikad se ne tretira tiho kao standardni i nikad ne ide na netDxf podatke.
  - Proširenje traži nove uzorke i zasebno odobrenje.
- **R3-D7 — GO:** standardni DWG spline bez zastavica zatvoren/periodičan smatra se otvorenim (dokaz 90/90).
  - Periodični spline obrađuje se samo unutar R3-D10.
  - Spline samo s fit točkama: nepodržan uz razlog.
  - Neispravni ili proturječni podaci: odbijanje.
  - Geometrijski zatvoren otvoreni spline se **ne** proglašava periodičnim.
- **Python/ezdxf — GO** isključivo za generiranje fiksnih referenci (ne runtime, ne build).
- **Obvezna pojašnjenja za P-B** (prije GO-a za P-B):
  1. `TryCreatePeriodic` gradi **i** proširene kontrolne točke/težine **i** prošireni vektor čvorova (§12.3). Ne smije
     samo premjestiti točke uz postojeći vektor. Testovi uspoređuju točke u istom parametru.
  2. Težine (S2) moraju biti poravnate sa svojim točkama i dokazano sudjelovati u evaluaciji (T8). Provjera broja težina nije dovoljna.
  3. DXF izravno čitanje (P-C) mora biti odvojeno od REGION logike. Ako ne može jednoznačno identificirati ili provjeriti
     entitet, odbija ga i nikad ne miješa djelomične sirove podatke s netDxf podacima.
  4. Identitet DWG-a dosljedno u cacheu i provenanceu. Prije P-C provjeriti da se cache iz starih pravila ne može
     ponovno upotrijebiti pod novim identitetom.
- **Primarni kriteriji** (bilo koji pad = STOP, i kad se površina i opseg podudaraju):
  - točke u istom parametru ≤ 1e-9 · dijagonala;
  - DXF ↔ DWG: ista domena i iste točke;
  - zatvaranje i šav prema neovisnoj referenci, bez pretpostavke o redu glatkoće;
  - S2: težine sudjeluju.
  Gabarit, površina, duljina i `LIST` (≤ 1e-5) su dodatne provjere.

### 12.13 P-B0 — izvedeno (GO 2026-10-14; bez produkcijskih izmjena)

- Generator `tools/r3-reference/periodic_refs.py`, izlaz `tests/TestData/References/R3/periodic-refs.json`:
  - pokrenut s ezdxf 1.4.4, numpy 2.2.6, Python 3.10.12;
  - determinističan (dva pokretanja daju bajt-identičan izlaz);
  - sirovi podaci ezdxf-a = izravno čitanje DXF teksta, inače generator staje.

  | Uzorak | Površina / `LIST` (rel.) | Duljina / `LIST` (rel.) | Šav | Kut tangenti na šavu | Učinak težina |
  |---|---|---|---|---|---|
  | S1 | 1 837 048,385856 (2,4e-11) | 4933,775358 (2,1e-7) | 9,4e-13 | 0 | — |
  | S2 (in) | 331,882553 (1,6e-7) | 68,236690 (1,6e-6) | 8,9e-16 | 0 | 1,408 in (4,4 % dijagonale) |
  | S3 | 2 803 606,151570 (1,1e-11) | 6156,306764 (3,6e-6) | 0 | 0 | — |

- DWG fikstura `periodic-dwg-raw.json`: zapisuje je spike R3PA (`--json`) iz ACadSharpa 3.8.0, bez obrade.
- Karakterizacija `R3PeriodicCharacterizationTests` (A):
  - snimka današnjeg DXF izlaza za S1, S1_Coincident, S2 i S3 (`dxf-characterization.json`);
  - test cjelovitosti referenci (SHA-256 uzoraka u obje fiksture).
- **Nalaz za S3** (dijagnostika `R3PeriodicSplineDiagnosticTests`, S3 dodan u popis):
  - netDxf S3 **ne** preoblikuje: 9 cp, 12 čvorova = sirovo, `IsClosedPeriodic=False`, `IsClosed=True`;
  - krivulja iz sirovih podataka prema netDxf poligonu: 9,4e-13;
  - današnji uvoz S3 (1 entitet, 256 segmenata) je dakle **geometrijski ispravan**, kao i S2.
  - Posljedica za P-C: T10 se proširuje — **S2, S3 i S1_Coincident moraju ostati bajt-identični**; namjerno se mijenja samo S1.
  - Zapažanje (hipoteza, ne dokaz): netDxf je preoblikovao samo S1, jedini periodični uzorak izrađen fit metodom
    (70 = 3339 sadrži bitove 256 i 1024; ACadSharp `Flags1 = MethodFitPoints`). Okidač P-C ne ovisi o tome — vrijedi za
    sve periodične (bit 1 + bit 2).
- Stanje: build 0/0; karakterizacija 2/2 (snimka zapisana uz namjeran pad pri snimanju); R0 169/169; SHA uzoraka isti;
  `git diff -- src` prazan. Puni gate nije pokretan.

### 12.14 `TryCreatePeriodic` — precizan algoritam i dokazni testovi (za pregled prije GO-a za P-B; bez koda)

P-B0 je commitan kao `7f7f9a5`. Ovdje se zaključava algoritam; implementacija tek uz zaseban GO.

**Ulaz** (`CadSplineForm.PeriodicOnePeriod`, kako ga DWG adapter predaje bez obrade):

- stupanj p;
- čvorovi t[0 … n] (n + 1 vrijednosti);
- kontrolne točke P[0 … n−1];
- težine w[0 … n−1] ili prazno;
- `Closure`.

**Provjere.** Redom; prva koja padne daje razlog, a spline se odbija bez geometrije:

| # | Uvjet | Razlog (u poruci) |
|---|---|---|
| V1 | `Closure = Closed` | „periodični zapis bez oznake zatvorenosti" |
| V2 | 1 ≤ p ≤ 10 | „stupanj izvan 1 … 10" |
| V3 | n ≥ p + 1 | „premalo kontrolnih točaka za stupanj" |
| V4 | broj čvorova = n + 1 | „broj čvorova nije n + 1" |
| V5 | čvorovi i koordinate konačni; čvorovi neopadajući | „nekonačne vrijednosti ili opadajući čvorovi" |
| V6 | T = t[n] − t[0] > 0 | „prazan period" |
| V7 | nijedna vrijednost čvora (ciklički, t[0] ≡ t[n]) se ne ponavlja više od p puta | „višestrukost čvora veća od stupnja (neprovjereno)" |
| V8 | težina 0 ili n; sve konačne i > 0 | „neispravne težine" |

V7 je konzervativna granica dokazanog opsega (uzorci imaju jednostruke unutarnje čvorove), ne matematička nužnost.

Poruka: `DEGENERATE_ENTITY` „Periodični SPLINE: ‹razlog› — preskočen.". Do nje može doći samo s DWG puta (R3-C); DXF
nikad ne predaje `PeriodicOnePeriod`.

**Konstrukcija** (egzaktna; nema aproksimacije ni umetanja čvorova):

1. s = (n − p) mod n (P-A2: 3/3 uzorka, jedini prolazni pomak, razmak ~14 redova veličine).
2. Proširene kontrolne točke i težine, ukupno n + p:

   Q[i] = P[(i + s) mod n], W[i] = w[(i + s) mod n], i = 0 … n + p − 1

   Kako je s = n − p, to je isto što i zadnjih p točaka staviti ispred svih n:
   [P(n−p) … P(n−1), P0 … P(n−1)]. Svaka težina ide **uz svoju** točku (isti indeks).
3. Prošireni čvorovi, ukupno n + 2p + 1:

   E[j] = t[m − q·n] + q·T, gdje je m = j − p i q = ⌊m / n⌋ (dolje, i za negativne m), za j = 0 … n + 2p

   Iz toga slijedi:
   - E[0 … p−1] = t[n−p … n−1] − T;
   - E[p … p+n] = t[0 … n] (izvorni period, nepromijenjen);
   - E[p+n+1 … n+2p] = t[1 … p] + T.
4. Rezultat je standardni zapis (n + p točaka, (n + p) + p + 1 čvorova). Predaje se **postojećoj** provjeri `Validate` i
   **postojećem** konstruktoru `NurbsCurve`. Pravilo „sve težine 1 = neracionalno" ostaje isto.

**Zašto je to ista parametarska krivulja:**

- domena `NurbsCurve` je [E[p], E[n+p]] = [t[0], t[n]], dakle isti parametar kao kod AutoCAD-a (`LIST` raspon) i kod
  DXF standardnog zapisa (P-A2: domena DWG = DXF, |Δ| = 0);
- na svakom rasponu [E[k], E[k+1]] krivulja ovisi samo o p + 1 susjednih točaka i 2p susjednih čvorova. Proširenje
  ponavlja točno one točke i čvorove koje periodičnost zahtijeva preko šava;
- dokaz za ove uzorke je mjerenje, ne izvod: P-A2 daje isto C(u) kao sirovi DXF do 1e-15 relativno na 10 000 u.

**Zatvaranje i šav:** C(t[0]) = C(t[n]) slijedi iz periodičnosti, a numerički se provjerava (T4). Red glatkoće na šavu
se ne pretpostavlja: tangente na oba kraja uspoređuju se s **neovisnom** referencom (`periodic-refs.json` → `start`/`end`),
ne međusobno.

**Uzorkovanje:** isto kao `Standard` + `Closed`, R2-D6: n_s točaka u = t[0] + T·j/n_s, j = 0 … n_s − 1, segment zatvaranja
dodaje `BuildSampledSegments`. Adaptivna petlja je nepromijenjena.

**Dokazni testovi P-B** (novi `R3PeriodicSplineTests`, A; reference samo iz `periodic-refs.json`, nikad iz `NurbsCurve`):

| Test | Ulaz | Dokazuje | Kriterij |
|---|---|---|---|
| B1 | DWG nizovi (`periodic-dwg-raw.json`) → `TryCreatePeriodic` | ista krivulja kao neovisna referenca u **istom u** (257 točaka) | ≤ 1e-9 · dijagonala (S1, S2, S3) |
| B2 | DXF sirovi standardni zapis (`periodic-refs.json` → `raw`) → postojeći `TryCreate` | P-C ulaz daje istu krivulju (priprema za P-C) | isto kao B1 |
| B3 | B1 prema B2 na 10 000 u | DWG = DXF, ista domena | ≤ 1e-9 · dijagonala; domena |Δ| = 0 |
| B4 | B1 | šav: |C(t0) − C(tn)|; tangente na oba kraja prema referenci | ≤ 1e-9 · dijagonala; kut ≤ 1e-7 rad (konačne razlike) |
| B5 | S2: (a) s težinama, (b) bez težina, (c) težine ciklički pomaknute za 1 prema točkama | težine sudjeluju i poravnate su sa svojim točkama | (a) prolazi B1; (b) i (c) odstupaju > 1e-3 · dijagonala |
| B6 | B1, uzorkovanje kroz `CadConversion` | jedna zatvorena kontura; segmenata = završni n; nema segmenta kraćeg od praga; Hausdorff prema referentnom poligonu | prema §12.5 T9 |
| B7 | sintetski neispravni periodični ulazi (V1–V8, po jedan na uvjet) | odbijanje s točnim razlogom, bez iznimke | poruka = tablica gore |
| B8 | dodatne provjere | gabarit; površina i duljina iz gustog poligona prema kvadraturi; `LIST` | §12.5 T5–T7 |

**Kako se dokazuje da se S2 i S3 ne mijenjaju, a S1 ispravlja:**

- **P-B** ne dira DXF put (netDxf adapter i dalje predaje `Standard` iz netDxf podataka). `R3PeriodicCharacterizationTests`
  ostaje zelen **bez ikakve promjene snimke** (sva četiri uzorka, uključujući S1 odbijen). Ako se snimka mijenja → STOP.
- **P-C** (zaseban GO): snimka se ponovno snima **samo za S1** (filtar uzorka u načinu snimanja).
  - `git diff` snimke mora pokazati promjenu samo u bloku `S1_Closed`. Blokovi S1_Coincident, S2 i S3 moraju biti
    bajt-identični (T10).
  - Novi S1 izlaz dokazuje se referencom (B2, B6 kroz DXF put), ne snimkom.
- R0 153/153 bit-identičan i R2 diferencijalni test 3078 nepromijenjen u oba koraka.

**Datoteke P-B** (planirano):

- `CadModel.cs` (`CadSplineForm`, polje `Form`);
- `NurbsCurve.cs` (`TryCreatePeriodic`; ništa drugo);
- `CadConversion.cs` (grananje po obliku i poruka za V1–V8);
- `NetDxfCadReader.cs` (predaje `Standard`; mehanički);
- testovi:
  - `R3PeriodicSplineTests` (A);
  - `NurbsCurveTests` (A, V1–V8);
  - `R3ClosureTests`, `R2DifferentialTests`, `R3PeriodicSplineDiagnosticTests` (B, mehanička prilagodba konstruktora).

Pravila 4 / `r4`, `PipelineVersion` 11 i R0 ostaju nepromijenjeni.

#### 12.14a Dopuna nakon pregleda (STOP za P-B do potvrde)

**1. Razdvajanje generičke valjanosti i podržanog opsega (odabrana mogućnost 1 vlasnika).**

| Sloj | Što provjerava | Što ne radi |
|---|---|---|
| `NurbsCurve.TryCreatePeriodic` (Import.Common, neutralno) | samo **matematičku valjanost** zapisa: V1–V8, stupanj 1 … 10 | ne zna za DWG verziju, ACadSharp ni R3-D10 |
| DWG adapter (R3-C, `Inostvor.Import.AcadSharp`) | **podržani opseg R3-D10**, prije predaje Commonu: AC1027, ACadSharp 3.8.0, stupanj ∈ {2, 3}, n + 1 čvorova, zastavice Closed + Periodic | izvan opsega ne predaje `PeriodicOnePeriod`, nego `UNSUPPORTED_ENTITY` „periodični SPLINE izvan provjerenog opsega (stupanj ‹p›, verzija ‹v›)" |

- Common za stupnjeve 1 i 4–10 **ne tvrdi** ispravnost na stvarnim crtežima. Takav ulaz nikad ne dolazi iz produkcije,
  jer ga adapter filtrira.
- Generička valjanost u Commonu ne proširuje podršku.
- Dokaz da adapter ne propušta nedopuštene stupnjeve i verzije pripada **R3-C** (test A1 tamo):
  - sintetski periodični entiteti stupnja 1, 4 i 10;
  - verzija ≠ AC1027;
  - svi moraju dati `UNSUPPORTED_ENTITY` s razlogom;
  - nijedan ne smije stići do `TryCreatePeriodic`, što se dokazuje brojačem poziva u testu ili arhitekturnim testom.
- U P-B, B7 testira V2 na granicama generičke valjanosti (stupanj 0 i 11 → odbijanje).

**2. Izvod konstrukcije (zašto je `E[j]` ista krivulja, a ne samo mjerenje).**

Periodična B-spline krivulja stupnja p s n točaka i periodom T definira se nad beskonačnim nizom čvorova
τ_k = t[k mod n] + ⌊k/n⌋·T (k ∈ ℤ) i beskonačnim nizom točaka P_k = P[k mod n]:

C(u) = Σ_k N_{k,p}(u) · P_k (racionalno: homogeno, s W_k = w[k mod n]),

gdje je N_{k,p} standardna B-spline baza nad τ s nosačem [τ_k, τ_{k+p+1}).

- Za u ∈ [t0, tn) = [τ_0, τ_n) nenulte su samo baze s k = −p … n−1, ukupno n + p.
- Te baze koriste čvorove τ_{−p} … τ_{n+p}, ukupno n + 2p + 1.
- Pomak indeksa za p (i = k + p, j = k + p) daje točno:
  - Q[i] = P_{i−p} = P[(i − p) mod n] = P[(i + s) mod n] uz s = (n − p) mod n;
  - W[i] = w[(i − p) mod n];
  - E[j] = τ_{j−p} = t[(j−p) mod n] + ⌊(j−p)/n⌋·T.

Standardna krivulja (Q, W, E) na domeni [E[p], E[n+p]] = [t0, tn] je stoga **po konstrukciji jednaka** periodičnoj, u
istom parametru: ista baza, iste točke, isti u.

Što je dokazano izvodom, a što mjerenjem:

- izvod vrijedi **uz pretpostavku** da točka P[k] pripada bazi koja počinje na čvoru t[k], tj. konvenciji indeksiranja ACadSharp/AutoCAD zapisa;
- tu konvenciju ne daje matematika, nego format. **P-A2 ju je izmjerio:** jedini prolazni pomak je upravo s = (n − p) mod n
  ≡ −p, točno vrijednost koju izvod predviđa za tu konvenciju, na 3/3 uzorka i s razmakom ~14 redova veličine;
- P-A2 spike koristi **istu** formulu za E[j] (`E[j] = t[m − q·n] + q·T`, q = ⌊m/n⌋). Mjerenje je dakle provjerilo baš
  ovu konstrukciju, a ne neku sličnu.

**3. Zaključani kriteriji P-B** (primarni; pad = STOP bez obzira na sekundarne):

- **B1 / B2 — cijela domena, uključujući čvorove i krajeve.** Referentni skup u svakog uzorka sadrži:
  - 257 jednoliko raspoređenih vrijednosti;
  - **svaki različiti čvor** t_k u domeni te t_k ± δ (δ = 1e-6 · T, odrezano na domenu);
  - oba kraja domene;
  - kriterij: ≤ 1e-9 · dijagonala.

  Za to se **generator referenci proširuje** (`knotPoints` u `periodic-refs.json`) i JSON ponovno generira. To je
  izmjena testnih podataka tipa C (infrastruktura), prijavljuje se, a postojeći podaci u JSON-u moraju ostati
  bajt-identični (dodaje se samo novo polje).
- **B3 — DXF ↔ DWG po točkama**, ne po površini ili duljini: isti u-skup kao B1 plus 10 000 jednoliko raspoređenih u;
  domena |Δ| = 0; ≤ 1e-9 · dijagonala.
- **B5 — težine (S2):**
  - (a) s težinama prolazi B1;
  - (b) bez težina odstupa > 1e-3 · dijagonala;
  - (c) težine ciklički pomaknute za 1 prema točkama odstupaju > 1e-3 · dijagonala;
  - (d) svaka pojedinačna težina promijenjena na 1 daje odstupanje > 0 **samo** u području utjecaja svoje točke.
    Lokalnost se provjerava na referentnim u izvan nosača: |Δ| ≤ 1e-12 · dijagonala.
- **B7 — po jedan test za svaki V1–V8**, uz točan razlog; V2 na granicama 0 i 11.
- **Nepromjenjivost u P-B:**
  - `dxf-characterization.json` bajt-identičan;
  - pravila 4 / `r4`, cache identiteti i `PipelineVersion` 11 nepromijenjeni;
  - produkcijski DXF uvoz daje isti izlaz (R0 153/153, R2 diferencijalni 3078);
  - nema DWG uvoza.
- **Sekundarno** (ne može nadomjestiti primarno): gabarit, površina i duljina iz kvadrature, `LIST` ≤ 1e-5.

#### 12.14b Zaključane precizacije (pregled vlasnika 2026-10-15)

**1. `knotPoints` u `periodic-refs.json` (odabrana preporuka vlasnika).**

- Polje `knotPoints` dodaje se u **isti** JSON. Datoteka se time namjerno mijenja, pa njezin hash **nije** kriterij.
- Kriterij je da sve postojeće vrijednosti i značenje ostanu iste: svako polje iz verzije `7f7f9a5` ima istu vrijednost.
  - Provjera je strukturna: dubinska usporedba svih postojećih ključeva i vrijednosti, uz izuzetak `knotPoints`.
  - Izvodi je skripta uz generator, `tools/r3-reference/compare_refs.py <stari> <novi>`, na stari JSON iz gita (`git show 7f7f9a5:…`).
  - Ishod mora biti „0 razlika u postojećim poljima".
- Novi SHA-256 datoteke i rezultat usporedbe upisuju se u README referenci. Promjena je tipa C (testna infrastruktura).
- `knotPoints` po uzorku sadrži:
  - za svaki različiti čvor t_k u [t0, tn]: u ∈ {t_k − δ, t_k, t_k + δ}, uz δ = 1e-6 · T, odrezano na domenu i bez duplikata;
  - za svaku vrijednost u: C(u) iz istog neovisnog evaluatora (ezdxf, sirovi DXF).

**2. B5(d) — lokalnost težine, s izričitom potporom.**

Uzorak S2 (DWG nizovi, n = 9, p = 3, s = 6). Izvorne težine su w[0] = w[1] = 2, ostale 1.

- **Izbor indeksa:** izvorni k = 0 (težina 2 ≠ 1).
  - U proširenom zapisu pojavljuje se na **jednom** indeksu: i = (k − s) mod n = (k + p) mod n = 3. Druga moguća pojava,
    i + n = 12, je izvan 0 … n + p − 1 = 11.
  - Duplikati postoje samo za k ∈ {n − p … n − 1} = {6, 7, 8}, pa k = 0 nema duplikata.
  - Test to provjerava izravno: W[3] = 2 i Q[3] = P[0], a nijedan drugi i nema (i + s) mod n = 0.
- **Potpora baze** N_{3,3} u proširenom vektoru čvorova E je [E[3], E[7]) = [t[0], t[4]] = [0; 23,844845510251936].
  - Leži unutar domene [0; 64,71362225244182], bez prelaska šava. Test to izračuna iz E, ne iz konstante.
  - Opće pravilo (za buduće uzorke): ako se k pojavljuje dvaput (k ≥ n − p), potpora je unija obje potpore presječena s [t0, tn].
- **Promjena:** samo w[0] := 1, uz iste točke i čvorove. Krivulja C₀ je izvorna, C₁ izmijenjena.
- **Kriteriji:**
  - **izvan potpore** (u iz B1 skupa i 10 000 jednoliko raspoređenih u, za koje vrijedi u < E[3] ili u > E[7]):
    max |C₁(u) − C₀(u)| ≤ 1e-12 · dijagonala. Na krajevima potpore N_{3,3} = 0, a de Boor ondje ne koristi Q[3];
  - **unutar potpore** (64 jednoliko raspoređenih u u otvorenom intervalu (E[3], E[7])):
    max |C₁(u) − C₀(u)| > 1e-3 · dijagonala, dakle promjena stvarno djeluje;
  - **sidro:** C₀ prolazi B1 prema neovisnoj referenci, pa se lokalnost ne mjeri na pogrešnoj krivulji.
- Test ne tvrdi da je racionalna krivulja globalno nepromjenjiva. Tvrdi samo lokalnost utjecaja jedne težine unutar potpore njezine baze.

**Granice P-B (nepromjenjive):**

- samo zajednički model, `TryCreatePeriodic` i pripadajući testovi;
- nema DWG adaptera ni uvoza;
- pravila 4 / `r4`, cache identiteti i `PipelineVersion` 11 nepromijenjeni;
- `dxf-characterization.json` bajt-identičan;
- R0 i R2 diferencijalni test bez razlike;
- svi primarni kriteriji B1–B8 moraju proći, a pad bilo kojeg znači STOP.

### 12.15 P-B — izvedeno (GO 2026-10-15; commit `53f696e`)

Produkcija samo u `Import.Common`:

- `CadSplineForm` i polje `CadSpline.Form` (zadano `Standard`, pa DXF adapter ostaje nepromijenjen);
- `NurbsCurve.TryCreatePeriodic` (V2–V8) i `ExtendPeriodic`. Unutar izvornog perioda koriste se doslovno t[0 … n]
  (bez t0 + T), pa je kraj domene točno tn;
- `CadConversion`: grana `PeriodicOnePeriod` (V1, poruka „Periodični SPLINE: ‹razlog› — preskočen.").

Testovi:

- novi `R3PeriodicSplineTests` (37 testova, A);
- `R2DifferentialTests` (B: dodana provjera oblika `Standard`).

Reference:

- `knotPoints` (69 točaka);
- `compare_refs.py` prema `7f7f9a5`: **0 razlika** u postojećim poljima (pokrenuto u okruženju asistenta nad datotekom
  iz `git show`);
- novi SHA `88D9B4EB…33CF7`.

| Kriterij | S1 | S2 | S3 | Prag | Ishod |
|---|---|---|---|---|---|
| B1 DWG → referenca (276/285/279 u) | 1,37e-12 | 2,89e-14 | 1,44e-12 | 1e-9 · dij. (2,2e-6 / 3,2e-8 / 2,8e-6) | PROLAZ |
| B2 DXF sirovi → referenca | 1,02e-12 | 2,13e-14 | 9,38e-13 | isto | PROLAZ |
| B3 DWG ↔ DXF (domena |Δ| = 0) | 1,53e-12 | 3,59e-14 | 1,83e-12 | isto | PROLAZ |
| B4 šav / kut tangente početak, kraj | 2,3e-13 / 6,5e-11, 4,2e-11 | 4,4e-16 / 2,0e-10, 9,3e-12 | 0 / 3,2e-12, 1,1e-11 | 1e-9 · dij. / 1e-7 rad | PROLAZ |
| B5 (b) bez težina / (c) pomaknute | — | 1,41 / 1,73 in | — | > 3,2e-2 in | PROLAZ |
| B5d i = 3, potpora [0; 23,8448]: izvan (6492 u) / unutar (64 u) | — | 0 / 1,12 in | — | ≤ 3,2e-11 / > 3,2e-2 | PROLAZ |
| B6 segmenata / vrh–krivulja | 256 / 0 | 256 / 0 | 256 / 0 | = n / ≤ 1e-9 · dij. | PROLAZ |
| B6 referenca → poligon (informativno) | 0,0999 mm | 0,0385 mm | 0,0702 mm | nema praga | — |
| B7 (13 + V1 + valjan) | | | | točan razlog | PROLAZ |
| B8 gabarit / površina / duljina (rel.) | 4,5e-13 / 9,4e-11 / 2,7e-11 | 3,6e-15 / 1,1e-10 / 3,8e-11 | 1,4e-12 / 9,9e-11 / 2,7e-11 | 1e-6 · dij. / 1e-8 / 1e-7 | PROLAZ |
| B8 `LIST` površina / duljina | 1,2e-10 / 2,1e-7 | 1,6e-7 / 1,6e-6 | 1,1e-10 / 3,6e-6 | ≤ 1e-5 | PROLAZ |

Nepromjenjivost:

- `dxf-characterization.json` bez razlike (git diff prazan), karakterizacija 2/2;
- R2 diferencijalni test (3078) prolazi;
- R0 169/169;
- **puni gate dvaput: 3005/0** (2968 + 37 novih);
- pravila 4 / `r4`, identiteti i `PipelineVersion` 11 nepromijenjeni; nema DWG adaptera ni P-C izmjena;
- `git diff --check` 0.

Otvoreno za odluku vlasnika: B6 udaljenost referenca → poligon (do 0,1 mm) posljedica je postojećeg R2 pravila
uzorkovanja (najviše 256 točaka, konvergencija duljine 1e-3), ne P-B. Produkcija nema brojčanu toleranciju teselacije,
pa vrijednost nije uvjetovana testom.

### 12.16 P-C — konačni plan (čeka pregled; bez implementacije)

Odluke vlasnika uz P-B (2026-10-15):

- P-B je prihvaćen.
- Prag teselacije se zasad ne uvodi. Odstupanja do 0,1 mm (§12.15, B6) zabilježena su; prag je zasebna odluka (proizvodna
  geometrija i svi korisnici poligonalnog prikaza) i nije dio P-C.

**1. Čitanje DXF-a — samo sirovi periodični SPLINE, odvojeno od REGION logike.**

- Nova klasa `DxfPeriodicSplineReader` (Import.NetDxf), **zasebna od `DxfSolidScanner`**. REGION kod se ne dira.
- Poziva se iz `NetDxfImporter` samo ako netDxf dokument sadrži barem jedan SPLINE (u crtežu ili u bloku). Za takve
  datoteke to je jedno dodatno čitanje; trošak se mjeri na R0 i prijavljuje.
- Čita samo odjeljke ENTITIES i BLOCKS i samo zapise `0/SPLINE`, s kodovima 5, 70, 71, 72, 73, 74, 40, 41, 10/20/30.
  Ostali entiteti i kodovi se preskaču bez tumačenja.
- U rezultat ulaze **samo** zapisi s bitom 2 (periodičan) u kodu 70. Svi ostali splineovi idu netDxf putem bez promjene.
- Izlaz je mapa handle → `RawPeriodicSpline` (stupanj, čvorovi, kontrolne točke, težine, kod 70) **ili** razlog odbijanja.
  Čitač nikad ne baca: kvar čitanja daje razlog odbijanja za sve periodične, a nikad djelomične podatke.
- Binarni DXF ne čita (nema tekstualnog oblika). Ponašanje ostaje **današnje** (vidi točku 2).

**2. Pravila po splineu u adapteru (`NetDxfCadReader`, novi preopterećeni `Read(doc, rawPeriodic)`):**

| Stanje | Što adapter predaje | Ishod u pretvorbi |
|---|---|---|
| Handle **nije** u mapi i netDxf `IsClosedPeriodic = false` | kao danas (netDxf podaci, `Standard`, `ParserRule`) | **bez promjene** (R0, S1_Coincident, svi neperiodični) |
| Handle u mapi, zapis valjan | sirovi podaci, `Standard`, `Closure = Closed`, `SourceFlag` | uzorkovanje kao danas za zatvoren standardni spline (S1 ispravljen; S2, S3 isti podaci kao danas) |
| Handle u mapi, zapis neispravan ili izvan opsega (V-DXF tablica) | neutralni zapis odbijanja (`CadRejected`, novo u Commonu) | `DEGENERATE_ENTITY` „Periodični SPLINE: izvorni podaci nečitljivi ili neispravni (‹razlog›) — preskočen.", bez geometrije |
| netDxf `IsClosedPeriodic = true`, a handle nije u mapi (npr. binarni DXF, kvar čitanja) | `CadRejected` | ista poruka uz razlog „izvorni podaci nedostupni" |

- **Nema povratka na netDxf podatke** ni u jednom slučaju odbijanja.
- Zadnji red danas već završava odbijanjem (`DEGENERATE_ENTITY` „SPLINE bez upotrebljive geometrije", jer netDxf-ovi
  preoblikovani čvorovi nisu n + p + 1). Mijenja se samo tekst poruke, ne ishod.

**V-DXF provjere sirovog zapisa** (prva koja padne daje razlog):

1. handle jedinstven u datoteci, inače se odbijaju **svi** zapisi s tim handleom;
2. bit 1 (zatvoren) postavljen uz bit 2; samo bit 2 je „neprovjereno";
3. 71 ∈ 1 … 10;
4. 72 = broj kodova 40;
5. 73 = broj točaka, svaka trojka potpuna i u redu 10 → 20 → 30;
6. 41 izostavljen ili točno 73 vrijednosti;
7. sve vrijednosti konačne i parsirane invarijantno.

Brojanje n + p + 1, neopadajuće čvorove i pozitivne težine nakon toga provjerava postojeći `NurbsCurve.TryCreate`
(poruka „SPLINE bez upotrebljive geometrije preskočen.", kao i danas).

**3. Očekivani rezultati:**

- **S1:** uvezen, 1 entitet, 1 zatvorena kontura, 256 segmenata. Dokaz:
  - vrhovi = `NurbsCurve` nad sirovim DXF-om u parametrima R2-D6 (≤ 1e-9 · dijagonala);
  - ta krivulja = neovisna referenca (B2, već zeleno);
  - `LIST` ≤ 1e-5 (sekundarno).
- **S2, S3, S1_Coincident:** izlaz bajt-identičan snimci `dxf-characterization.json`.
- Snimka se ponovno snima **samo za S1** (novi filtar `INOSTVOR_R3_CHAR_RECORD_ONLY=S1_Closed`, uz namjeran pad kao i dosad).
  `git diff` snimke smije pokazati promjenu **samo** u bloku `S1_Closed`.
- Sintetski DXF-ovi za svaku V-DXF provjeru, u `tests/TestData/Generated/R3/` (izvan R0): odbijanje s točnim razlogom,
  bez iznimke i bez geometrije. Uz to binarni DXF s periodičnim splineom, ako se može napraviti, inače se zapisuje kao neprovjereno.

**4. Verzija i identitet:**

- `CadConversionRules.Version` i `NetDxfImporter.ConversionRulesVersion` **4 → 5**;
- `import=DXF:netDxf@r5+3.0.1`;
- `PipelineVersion` **11** nepromijenjen.
- **Cache:** identitet ulazi u otisak dijela (`PartFingerprintService` → `ImportIdentity.Canonical()`), pa cache iz r4 nema
  isti ključ kao r5. To već dokazuje `Verzija_TrenutnaNeDijeliKljucCacheaSPrethodnom`, koji se prilagođava (B: r4 prema r5).
- `ArchitectureTests.Verzija_ParFiksiran`: B (5, 5, r5).
- CHANGELOG: DXF dijelovi se jednom preračunaju, a G7 potvrde na DXF dijelovima treba ponovno dati. Ispravljen je uvoz
  periodičnog SPLINE-a (AutoCAD fit metoda), koji se dosad odbijao.

**5. R0:**

- nijedan R0 crtež nema periodični SPLINE (R2-A: 3078/3078 bez bita 1 i 2), a S1 nije u R0 (`dwg dopuna` je isključen);
- R0 mora ostati **153/153 bit-identičan**, bez blagoslova;
- dopuštena promjena izlaza ograničena je na S1;
- zaglavlje `baseline.tsv` i dalje navodi `ConversionRulesVersion 4` jer bilježi stanje pri blagoslovu. Zapisi su
  valjani i pod v5, pa se zaglavlje ne prepisuje bez blagoslova (napomena u CHANGELOG-u i ovdje);
- R2 diferencijalni test (3078) nepromijenjen.

**6. Odvojenost:** nema DWG adaptera, ACadSharp ovisnosti u rješenju ni promjena routera i aplikacije. R3-C je zasebna faza.

**Datoteke P-C (planirano):**

- **Produkcija:**
  - `src/Inostvor.Import.NetDxf/DxfPeriodicSplineReader.cs` (novo);
  - `NetDxfCadReader.cs`, `NetDxfImporter.cs` (verzija 5 i poziv čitača);
  - `src/Inostvor.Import.Common/CadModel.cs` (`CadRejected`);
  - `CadConversion.cs` (grana za `CadRejected`, `CadConversionRules.Version` 5).
- **Testovi:**
  - `DxfPeriodicSplineReaderTests` (A: V-DXF i valjani S1/S2/S3);
  - `R3PeriodicDxfImportTests` (A: S1 prema referenci, S2/S3/S1_Coincident bajt-identični);
  - `R3PeriodicCharacterizationTests` (C: filtar snimanja po uzorku);
  - `ArchitectureTests` (B);
  - `dxf-characterization.json` (B: samo blok S1).
- **Testni podaci:** `tests/TestData/Generated/R3/*.dxf` (sintetski, označeni).
- **Dokumenti:** CHANGELOG, ADR-047 (oblik zapisa, izvorno čitanje), ovaj plan.

**Vrata P-C:**

- build 0/0;
- svi novi testovi zeleni;
- S1 prema referenci;
- diff snimke samo za S1;
- R0 153/153 bit-identičan;
- R2 diferencijalni test nepromijenjen;
- gate dvaput;
- `git diff --check`;
- izmjereno vrijeme R0 uvoza prije i poslije.

**STOP** ako se promijeni bilo koji R0 zapis, bilo koji blok snimke osim S1, ili ako S1 ne prolazi referencu.

#### 12.16a Zaključane tri točke (STOP za P-C do pregleda)

**A. Jednoznačno povezivanje sirovog zapisa s netDxf entitetom.**

Čitač indeksira **sve** zapise `0/SPLINE` (ENTITIES i BLOCKS) po kodu 5: handle → (kod 70, kod 8 sloj, kod 71 stupanj,
broj pojava). Podatke krivulje (40/41/10–30) čuva **samo** za periodične (bit 2). Povezivanje netDxf `Spline` entiteta
(u crtežu i u definicijama blokova; INSERT-ovi dijele isti objekt bloka, pa i isti handle):

| # | Uvjet | Ishod |
|---|---|---|
| P1 | handle netDxf entiteta postoji u indeksu **točno jednom** | dalje na P2 |
| P2 | sirovi zapis nije periodičan (bit 2 = 0) | **današnji put** (netDxf podaci), bez promjene |
| P3 | periodičan, a stupanj (71) i sloj (8) **jednaki** netDxf entitetu | povezano → sirovi podaci (V-DXF 1–7) |
| P4 | periodičan, a stupanj ili sloj se razlikuju | odbijanje „povezivanje nejednoznačno (stupanj/sloj)" |
| P5 | handle se u datoteci pojavljuje više puta | odbijanje **svih** entiteta s tim handleom: „dvostruki handle" |
| P6 | handle netDxf entiteta ne postoji u indeksu | ako datoteka ima **ijedan** periodični sirovi zapis koji nije povezan (bez koda 5 ili handle bez para) → odbijanje „povezivanje nejednoznačno"; inače današnji put. Uz to, netDxf `IsClosedPeriodic = true` bez para uvijek ide u odbijanje (danas već odbijen) |
| P7 | periodični sirovi zapis bez para u netDxf dokumentu | broji se. Ako je > 0, aktivira P6 za sve nepovezane netDxf splineove te datoteke |

- Kod 5 je za SPLINE obavezan od R13 nadalje; SPLINE ne postoji u R12. Datoteka koja to krši je izvan opsega i ide u
  odbijanje, nikad u nagađanje.
- **Dokaz povezivanja na postojećim podacima** (test A u P-C): na svih 153 R0 crteža i na S1, S2, S3 i S1_Coincident
  svaki netDxf `Spline` je P1 + (P2 ili P3), a P4–P7 = 0. Za R0 to znači 3078/3078 povezanih kao neperiodični (P2).

**B. Mjerenje dodatnog prolaza kroz R0.**

- **Korak P-C0** (prije bilo koje produkcijske izmjene, mjerni test kategorije Mjerenje): uvoz svih 153 R0 crteža
  `NetDxfImporter`-om, 1 zagrijavanje i 5 ponavljanja.
  - Bilježi medijan i najgori ukupni zid po ponavljanju, broj datoteka sa SPLINE-om (koje bi aktivirale čitač) i
    stroj/runtime.
  - Rezultat se upisuje ovdje kao **osnovica** (P-C0 je zaseban mali GO ili dio P-C GO-a, po odluci vlasnika).
- **Nakon P-C** isti test na istom stroju, plus zasebno vrijeme samog `DxfPeriodicSplineReader`-a nad istim datotekama.
- **Kriterij:** medijan ukupnog R0 uvoza poraste za **≤ 5 %**.
  - Ako je više → STOP i odluka (npr. jedan zajednički prolaz s `DxfSolidScanner`-om, što bi diralo REGION kod pa traži zasebno odobrenje).
  - Ishod se prijavljuje u svakom slučaju, s apsolutnim i relativnim brojevima.

**C. Cache iz r4 ne može se iskoristiti kao rezultat r5.**

Identitet pretvorbe ulazi u **oba** cache sloja:

| Sloj | Ključ | Kako r4 ≠ r5 |
|---|---|---|
| Spremljeni cache projekta (`ProjectStore`) | `CacheKey.ComputeInputHash(izvori, tehnologija, identitet)`. Pri učitavanju se uspoređuje s očekivanim (`ProjectStore` r. 369–370); nejednakost → cache odbačen (`null`) | identitet `…@r4…` ≠ `…@r5…` → drugi hash → cache se ne koristi |
| Layer-1 cache putanje (`PartProcessor`, ADR-035) | `PartProcessingFingerprint` iz `PartFingerprintService`, koji uključuje redak `import=<identitet.Canonical()>` | drugi otisak → promašaj → generator se ponovno izvodi |

Dokazni testovi u P-C (B = izmjena postojećih, A = novi):

- `ArchitectureTests.Verzija_TrenutnaNeDijeliKljucCacheaSPrethodnom` (B): `ComputeInputHash` s
  `NetDxfImportIdentityProvider("3.0.1", 4)` ≠ s trenutnom verzijom (5); `ConversionRulesVersion` = 5.
- `ArchitectureTests.Verzija_ParFiksiran` (B): (5, 5, `import=DXF:netDxf@r5+3.0.1`).
- **Novi A (Data):** projekt spremljen s cacheom pod identitetom r4, zatim učitan s providerom r5. Cache mora biti odbačen
  (`null`), a projekt i izvori netaknuti. Obrnuto (r5 → r4) isto. Ista verzija → cache se koristi (kontrola). Proširuje
  postojeći obrazac `F0ProjectCacheIdentityTests` stvarnim verzijama 4 i 5, ne apstraktnim promjenama.
- **Novi A (Core):** isti dio s identitetom r4 i r5 → različit `PartProcessingFingerprint`. Layer-1 cache napunjen pod r4
  → pod r5 promašaj i generator pozvan točno jednom (brojač). Proširuje obrazac `F0ImportIdentityTests.PromjenaIdentiteta_StaraPutanjaSeNeKoristi`.
- G7 potvrde vezane su uz otisak dijela, pa se nakon prijelaza na r5 ne prenose. To ide u CHANGELOG i već je pokriveno istim otiskom.

Granice P-C se ne mijenjaju (§12.16): nema DWG-a, `PipelineVersion` 11, R0 bit-identičan, promjena izlaza samo za S1.

#### 12.16b Uža semantika odbijanja (zamjenjuje P6 i P7 iz §12.16a; vlasnik 2026-10-15)

Načelo: odbija se **samo** ono što je konkretno nejednoznačno ili neispravno. Ostali jednoznačno povezani splineovi idu
uobičajenim putem. Par se nikad ne nagađa i netDxf geometrija se nikad ne koristi kao zamjena za prepoznati periodični zapis.

| # | Slučaj | Ishod |
|---|---|---|
| P6′ | periodični sirovi zapis koji se ne može jednoznačno povezati (bez koda 5, handle bez para u netDxf dokumentu, ili P5) | odbija se **taj zapis**: dijagnostika `DEGENERATE_ENTITY` „Periodični SPLINE bez jednoznačnog para — preskočen." (uz handle ako postoji) |
| P7′ | netDxf `Spline` bez para u indeksu (handle nije u datoteci) | odbija se **samo** ako postoji konkretna dvosmislenost: (a) netDxf `IsClosedPeriodic = true`, ili (b) postoji nepovezani periodični sirovi zapis (P6′) s **istim stupnjem i istim slojem**, pa bi to mogao biti njegov par. Inače današnji put |
| — | P1–P5 | nepromijenjeni (§12.16a) |

- Odbijanje nikad ne zahvaća entitet koji je jednoznačno povezan (P1 + P2 ili P3). Isto vrijedi za entitet bez para koji nema konkretnu dvosmislenost (P7′ inače).
- Dvosmislenost (b) je konzervativna: zapis i entitet koji bi mogli biti isti objekt nikad se ne spajaju nagađanjem, nego se odbijaju **oboje**.

**Sintetski testovi** (P-C, A). DXF-ovi izvedeni tekstualnom izmjenom `S2_rational.dxf`, s generatorom
`tools/r3-reference/synthetic_periodic_dxf.py`, u `tests/TestData/Generated/R3/` (izvan R0, označeni kao sintetski):

| Test | Sadržaj | Očekivano |
|---|---|---|
| U1 | S2 periodični (povezan) + otvoreni CV spline na drugom sloju, s vlastitim handleom | oba uvezena; otvoreni bajt-identičan istom splineu u datoteci bez periodičnog |
| U2 | periodični zapis bez koda 5 (P6′) + valjan otvoreni spline na **drugom** sloju / stupnju bez para u indeksu | periodični odbijen (P6′); otvoreni **uvezen** (nema dvosmislenosti) |
| U3 | kao U2, ali otvoreni spline ima **isti** stupanj i sloj kao nepovezani periodični | oba odbijena (P6′ + P7′b), s točnim razlozima |
| U4 | neispravan periodični zapis (npr. 72 ≠ broj 40) + valjan povezan otvoreni spline | periodični odbijen (V-DXF); otvoreni uvezen bez promjene |
| U5 | dvostruki handle na periodičnom zapisu + nepovezani valjan spline s drugim handleom | entiteti s dvostrukim handleom odbijeni (P5); drugi uvezen |

Kriterij za U1–U5: broj uvezenih entiteta i upozorenja točno prema tablici. Uvezeni neperiodični spline daje isti
izlaz kao isti spline uvezen sam (bajt-identičan potpis segmenata).

### 12.17 P-C0 — mjerenje osnovice (GO 2026-10-15; samo mjerenje)

- Test `tests/Inostvor.Integration.Tests/R3/R3PcR0TimingTests.cs` (Mjerenje): uvoz svih 153 R0 crteža, 1 zagrijavanje
  i 5 ponavljanja, s medijanom, najgorim i najboljim ukupnim vremenom.
- Bilježi broj datoteka sa zapisom `0/SPLINE` u tekstu (kandidati za čitač), stroj (`PROCESSOR_IDENTIFIER`, jezgre,
  arhitektura), OS, runtime i konfiguraciju. Izvještaj: `r3-pc0-r0-vrijeme.txt`.
- **Rezultat (2026-10-15, prije P-C):**

  | Mjera | Vrijednost |
  |---|---|
  | datoteka | 153; sa zapisom `0/SPLINE` (kandidati za čitač): **8** |
  | ponavljanja [ms] | 2515,4 · 2588,0 · 2351,1 · 2333,8 · 1960,6 (+1 zagrijavanje) |
  | medijan / najgore / najbolje | **2351,1** / 2588,0 / 1960,6 ms |
  | stroj | Intel64 Family 6 Model 186 Stepping 3, 12 jezgri, X64 |
  | OS / runtime / konfiguracija | Windows 10.0.26200 / .NET 9.0.17 / Release |

- **Nalaz:** raspon ponavljanja je 1960–2588 ms, tj. otprilike −17 % do +10 % oko medijana. To je **veće od kriterija ≤ 5 %**,
  pa usporedba medijana „prije/poslije" sama po sebi ne može pouzdano razlikovati 5 % usporenja od šuma.
- **Prijedlog (odluka vlasnika, kriterij se ne mijenja bez nje):**
  1. Primarni kriterij je **izravno izmjereno vrijeme samog čitača** nad svih 153 datoteke (1 zagrijavanje, 5 ponavljanja,
     medijan) ≤ 5 % medijana osnovice (≤ 117,6 ms). Čitač je jedini novi rad, pa je to izravna mjera dodatnog prolaza.
  2. Usporedba ukupnog medijana prije i poslije ostaje **sekundarna i informativna**, uz 15 ponavljanja na istom stroju.
  3. Ako (1) prelazi 5 % → STOP i odluka (npr. zajednički prolaz s `DxfSolidScanner`).

### 12.18 P-C — izvedeno (GO 2026-10-16; commit `9e8edee`)

- **Produkcija:**
  - `DxfPeriodicSplineReader` (novi, odvojen od `DxfSolidScanner`);
  - `PeriodicSplineResolver` (P1–P5, P6′, P7′);
  - `NetDxfCadReader.Read(doc, resolver)`;
  - `NetDxfImporter`: čitač samo ako dokument ima SPLINE, pravila v5;
  - `CadRejected` (Common);
  - `CadConversion`: grana `CadRejected`, `CadConversionRules.Version` 5.
- **Dopuna pravila P6′** (ne mijenja načelo §12.16b): periodični zapisi s **dvostrukim** handleom ulaze u P6′ i u ključeve P7′b.
  Bez toga bi netDxf-ova preimenovana druga kopija mogla proći današnjim putem s netDxf geometrijom, što je zabranjeno.
- **Pojašnjenje U3:** povezani spline istog stupnja i sloja **nije** odbijen. P7′ vrijedi samo za netDxf splineove bez para
  u indeksu. Odbijeni su nepovezani periodični zapis (P6′) i njegova netDxf kopija (P7′b).
- **Sintetski DXF-ovi U0–U5** su u `tests/Inostvor.Import.Common.Tests/Synthetic/R3/` (izvan `tests/TestData`, da ne
  ulaze u R0 manifest; odstupanje od lokacije u §12.16). Generator: `tools/r3-reference/synthetic_periodic_dxf.py`.
- **Testovi:**
  - `R3DxfPeriodicSplineReaderTests` (A);
  - `R3PeriodicDxfImportTests` (A: S1, U1–U5);
  - `R3PeriodicAssociationTests` (A, Integration: R0 i uzorci);
  - `F0ProjectCacheIdentityTests` (A: r4 ↔ r5) i `F0ImportIdentityTests` (A: Layer-1 r4 → r5);
  - `ArchitectureTests` (B: 5/5/r5, r4 ≠ r5);
  - `R3PeriodicCharacterizationTests` (C: snimanje samo odabranih uzoraka);
  - `R3PcR0TimingTests` (Mjerenje: čitač ≤ 117,6 ms);
  - `dxf-characterization.json` (B: samo blok S1).

#### 12.18a Prvi prolaz vrata (2026-10-16) — STOP, i odluke vlasnika

| Vrata | Ishod |
|---|---|
| build | 0 / 0 |
| snimka | diff samo u bloku `S1_Closed` (0 → 1 entitet, 256 segmenata) |
| S1 prema referenci | vrh–krivulja 0 (prag 2,2e-6) |
| U1, U2, U4 | PROLAZ |
| U3 | pad zbog **greške testa**: zabranjivao je i standardni `SPLINE_TESSELLATED` za 1CC; ponašanje je ispravno |
| U5 | netDxf ne učitava datoteku s dvostrukim handleom (`Success = false`) |
| povezivanje (R0 i uzorci) | 0 problema; 3229 neperiodičnih, 3 periodična |
| cache (Data, Core) | novi testovi zeleni u punom gateu |
| **čitač** | **medijan 342,5 ms > 117,6 ms (14,6 % osnovice) — primarni kriterij pao** |
| ukupni uvoz (informativno) | 2400,3 ms (osnovica 2351,1) |

Odluke vlasnika:

- **Optimizacija čitača — GO, bez promjene ponašanja:**
  - jedno dekodiranje i retci kao odsječci bajtova;
  - parsiranje samo unutar SPLINE zapisa, a podaci krivulje samo za periodične;
  - redoslijed provjera i razlozi isti;
  - prag 117,6 ms i postupak mjerenja isti.
  Ako ni tada ne prođe → STOP. Zajednički prolaz s REGION-om nije odobren.
- **U3 — GO za ispravak testa:** zabranjeno je samo `DEGENERATE_ENTITY` za 1CC.
- **U5 — kontrolirani neuspjeh cijelog uvoza**, ali samo ako je dokazan:
  - netDxf `Load` odbija datoteku (iznimka ili `null`);
  - uvoz ima `Success = false`, 0 entiteta i poruku greške;
  - čitač iz iste datoteke prepoznaje dvostruki handle 1BE (2 periodične kopije).
  Djelomičan rezultat = pad testa. Pokrivenost P5 ostaje u testovima čitača i povezivanja.

#### 12.18b Drugi prolaz vrata (2026-10-16) — sva vrata zelena

| Vrata | Ishod |
|---|---|
| Release build | 0 upozorenja / 0 grešaka |
| P-C testovi (V-DXF, U1–U5, S1, karakterizacija, R2 diferencijalni, arhitektura) | zeleni |
| U5 | netDxf `Load` → `null`; uvoz `Success = false`, 0 entiteta, poruka greške; čitač: 1BE × 2, obje kopije periodične |
| S1 prema referenci | vrh–krivulja 0 (prag 2,2e-6), 256 segmenata |
| karakterizacija | diff samo u bloku `S1_Closed` (4 + / 4 −); S2, S3 i S1_Coincident nepromijenjeni |
| povezivanje (153 R0 + 4 uzorka) | 0 problema; neperiodičnih 3229, periodičnih 3 |
| cache Data (r4 ↔ r5, kontrola) / Core (Layer-1 r4 → r5) | 3/3 / 1/1 |
| **čitač (primarno)** | **medijan 47,3 ms = 2,01 % osnovice (granica 117,6 ms)**; ponavljanja 46,4 · 46,6 · 47,3 · 52,9 · 70,3 |
| ukupni uvoz (informativno, 15×) | medijan 1383,8 ms (1289,2–1563,1). Niže od osnovice 2351,1 ms zbog stanja stroja i šuma, ne zbog P-C; ne tumači se kao ubrzanje |
| R0 | 169/169 bit-identičan |
| puni gate dvaput | **3031/0** (Import.Common 171, Integration 368, Data 100, Core 752, …) |
| `git diff --check` | 0 |

Pravila 5 / `import=DXF:netDxf@r5+3.0.1`, `PipelineVersion` 11. Nema DWG-a.

## 13. R3-C — plan DWG adaptera (GO samo za plan, 2026-10-16; bez koda, bez paketa)

### 13.1 Što je dokazano, što je predloženo, što je neprovjereno

| Tvrdnja | Status | Dokaz / napomena |
|---|---|---|
| ACadSharp 3.8.0 čita C0.2 korpus (AC1014–AC1032) s istim konturama kao 2.3.1-beta | **dokazano za spike put** | §9.4. Pretvorba je bila spike kod, ne produkcijski adapter i Common |
| R13/R14 `Layer.IsOn` točan u 3.8.0 | dokazano za uključene slojeve | §9.4; isključen sloj na R14 **neprovjeren** (S7 nije izrađen) |
| Jedinice mm/in/cm/m iz DWG zaglavlja | dokazano na S6 i korpusu | §9.5, §10 |
| Periodični zapis iz ACadSharpa (n točaka, n + 1 čvorova) i poravnanje s = (n − p) mod n | dokazano na S1, S2, S3 (AC1027, stupanj 2–3) | P-A2 §12.11b |
| `TryCreatePeriodic` = neovisna referenca (B1–B8) | dokazano na **fiksturama** (sirovi nizovi iz spikea) | P-B §12.15. Pravi DWG put kroz adapter još nije testiran |
| Standardni CV spline bez zastavica = otvoren | dokazano 90/90 | R3-D7 |
| Paket: identitet (SHA-512 = nuget.org), repozitorijski potpis | dokazano | §10.1, §10.8 |
| Licenca MIT, za net9 bez ovisnosti | dokazano iz cataloga nuget.org | `licenseExpression: MIT`, „Copyright (c) 2026 Albert Domenech". Tekst licence **nije u paketu** (catalog `packageEntries` nema LICENSE); dohvaća se iz izvornog repozitorija, **neprovjereno** |
| Produkcijski adapter (sve vrste entiteta, INSERT kroz Common, elipse, bulge, OCS) | **predloženo, neprovjereno** | dokazuje se testovima R3-C |
| Normala −Z, stari POLYLINE, REGION/3DSOLID, proxy, oštećen DWG koji se tiho pročita | **neprovjereno** | nema uzoraka (§10.3, §9.6) |
| Periodični spline izvan AC1027 ili izvan stupnja 2–3, zatvoren neperiodični, samo fit točke | **neprovjereno ili nepodržano** | R3-D10, R3-D7 |

P-A/P-A2/P-B dokazuju poravnanje i matematiku periodičnog zapisa na tri uzorka. **Ne** dokazuju ispravnost cijelog
produkcijskog adaptera — to je zadatak R3-C testova (§13.5).

### 13.2 Opseg (prijedlog; odluka R3-D11)

Vlasnik je u GO-u za plan naveo „ograničen na već dokazani opseg AC1027". Za periodične splineove to je već R3-D10. Za
**ostale** entitete dokazi postoje šire (C0.2: AC1014–AC1032, ali na spike putu). Dvije dosljedne mogućnosti:

- **(a) strogo:** cijeli DWG uvoz samo za AC1027. Ostale verzije daju `ImportResult.Fail` „DWG verzija ‹v› nije podržana
  (provjereno: AC1027)". Najmanji opseg, ali većina korpusa (AC1014, AC1015, AC1018, AC1021, AC1024, AC1032) se odbija.
- **(b) prema dokazima:** AC1014–AC1032 za entitete pokrivene C0.2 parovima, uz uvjet da se ti parovi **ponovno dokažu
  na produkcijskom putu** (§13.5 T-C2). Periodični splineovi samo AC1027 (R3-D10).

Preporuka je **(b)**, jer gate tada svaku verziju dokazuje produkcijskim kodom. Ako ne odlučiš drugačije, plan se piše za
**(a)**, kako je izrečeno u GO-u, a (b) ostaje zasebna odluka.

Izvan opsega R3-C, za oba izbora:

- router i aplikacija (`.dwg` u biraču, Explorer, `ProjectDxfSource.Format`) — to je R3-D/R3-E;
- registracija u DI aplikacije;
- izmjena DXF puta;
- DWG pisanje.

### 13.3 Arhitektura

```
DWG ──ACadSharp 3.8.0──► AcadSharpCadReader (SAMO kopira) ──► CadDocument ──► CadConversion (Common, nepromijenjena pravila)
                                                                            ▲
DXF ──netDxf──► NetDxfCadReader (+ DxfPeriodicSplineReader) ─────────────────┘   (DXF put se NE mijenja)
```

- **Novi projekt** `src/Inostvor.Import.AcadSharp` (net9.0). Referencira samo `Inostvor.Core`, `Inostvor.Import.Common`
  i `ACadSharp` `[3.8.0]` (točna verzija u `Directory.Packages.props`).
  - `RestorePackagesWithLockFile` **samo** u njemu i u njegovom test projektu (R3-D6); `packages.lock.json` u gitu.
  - Gate dobiva korak `dotnet restore --locked-mode` za ta dva projekta.
  - `Inostvor.App` ga **ne** referencira u R3-C.
- **Razredi:**
  - `AcadSharpCadReader` — preslikavanje i ništa više; isti arhitekturni zahtjevi kao netDxf adapter;
  - `AcadSharpImporter` (`IDxfImporter`) — čitanje, provjera verzije, try/catch → `Fail`;
  - `AcadSharpImportIdentityProvider`;
  - `AcadSharpImportPlugin` (`[".dwg"]`) — postoji, ali **nije registriran** u aplikaciji.
- **Čitanje:**
  - `DwgReader.Read(path, DwgReaderConfiguration { CrcCheck = false, IgnoreProxyGraphics = true })` (R3-A: `CrcCheck` ništa nije mijenjao);
  - svaka iznimka → `Fail` „Greška pri čitanju DWG-a: …", bez djelomičnog rezultata;
  - notifikacije razine `Error`: **odluka R3-D12**. Prijedlog: ≥ 1 → `Fail` (konzervativno; učinak na korpus se mjeri u T-C2).
- **Minimalne izmjene Commonu (R3-D13)** — potrebne jer adapter ne smije računati. DXF izlaz se ne mijenja, dokazuje R0:
  1. `CadArc` i `CadInsert` dobivaju izričitu jedinicu kuta (`CadAngleUnit.Degrees` / `Radians`, obrazac E1). netDxf
     predaje `Degrees` kao i dosad; ACadSharp predaje `Radians`. Pretvorbu radi samo Common.
  2. `CadUnsupported` dobiva neobavezni `Reason`. Bez razloga poruka ostaje **doslovno** ista (DXF). S razlogom:
     „Entitet tipa ‹T› nije podržan (‹razlog›) i preskočen je."
  - Verzija pravila ostaje **5**: nijedan DXF izlaz se ne mijenja, a DWG izlaz dosad nije postojao.

### 13.4 Preslikavanje entiteta (adapter)

| ACadSharp | Neutralni model | Napomena / opseg |
|---|---|---|
| `Line`, `Circle` | `CadLine`, `CadCircle` | — |
| `Arc` | `CadArc` (`Radians`) | — |
| `LwPolyline` | `CadPolyline2D` (bulge) | — |
| `Ellipse` | `CadEllipse` (`ParameterRadians`, E1) | `MajorAxisEndPoint`, `RadiusRatio` kopiraju se; puni i luk |
| `Insert` | `CadInsert` (`Radians`, blok lijeno) | neuniformna skala po B2 (i) u Commonu. **Neprovjereno → `UNSUPPORTED_ENTITY` s razlogom:** `HasDynamicSubclass` (dinamički blok), `IsMultiple` (MINSERT, redovi/stupci), `SpatialFilter` (izrezani blok) |
| `Spline`, `Periodic` + `Closed`, n + 1 čvorova, stupanj ∈ {2, 3}, verzija AC1027 | `CadSpline(PeriodicOnePeriod, Closed, SourceFlag)` | R3-D10. `TryCreatePeriodic` (V2–V8) ostaje generički u Commonu |
| `Spline`, periodičan, ali izvan gornjeg opsega | `CadUnsupported(Reason = "periodični SPLINE izvan provjerenog opsega (stupanj ‹p›, verzija ‹v›)")` | ne stiže do `TryCreatePeriodic` |
| `Spline`, standardni (n + p + 1), bez `Closed`/`Periodic` | `CadSpline(Standard, Open, SourceFlag)` | R3-D7 |
| `Spline`, standardni sa `Closed` bez `Periodic` | `CadUnsupported(Reason = "zatvoren neperiodični SPLINE (neprovjereno)")` | nema uzorka |
| `Spline`, 0 kontrolnih točaka (samo fit) | `CadUnsupported(Reason = "SPLINE samo s fit točkama")` | R3-D7 |
| `Spline`, ostalo proturječno (broj čvorova, težina) | `CadRejected` → `DEGENERATE_ENTITY` | bez nagađanja |
| `Polyline2D/3D`, `Region`, `Solid3D`, `ProxyEntity`, `UnknownEntity`, tekst, kote, šrafure | `CadUnsupported` (s razlogom gdje pomaže) | REGION/3DSOLID iz DWG-a samo upozorenje (§10.3) |
| sloj | `IsOn`, `Flags.Frozen` | bez R13/R14 iznimke (§12.18 / §9.4) |
| jedinice | `Header.InsUnits` → `CadUnits` | — |

**Nikad** se ne koristi netDxf ni ACadSharpov evaluator (`PolygonalVertexes`, `PointOnSpline`) kao zamjena. To se provjerava arhitekturnim testom (članovi koje adapter referencira).

### 13.5 Testovi (A = novi; adapter i uvoz odvojeni)

| Test | Razina | Sadržaj | Kriterij |
|---|---|---|---|
| T-C1 | adapter (`CadDocument`) | svaki redak §13.4 sintetski: ACadSharp entiteti stvoreni u memoriji (`CadDocument` ACadSharpa s postavljenom verzijom zaglavlja) | točan neutralni tip, oblik, zatvorenost, porijeklo i razlog; izvan opsega **nikad** `PeriodicOnePeriod` |
| T-C2 | uvoz | DWG ↔ DXF parovi iz `dwg dopuna` (22 DWG u gitu), po izboru R3-D11 | konture: broj, vrsta, smjer, lukovi, Hausdorff ≤ 0,01 mm, površina i duljina (ADR-047 §6). Prazno ili neuspjelo nije prolaz |
| T-C3 | uvoz | S1, S2, S3 iz DWG-a | isti segmenti kao DXF uvoz (P-C) ≤ 1e-9 · dijagonala; vrhovi na neovisnoj referenci (`periodic-refs.json`) ≤ 1e-9 · dijagonala; šav, tangente, S2 težine prema B4/B5 na **stvarnom** DWG putu |
| T-C4 | adapter | sirovi nizovi iz pravog DWG-a = `periodic-dwg-raw.json` (bez obrade) | bajt-jednako (zaštita od tihe promjene ACadSharpa) |
| T-C5 | uvoz | izvan opsega: stupanj 1, 4, 10; verzija ≠ AC1027 (sintetski); samo fit točke (`S1_Coincident_open.dwg`); zatvoren neperiodični | `UNSUPPORTED_ENTITY` s razlogom; brojač dokazuje da `TryCreatePeriodic` nije pozvan |
| T-C6 | uvoz | oštećene **kopije** u privremenoj mapi (odrezano, invertirani bajtovi) | `Fail` bez entiteta, ili uspjeh s brojem entiteta = izvorniku (tiho oštećenje se bilježi, §9.6) |
| T-C7 | uvoz | SHA-256 svakog izvornog DWG-a prije i poslije svakog testa | jednako |
| T-C8 | identitet | kanonski redak; DWG ≠ DXF; `ComputeInputHash` i otisak dijela različiti za isti izvor | §13.6 |
| T-C9 | arhitektura | AcadSharp adapter bez pravila, `NurbsCurve`, ACadSharp evaluatora i aritmetike nad koordinatama; Common bez ACadSharpa; App bez reference na AcadSharp | refleksija nad referencama (obrazac `ArchitectureTests`) |
| T-C10 | regresija | R0 153/153 bit-identičan; `dxf-characterization.json` bajt-identičan; R2 diferencijalni test; DXF testovi P-B/P-C | bez razlike |

Postojeće reference (`periodic-refs.json`, `periodic-dwg-raw.json`) se **samo čitaju**. Ako ih ACadSharp iz pravog DWG-a ne reproducira bajt-jednako (T-C4) → STOP, bez prepisivanja.

### 13.6 Identitet i cache

- **DWG:** `import=DWG:ACadSharp.a1@r5+3.8.0`
  - `Format = DWG`;
  - `ImporterId = ACadSharp.a1` (revizija adaptera, R3-D8);
  - `RulesVersion = CadConversionRules.Version` (5), uz test para kao kod netDxf-a;
  - `PackageVersion` iz informacijske verzije sklopa ACadSharp.
- **DXF:** `import=DXF:netDxf@r5+3.0.1` **nepromijenjen**.
- Format je dio identiteta, pa DWG i DXF nikad ne dijele ključ (F0 T4). Dokaz: postojeći `DxfIDwg_NikadIstiKanonskiRedak` i T-C8.
- **Pravila povećanja:**
  - promjena preslikavanja u adapteru koja može promijeniti izlaz → `a2`;
  - promjena Commona koja mijenja izlaz → r6 za **oba** formata;
  - nova verzija ACadSharpa → `+x.y.z` (automatski).
- **Cache:** DWG dijelovi u R3-C ne postoje u aplikaciji (nema routera), pa ništa staro ne treba poništiti. Prvi DWG dio u
  R3-D dobiva novi ključ.
- `PipelineVersion` **11** nepromijenjen.

### 13.7 Datoteke (planirano, ništa još nije dodano)

| Područje | Datoteke |
|---|---|
| Paket | `Directory.Packages.props` (`ACadSharp` `[3.8.0]`); `src/Inostvor.Import.AcadSharp/packages.lock.json`; `tests/Inostvor.Import.AcadSharp.Tests/packages.lock.json` |
| Produkcija (novo) | `src/Inostvor.Import.AcadSharp/Inostvor.Import.AcadSharp.csproj`, `AcadSharpCadReader.cs`, `AcadSharpImporter.cs`, `AcadSharpImportIdentityProvider.cs`, `AcadSharpImportPlugin.cs`, `ServiceCollectionExtensions.cs` (`AddInostvorDwgImport`, **nepozvan** iz App-a), `PublicAPI.*.txt` |
| Common (R3-D13) | `CadModel.cs` (`CadAngleUnit`, `CadUnsupported.Reason`), `CadConversion.cs` (pretvorba kuta po jedinici, poruka s razlogom) |
| netDxf (mehanički) | `NetDxfCadReader.cs` (predaje `Degrees`) |
| Testovi | `tests/Inostvor.Import.AcadSharp.Tests/*` (T-C1, T-C4, T-C5, T-C8, T-C9); `tests/Inostvor.Integration.Tests/R3/R3DwgImportTests.cs` (T-C2, T-C3, T-C6, T-C7); `ArchitectureTests` (B: Common bez ACadSharpa) |
| Rješenje | `Inostvor.sln` (dva nova projekta) |
| Dokumenti | ovaj plan, ADR-047, CHANGELOG (samo interno: „DWG adapter, nije u aplikaciji") |
| Licenca | `AboutInfo.Licenses` + tekst licence: **R3-E** (kad se paket stvarno distribuira s aplikacijom); u R3-C samo zapis ovdje |

### 13.8 Rizici i STOP

| Rizik | Mjera | STOP |
|---|---|---|
| ACadSharp na produkcijskom putu daje drukčije podatke nego u spikeu | T-C4 (bajt-jednako fiksturi), T-C2 | bilo koja razlika bez objašnjenja |
| Izmjena Commona (kut, razlog) promijeni DXF | R0 bit-identičan, karakterizacija, R2 diferencijalni | bilo koja R0 ili DXF razlika |
| Tiho oštećen DWG | T-C6; dokumentiran neprovjeren rizik (§9.6) | djelomična geometrija uz `Fail` |
| Restore povuče drugu verziju | lock + `--locked-mode`; SHA-512 = catalog | restore pada ili se hash razlikuje |
| Dinamički blokovi, OCS −Z, stari POLYLINE | nepodržano, uz razlog | bilo koji tihi uvoz |
| Licenca | MIT potvrđen iz cataloga; tekst iz repozitorija prije R3-E | licenca različita od MIT |

**Vrata R3-C:**

- build 0/0;
- `dotnet restore --locked-mode` za dva nova projekta;
- T-C1–T-C10 zeleni;
- R0 153/153 bit-identičan;
- `dxf-characterization.json` bez razlike;
- R2 diferencijalni test;
- puni gate dvaput;
- `git diff --check`.

Bez blagoslova R0.

### 13.9 Odluke za tebe prije GO-a za implementaciju

| # | Pitanje | Prijedlog |
|---|---|---|
| R3-D11 | opseg verzija za neperiodične entitete | (b) AC1014–AC1032, uz ponovni dokaz na produkcijskom putu (T-C2); periodični samo AC1027 |
| R3-D12 | notifikacije `Error` iz ACadSharpa | ≥ 1 → `Fail` |
| R3-D13 | Common: jedinica kuta i `CadUnsupported.Reason`, uz verziju pravila 5 | da (DXF izlaz nepromijenjen, dokaz R0) |
| R3-D14 | licenca u `AboutInfo` i tekst licence | u R3-E, kad se paket distribuira |

## 14. R3-C — implementacija (GO 2026-10-16, odluke R3-D11–R3-D14; gate zelen, čeka pregled)

### 14.1 Što je napravljeno

| Područje | Datoteke |
|---|---|
| Paket | `Directory.Packages.props`: `ACadSharp` `[3.8.0]`; `RestorePackagesWithLockFile` u oba nova projekta |
| Adapter (novo) | `src/Inostvor.Import.AcadSharp/`: `AcadSharpCadReader` (samo preslikavanje), `AcadSharpImporter` (verzija, Error → Fail, iznimka → Fail, vremenski limit), `AcadSharpImportIdentityProvider` (`import=DWG:ACadSharp.a1@r5+3.8.0`), `AcadSharpImportPlugin` (`.dwg`), `AcadSharpImportModule` (interna tvornica) |
| Common (R3-D13) | `CadModel.cs` (`CadAngleUnit`, `CadUnsupported.Reason`), `CadConversion.cs` (`ToRadians`, poruka s razlogom); `Inostvor.Import.Common.csproj` (InternalsVisibleTo za adapter i njegove testove) |
| netDxf | **bez izmjene** (zadana jedinica `Degrees` = dosadašnje ponašanje) |
| Testovi | `tests/Inostvor.Import.AcadSharp.Tests` (T-C1, T-C3, T-C4, T-C5, T-C6, T-C7, T-C8, T-C9, R3-D11, R3-D12); `tests/Inostvor.Integration.Tests/R3/R3DwgImportTests.cs` (T-C2, T-C3b); `tests/Inostvor.Import.Common.Tests/R3cAngleUnitTests.cs` (kutovi, predznaci, granice, INSERT, razlog) |

Aplikacija, DI, router i DXF put nisu dirani. Verzija pravila 5, DXF identitet `r5`, `PipelineVersion` 11.

### 14.2 Odstupanja od §13 (za potvrdu)

1. **Dinamički blok.** §13.4 je predvidio `Insert.HasDynamicSubclass`. U ACadSharpu 3.8.0 to svojstvo **uvijek** vraća
   `true` (IL: `ldc.i4.1; ret`) pa bi odbilo svaki INSERT. Adapter koristi `BlockRecord.IsDynamic` (postoji
   `ACAD_ENHANCEDBLOCK` graf). Test T-C1 dokazuje oboje.
2. **ELLIPSE → nepodržano (prijedlog R3-D15).** Common prima `MajorAxisFull`, `MinorAxisFull`, `RotationDeg`; ACadSharp
   daje vektor velike osi i omjer. Pretvorba je aritmetika koju adapter ne smije raditi, a Common je u R3-D13 nije dobio.
   Do odluke: `UNSUPPORTED_ENTITY` s razlogom „ELLIPSE iz DWG-a još nije podržan, čeka odluku R3-D15". T-C2 to izuzima
   izričito (`ellipse_arc`, `ellipse_full`). Prijedlog R3-D15: `CadEllipse` dobiva izričit oblik zapisa „os + omjer"
   (obrazac E1/R3-D13), pretvorba u Commonu, DXF nepromijenjen.
3. **Normala −Z → nepodržano s razlogom** (§10.3, nema uzorka S4). Kose normale idu u Common i dobivaju
   `UNSUPPORTED_NORMAL` kao u DXF-u.
4. **DI ekstenzija nije dodana.** `AddInostvorDwgImport` bi registrirao drugi `IImportPlugin`, a postojeći
   `AddInostvorImport` uzima *zadnji* registrirani plugin za `IDxfImporter` — DXF bi tiho postao DWG. Registracija ide s
   routerom (R3-D). Zato nema ni `PublicAPI.*.txt` (modul nema javnih tipova).
5. **T-C5 bez brojača u produkciji.** Izvan opsega adapter predaje `CadUnsupported`, a jedini put do
   `TryCreatePeriodic` je `CadSpline` oblika `PeriodicOnePeriod`; testovi to dokazuju tipom zapisa i porukom, bez
   dodavanja brojača u Common.
6. **Nepoznati entiteti se zadržavaju** (`KeepUnknownEntities = true`) da dobiju `UNSUPPORTED_ENTITY` umjesto da tiho
   nestanu.
7. **Raspored testova.** T-C3/T-C6/T-C7 su u testnom projektu adaptera (trebaju Common iznutra); T-C2 i T-C3b u
   integracijskim testovima (trebaju netDxf i gradnju kontura). Integracijski projekt dobiva referencu na adapter.

### 14.3 Poznate razlike DWG ↔ DXF koje NISU greška

- `AttributeDefinition` iz definicija blokova: ACadSharp ih drži među entitetima bloka, netDxf odvojeno → DWG ima
  dodatna `UNSUPPORTED_ENTITY` upozorenja bez geometrije.
- Nepodržani entiteti bez normale u ACadSharpu (tekst, kote) dobivaju +Z; kosa normala tada daje
  `UNSUPPORTED_ENTITY` umjesto `UNSUPPORTED_NORMAL` (oba preskaču entitet).

### 14.4 Odluka za tebe

| # | Pitanje | Prijedlog |
|---|---|---|
| R3-D15 | DWG ELLIPSE | **ODLUČENO (vlasnik, 2026-10-16):** u R3-C ostaje nepodržana — `UNSUPPORTED_ENTITY` s razlogom; bez aproksimacije lukovima ili segmentima, bez tihog nestanka. Podrška tek u zasebnom koraku s vlastitim referencama i testovima (prijedlog: izričit oblik „os + omjer" u `CadEllipse`, pretvorba u Commonu, DXF nepromijenjen) |
| R3-D16 | dinamički blok po `BlockRecord.IsDynamic` umjesto `HasDynamicSubclass` | **ODLUČENO (vlasnik, 2026-10-16):** prihvaćeno. `HasDynamicSubclass` je u 3.8.0 uvijek `true`. Testovi: dinamički blok prepoznat i odbijen s razlogom; kontrola — statički blok nije dinamički i preslikava se kao INSERT. Dinamički blokovi u R3-C ostaju nepodržani |

### 14.5 Gate (2026-10-16)

- `restore --locked-mode` za oba nova projekta: prolaz; lock: ACadSharp `[3.8.0]`, content hash `XXyrcCaL…dQA==` (= §10.8).
- Build Release: 0 upozorenja, 0 grešaka.
- Puni gate dvaput: zelen (AcadSharp.Tests 71/71, Import.Common 189/189, Integration 411/411, ostali nepromijenjeni).
- T-C2: 43/43 (40 parova + DXFPART0 + T-C3b ×3); najveći Hausdorff DWG ↔ DXF 1,8e-12 mm (prag 0,01).
- T-C3: vrh–krivulja ≤ 1,5e-12, krivulja–referenca ≤ 1,4e-12, šav ≤ 2,3e-13, tangente ≤ 2e-10 rad (prag 1e-7).
- T-C6: odrezane kopije → Fail bez entiteta; `N2_mjesovito_2018` (64 B invertirano) → uspjeh, ista geometrija;
  LUBANJA (64 B) → ACadSharp vraća 959 entiteta + 1 Error („Could not read LINE 17811"), uvoz Fail (R3-D12).
- Reference i izvorni DWG/DXF bez razlike (`git diff`); `git diff --check` čist.
- Odstupanje od §13.4 (R3-D16, prihvaćeno): dinamički blok po `BlockRecord.IsDynamic`; kontrolni test za statički blok
  dodan nakon gatea (samo asercije u postojećem testu `Insert_MinsertIIzrezaniIDinamicki_NepodrzaniSRazlogom`).
- R3-D15 (prihvaćeno): DWG ELLIPSE ostaje nepodržana s razlogom; bez zamjenske geometrije.
- Ispravci tijekom gatea (samo testovi, C): CS0104 `Tolerance` (ACadSharp.Entities ↔ Kernel); fiksura dinamičkog bloka
  (konstruktor `Insert` klonira `BlockRecord`, graf se dodaje nakon stvaranja INSERT-a).

## 15. Prije R3-E — licenca (R3-D14) i pregled `Inostvor.sln` (2026-10-16, bez izmjena koda)

### 15.1 R3-D14 — licenca ACadSharpa 3.8.0

| Provjera | Nalaz | Izvor |
|---|---|---|
| Licenca ACadSharpa | **MIT**, puni tekst; „Copyright (c) 2021 Albert Domenech" | `LICENSE` u repozitoriju na TOČNOM commitu paketa `3a1c66b9932f9e2dbfbbf3f03660c97d52e49b02` (iz `nuspec` → `repository commit`) |
| Licenca u paketu | samo izraz `MIT` u `nuspec`; **datoteke LICENSE u paketu nema**; `AssemblyCopyright` = „Copyright (c) 2026 Albert Domenech" | `ACadSharp.nuspec`, metapodaci DLL-a |
| Ugrađeni kod drugih projekata | DLL sadrži i imenske prostore `CSMath` i `CSUtilities` (git submodul `src/CSUtilities`, commit `b1f53ee2c68143173100d031adcdb275f524aea9` na istom commitu ACadSharpa) | `ACadSharp.dll` (TypeDef), GitHub tree API |
| Licenca CSUtilities | **MIT**, „Copyright (c) 2020 Albert Domenech" | `LICENSE` na commitu `b1f53ee` |
| Ovisnosti za net9.0 | nema NuGet ovisnosti (System.Memory / CodePages samo za netstandard/net48) | `nuspec` |
| Druge obavijesti | u paketu, README-u i nizovima DLL-a nema obavijesti trećih strana (GPL, LibreDWG, netDxf i sl.) | pretraga paketa |

**Obveze pri distribuciji (MIT, oba projekta):** uz aplikaciju uključiti obavijest o autorskom pravu i tekst dozvole —
za ACadSharp i za CSUtilities (ugrađen u isti DLL). Nema copyleft obveze, nema ograničenja komercijalne upotrebe,
izmjena ni sublicenciranja; softver je „as is", bez jamstva.

**Prijedlog za R3-E (ne sada):**

- `THIRD-PARTY-NOTICES` (ili ekvivalent u instalaciji) s doslovnim tekstom obje MIT licence; godine prema izvornim
  datotekama (ACadSharp 2021, CSUtilities 2020), uz napomenu verzije 3.8.0 / commit `3a1c66b`.
- `AboutInfo.Licenses`: `ACadSharp 3.8.0 — MIT` i `CSUtilities (ugrađen u ACadSharp) — MIT`.

**Granice provjere (neprovjereno):**

- porijeklo pojedinih izvornih datoteka ACadSharpa nije revidirano datoteku po datoteku (provjereni su LICENSE,
  paket, README i nizovi u DLL-u);
- MIT ne daje izričito patentno pravo; zaštitni znakovi (npr. „DWG", „AutoCAD") nisu predmet licence;
- ovo nije pravni savjet — za komercijalnu distribuciju preporuka je kratka pravna potvrda.

### 15.2 Pregled `Inostvor.sln` (+237 redaka u `c64cd80`)

Stanje u `c64cd80` (418 redaka, 26 projekata; zamijenjeno u `7f38d70`, vidi dolje):

- `SolutionConfigurationPlatforms` imao je 6 konfiguracija: Debug/Release × Any CPU, x64, x86.
- Svaki projekt ima 12 redaka u `ProjectConfigurationPlatforms` (6 × ActiveCfg/Build.0); x64/x86 se za sve biblioteke
  i testove preslikavaju na **Any CPU**; jedino `Inostvor.App` ima `Debug|x64 → Debug|x64` i `Release|x64 → Release|x64`.
- Dva nova projekta pravilno su ugniježđena (`src`, `tests`).

**Riješeno (`7f38d70`).** Diff prema `c64cd80~1` pokazao je da je rješenje prije R3-C imalo SAMO platformu x64
(App x64 → x64, ostali x64 → Any CPU); `dotnet sln add` dodao je Any CPU i x86, pa se App gradio kao Any CPU
(`bin\Release\…\win-x64`). Commit `7f38d70` vratio je `.sln` na stanje `c64cd80~1` + samo 14 dodanih redaka (dva
nova projekta, x64 → Any CPU); izlaz aplikacije opet `bin\x64\Release\…`, gate zelen dvaput. Pravilo za ubuduće:
nove projekte u `.sln` dodavati ručno (ne `dotnet sln add`), uz provjeru diffa „0 uklonjenih redaka".

## 16. R3-E — plan uključivanja DWG uvoza u aplikaciju (GO samo za inventar i plan, 2026-10-16; bez koda)

### 16.1 Inventar — postojeće stanje (provjereno u kodu)

| Područje | Stanje | Mjesto |
|---|---|---|
| Kompozicijski korijen | `AddInostvorImport()` registrira `IImportPlugin` (netDxf), `IDxfImporter` = **zadnji registrirani** `IImportPlugin.CreateImporter()`, `IImportIdentityProvider` = netDxf, `IMarkerDxfExporter` | `src/Inostvor.Import.NetDxf/ServiceCollectionExtensions.cs`; poziv u `App.xaml.cs:75` |
| Inicijalizacija plugina | `foreach (GetServices<IImportPlugin>()) Initialize(host)` | `App.xaml.cs:206` |
| Potrošači `IDxfImporter` (jedna instanca) | `PartGeometryResolver` (geometrija dijela, ADR-010), `MainViewModel.ProcessDxfAsync` (validacija pri uvozu; upozorenja → log/konzola, prvih 20) | `Core/Services/PartGeometryResolver.cs`, `ViewModels/MainViewModel.cs:1480` |
| Potrošači `IImportIdentityProvider` | `PartFingerprintService` (otisak dijela), `ProjectStore` (ključ cachea), `MainViewModel` | `Core/Services`, `Data/Project/ProjectStore.cs` |
| Izvor u projektu | `ProjectDxfSource(Id, FileName, SourcePath, Sha256)` — **nema polja formata**; `FileName` (s ekstenzijom) čuva se kroz radnu kopiju (`DxfWorkingCopyStore.CopyIn`) i arhivu projekta (`dxf/{id}/{FileName}`) | `Core/Model/Project/ProjectDocument.cs`, `Data/Project/*` |
| Birači datoteka | `[".dxf"]` tvrdo u `MainViewModel.OpenDxfAsync` i `JobExplorerProvider` („Dodaj DXF") | `MainViewModel.cs:1315`, `Explorer/ExplorerProviders.cs:25` |
| Podrijetlo geometrije | `GeometryProvenance.Format = "DXF"` tvrdo; `PartItemViewModel.TypeLabel` „DXF" | `JobViewModel.cs:339`, `PartItemViewModel.cs:142` |
| Izvoz oznaka grešaka (ADR-029) | piše DXF iz **kontura** (ne iz izvora) → radi i za DWG dio | `MainViewModel.ExportGapReportAsync` |
| `AboutInfo.Licenses` | 10 zapisa (uključuje i razvojne: xUnit, Shouldly, BenchmarkDotNet); **ne prikazuje se nigdje u UI-ju** | `ViewModels/AboutInfo.cs` |
| Obavijesti trećih strana | **ne postoje** (nijedna `NOTICE`/`THIRD-PARTY` datoteka) | — |
| Distribucija | App: unpackaged, self-contained (`WindowsPackageType=None`, `WindowsAppSDKSelfContained`), x64; **nema publish profila ni instalacijskog postupka** u repozitoriju | `Inostvor.App.csproj` |
| Testovi kompozicije | nema testa DI-ja aplikacije; `IntegrationChain` gradi lanac ručno (`new NetDxfImporter()`) | `tests/Inostvor.Integration.Tests/IntegrationChain.cs` |

**Nalazi bitni za plan:**

1. Registracija drugog `IImportPlugin` danas bi **tiho zamijenila** DXF importer (`GetRequiredService` vraća zadnju registraciju) — razlog zašto R3-C nije dodao DI.
2. Format izvora određuje se samo ekstenzijom `FileName` (pouzdano sačuvana kroz kopije i arhivu). Korpus ima i velika slova (`.DWG`).
3. Obveza MIT obavijesti postoji već danas i za postojeće distribuirane komponente (netDxf, SkiaSharp, CommunityToolkit, Microsoft.Data.Sqlite — MIT; Serilog, Dapper — Apache-2.0; Clipper2 — BSL-1.0), a nije ispunjena. R3-E to otkriva; opseg je odluka R3-D19.
4. Upozorenja uvoza (uključujući `UNSUPPORTED_ENTITY` s razlogom) danas su vidljiva samo u konzoli/logu pri uvozu; `PartGeometryResolver` ih pri reobradi ne prosljeđuje.

### 16.2 Predložena arhitektura (odluke R3-D17, R3-D18)

```
IImportPlugin (netDxf, ".dxf")  ┐                        ┌─► IDxfImporter            (usmjerivač po ekstenziji)
IImportPlugin (ACadSharp,".dwg")├─► ImportRouter (Sdk) ──┤
IImportIdentitySource (oba)     ┘   provjera pri startu  └─► IImportIdentityProvider (usmjerivač po FileName)
```

- **`ImportRouter`** (novi, `Inostvor.Sdk.Import`, javno → `PublicAPI.Unshipped`): gradi se iz SVIH `IImportPlugin`.
  - Ekstenzije se normaliziraju (mala slova, s točkom). **Ista ekstenzija u dva plugina → `InvalidOperationException` pri pokretanju** (fail-fast, nikad „zadnji pobjeđuje").
  - `Import(path)`: ekstenzija → importer; nepoznata ekstenzija → `ImportResult.Fail("Format '<ext>' nije podržan …")`.
  - `SupportedExtensions` (za birače datoteka) — jedan izvor istine umjesto tvrdog `[".dxf"]`.
- **Identitet:** novo neobvezno sučelje `IImportIdentitySource` (Sdk) s `CreateIdentityProvider()`; implementiraju ga oba plugina. Usmjerivač identiteta bira po ekstenziji `ProjectDxfSource.FileName`; plugin bez izvora identiteta → greška pri pokretanju (F0: nikad otisak bez identiteta). `IImportPlugin` se **ne mijenja** (zamrznut RC1).
- **Registracija:**
  - `AddInostvorImport()` (netDxf): i dalje registrira plugin i `IMarkerDxfExporter`; `IDxfImporter`/`IImportIdentityProvider` **prelaze u usmjerivač** (isto ponašanje za `.dxf`, dokaz R0).
  - novo `AddInostvorDwgImport()` (AcadSharp, javno → `PublicAPI`): registrira samo plugin.
  - novo `AddInostvorImportRouting()` (Sdk): registrira usmjerivače kao `IDxfImporter` i `IImportIdentityProvider`. Poziva se jednom u `App.xaml.cs`.
- **Alternativa (odbačena u prijedlogu):** ključne DI registracije (`AddKeyedSingleton(".dwg")`) — skriva pravila u DI-ju, teže za test i ne daje provjeru duplikata.

### 16.3 Aplikacija — izmjene ponašanja (odluka R3-D20)

| Mjesto | Danas | Prijedlog |
|---|---|---|
| Birač u `MainViewModel` i Exploreru | `[".dxf"]` | `ImportRouter.SupportedExtensions` (`.dxf`, `.dwg`) |
| Natpis „Dodaj DXF", status poruke | „DXF" | „Dodaj crtež (DXF/DWG)"; poruke s imenom formata |
| `GeometryProvenance.Format` | `"DXF"` | iz ekstenzije (`DXF`/`DWG`) |
| `PartItemViewModel.TypeLabel` | „DXF" | iz ekstenzije izvora |
| Nazivi tipova u kodu (`ProjectDxfSource`, `IDxfImporter`) | — | **ne mijenjaju se** (zamrznuta javna površina, perzistencija) |

### 16.4 Licence i distribucija (R3-D14 provedba, odluke R3-D19, R3-D22)

- `THIRD-PARTY-NOTICES.txt` (u `src/Inostvor.App`, `Content` s `CopyToOutputDirectory` i `CopyToPublishDirectory`):
  doslovni MIT tekst **ACadSharp** (Copyright (c) 2021 Albert Domenech; verzija 3.8.0, commit `3a1c66b`) i
  **CSUtilities** (Copyright (c) 2020 Albert Domenech; ugrađen u ACadSharp.dll, commit `b1f53ee`).
  Izvor teksta: LICENSE datoteke na tim commitima (§15.1) — preuzete, ne prepisane iz sjećanja.
- `AboutInfo.Licenses`: `new("ACadSharp", "MIT")`, `new("CSUtilities (ugrađen u ACadSharp)", "MIT")`.
- **R3-D19 (opseg):** (a) samo ACadSharp + CSUtilities (minimum R3-E); (b) i sve ostale komponente koje se distribuiraju
  (netDxf, SkiaSharp, CommunityToolkit, Sqlite, Serilog, Dapper, Clipper2, Windows App SDK) — ispravlja postojeći propust.
  Prijedlog: **(a) u R3-E, (b) kao zasebna kratka faza odmah nakon**, da R3-E ostane ograničen.
- **R3-D22 (provjera paketa):** u repozitoriju nema publish postupka. Prijedlog: definirati referentnu naredbu
  `dotnet publish src\Inostvor.App -c Release -r win-x64 -p:Platform=x64 -o artifacts\publish` i provjeru (PowerShell
  u `tools/`, ne u gateu) da izlaz sadrži `Inostvor.exe`, `ACadSharp.dll`, `Inostvor.Import.AcadSharp.dll`,
  `Inostvor.Import.NetDxf.dll`, `netDxf.dll` i `THIRD-PARTY-NOTICES.txt` s oba teksta (SHA-256 bloka teksta = izvor).

### 16.5 Granice podrške (nepromijenjene; R3-D15, R3-D16)

- ELLIPSE (DWG), dinamički blokovi, MINSERT, XCLIP, normala −Z, stari POLYLINE, REGION/3DSOLID/BODY, proxy → `UNSUPPORTED_ENTITY` s razlogom; nikad zamjenska geometrija.
- **Izvješćivanje (odluka R3-D21):** danas se razlog vidi samo u konzoli/logu (prvih 20). Prijedlog: zadržati to i dodati
  sažetak u statusnu poruku uvoza („Učitano: x.dwg — N entiteta preskočeno, detalji u konzoli"), uz test da poruka
  nepodržanog entiteta s razlogom stiže u log. Bez novog UI panela u R3-E.

### 16.6 Testovi (E-T; A = novi)

| Test | Razina | Sadržaj | Kriterij |
|---|---|---|---|
| E-T1 | Sdk | usmjerivač: `.dxf`/`.DXF` → netDxf, `.dwg`/`.DWG` → ACadSharp, nepoznata ekstenzija → `Fail` | točan importer po imenu; `Fail` bez entiteta |
| E-T2 | Sdk | **konkurentska registracija**: dva plugina s `.dxf` (bilo kojim redoslijedom) | iznimka pri izgradnji s imenima oba plugina; nikad tiha zamjena |
| E-T3 | Sdk | redoslijed registracije ne utječe na izbor (DXF prvi / DWG prvi) | isti importer za istu ekstenziju |
| E-T4 | Sdk/Core | usmjerivač identiteta: `.dxf` → `import=DXF:netDxf@r5+3.0.1` (bajt-isti kao danas), `.dwg` → `import=DWG:ACadSharp.a1@r5+3.8.0`; plugin bez identiteta → greška pri startu | kanonski redci; `CacheKey.ComputeInputHash` za DXF izvor **jednak vrijednosti prije R3-E** (fiksni ulaz) |
| E-T5 | kompozicija | DI kao u aplikaciji (bez WinUI): `AddInostvorImport` + `AddInostvorDwgImport` + `AddInostvorImportRouting` | `IDxfImporter` je usmjerivač; 2 plugina inicijalizirana; DXF i DWG dio iz korpusa uvezen ispravnim importerom |
| E-T6 | integracija | **stvarni aplikacijski lanac** (`PartGeometryResolver` → konture → validacija → putanja → G-kod) za DWG iz korpusa (npr. `insert_scale2_rot90.dwg`, `S1_Closed.dwg`, `N2_mjesovito_2018.dwg`) | G-kod nastaje; konture = T-C2 referenca DXF para |
| E-T7 | ViewModels | `JobViewModel.AddDxfParts([".dwg"])` + spremi/otvori projekt (`ProjectStore`) | `FileName`/ekstenzija sačuvani; identitet DWG; cache ključ DWG ≠ DXF istog crteža; reotvaranje daje iste konture |
| E-T8 | ViewModels | uvoz DWG-a s elipsom (`ellipse_full.dwg`) | uspjeh; poruka `UNSUPPORTED_ENTITY` s razlogom R3-D15 u logu; status javlja preskočene entitete; 0 zamjenske geometrije |
| E-T9 | regresija | R0 153/153 **kroz usmjerivač** (`IntegrationChain.ImportFile` → router) + karakterizacija + R2/P-C | bit-identično; reference bez promjene |
| E-T10 | arhitektura | App referencira AcadSharp samo kroz `AddInostvorDwgImport`; Common bez ACadSharpa; usmjerivač bez geometrijske logike | refleksija nad referencama |
| E-T11 | licence | `AboutInfo.Licenses` sadrži oba zapisa; `THIRD-PARTY-NOTICES.txt` u izlazu builda App-a sadrži oba MIT teksta | test nad izlaznom mapom + publish provjera (R3-D22) |

Prilagodba postojećih testova (B, namjerno): `TC9_AplikacijaIDrugiProjekti_BezReferenceNaDwgAdapter` mijenja se u „samo App
(kompozicijski korijen) smije referencirati adapter"; obrazloženje u commitu.

### 16.7 Koraci implementacije (nakon GO-a; svaki s gateom)

1. **E1 — usmjerivač i identitet (Sdk + adapteri), bez App-a:** `ImportRouter`, `IImportIdentitySource`, `AddInostvorImportRouting`, `AddInostvorDwgImport`; E-T1…E-T5, E-T9, E-T10. DXF izlaz bit-identičan.
2. **E2 — aplikacija:** `App.xaml.cs` (registracije), birači, natpisi, `GeometryProvenance.Format`, `TypeLabel`, status sažetak; E-T6…E-T8; ručni smoke (uvoz DWG-a, spremi/otvori).
3. **E3 — licence i paket:** `THIRD-PARTY-NOTICES.txt`, `AboutInfo`, publish provjera; E-T11; puni gate dvaput, `git diff --check`.
4. Dokumentacija: ovaj plan (§16 → stanje), CHANGELOG (korisnička promjena: „uvoz DWG-a (R14–2018), s ograničenjima"), ADR-047 dopuna.

### 16.8 Rizici i STOP

| Rizik | Mjera | STOP |
|---|---|---|
| DXF tiho promijenjen usmjeravanjem | R0 kroz router, karakterizacija, E-T4 hash | bilo koja razlika |
| Dvostruka registracija ekstenzije | E-T2 fail-fast | tihi izbor |
| Cache stari ↔ novi | identitet DXF nepromijenjen; DWG nov ključ | promjena DXF ključa |
| Platforma App-a | provjera izlaza `bin\x64\Release` u gate naredbama | drugi izlaz |
| Distribucija bez obavijesti | E-T11 + publish provjera | nedostaje tekst licence |
| Licenca drugih komponenti | R3-D19 | — (odluka, ne STOP) |

### 16.9 Odluke za tebe prije GO-a za implementaciju

| # | Pitanje | Prijedlog |
|---|---|---|
| R3-D17 | mjesto i oblik usmjerivača | `ImportRouter` u `Inostvor.Sdk.Import`, fail-fast na dupliku, izbor po ekstenziji |
| R3-D18 | identitet po formatu | novo `IImportIdentitySource` (Sdk), izbor po ekstenziji `FileName`; bez polja formata u `ProjectDxfSource` |
| R3-D19 | opseg obavijesti | (a) ACadSharp + CSUtilities u R3-E; (b) ostale komponente zasebno odmah nakon |
| R3-D20 | korisnički natpisi i podrijetlo | kako u §16.3; nazivi tipova u kodu ostaju |
| R3-D21 | izvješćivanje o nepodržanom | log/konzola + sažetak u statusu, bez novog panela |
| R3-D22 | provjera distribucije | referentna `dotnet publish` naredba + skripta provjere u `tools/` (izvan gatea) |

### 16.10 Odluke vlasnika (2026-10-16) i obvezni kriteriji — GO za R3-E (E1 → E2 → E3, svaki sa svojim gateom)

| # | Odluka | Uvjet |
|---|---|---|
| R3-D17 | GO — `ImportRouter` u `Inostvor.Sdk` | duplikat ekstenzije → jasna greška pri pokretanju; nikad izbor po redoslijedu registracije |
| R3-D18 | GO — `IImportIdentitySource`, izbor po ekstenziji (i `.DXF`/`.DWG`) | identitet DXF-a i njegov cache ključ bajt-isti |
| R3-D19 | GO uz ograničenje — u R3-E puni MIT tekstovi ACadSharp + CSUtilities i dva zapisa u `AboutInfo.Licenses` | ostale komponente: **zasebna, obvezna faza prije javne distribucije** |
| R3-D20 | GO — „Dodaj crtež (DXF/DWG)", format iz ekstenzije | nazive tipova u kodu ne mijenjati bez potrebe |
| R3-D21 | GO uz preciziranje — log/konzola + sažetak u statusu, bez panela | sažetak broji **sve** nepodržane entitete (ne samo prvih 20) i razlog se čuva i **pri ponovnoj obradi** |
| R3-D22 | GO — referentni `dotnet publish` + skripta u `tools/`, izvan gatea | skripta provjerava **stvarne izlazne datoteke** (komponente i licencne obavijesti) |

**Obvezni kriteriji prihvaćanja:**

1. **DXF regresija:** netDxf je odabran za `.dxf` neovisno o redoslijedu registracije; R0, karakterizacija, identitet i cache ključ DXF-a nepromijenjeni.
2. **DWG end-to-end:** DWG → stvarni aplikacijski lanac → normalan `Part`, tehnologija, G-kod; spremanje i ponovno otvaranje projekta (`.ino`).
3. **Nepodržano:** ELLIPSE (R3-D15), dinamički blokovi, REGION, 3DSOLID — nepodržani s konkretnim razlogom; nema tihog izostavljanja.
4. **Distribucija:** dva zapisa licenci nisu dokaz pokrivenosti svih ovisnosti; R3-E smije zatvoriti svoj gate, ali **javna distribucija čeka** cjelokupan popis licenci i obavijesti (R3-D19 b).
5. **Platforma:** `.sln` ostaje samo x64 (`7f38d70`); novi projekti ručno, diff bez uklonjenih redaka.
6. **Dokumentacija:** ispravak §15.2 i ovaj §16 ulaze u prvi smisleni commit R3-E (E1).

### 16.11 E1 — provedba (usmjerivač i identitet, bez izmjena aplikacije)

- `Inostvor.Sdk`: `IImportIdentitySource`, `ImportRouter` (`IDxfImporter` + `IImportIdentityProvider`),
  `ImportRoutingServiceCollectionExtensions.AddInostvorImportRouting()` (idempotentno, `TryAdd`); referenca na
  `Microsoft.Extensions.DependencyInjection.Abstractions` (već u CPM-u).
- netDxf: plugin implementira `IImportIdentitySource`; `AddInostvorImport()` registrira plugin (`TryAddEnumerable`),
  izvoznik oznaka i **usmjerivač** (umjesto izravnog `IDxfImporter`/`IImportIdentityProvider`). Aplikacija se ne mijenja:
  s jednim pluginom usmjerivač za `.dxf` daje isti importer i isti identitet.
- AcadSharp: plugin implementira `IImportIdentitySource`; javni `AddInostvorDwgImport()` (+ `PublicAPI.*.txt`); u E1
  **nije pozvan** iz aplikacije.
- Testovi (Integration, `R3/R3eRouterTests.cs`): E-T1…E-T5, E-T9 (svih R0 datoteka kroz usmjerivač = izravni netDxf,
  L1/L2 bajt-isto), E-T10 (Sdk bez geometrije i adaptera). `R0Canonical.Compute` dobiva neobvezni importer (C).
- Lock datoteke AcadSharp projekata mijenjaju se zbog nove tranzitivne ovisnosti (DI.Abstractions preko Sdk-a); ACadSharp
  zapis mora ostati isti.

### 16.12 E1 — gate (2026-10-16)

- Restore + `--locked-mode` za oba AcadSharp projekta: prolaz; ACadSharp u lock datoteci nepromijenjen (`[3.8.0]`,
  content hash `XXyrcCaL…dQA==`); lock datoteke dobile su tranzitivnu DI.Abstractions (očekivano).
- Build Release: 0 upozorenja, 0 grešaka; izlaz aplikacije `bin\x64\Release\…` (x64 sačuvan); `Inostvor.sln` bez izmjene.
- `R3eRouterTests` (E-T1…E-T5, E-T9, E-T10): 29/29; R0 filter 171/171 (uključuje E-T9: svih 153 R0 crteža kroz
  usmjerivač bajt-isto kao izravni netDxf).
- Puni gate dvaput zelen (Integration 440/440, AcadSharp 71/71, Common 189/189, ostali nepromijenjeni).
- Reference, ByVendor i R0 golden bez razlike; `git diff --check` čist.

### 16.13 E2 — provedba (aplikacija, DI, UI, end-to-end; čeka gate)

- **DI:** `Inostvor.App` referencira `Inostvor.Import.AcadSharp`; `App.xaml.cs` zove `AddInostvorDwgImport()` uz
  `AddInostvorImport()`. `IDxfImporter` i `IImportIdentityProvider` aplikacije su `ImportRouter` (oba plugina).
  `Inostvor.sln` se ne mijenja.
- **Usmjerivač (Sdk):** dodatni konstruktor s `ILogger`; nakon SVAKOG uvoza (prvog i ponovne obrade) log dobiva sažetak
  „Uvoz ‹datoteka›: preskočeno entiteta: N" i po grupi „N× [KOD] razlog". `ImportWarningSummary` (javno) broji SVA
  preskočena upozorenja (`UNSUPPORTED_ENTITY`, `UNSUPPORTED_NORMAL`, `DEGENERATE_ENTITY`, `REGION_UNSUPPORTED`) i javlja
  dosegnutu granicu upozorenja.
- **UI:** Explorer „Dodaj crtež (DXF/DWG)", alatna traka „Otvori crtež (DXF/DWG)"; birači dobivaju ekstenzije iz
  usmjerivača; `GeometryProvenance.Format` i `TypeLabel` po ekstenziji; status uvoza „Učitano: x — preskočeno
  entiteta: N (nepodržano ili neispravno, razlozi u konzoli)". Bez novog panela.
- **Testovi:** `Integration/R3/R3eAppPipelineTests` (E-T6 DWG → PartProcessor → tehnologija → G-kod = DXF par; E-T7 `.ino`
  spremi/otvori s DWG izvorom kroz pravi `ProjectStore`, izvornik netaknut; E-T8 elipsa: razlog u logu pri prvom uvozu i
  pri svakoj ponovnoj obradi, sažetak > 20); `ViewModels.Tests` (natpis, ekstenzije birača s usmjerivačem i bez njega,
  format DWG, statusna poruka); `AcadSharp.Tests` (REGION/3DSOLID s razlogom; TC9 → samo App smije referencirati adapter).
- **Namjerne izmjene postojećih testova (B):** naslov komande „Dodaj DXF" → „Dodaj crtež (DXF/DWG)" u dva Explorer
  testa; TC9 dopušta referencu samo iz kompozicijskog korijena.
- `Integration.Tests` dobiva referencu na `Inostvor.Data` (E-T7); `IntegrationChain.RunFull` dobiva neobvezni importer (C).

### 16.14 E2 — gate i ručna provjera (2026-10-17); nalaz 2b i popravak R3-E2b

**E2 gate (`0559675`):** build 0/0, x64 izlaz; R3-E testovi 35/35; R0 + T-C2 214/214; puni gate dvaput zelen
(Integration 446, ViewModels 1023, AcadSharp 72, Common 189); reference, `.sln` i lock datoteke nepromijenjeni.

**Ručna provjera u aplikaciji (vlasnik):**

| Točka | Rezultat |
|---|---|
| `insert_scale2_rot90.dwg` | PROLAZ — 20 × 40 mm, isto kao DXF par; oznaka DWG |
| `ellipse_full.dwg` kroz alatnu traku | PROLAZ — status „preskočeno entiteta: 1 (…)", razlog R3-D15 u konzoli, ponovljen pri ponovnoj obradi; bez zamjenske geometrije |
| `ellipse_full.dwg` kroz Explorer „Dodaj crtež" | **NALAZ 2b** — razlog samo u konzoli, status nepromijenjen (odstupanje od R3-D21) |
| spremi `.ino` → zatvori → otvori | PROLAZ; izvorni DWG-ovi netaknuti (SHA, `git status`) |

**R3-E2b (GO vlasnika, uski popravak):**

- Explorer „Dodaj crtež" uvozi odabrane crteže prije dodavanja (kao alatna traka) i javlja rezultat kroz
  `IImportStatusSink` (interno; implementira ga `MainViewModel`) → ista statusna poruka; za više crteža zbroj
  preskočenih svih crteža i broj neuspjelih.
- Log „DXF učitan" → „Crtež učitan".
- Testovi (`ViewModels.Tests`): Explorer uvoz s nepodržanim entitetom javlja sažetak s razlogom; `MainViewModel` kao
  primatelj postavlja status (jedan i više crteža, neuspjeh).
- Bez novog panela, bez licenci, bez izmjene `Inostvor.sln` i lock datoteka.

### 16.15 E3 — licence i distribucija (GO 2026-10-17; prethodno: E2b `45ffe77`)

**E2b zatvoren:** `45ffe77` — Explorer „Dodaj crtež" javlja isti statusni sažetak kao alatna traka; log „Crtež
učitan"; gate dvaput zelen; ručno potvrđeno u aplikaciji (Explorer uvoz `ellipse_full.dwg` → status „preskočeno
entiteta: 1 (…)", bez retka „Crtež učitan"). Ručna provjera E2 zatvorena (točke 1, 2a, 2b, 3).

**E3 provedba:**

- `src/Inostvor.App/THIRD-PARTY-NOTICES.txt`: doslovni MIT tekstovi s obavijestima o autorskom pravu —
  ACadSharp („Copyright (c) 2021 Albert Domenech", LICENSE na `3a1c66b`) i CSUtilities („Copyright (c) 2020 Albert
  Domenech", LICENSE na `b1f53ee`), svaki između redaka `===== BEGIN/END LICENSE: ‹ime› =====`.
  `Inostvor.App.csproj`: `None Update` s `CopyToOutputDirectory` i `CopyToPublishDirectory` (`PreserveNewest`).
- `AboutInfo.Licenses`: `ACadSharp — MIT`, `CSUtilities (ugrađen u ACadSharp) — MIT`.
- Test `ViewModels.Tests/R3eLicenseNoticesTests`: zapisi u `AboutInfo`; SHA-256 STABILNIH blokova (CRLF → LF, bez
  rubnih praznina) — `ACadSharp` `E0F8D7CE…22F2`, `CSUtilities` `E6A25B6D…D8E2`; isti SHA i uz CRLF; svaki zapis ↔ blok;
  postavke kopiranja u projektu.
- `tools/publish-check.ps1` (izvan gatea): build aplikacije (izlaz iz MSBuild `TargetDir`, mora biti `bin\x64\…`),
  referentni `dotnet publish -c Release -r win-x64 -p:Platform=x64 --self-contained true -o artifacts\publish-check\publish`;
  u OBJE mape provjera stvarnih datoteka (`Inostvor.App.exe`, `Inostvor.App.dll`, `ACadSharp.dll`,
  `Inostvor.Import.AcadSharp.dll`, `Inostvor.Import.NetDxf.dll`, `netDxf.dll`, `THIRD-PARTY-NOTICES.txt`) i SHA
  blokova licenci; `git status` izvora prije = poslije; izlaz 0/1 s popisom neuspjeha. Build i publish rade restore u
  zaključanom načinu (`-p:RestoreLockedMode=true`) — lock se nikad ne prepisuje tiho.
- `src/Inostvor.Import.AcadSharp/packages.lock.json`: odobrena dopuna (opcija A) — prazan target `net9.0/win-x64`
  koji traži RID restore publisha aplikacije (prvi publish-check ga je otkrio kao promjenu izvora). Paketi, verzije
  i `contentHash` (ACadSharp 3.8.0) nepromijenjeni; gate to provjerava tekstualno i kroz JSON. Jer projekt sam nije
  deklarirao RID, zaključani restore rješenja padao je s NU1004 (lock: win-x64, projekt: prazno); zato
  `Inostvor.Import.AcadSharp.csproj` deklarira `<RuntimeIdentifiers>win-x64</RuntimeIdentifiers>` (samo restore;
  izlazna putanja i DLL nepromijenjeni).

**Javna distribucija: NO-GO.** R3-D19 b (obavijesti za sve ostale distribuirane komponente: netDxf, SkiaSharp,
CommunityToolkit.Mvvm, Microsoft.Data.Sqlite, Serilog, Dapper, Clipper2, Windows App SDK, .NET runtime …) je
**obvezan preduvjet** javne distribucije. `AboutInfo.Licenses` i dalje navodi i razvojne komponente (xUnit, Shouldly,
BenchmarkDotNet) koje se ne distribuiraju — pregled u istoj fazi.

### 16.16 R3-D19 b — obavijesti za sve distribuirane komponente (GO 2026-10-17; prethodno: E3 `dafa811`)

**Odluke vlasnika:** a) kazalo u `THIRD-PARTY-NOTICES.txt` + mapa `licenses\` s izvornim datotekama — DA;
b) izvori: datoteka iz točno distribuiranog paketa, inače upstream repozitorij na commitu iz `.nuspec` (tag kad
commita nema) — DA, uz STOP ako tekst nije pouzdano utvrđen; c) EULA i pravna provjera kao zasebni **R3-D19 c** — DA.

**Inventar** (`artifacts/r3d19b/inventory.ps1`, `fetch-upstream.ps1`): 50 paketa iz `Inostvor.App.deps.json`
publish izlaza; 49 ima datoteke u izlazu, metapaket `Microsoft.Data.Sqlite` 9.0.0 nema (pokriva ga
`Microsoft.Data.Sqlite.Core`). `Microsoft.Web.WebView2.Core.Projection` dolazi iz paketa WebView2 (SHA publish
datoteke = `lib_manual/net8.0-windows10.0.17763.0`). `Microsoft.Windows.SDK.NET.dll` i `WinRT.Runtime.dll` bajtno
su jednaki `lib/net8.0` paketa `Microsoft.Windows.SDK.NET.Ref` 10.0.19041.57 i navedeni su kao Distributable Code
u REDIST.TXT (learn.microsoft.com/en-us/legal/windows-sdk/redist, UPDATED 10/21/2024); licenca je `licenseUrl` iz
nuspeca (`aka.ms/WinSDKLicenseURL` → `sdk_license.rtf`, preuzeto 2026-10-17, NIJE verzionirana — pitanje za D19 c).
Commit `7e1ba99` iz ProductVersion `Microsoft.Windows.SDK.NET.dll` ne postoji u CsWinRT; `WinRT.Runtime.dll` 2.2.0
(`8649ee3`) ima dodatno CsWinRT MIT kao obavijest o podrijetlu. Dapper `License.txt` samo upućuje na Apache 2.0 —
priložen je kanonski tekst (`licenses/Apache-2.0/LICENSE-2.0.txt`, SHA `CFC7749B…`, provjeren prema apache.org).

**Provedba:**

- `src/Inostvor.App/licenses/**` (23 datoteke): bajtne kopije, `.gitattributes` `-text -whitespace` (git ne mijenja
  završetke redaka; izvorni tekst nije whitespace greška). `Inostvor.App.csproj`: `None Update="licenses\**\*"`
  kopira u build i publish.
- `THIRD-PARTY-NOTICES.txt`: blok `BEGIN/END INDEX`, 20 zapisa (`Version`, `Packages` ili `EmbeddedIn`, `License`,
  `Files`, `Source`); E3 blokovi ACadSharp/CSUtilities nepromijenjeni (`Files: inline`).
- `AboutInfo.Licenses`: točno 20 zapisa kazala (isti naziv i licenca); uklonjeni xUnit, Shouldly, BenchmarkDotNet.
- Test `ViewModels.Tests/R3d19bLicenseFilesTests`: obvezna polja; 49 paketa jedinstveno; `EmbeddedIn` → paket iz
  kazala; AboutInfo = kazalo; datoteke kazala = očekivane = stvarne; SHA-256 SIROVIH bajtova (bez normalizacije);
  inline zapisi imaju blokove; csproj i `.gitattributes`.
- `tools/publish-check.ps1` (build i publish): datoteke kazala bajtno jednake izvoru, bez viška u `licenses`;
  paket je distribuiran samo ako mu datoteka stvarno postoji u izlazu; svaki distribuirani paket u kazalu i obrnuto
  (obrnuti smjer strogo samo za publish — framework-dependent build nema .NET runtime, to je INFO); SVAKA datoteka
  izlaza pripada aplikaciji ili paketu (deps.json, ime datoteke u mapi paketa ili unutar njegova `.msix` — samostalni
  Windows App SDK). Prvi prolaz: build 374, publish 544 datoteke, sve pripisane; publish 49/49 paketa.

**Javna distribucija: i dalje NO-GO** do **R3-D19 c**: uvjeti Windows App SDK-a (3.b) i Windows SDK-a (Distribution
Requirements) traže uvjete za krajnje korisnike koji štite Microsoft, obeštećenje i (SDK) valjanu obavijest o autorskom
pravu u programu; neverzionirani `sdk_license.rtf`. Zeleni tehnički testovi to ne rješavaju.

### 16.17 R3-D15 — DWG elipse (GO 2026-10-17; prethodno: R3-D19 b `09ad7fd`)

**Odluke vlasnika:** D15-a pretvorba samo u Common-u (adapter predaje izvorni zapis); D15-b neispravni zapisi →
`DEGENERATE_ENTITY` bez korekcije i geometrije, postojeći razlozi za normale; D15-c jednaki parametri koji nisu
kanonska puna elipsa (|kraj − početak| = 2π) → `DEGENERATE_ENTITY` (DXF ponašanje se ne mijenja); D15-d parametar
raste, kraj < početak = luk preko nule, INSERT čuva geometriju i smjer; **D15-e A** — uzorkovanje Common v5 se NE
mijenja, popravak je zasebna faza; D15-f identitet `DWG:ACadSharp.a2@r5+3.8.0`, DXF `DXF:netDxf@r5+3.0.1`
nepromijenjen; D15-g dodatni parovi (DWG 2000/2013/2018 prema DXF-u 2018): `ellipse_rot37_wrap` (os 37°, omjer 0,5,
parametri 4,993 → 7,573 — luk preko nule), `ellipse_in_block` (luk 0 → π u bloku; INSERT na (0,0); rotacija 30° na (100,0); zrcaljen Y = −1 na (0,0) — s
izvornim lukom čini zatvorenu elipsu od dva luka; mjerilo 2 na (0,−80)), `ellipse_ratio1` (puna elipsa, poluosi 25,
os 180°). Prva verzija `ellipse_in_block` imala je zrcaljenje X = −1 na istom mjestu: gornja polovica je simetrična oko
osi Y, pa je kopija prelazila isti put unatrag i tvorila konturu površine ≈ 0 (predznak slučajan) — ispravljen crtež,
ne test. E-T8: `polyline3D` (3DPOLY, DWG 2000/2013/2018 + DXF 2018) — DWG primjer nepodržanog entiteta s razlogom.

**Provedba:**

- `Inostvor.Import.Common/CadEllipseAxisForm.cs`: zapis (središte, vektor velike osi, omjer, parametri u radijanima)
  → `CadEllipse` (pune osi 2|v| i 2|v|·omjer, kut atan2, `ParameterRadians`) ili `CadRejected` s razlogom: vrijednost
  nije konačan broj; velika os nije u ravnini elipse (uz normalu ±Z); velika os duljine nula; omjer izvan (0, 1];
  mala os duljine nula; jednaki parametri, a zapis nije kanonska puna elipsa. Kosa normala → `UNSUPPORTED_NORMAL`
  (postojeća OCS provjera). `CadConversionRules.Version` ostaje 5 (postojeći putovi nepromijenjeni).
- `AcadSharpCadReader`: `Ellipse` → `CadEllipseAxisForm.Create(Center, MajorAxisEndPoint, RadiusRatio,
  StartParameter, EndParameter)`; normala −Z i dalje nepodržana (§10.3). Izvedene vrijednosti ACadSharpa
  (`MajorAxis`, `MinorAxis`, `Rotation`, `IsFullEllipse`, `MinorAxisEndPoint`, …) zabranjene arhitekturnim testom.
- `ImporterId` `ACadSharp.a2` — otisak svakog DWG dijela mijenja se jednom (ponovna obrada pri otvaranju).

**Testovi:** A — `Common.Tests/R3d15EllipseAxisFormTests` (pretvorba za kutove 0/37/90/180/270/323°, luk preko nule,
kanonska puna elipsa, gotovo puna, omjer 1, 11 neispravnih zapisa → `DEGENERATE_ENTITY` uz netaknute ostale
entitete, kosa normala, INSERT s mjerilom/rotacijom/zrcaljenjem: točke na transformiranoj elipsi i smjer);
`AcadSharp.Tests` (izvorni zapis = izravni poziv Common-a, omjer > 1, normala −Z, elipsa u bloku pod INSERT-om);
E-T6 za `ellipse_full`, `ellipse_arc`, `LUBANJA_sub` (DWG → G-kod = DXF). B (namjerno) — T-C2 bez izuzetka za
elipsu (+ parovi iz D15-g), test identiteta `a2`, E-T8 s primjerom starog 3D POLYLINE-a (`polyline3D_2018.dwg`) umjesto
`ellipse_full.dwg` (prije pokušan `DXFPART0.DWG` — DWG nema stari POLYLINE), D11 broj DWG-ova 40 → 52.

**Neriješeno ograničenje (NIJE zadovoljena tolerancija).** D15 potvrđuje KOMPATIBILNOST DWG-a s postojećim DXF
uvozom, ne apsolutnu točnost. Postojeće uzorkovanje (Common v5, i za DXF od R0) bira korak parametra iz polumjera
zakrivljenosti b²/a kao da je kut, pa je na krajevima velike osi stvarni kut veći za a/b; odstupanje tetive od
analitičke elipse raste približno s (a/b)² · 0,01 mm. Izmjereno (isti algoritam, Python, 64 uzorka po tetivi):

| crtež / elipsa | a × b (mm) | tetiva | najveće odstupanje (mm) |
|---|---|---|---|
| `ellipse_full` | 30 × 15 | 61 | 0,040 |
| `ellipse_arc` (t 0 → π) | 40 × 16 | 29 | 0,058 |
| `LUBANJA_sub` puna 2580 / 2583 | 50 × 24,4 / 47,4 × 21,8 | 77 / 71 | 0,042 / 0,046 |
| `LUBANJA_sub` puna 2650 / 2651 | 63,1 × 30,8 / 59,8 × 27,5 | 87 / 79 | 0,041 / 0,047 |
| `LUBANJA_sub` luk 41A3 / 41B8 | 42 × 20,5 / 39,8 × 18,3 | 16 / 15 | 0,037 / 0,040 |
| sintetički | 100 × 10 / 500 × 100 | 23 / 100 | 0,93 / 0,24 |

**Zasebna faza (nije odobrena):** Common v6 — adaptivna podjela parametarskog intervala s provjerom geometrijske
pogreške, s dokazom jamstva ≤ 0,01 mm; mijenja DXF i DWG izlaz za crteže s elipsama (oba identiteta, R0 uz dokaze).

**Javna distribucija: i dalje NO-GO** do R3-D19 c.

### 16.18 Common v6 — ugovor implementacije certifikatora (odluka vlasnika 2026-10-17; samo zapis, implementacija NO-GO)

Odnosi se na certifikator iz plana Common v6 (kriteriji E i P, provjere P1–P4) i prototip
`artifacts/c6/certifier_prototype.py` (`accept_P`). Prototip nije dio repozitorija ni runtimea.

**Pravilo 1 — točno svođenje i provjera kandidata s.**

1. Kandidat s točno se ograničava na interval komada [L, R].
2. Dobivena vrijednost zatim se točno provjerava prema P1. Samo ograničavanje nije dokaz pripadnosti; pripadnost
   dokazuje isključivo točna provjera P1.
3. Ako provjera ne prođe, interval se ne prihvaća; slijedi dijeljenje, a ako se ni tada ne može dokazati — `NEDOKAZANO`.

**Pravilo 2 — zajednička karta za oba kraja intervala.**

1. *Uvjet prihvaćanja:* oba kraja moraju točno proći P1 za isti komad iste karte.
2. *Heuristika izbora:* preporučuje se karta s najmanjom najvećom udaljenošću krajeva (min-max), tj. karta koja
   minimizira najveću od udaljenosti njezinih dvaju krajeva. Izbor je heuristika; nije potrebno dokazivati da je
   min-max optimalan ni da je karta jednoznačna.
3. *Neuspjeh provjere:* ako nijedna isprobana karta ne zadovolji točan uvjet iz točke 1, interval se ne prihvaća;
   slijedi dijeljenje, a konačno `NEDOKAZANO` ako se uvjeti ne mogu dokazati.
4. *Sigurnost:* ne ovisi o optimalnosti min-max izbora ni o jednoznačnosti karte; proizlazi iz leme V, pokrivanja K2
   i točnih provjera kriterija E/P.

**Status dokaza i gate.**

- Python prototip: prihvaćeni rezultati (`artifacts/c6/run2.log`: §4.3, §4.4, §4.5 — sve prošlo) provjera su
  ponašanja prototipa, ne dokaz matematičke ispravnosti.
- Buduća C# implementacija mora dati iste ishode kao prototip na istim regresijskim ulazima
  (`regression_set_v6b.jsonl`, 16 slučajeva), uključujući namjerno grube polilinije i slučajeve `NEDOKAZANO`;
  mjere se vrijeme i memorija.
- Obvezni regresijski skup: `artifacts/c6/regression_set_v6b.jsonl`, SHA-256
  `daaf06e71a5e489e37dfe5683dcc9a2c745412d641115fed8854e5a88f3f1ce9`; 16 zapisa = 8 slučajeva iz §4.5 × {v6 →
  `PROSLO`, grubo → `NEDOKAZANO`}, jedinstveni po (naziv, vrsta), ishod prototipa = očekivani ishod u svih 16.
  Izmjerena pogreška (donja granica): v6 0,0016–0,00994 mm; grubo 0,0105–0,0127 mm. Skup
  `regression_set_v6.jsonl` (prethodno, neispravno mjerenje) nije obvezan i ne koristi se. Skup je u `artifacts/`
  (ne commita se); premještanje u testne podatke repozitorija zasebna je odluka uz GO za implementaciju.
- Dokaz sigurnosti temelji se na lemama i točnim provjerama, ne na prolasku testova.

**Status:** Common v6 NO-GO za implementaciju; R3-D19 c i javna distribucija na čekanju. Ovaj zapis ne mijenja kod,
testove, reference ni verzije.

### 16.19 Common v5.1 — ograničeno odstupanje tessellacije (PLAN; GO 2026-10-18 samo za dokumentaciju)

**Opseg odobrenja:** vlasnik je dao GO samo za upis i razradu ovog plana. Nisu odobreni kod, testne izmjene, promjena
verzija ili identiteta u implementaciji ni commit. **Provedba je BLOKIRANA** dok se ne razriješe B1–B3 (§16.19.8).
Popravak elipse ne smije dobiti oznaku „riješeno“ dok isti problem postoji u drugoj putanji pretvorbe.

**Naziv:** „Common v5.1“ je radni naziv ovog popravka. Certifikator iz §16.18 odsad se zove **certifikator C6**, da se
ne miješa s `CadConversionRules.Version = 6`. Ograda iz ovog plana ne zatvara obveze certifikatora C6; to su dva
različita pristupa.

#### 16.19.1 Cilj i tolerancija

- Hausdorffova udaljenost između izvorne krivulje (u **svjetskim** koordinatama, nakon INSERT matrice) i polilinije
  mora biti ≤ `TessellationTolerance` (danas 0,01 mm).
- Ciljna ograda segmentacije: ε = `TessellationTolerance` / 2 (0,005 mm). Ostatak rezerve pokriva pogreške binary64
  (§16.19.5).
- Uzrok današnjeg odstupanja (§16.17): `SampleEllipse` (`CadConversion.cs`, retci 601–603) računa korak **polarnog
  kuta** za kružnicu polumjera b²/a, a koristi ga kao korak **parametra t**; na krajevima velike osi stvarni kut je
  veći za faktor a/b, pa odstupanje raste približno s (a/b)².

#### 16.19.2 Ograda (dokaz)

Neka je r(t) = c + M·(a·cos t, b·sin t), gdje je M linearni dio ukupne matrice (rotacija elipse i INSERT, uključujući
neuniformno mjerilo i zrcaljenje), a σ_M = ‖M‖₂ njegova najveća singularna vrijednost. Neka je [t₀, t₁] jedan korak,
Δt = t₁ − t₀ i L(t) = r(t₀) + λ(t)·(r(t₁) − r(t₀)), uz λ(t) = (t − t₀)/Δt ∈ [0, 1].

1. L(t) je linearna interpolacija r u t₀ i t₁; kad t prolazi [t₀, t₁], L(t) prolazi cijelu tetivu.
2. e(t) = r(t) − L(t) = −∫ G(t, s)·r″(s) ds, gdje je G Greenova funkcija za d²/dt² s nultim rubnim uvjetima:
   G ≥ 0 i ∫ G(t, s) ds = (t − t₀)(t₁ − t)/2 ≤ Δt²/8. Nejednakost trokuta za integral vektorske funkcije daje
   |e(t)| ≤ (Δt²/8)·max|r″|.
3. r″(s) = −M·(a·cos s, b·sin s), pa je |r″| ≤ σ_M·a (uz b ≤ a).
4. Za svaki t vrijedi |r(t) − L(t)| ≤ σ_M·a·Δt²/8. Svaka točka luka ima točku tetive na toj udaljenosti i obratno,
   pa je Hausdorffova udaljenost luka i tetive ≤ σ_M·a·Δt²/8. ∎

Ograda ne treba duljinu luka, zakrivljenost ni posebnu analizu krajeva osi. Ne ovisi o b.

**Pravilo:** Δt_max = √(8ε / (σ̄_M·a)); N = max(8, ⌈raspon / Δt_max⌉); raspon kao danas (2π za punu elipsu,
`NormalizeAngle(kraj − početak)` za luk, uključujući luk preko nule). σ̄_M je gornja ograda za σ_M:
σ̄_M = Q + R linearnog dijela (σ ≤ Q + R, dokaz u `artifacts/c6/review-G/ZAKLJUCAK-G.md` §4.1), izračunata
binary64 aritmetikom i uvećana za faktor (1 + 2⁻⁴⁸) da pokrije zaokruživanje.

**Kružnica (a = b).** Iz cos y ≥ 1 − y²/2 slijedi acos(1 − x) ≥ √(2x), pa je √(8ε/a) ≤ 2·acos(1 − ε/a): korak v5.1
je manji ili jednak koraku `TessellateArc` za istu toleranciju. Pravilo je dakle konzervativno i za kružnicu, ali
**ne daje identičan izlaz**. Identičan izlaz nije zahtjev: CIRCLE i ARC idu kroz `TessellateArc` i ne mijenjaju se;
mijenja se samo ELLIPSE s omjerom 1 (npr. `ellipse_ratio1`, gdje se DWG i DXF i dalje uspoređuju međusobno).

#### 16.19.3 Podcjelina A — ELLIPSE (`SampleEllipse`)

- Uzorkovanje i dalje u lokalnim koordinatama, ali N iz §16.19.2 s σ̄_M **ukupne** matrice koju prima `MapEntity`
  (danas se matrica ne prosljeđuje u `SampleEllipse` — potrebna je izmjena potpisa).
- Donja granica 8 tetiva ostaje.
- Ako je N > `Tessellation.MaxChordsPerArc` (4096): entitet se **odbija** (`DEGENERATE_ENTITY` ili novi kod, odluka
  pri GO-u za implementaciju) s porukom koja navodi potreban broj tetiva. Tiho ograničavanje (`Math.Clamp`, redak 604)
  se uklanja. Uz ε = 0,005 mm odbijanje nastaje tek za σ_M·a iznad približno 17 m.

#### 16.19.4 Podcjelina B — luk pod neuniformnim mjerilom INSERT-a (`SegmentTransform`)

- Nalaz: `SegmentTransform.Transform` za nekonformnu matricu (retci 75–90) tessellira luk u **lokalnim** koordinatama s
  tolerancijom `tessellationTolerance`, a zatim točke transformira. Pogreška u svijetu je do σ_M·tolerancija. Ista
  posljedica nastaje i u `TessellateArc`: broj tetiva tiho se ograničava na 4096.
- Pozivatelji: `CadConversion.cs` retci 349 (ARC/CIRCLE), 399 (bulge u LWPOLYLINE) i 781.
- Popravak (prijedlog): lokalna tolerancija = ε / σ̄_M, uz ε = `TessellationTolerance` / 2; prekoračenje 4096 →
  odbijanje kao u A. `SegmentTransform.Transform` je u `PublicAPI.Shipped.txt` (Kernel). **Odluka I-3 (vlasnik,
  2026-10-18, §16.19.8):** javni ugovor ostaje u svjetskim koordinatama; lokalna tolerancija računa se interno kao
  ε/σ̄_M uz konzervativnu gornju ogradu σ̄_M. Konformne matrice ostaju lukovi (bez promjene).
- Vlastiti testovi (§16.19.7, T-B1–T-B4).

#### 16.19.5 Binary64: domena, pretpostavka P-s i ograda (revizija 2, GO 2026-10-18 za dokumentaciju)

**Što se promijenilo u odnosu na prvu verziju (pregled C1–C3).** (1) Pravilo za N iz §16.19.2 dobiva sigurnu
računsku izvedbu (C1); faktor 1 + 4u iz prijedloga **nije dovoljan** kad se uračuna i zaokruživanje posljednjeg
množenja, pa se koristi 1 + 8u (dokaz u 16.19.5.2). (2) Domena se više ne zadaje nad svjetskim središtem, nego nad
ovojnicom X međurezultata kroz lanac INSERT-a (C2). (3) Završna nejednakost d_H < 0,01 mm iz prve verzije bila je
preuranjena: **nije utvrđena** dok se ne izvede i pregleda δ_pt (I-1) (C3).

##### 16.19.5.1 Oznake, domena i pretpostavka P-s

- u = 2⁻⁵³ (jedinično zaokruživanje binary64, zaokruživanje na najbliže); fl(·) je rezultat jedne binary64 operacije.
  Za svaki konačni normalni rezultat vrijedi fl(z) = z(1 + δ), |δ| ≤ u (R2 iz paketa v2); `Math.Sqrt` je pravilno
  zaokružen (P1); `Math.Ceiling` je točan.
- ε̂ = fl(`TessellationTolerance`·0,5) = 0,005000000000000000104… mm (binary64 0,01 je za 2,1·10⁻¹⁹ veći od 0,01;
  množenje s 0,5 je točno). Ograde se izvode za ε̂.
- raspon_c je binary64 vrijednost raspona koju kod stvarno koristi (`Math.Tau` za punu elipsu, rezultat
  `NormalizeAngle` za luk); točke se uzorkuju upravo nad njom.
- σ̄_M je binary64 gornja ograda spektralne norme linearnog dijela **stvarno korištene** (izračunate) matrice M̂;
  razlika između M̂ i idealne matrice INSERT-a pripada δ_pt (16.19.5.3).

**Domena** (provjerava se pri uzorkovanju; izvan nje entitet se odbija s razlogom — nova promjena ponašanja, kod i
tekst odbijanja: I-2):

1. 10⁻⁶ mm ≤ σ̄_M·a ≤ 10⁶ mm;
2. |početni i krajnji parametar| ≤ T = 64 rad (prva verzija: 2²⁰; smanjeno zbog δ_kraj, 16.19.5.4);
3. ovojnica X ≤ 10⁹ mm (definicija u 16.19.5.3);
4. dubina INSERT-a D ≤ `MaxInsertDepth` = 32 (postojeće ograničenje).

**P-s (pretpostavka o platformi, nije dokazana):** |`Math.Cos`(x) − cos x| ≤ 2⁻⁵⁰ i |`Math.Sin`(x) − sin x| ≤ 2⁻⁵⁰
za svaki binary64 x s |x| ≤ 2T, i za kutove rotacije elipse i INSERT-a. Domena je kontinuum, pa se P-s **ne može
provjeriti** testom; test T-P samo traži protuprimjer na odabranim točkama (rubovi domene, blizu višekratnika π/2,
slučajni uzorci uz referencu visoke preciznosti). P-s je iste vrste kao P3 certifikatora C6, ali znatno slabiji.

**Parametar se ne reducira** (`Math.IEEERemainder` se ne uvodi): operacija ostatka je točna u odnosu na binary64
djelitelj, ali `Math.Tau` nije 2π (|τ̂ − 2π| ≈ 2,45·10⁻¹⁶), pa bi redukcija kao cjelina pomaknula parametar za do
|k|·|τ̂ − 2π|. Ograda se izvodi nad stvarno izračunatim parametrima t̂_i.

##### 16.19.5.2 Siguran broj tetiva (C1)

**Izračun** (ovim redoslijedom, svaka operacija zasebna binary64 operacija, bez preuređivanja i FMA):

d₁ = fl(8·ε̂) (točno, potencija broja 2); d₂ = fl(σ̄_M·a); d₃ = fl(d₁/d₂); Δt̂ = fl(√d₃);
q̂ = fl(raspon_c/Δt̂); m = fl(q̂·c₈), uz c₈ = 1 + 2⁻⁵⁰ = 1 + 8u (binary64, točno);
ako m > 4096 → odbijanje (§16.19.3); inače N = max(8, ⌈m⌉).

**Tvrdnja:** N ≥ q := raspon_c/Δt, gdje je Δt = √(8ε̂/(σ̄_M·a)) točna vrijednost. Tada je korak raspon_c/N ≤ Δt.

**Dokaz.**

1. U domeni su d₂ ∈ [10⁻⁶, 10⁶]·(1 ± u), d₃, Δt̂, q̂ i m normalni i konačni (raspon_c ≥ `Tolerance.Angular` jer
   kod raspon manji od toga zamjenjuje s 2π), pa za svaku operaciju vrijedi R2.
2. d₂ = σ̄_M·a·(1 + e₁), d₃ = (d₁/d₂)(1 + e₂), Δt̂ = √d₃·(1 + e₃), q̂ = (raspon_c/Δt̂)(1 + e₄), |eᵢ| ≤ u.
   Odatle Δt̂/Δt = √((1 + e₂)/(1 + e₁))·(1 + e₃) i q = q̂·(Δt̂/Δt)/(1 + e₄), pa je
   q ≤ q̂·((1 + u)/(1 − u))^{3/2}.
3. m = q̂·c₈·(1 + e₅) ≥ q̂·(1 + 8u)(1 − u).
4. (1 + 8u)(1 − u) = 1 + 7u − 8u². Uz x = 2u/(1 − u) ≤ 2u + 4u² i (1 + x)^{3/2} ≤ 1 + 1,5x + 0,375x² (ostatak
   Taylorova razvoja, druga derivacija ≤ 0,75 za x ≥ 0) vrijedi ((1 + u)/(1 − u))^{3/2} ≤ 1 + 3u + 8u². Razlika je
   ≥ 4u − 16u² > 0, pa je m ≥ q.
5. ⌈·⌉ je točan i monoton, pa je N ≥ ⌈m⌉ ≥ ⌈q⌉ ≥ q. ∎

**Napomena:** s faktorom 1 + 4u lijeva strana u koraku 4 je 1 + 3u − 4u², a desna može biti 1 + 3u + 4,5u²; točna
provjera (mpmath, 400 bita) potvrđuje da nejednakost tada **ne vrijedi**. Faktor 1 + 8u može dodati najviše jednu
tetivu više od nužnog. Kad je točan q neposredno iznad cijelog broja n, ispravno N = n + 1 i pravilo ga daje.

**Test T-N (planiran):** ulazi za koje je q neposredno iznad i neposredno ispod cijelog broja (konstruirani točnim
racionalnim računom u testu, `BigInteger`); provjera N ≥ ⌈q⌉ točnim racionalnim računom; m > 4096 → odbijanje.

**Pravilo iz §16.19.2** (N = max(8, ⌈raspon/Δt_max⌉)) ostaje matematička definicija; ova izvedba je njegova obvezna
računska provedba.

##### 16.19.5.3 Pogreška točke δ_pt i ovojnica X (C2)

**Ovojnica.** Za lanac INSERT-a dubine D s linearnim dijelovima M_k i translacijama t_k (k = 1 … D, od unutarnjeg
prema vanjskom) i lokalnu elipsu sa središtem c_lok i velikom poluosi a:

X = (∏_{k=1}^{D} ‖|M_k|‖_∞)·(|c_lok|_∞ + a) + Σ_{k=1}^{D} (∏_{j>k} ‖|M_j|‖_∞)·|t_k|_∞,

gdje je |M| matrica apsolutnih vrijednosti, a ‖·‖_∞ norma najvećeg zbroja retka. X je gornja granica apsolutne
vrijednosti **svakog** međurezultata u lancu, uključujući one koji se kasnije ponište (velika lokalna koordinata i
suprotna velika translacija). X se računa u `MapInsert` rekurziji, binary64 aritmetikom zaokruženom prema gore (ili s
faktorom 1 + 2⁻⁴⁰ po razini), i uspoređuje s 10⁹ mm.

**Struktura ograde** (izvod red po red: obveza I-1). Svaka operacija čiji je rezultat po apsolutnoj vrijednosti ≤ X
unosi apsolutnu pogrešku ≤ u·X; pogreške se kroz kasnije linearne operacije prenose s faktorom ≤ ‖|M|‖_∞, koji je već
sadržan u X. Doprinosi:

| Izvor | Broj zaokruživanja (privremeno, I-1) |
|---|---|
| lokalna točka: a·cos, b·sin, rotacija elipse, zbroj sa središtem | ≈ 8 |
| sastavljanje matrice po razini (T·S·R·T i umnožak s vanjskom matricom) | ≈ 8 po razini |
| `TransformPoint` (dva množenja i dva zbrajanja po koordinati) | ≈ 4 |
| P-s za cos/sin parametra, rotacije elipse i rotacije svakog INSERT-a | D + 2 članova veličine 2⁻⁵⁰·X |

Iz toga δ_pt ≤ √2·(K·u + K_s·2⁻⁵⁰)·X (√2 za prijelaz s ∞-norme na euklidsku), uz privremene K ≈ 8D + 12 i
K_s = D + 2. Za D = 32: K ≈ 268, K_s = 34. **Uvjet koji I-1 mora dokazati:** K ≤ 900 i K_s ≤ 40 za stvarni
redoslijed operacija u C# kodu. Uz X ≤ 10⁹ mm to bi dalo δ_pt ≤ √2·(900u + 40·2⁻⁵⁰)·10⁹ ≈ 1,9·10⁻⁴ mm. Ovo je
**ciljna vrijednost, ne dokazana tvrdnja**.

##### 16.19.5.4 Duljina koraka i krajnje točke

1. **Unutarnje točke.** Vrh p̂_i aproksimira r(t̂_i), točku na elipsi za parametar t̂_i; razlika je δ_pt. Pogreška
   t̂_i ne pomiče točku s krivulje, nego mijenja duljinu koraka.
2. **Duljina koraka.** t̂_i = fl(početak + fl(fl(raspon_c·i)/N)); |t̂_i − (početak + raspon_c·i/N)| ≤ 3u·(T + 2π)
   (prvi član pri i = 0 je točan). Stvarni korak ≤ raspon_c/N + 6u·(T + 2π) ≤ Δt·(1 + η), uz
   η = 6u(T + 2π)/Δt ≤ 6u·70/(2·10⁻⁴) ≈ 2,4·10⁻¹⁰ (Δt ≥ √(8ε̂/10⁶) = 2·10⁻⁴ rad). Ograda segmentacije:
   ≤ ε̂·(1 + η)².
3. **Krajnja točka luka.** Kraj uzorkovanja t̂_N odstupa od početak + raspon_c za ≤ 3u·(T + 2π); raspon_c odstupa od
   izvornog raspona za zaokruživanje u `NormalizeAngle` i za τ̂ ≠ 2π (≤ 3u·(T + 2π) + 2,45·10⁻¹⁶·k, k ≤ T/π + 1).
   Uz |r′| ≤ σ̄_M·a: δ_kraj ≤ 10⁶·(6u·70 + 2,45·10⁻¹⁶·22) ≈ 5·10⁻⁸ mm. Za punu elipsu isti član pokriva razmak između
   zadnje i prve točke, koji zatvara segment zatvaranja (`BuildSampledSegments`). Točan izraz za `NormalizeAngle`
   ulazi u I-1.

##### 16.19.5.5 Završna ograda — oblik, ne zaključak

d_H ≤ ε̂·(1 + η)² + δ_pt + δ_kraj.

Prvi član je dokazan (§16.19.2 i 16.19.5.2) uz domenu; η i δ_kraj su izvedeni gore uz domenu i P-s; δ_pt ima samo
strukturu i ciljnu vrijednost. **Zaključak d_H < 0,01 mm nije utvrđen** dok I-1 ne dokaže K ≤ 900 i K_s ≤ 40 za
stvarni kod i dok se izvod ne pregleda. Ako bi se zaključak potvrdio, vrijedio bi uz P1, P-s i domenu iz 16.19.5.1.

#### 16.19.6 Verzije, identitet i cache

| Konstanta | Sada | v5.1 |
|---|---|---|
| `CadConversionRules.Version` | 5 | 6 |
| `NetDxfImporter.ConversionRulesVersion` | 5 | 6 |
| `AcadSharpImporter.ConversionRulesVersion` | 5 | 6 |

Identiteti (`ImportIdentity`, `…@r{RulesVersion}+…`): `DXF:netDxf@r6+3.0.1` i `DWG:ACadSharp.a2@r6+3.8.0`. Otisak
svakog dijela iz DXF-a i DWG-a mijenja se jednom (ponovna obrada pri otvaranju), i za crteže bez elipsa — to je
promjena identiteta, ne izlaza.

**`CacheKey.PipelineVersion` (11) se NE mijenja.** Obrazloženje iz koda (`CacheKey.cs`, F0, ADR-047 §5.4): granica
je lista `ImportedEntity`; promjene prije nje (pravila pretvorbe CAD-a) diraju samo `RulesVersion` importera, a
„svaka promjena povećava točno jedan brojač“. v5.1 mijenja samo pretvorbu, pa diže `RulesVersion`.

**`TessellationTolerance` nije u identitetu ni u cache ključu.** Provjereno: `ImportSettings.TessellationTolerance`
(zadano 0,01) ne pojavljuje se u `ImportIdentity` ni u `CacheKey.CanonicalTechnology`, a nijedno mjesto u kodu ne
postavlja vrijednost različitu od zadane. Posljedica: danas nema zastarjelog cachea, jer je vrijednost stalna. Ako bi
postala podesiva, promjena ne bi poništila cache i stari bi izlaz tiho ostao.

**Odluke vlasnika (2026-10-18):**

- **B2 — varijanta (a):** `TessellationTolerance` = 0,01 mm je **konstanta pravila pretvorbe**. Svaka promjena
  vrijednosti zahtijeva novi `RulesVersion`. Obvezan regresijski test fiksira vrijednost 0,01. Test sam ne jamči
  nepromjenjivost; implementacija pravila mora osigurati da pretvorba koristi tu konstantu (npr. da vrijednost
  različita od nje ne može doći do `CadConversion` bez promjene `RulesVersion`) — način: I-5.
- **`PipelineVersion`** ostaje 11; promjena pripada `RulesVersion` (pravilo F0).

#### 16.19.7 Testovi i regresija (planirano; ništa nije dodano)

- **Bez elipsa i bez neuniformnog INSERT-a:** izlaz (`ImportedEntity`, G-kod) bajtno isti kao prije; R0 za takve
  crteže nepromijenjen. Mijenja se samo identitet (`r6`).
- **T-A1** analitičko odstupanje (gusto uzorkovanje kao empirijska provjera, ne dokaz) ≤ ε za tablicu iz §16.17:
  `ellipse_full`, `ellipse_arc`, `LUBANJA_sub`, sintetičke 100 × 10 i 500 × 100 mm.
- **T-A2** broj tetiva jednak N iz računskog pravila §16.19.5.2 (izračunat neovisno u testu).
- **T-A3** luk preko nule (`ellipse_rot37_wrap`): smjer, krajnje točke i odstupanje.
- **T-A4** elipsa pod INSERT-om s mjerilom 2, zrcaljenjem i neuniformnim mjerilom (3, 1): odstupanje u svijetu ≤ ε.
- **T-A5** slučaj s N > 4096: entitet odbijen s razlogom, ostali entiteti netaknuti; nema tihog ograničenja.
- **T-A6** omjer 1 i omjer blizu 1; vrlo male poluosi (blizu `Tolerance.Geometric`); neispravne vrijednosti i dalje
  `DEGENERATE_ENTITY` (§16.17, D15-b).
- **T-B1–T-B4** luk, puna kružnica i bulge-segment pod neuniformnim mjerilom (3, 1) i (1, 0,2): odstupanje u svijetu
  ≤ ε; konformne matrice i dalje daju `ArcSeg`; prekoračenje 4096 → odbijanje.
- **T-P** test pretpostavke P-s na rubu domene (vrijednosti `Math.Cos`/`Math.Sin` uz referencu visoke preciznosti).
- E-T6 (DWG → G-kod = DXF) ostaje zelen za sve parove; očekivani izlaz za elipse se mijenja.
- Procjena broja tetiva (Python, isti model kao §16.17): `ellipse_full` 61 → 173, `ellipse_arc` 29 → 100,
  `LUBANJA_sub` 77–79 → 223–243, sintetičke 23 → 315 i 100 → 703; u prosjeku približno 2,9 puta više tetiva po
  elipsi. Prije implementacije izmjeriti utjecaj na vrijeme uvoza i obrade za `LUBANJA_sub` i R0 crteže s elipsama.

#### 16.19.8 Blokade provedbe (B) i obveze plana za implementaciju (I)

- **B1 — SPLINE (nalaz, provjereno u kodu).** `SampleSpline` → `SampleAdaptive` (`CadConversion.cs`, retci 525–568)
  udvostručuje broj uzoraka (32 → najviše 256) dok se **duljina poligona** ne promijeni za manje od 10⁻³ relativno.
  Taj kriterij **ne jamči nikakvo geometrijsko odstupanje**; uzorkovanje je u lokalnim koordinatama, a matrica se
  primjenjuje poslije (`BuildSampledSegments`), pa INSERT dodatno množi pogrešku s σ_M. Isti put koristi i SAT
  intcurve (REGION). Za SPLINE treba zaseban plan ograde (npr. za neracionalni B-spline |C″| omeđen drugim
  razlikama kontrolnih točaka; racionalni zahtijeva vlastitu analizu). Do tada v5.1 ne smije tvrditi toleranciju za
  SPLINE. **Odluka vlasnika (2026-10-18):** SPLINE i SAT intcurve predmet su zasebnog plana; ovaj popravak za njih ne
  tvrdi nikakvo jamstvo tolerancije.
- **B2 — cache i identitet tolerancije: RIJEŠENO odlukom** (§16.19.6, varijanta (a)); provedba kroz I-5.
- **B3 — numerička ograda: OTVORENO.** Implementacija blokirana dok se ne pregleda i prihvati §16.19.5 (revizija 2),
  uključujući I-1 (δ_pt, K ≤ 900, K_s ≤ 40) i odluku o domeni (odbijanje izvan domene je nova promjena ponašanja).
- **I-1** izvod δ_pt red po red za stvarni redoslijed operacija u C# kodu (lokalna točka, sastavljanje matrica po
  razinama INSERT-a, `TransformPoint`, P-s članovi) te točan izraz za `NormalizeAngle` u δ_kraj.
- **I-2** odluka o kodu odbijanja (postojeći `DEGENERATE_ENTITY` ili novi) i tekstu poruke, za N > 4096 i za
  ulaze izvan domene.
- **I-3 — odlučeno (vlasnik, 2026-10-18):** javni ugovor `SegmentTransform.Transform` ostaje u **svjetskim**
  koordinatama; lokalna tolerancija računa se interno kao ε/σ̄_M uz konzervativnu gornju ogradu σ̄_M. Javni ugovor
  se ne mijenja bez potrebe. (Ovo zamjenjuje otvoreno pitanje iz §16.19.4.)
- **I-4** ažuriranje R0 referenci za crteže s elipsama i s neuniformnim INSERT-om, uz dokaz da se ostali ne mijenjaju.
- **I-5** način na koji implementacija osigurava B2 (a): tolerancija kao konstanta pravila, uz regresijski test.

**Status (2026-10-18, revizija 2):** dokumentacija dopunjena (§16.19.5, §16.19.6, §16.19.8). Provedba NO-GO: B1
zaseban plan, B3 otvoreno; za implementaciju treba pregled dopunjenog dokaza i novi izričit GO. Certifikator C6
(§16.18) nepromijenjen i i dalje NO-GO. Ovaj zapis ne mijenja kod, testove, reference ni verzije.

#### 16.19.9 Odluka B — razine jamstva (GO 2026-10-18 za upis)

**Odluka vlasnika (2026-10-18): smjer B.** Jamstvo v5.1 ima tri razine:

1. **Segmentacija — dokazano.** U egzaktnoj aritmetici Hausdorffova udaljenost tetiva od elipse je ≤ ε̂
   (§16.19.2); siguran broj tetiva N uz P1 (§16.19.5.2, C1).
2. **Numerička realizacija — procjena, nije dokazano.** Doprinos binary64 aritmetike, transformacija, trigonometrije
   i normalizacije kuta procijenjen je na približno 3·10⁻⁴ mm za DWG put (`artifacts/c6/I1-dpt.md`, nacrt). To **nije
   potvrđena gornja granica**; testovi je potkrepljuju, ne dokazuju. Pretpostavke: P1, P-s, P-s′ i domena D1–D6.
3. **Ukupno jamstvo ≤ 0,01 mm — NIJE dokazano.** Za prihvaćene ulaze ne tvrdi se matematički dokazana ukupna
   pogreška ≤ 0,01 mm. Projektna rezerva od 0,005 mm (razlika između `TessellationTolerance` i ε̂) namijenjena je
   numeričkim doprinosima, ali nije dokaz da svi ti doprinosi stanu u nju. Procjena iz razine 2 (oko 3·10⁻⁴ mm)
   unutar je rezerve, ali je i sama samo procjena.

**Domena D6 — uvjet primjenjivosti procjene iz razine 2** (nije dokaz relativnog modela za sve operacije). Uvjet se
odnosi na **stvarne, već zaokružene operande** svake operacije množenja u izračunu točke: svaki takav operand mora
biti 0 ili imati |x| ∈ [2⁻⁵⁰⁰, 2⁵⁰⁰]. To uključuje:

- elemente svih izračunatih matrica, uključujući međurezultate sastavljanja lokalne transformacije u `MapInsert`
  (T(−o)·S, (T(−o)·S)·R, ((T(−o)·S)·R)·T(p)), umnožak s nadređenom matricom (Q_k), OCS umnožak i M̂;
- elemente lokalne i svjetske točke;
- a, b, a·omjer, `Math.Cos`/`Math.Sin` parametra i kutova rotacije, c_deg, kutove u `DegToRad`, međurezultat
  atan2·180 i faktor jedinica.

Uvjet se mora provjeriti nad tim operandima prije nego što se rezultat prihvati — izravno ili konzervativnom
ovojnicom; način provjere određuje I-2.

Uz D6 je točan umnožak dvaju operanda 0 ili |x·y| ∈ [2⁻¹⁰⁰⁰, 2¹⁰⁰⁰], dakle normalan, pa vrijedi relativna ograda
(≤ u). Za zbrajanje i oduzimanje konačnih binary64 operanada **podljev ne uvodi dodatnu pogrešku**: prema R4 točan
zbroj je višekratnik od 2⁻¹⁰⁷⁴, pa je u subnormalnom rasponu točno prikaziv (dokaz: točan zbroj z = k·2⁻¹⁰⁷⁴ s
|z| < 2⁻¹⁰²² ima |k| < 2⁵², dakle je subnormalni binary64 broj). Uobičajeno zaokruživanje normalnog zbroja (≤ u)
ostaje i ulazi u procjenu. Izvan D1–D6 entitet se odbija s razlogom (I-2).

**DXF ograničenja (svjesno prihvaćena):**

- **O-1:** vrijednosti koje izvodi netDxf (`MajorAxis`, `MinorAxis`, `Rotation`) nemaju ogradu; za DXF elipse razina
  2 ne vrijedi bez pretpostavke P-n ili čitanja izvornih parametara.
- **O-2:** DXF lukovi elipse s polarnim krajevima ostaju blokirani dok se ne zatvore uvjeti provjere po entitetu
  prema teoremu G i F13 (P3a, P3b, L1, L2) i ne odabere R_dop (odluka vlasnika: provjera po entitetu, ne globalno
  ograničenje omjera a/b). Rad na DWG elipsama se zbog toga ne zaustavlja.

**Obvezni testovi:** T-A1–T-A6, T-B1–T-B4, T-N i T-P (§16.19.7, §16.19.5.2) te testovi odbijanja izvan D1–D6.

**Status:** I-1 ostaje nacrt, nije dokaz; numerička procjena od približno 3·10⁻⁴ mm nije dokazana gornja granica.
Implementacija traži zaseban GO. Certifikator C6 (§16.18) nepromijenjen i i dalje NO-GO. Ovaj zapis ne mijenja kod,
testove, reference ni verzije.

#### 16.19.10 Provedba (zapis; GO 2026-10-18 samo za ovaj odjeljak)

**Commit.** Implementacija koraka V1–V4 je u commitu `b544d24` (27 datoteka: 6 u `src/`, 9 testnih izvora,
`baseline.tsv` i 10 R0 zapisa, `tools/bless-r0.ps1`). V0 je bio inventura i početno mjerenje, bez izmjene koda.
Verzije: `CadConversionRules.Version` i oba `ConversionRulesVersion` = 6, identiteti `DXF:netDxf@r6+3.0.1` i
`DWG:ACadSharp.a2@r6+3.8.0`, `CacheKey.PipelineVersion` = 11 (nepromijenjen). Tolerancija je konstanta pravila
0,01 mm (I-5); druga vrijednost postavke baca iznimku.

**Segmenti i vrijeme.** Isti postupak kao V0 (pomoćni projekt `ImportTiming`, Release, 3 zagrijavanja + 30 mjerenja,
medijan). Broj segmenata nakon provedbe točno se podudara s predviđanjem V0 za svih šest konfiguracija.

| Crtež | Segmenata (predviđeno = dobiveno) | Medijan V0 (prije) | Medijan nakon provedbe | Omjer | Granica 1,5 × V0 |
|---|---|---|---|---|---|
| LUBANJA_sub DXF | 4377 | 49,5 ms | 45,5 ms | 0,92 | 74,2 ms |
| LUBANJA_sub_no_regions DXF | 4376 | 44,5 ms | 47,8 ms | 1,07 | 66,8 ms |
| LUBANJA_sub_no_regions DWG | 4376 | 20,9 ms | 22,9 ms | 1,09 | 31,4 ms |
| sub_93x51 DXF | 1971 | 4,28 ms | 4,44 ms | 1,04 | 6,41 ms |
| ellipse_full DXF | 173 | 0,764 ms | 0,816 ms | 1,07 | 1,15 ms |
| ellipse_full DWG | 173 | 2,62 ms | 2,54 ms | 0,97 | 3,94 ms |

Svih šest medijana je ispod granice 1,5 × osnovice u prvom mjerenju; ponavljanje nije bilo potrebno. Najveći omjer je
1,09 (LUBANJA_sub_no_regions DWG). Mjerenja imaju raspon reda veličine ±30 % (npr. LUBANJA_sub DXF u V0: 35–65 ms),
pa omjeri ispod 1 nisu dokaz ubrzanja.

**R0.** Selektivni blagoslov (`tools/bless-r0.ps1 -Only`) prepisao je točno pet odobrenih crteža (LUBANJA_sub_200x190,
sub_93x51, ellipse_arc, ellipse_full, insert_nonuniform_scale): 10 zapisa L1/L2 i 5 redaka `baseline.tsv`.
Preostalih 148 R0 crteža (od 153) provjereno je snimkom SHA-256 prije i poslije: bajtno nepromijenjeni (zapisi i
redci). Izlazni kod skripte za blagoslov nije dokaz (skripta ga ne prosljeđuje); dokaz su snimka i R0 testovi nakon
blagoslova: 156/156 zeleno. Cijeli niz testova prije blagoslova (V3): sve zeleno osim R0 na točno tih pet crteža.

**Odstupanja od teksta plana.**

- **D2, kut INSERT-a.** Provedeno pravilo: kut u **stupnjevima** reducira se `% 360.0` prije pretvorbe (odluka
  vlasnika uz GO za V1; za |kut| < 360 rezultat je bitovno isti kao prije). Kut u **radijanima** (DWG put) izvan ±2π
  se ne reducira, nego se bilježi kao kršenje domene i **odbija samo elipse** u toj grani (`UNSUPPORTED_ENTITY` s
  razlogom); linije, lukovi i ostali entiteti grane uvoze se kao i prije. Plan provedbe (I-2) predviđao je poruku
  „grana preskočena“, tj. odbijanje cijele grane; provedba je uža. Vlasnik je to ponašanje vidio u izvještaju V1;
  zasebna formalna odluka o njemu nije donesena.
- **REGION/SAT bez pred-provjere broja tetiva.** Poziv `SegmentTransform` u putu REGION-a nema pred-provjeru (I-7 (a)).
  U **trenutačnom** putu REGION koristi samo korijensku matricu `Scale(s, s)` (uniformna, s ≥ 1), pa je konformna:
  luk ostaje luk i tessellacija pod neuniformnom transformacijom ne nastupa. To vrijedi samo za taj put; nije opće
  jamstvo za buduće putove s neuniformnim transformacijama. Kad bi se ipak dosegnuo, Kernel baca iznimku (nema tihog
  ograničenja), pa uvoz datoteke pada s porukom. REGION/SAT je izvan opsega v5.1 (B1).
- **T-P (test pretpostavke P-s)** iz popisa obveznih testova (§16.19.9) **nije provedeno**. P-s ostaje pretpostavka
  o platformi bez testa koji traži protuprimjer. *[Dopuna 2026-10-23: T-P je naknadno proveden kao jednokratno mjerenje,
  vidi §16.20.17; P-s i dalje ostaje pretpostavka o platformi, ne dokaz. Gornji tekst opisuje stanje u trenutku zapisa.]*

**Otvorene stavke (status nepromijenjen ovim commitom).**

- **B1 — SPLINE i SAT intcurve:** zaseban plan; v5.1 za njih ne tvrdi toleranciju (§16.19.8, §16.19.9).
- **O-1 — izvedene vrijednosti netDxf-a** (`MajorAxis`, `MinorAxis`, `Rotation`): bez ograde; razina 2 za DXF elipse
  ne vrijedi bez P-n ili čitanja izvornih parametara (§16.19.9). DXF elipse koriste v5.1 uzorkovanje (zajednička
  pretvorba), ali bez te tvrdnje.
- **O-2 — DXF lukovi elipse s polarnim krajevima:** jamstvo blokirano do zatvaranja uvjeta provjere po entitetu
  (teorem G, F13: P3a, P3b, L1, L2) i odabira R_dop (§16.19.9). Entiteti se ne odbijaju; uvoze se v5.1 uzorkovanjem
  bez jamstva.
- **Domena D2–D6 za lukove** (ARC, CIRCLE, bulge pod neuniformnim INSERT-om): nije uvedena; za lukove je proveden
  samo siguran N i odbijanje iznad 4096 (§16.19.4).
- **Oznaka „R2“ u zaglavlju `baseline.tsv`:** test koji piše zaglavlje selektivnog blagoslova ima fiksnu oznaku
  „(R2, docs/design/R2-TESELACIJA-PLAN.md)“; zaglavlje nakon ovog blagoslova je zato netočno označeno. Kozmetika
  (zapisi i usporedba nisu zahvaćeni); ispravak je zasebna odluka.
- Nepromijenjeno od ranije: razina 2 (I-1) je procjena, ne dokaz; ukupno jamstvo ≤ 0,01 mm nije dokazano (§16.19.9);
  certifikator C6 (§16.18) i dalje NO-GO.

### 16.20 B1 — SPLINE s ograničenim odstupanjem (PLAN; GO 2026-10-19 samo za dokument; bez koda)

**Opseg odobrenja:** GO je dan samo za izradu ovog plana. Kod, testovi, verzije, R0 i commit nisu odobreni; svaki korak
provedbe traži zaseban GO (kao §16.19).

#### 16.20.1 Nalaz (S0, S0b) i uzrok

- **S0** (`artifacts/c6/s0/`): 3078 SPLINE-ova iz R0, stvarni izlaz iz R0 zapisa, referenca ezdxf (vrhovi na referenci
  do 1,7·10⁻⁹ mm), točan Hausdorff u oba smjera (20k/80k, konvergirano). **3 iznad 0,01 mm:** grunf_hajduk 25F
  0,0131 mm, spline_wave 8A 0,0118 mm, grunf_boljenesto 25F 0,0114 mm.
- **S0b** (`artifacts/c6/s0b/`): stvarni izlaz aplikacije (pomoćni program, isti usmjerivač uvoza) za zatvorene
  periodične uzorke: **S1_Closed 0,1236 mm, S3_periodic_deg2 0,1226 mm**, DXF i DWG jednako (razlika segmenata
  ≤ 1,4·10⁻¹² mm); referenca provjerena prema AutoCAD LIST opsegu (relativno ≤ 3,6·10⁻⁶).
- **Uzrok** (`CadConversion.SampleAdaptive`): broj točaka se udvostručuje (32 → najviše 256) dok se **duljina poligona**
  ne promijeni za < 10⁻³ relativno. Taj kriterij ne omeđuje odstupanje; granica 256 tiho ograničava broj tetiva
  (S1/S3: opseg ≈ 5–6 m, 256 tetiva po ≈ 20 mm). Uzorkovanje je uniformno u parametru po cijeloj domeni, pa su ravni
  dijelovi preuzorkovani, a zakrivljeni podzorkovani. Matrica INSERT-a primjenjuje se poslije (pogreška × σ_M).

#### 16.20.2 Ograda (dokaz razine 1) — neracionalni B-spline

Neka je C(u) = Σ P_i N_{i,p}(u), stupanj p ≥ 2, čvorovi k_0 … k_m, domena [k_p, k_n] (n = broj kontrolnih točaka;
za periodični zapis vrijedi isto nad proširenim podacima `NurbsCurve.ExtendPeriodic`).

1. **Derivacija B-splinea je B-spline** (Piegl i Tiller, *The NURBS Book*, 2. izd., §3.3, jedn. 3.4):
   C′(u) = Σ D_i N_{i,p−1}(u), D_i = p·(P_{i+1} − P_i)/(k_{i+p+1} − k_{i+1});
   C″(u) = Σ E_i N_{i,p−2}(u), E_i = (p − 1)·(D_{i+1} − D_i)/(k_{i+p+1} − k_{i+2}) (član s nultim nazivnikom je 0, jer
   je pripadna bazna funkcija identički 0).
2. **Konveksna ljuska.** Na rasponu čvorova [k_j, k_{j+1}) (k_j < k_{j+1}) od nule su različite samo N_{i,p−2} za
   i = j − p … j − 2 (indeksi kao u nizu E); one su nenegativne i zbroj im je 1. Zato je C″(u) u konveksnoj ljusci tih
   E_i, pa je |C″(u)| ≤ M_j := max_{i=j−p}^{j−2} |E_i| za u u rasponu.
3. **Tetiva.** Isti argument kao §16.19.2 (linearna interpolacija vektorske funkcije, Greenova funkcija): ako je raspon
   podijeljen na m_j jednakih koraka h_j = (k_{j+1} − k_j)/m_j, Hausdorffova udaljenost luka i tetive na svakom koraku je
   ≤ M_j·h_j²/8. Pod linearnim dijelom M matrice: ≤ σ_M·M_j·h_j²/8.
4. **Pravilo:** m_j = max(1, ⌈(k_{j+1} − k_j)/Δ_j⌉), Δ_j = √(8ε/(σ̄_M·M_j)); ako je M_j = 0 (dio je ravan), m_j = 1.
   Ukupno odstupanje polilinije od krivulje je ≤ ε. Za p = 1 polilinija je točna (C″ = 0).
5. **Siguran izračun broja** (kao §16.19.5.2): d₁ = 8ε, d₂ = σ̄_M·M_j, Δ̂ = √(d₁/d₂), m = ((k_{j+1} − k_j)/Δ̂)·(1 + 2⁻⁵⁰),
   m_j = max(1, ⌈m⌉); M_j se računa s faktorom (1 + 2⁻⁴⁰) prema gore (zaokruživanje razlika i dijeljenja).

#### 16.20.3 Racionalni B-spline (težine)

C = A/w, uz A(u) = Σ w_i P_i N_{i,p}, w(u) = Σ w_i N_{i,p}. Uvjet: sve težine w_i > 0 (inače `DEGENERATE_ENTITY`, kao
danas za neispravne podatke). Na rasponu j, nad homogenim kontrolnim točkama (w_i P_i, w_i) i njihovim derivacijskim
točkama (točka 16.20.2.1) vrijedi:

- w ≥ w_min,j > 0 (konveksna ljuska težina);
- |C − O_j| ≤ R_j := max |P_i − O_j| (konveksna ljuska, pozitivne težine), uz lokalno ishodište O_j (npr. P_{j−p}); C″ ne
  ovisi o translaciji, a lokalno ishodište sprječava rast ograde s udaljenošću crteža od ishodišta;
- iz C′ = (A′ − w′C)/w i C″ = (A″ − 2w′C′ − w″C)/w (oba s A, C pomaknutima za O_j):
  |C′| ≤ (|A′|_max + |w′|_max·R_j)/w_min,j i
  M_j := (|A″|_max + 2|w′|_max·|C′|_max + |w″|_max·R_j)/w_min,j.

Ograda je konzervativna (više tetiva), ali valjana; pravilo za m_j isto kao u 16.20.2.

**Procjena (Python, isti propis, ε = 0,005 mm, bez INSERT-a; `artifacts/c6/b1/b1_procjena.py`)** — broj tetiva i
izmjereno odstupanje polilinije po novom pravilu (gusta referenca 40 001 točka):

| Slučaj | Danas (segmenata) | B1 (procjena) | dH po B1 |
|---|---|---|---|
| S1_Closed (periodičan, st. 3) | 256 | 1121 | 0,00498 mm |
| S3_periodic_deg2 (periodičan, st. 2) | 256 | 1047 | 0,00499 mm |
| S2_rational (racionalan) | — | 421 | 0,00466 mm |
| spline_wave 8A | 127 | 193 | 0,00478 mm |
| grunf_hajduk 25F | 63 | 119 | 0,00402 mm |
| grunf_hajduk (1526 SPLINE-ova ukupno) | 96 138 | 48 418 | — |
| grunf_boljenesto (1517) | 95 571 | 45 219 | — |

Na velikim crtežima (grunf) ukupan broj segmenata **pada** otprilike na pola: današnji algoritam preuzorkuje ravne
dijelove, a B1 raspoređuje tetive po zakrivljenosti rasponâ.

#### 16.20.4 Opseg i ponašanje

- **U opsegu:** SPLINE (DXF i DWG, neperiodični i periodični, neracionalni i racionalni, p ≥ 1), uključujući SPLINE pod
  INSERT-om (σ̄_M i ovojnica iz `SafeTessellation`, kao elipsa).
- **Gornja granica:** zbroj m_j > 4096 → `UNSUPPORTED_ENTITY` s razlogom (kao §16.19.3); nema tihog ograničavanja.
  Odluka vlasnika (§16.20.8): granica ostaje 4096.
- **Izvan opsega (odluka vlasnika, §16.20.8):** SAT intcurve u REGION-u (ista `SampleAdaptive` petlja, vlastiti
  evaluator `AcisBSpline`) — zasebna stavka (B1-SAT), ostaje na `SampleAdaptive`; SPLINE samo s fit točkama (danas
  `UNSUPPORTED_ENTITY`) ostaje izvan opsega.
- **Razina jamstva** (kao §16.19.9): razina 1 (ograda segmentacije u egzaktnoj aritmetici) dokazuje se ovim planom;
  numerička realizacija (binary64, INSERT) je procjena; ukupno jamstvo ≤ 0,01 mm se ne tvrdi.

#### 16.20.5 Verzije, R0, vrijeme

- `CadConversionRules.Version` i oba `ConversionRulesVersion`: 6 → 7; identiteti `@r7`; `PipelineVersion` ostaje 11.
- R0 mijenja **6** crteža (svi sa SPLINE-om): `ByVendor/grunf_boljenesto_700x850.dxf`, `ByVendor/grunf_hajduk_800x1000.dxf`,
  `ByVendor/hajduk_210x210_plasma.dxf`, `ByVendor/sub_93x51.dxf`, `Decorative/spline_closed.dxf`,
  `Decorative/spline_wave.dxf`; ostalih 147 bajtno isto (provjera kao V4 za v5.1).
- Vrijeme: osnovica i prag 1,5× kao v5.1 (V0/V4), uz dodane grunf crteže; očekivano manje segmenata na grunf crtežima.

#### 16.20.6 Testovi (planirano)

- **T-S1** neracionalni st. 2 i 3, otvoreni: odstupanje ≤ ε (gusta referenca, empirijski) i broj tetiva = pravilo.
- **T-S2** zatvoreni i periodični (S1_Closed, S3_periodic_deg2, DXF i DWG): ≤ ε; DXF = DWG.
- **T-S3** racionalni (S2_rational): ≤ ε; težina ≤ 0 → `DEGENERATE_ENTITY`.
- **T-S4** pod INSERT-om (mjerilo 2, zrcaljenje, neuniformno (3, 1)): ≤ ε u svijetu.
- **T-S5** zbroj m_j > granice → `UNSUPPORTED_ENTITY`, ostali entiteti netaknuti.
- **T-S6** p = 1 (polilinija točna), višestruki čvorovi (rasponi nulte duljine), M_j = 0.
- **T-S7** siguran broj (kao T-N): q neposredno iznad cijelog broja, točan račun.
- **T-S8** ograda M_j: za slučajne krivulje max|C″| izmjeren gustim uzorkovanjem ≤ M_j (provjera implementacije
  konveksne ljuske).
- Postojeći: R2 diferencijalni testovi i R3 periodični testovi (P-B/P-C) ostaju zeleni ili se namjerno ažuriraju (B).

#### 16.20.7 Koraci (svaki sa zasebnim GO-om i vratima kao v5.1)

| Korak | Sadržaj |
|---|---|
| W0 | osnovica: broj segmenata i vrijeme za 6 R0 crteža + S1/S3 (stvarni izlaz, kao S0b) |
| W1 | `SplineChordCount` (ograda M_j, siguran m_j) + zamjena `SampleAdaptive` za SPLINE + testovi T-S1–T-S8 |
| W2 | verzije 7, identiteti r7 (zaštitni testovi) |
| W3 | R0 blagoslov 6 crteža, provjera ostalih 147, vrijeme ≤ 1,5× |
| W4 | commit (W1–W3 zajedno) uz odobrenje; zapis provedbe u ovom odjeljku |

**Odluke vlasnika prije W1:** zabilježene u §16.20.8.

**Status:** plan; provedba NO-GO do zasebnog GO-a. Kod, testovi, R0 i verzije nisu mijenjani.

#### 16.20.8 Odluke vlasnika (2026-10-19)

1. **Granica 4096 tetiva po SPLINE-u ostaje.** Ne povećava se unaprijed (S1/S3 trebaju ≈ 1100). SPLINE kojem bi za
   dokazanu ogradu trebalo više od 4096 tetiva odbija se s razlogom (`UNSUPPORTED_ENTITY`); grublja aproksimacija se nikad
   ne prihvaća tiho.
2. **SAT intcurve je izdvojen iz B1** (zasebna stavka B1-SAT). B1 obuhvaća DXF i DWG SPLINE: racionalne, periodične,
   zatvorene i pod INSERT transformacijama.
3. **ε = tolerancija/2** (tolerancija 0,01 mm, ε = 0,005 mm), kao v5.1. Konačna provjera mora potvrditi stvarnu
   Hausdorffovu udaljenost ≤ 0,01 mm; procjena algoritma ili uzorkovanje nisu dokaz.

#### 16.20.9 Provjera ograde prije W1

**Pretpostavke (eksplicitno):**

- A1 — stupanj p ≥ 1; broj čvorova = n + p + 1; čvorovi nepadajući; domena [k_p, k_n] s k_p < k_n (inače
  `DEGENERATE_ENTITY`, kao danas).
- A2 — racionalni: sve težine w_i > 0 i konačne (inače `DEGENERATE_ENTITY`). Bez te pretpostavke ne vrijede ni
  konveksna ljuska za C ni donja granica nazivnika w.
- A3 — ograda se računa nad **istim** podacima koje koristi evaluator (`NurbsCurve`, uključujući periodični zapis proširen
  s `ExtendPeriodic`), pa vrijedi za krivulju koju aplikacija stvarno uzorkuje.
- A4 — transformacija: linearni dio M (INSERT, OCS, jedinice) djeluje na C″ linearno, (M·C)″ = M·C″, pa je
  |(M·C)″| ≤ σ_M·M_j; translacija ne utječe na C″. Za racionalni slučaj vrijedi isto (afina slika racionalne krivulje
  je ista racionalna krivulja s transformiranim kontrolnim točkama i istim težinama).

**Lokalnost (neracionalni).** Za u ∈ [k_j, k_{j+1}), k_j < k_{j+1}, od nule su različite samo N_{i,p}(u) za
i = j − p … j. Derivacijska formula (16.20.2.1) prenosi to na C′ (D_{j−p} … D_{j−1}, baza stupnja p − 1 nad čvorovima
k_1 … k_{m−1}) i na C″ (E_{j−p} … E_{j−2}, baza stupnja p − 2 nad k_2 … k_{m−2}). Te bazne funkcije su nenegativne i
na rasponu daju zbroj 1 (particija jedinice za stupanj ≥ 0), pa je C″(u) konveksna kombinacija tih E_i i
|C″(u)| ≤ M_j. Za p = 2 je C″ po rasponu konstantna (= jedan E_i); za p = 1 je C″ = 0. Raspon je poluotvoren; na
čvoru k_{j+1} krivulja je neprekinuta (C⁰), pa ograda tetive (koja koristi samo |C″| na otvorenom rasponu i
neprekinutost na zatvorenom) vrijedi i kad je C″ na čvoru prekinuta (višestruki čvorovi).

**Rubni slučajevi:** rasponi nulte duljine (višestruki čvorovi) se preskaču; član E_i s nultim nazivnikom je 0 jer je
pripadna bazna funkcija identički 0; M_j = 0 daje jednu tetivu (dio je pravac); zatvoreni i periodični SPLINE nemaju
poseban slučaj u ogradi (domena je ista), segment zatvaranja je točan (spaja posljednju i prvu točku koje su na
krivulji).

**Racionalna ograda** (16.20.3) koristi samo A2 i konveksne ljuske nad rasponom: w ≥ w_min,j, |C − O_j| ≤ R_j,
|A′|, |w′|, |A″|, |w″| ≤ maksimumi derivacijskih točaka homogene krivulje na rasponu, i identitete
C′ = (A′ − w′C)/w, C″ = (A″ − 2w′C′ − w″C)/w (iz A = w·C), sve uz isto lokalno ishodište O_j.

**Numerička provjera implementacije ograde** (`artifacts/c6/b1/b1verify2.py`, vlastiti de Boorov evaluator, druga
derivacija konačnim razlikama; provjera, ne dokaz): 3061 raspon u 600 slučajnih krivulja (stupanj 2–5; clampani,
neclampani i s višestrukim unutarnjim čvorom; neracionalni i racionalni, težine 0,1–5; koordinate do ±10⁴) —
**0 kršenja** |C″| ≤ M_j (tolerancija konačnih razlika 10⁻³); najveći omjer |C″|/M_j: neracionalni 1,0 (ograda je
točna za p = 2 i na rubovima raspona), racionalni ≤ 0,99.

**Ograničenje referentnog alata (nalaz):** ezdxf `BSpline` u ovoj provjeri **ne evaluira ispravno neclampane** vektore
čvorova (razlika prema de Booru do 10¹¹ za slučajne neclampane podatke; `b1_ezdxf_neclampano.out.txt`). DXF zapisi
S1_Closed, S2_rational i S3_periodic_deg2 su **clampani** (k_0 = … = k_p), pa se ezdxf i de Boor na njima slažu
(≤ 1,4·10⁻¹² mm) i rezultati S0/S0b ostaju valjani. Za testove B1 s neclampanim podacima (DWG periodični put,
`ExtendPeriodic`) referenca mora biti vlastiti evaluator ili clampani ekvivalent, ne ezdxf.

#### 16.20.10 W1 — priprema (za zasebno odobrenje; ništa nije implementirano)

- **Nova datoteka** `src/Inostvor.Import.Common/SplineTessellation.cs` (internal): `TryParameters(NurbsCurve, Matrix3x2d,
  TransformEnvelope, ε, out List<double> u, out string? razlog)` — po rasponu M_j (16.20.2/16.20.3), m_j sigurnim
  izračunom (16.20.2.5), zbroj > 4096 → odbijanje; σ̄_M iz `SafeTessellation.SigmaUpper` uz ovojnicu kao elipsa.
- **`NurbsCurve`**: internal pristup podacima (stupanj, čvorovi, točke, težine) i evaluacija u zadanim parametrima
  (postojeći `Evaluate`); bez promjene evaluacije.
- **`CadConversion`**: SPLINE (oba slučaja: `PeriodicOnePeriod` i standardni) koristi novi put umjesto
  `SampleSpline`/`SampleAdaptive`; `SampleAdaptive` ostaje za SAT intcurve (odluka 2). Zatvoreni: posljednja točka se ne
  ponavlja, segment zatvaranja kao danas (`BuildSampledSegments`).
- **Testovi:** T-S1–T-S8 (16.20.6), reference vlastitim evaluatorom za neclampane podatke; postojeći R2/R3 testovi
  koji fiksiraju broj uzoraka SPLINE-a ažuriraju se kao namjerna promjena (B), uz popis.
- **Vrata W1:** build bez upozorenja; svi testovi zeleni osim R0 na točno 6 SPLINE crteža (§16.20.5); stvarni izlaz za
  S1/S3 (DXF i DWG) izmjeren kao S0b: dH ≤ 0,01 mm (cilj ≤ 0,005 mm za segmentaciju); `.sln` i lock nepromijenjeni.


#### 16.20.11 W1 — provedba i razine jamstva (2026-10-19; necommitano dok vlasnik ne odobri)

- **Dokazano (razina 1):** ograda segmentacije u egzaktnoj aritmetici nad pohranjenim podacima (16.20.2, 16.20.3).
- **Dokazano uz provjeru u izvršavanju (zaokruživanje ograde i koraka, `artifacts/c6/w1/zaokruzivanje-analiza.md`):**
  - R-1: svi međurezultati ograde moraju biti 0 ili u [2⁻⁵⁰⁰, 2⁵⁰⁰]; inače `UNSUPPORTED_ENTITY` („ograda zakrivljenosti
    izvan podržanog numeričkog raspona“). Pod tim uvjetom vrijedi relativni model pogreške.
  - Neracionalni M̂_j ≥ M*_j (dokaz u analizi §1).
  - R-2: racionalna ograda uključuje apsolutni član za zaokruživanje homogenih točaka (4p·u·max‖Ĥ‖₁/min den1 u |A′|,
    2(p − 1)·taj član/min den2 u |A″|); relativne pogreške pokriva završni faktor 1 + 2⁻⁴⁰ (monotonost formule).
  - R-3: stvarni izračunati koraci parametara provjeravaju se a posteriori prema Δ̂_j; neuspjeh → m_j + 1 (najviše 4 puta),
    zatim odbijanje („koraci parametra ne mogu se dokazati unutar ograde tetive“). Granica 4096 ostaje.
- **Nije dokazano (razina 2, R-4 odgođen):** pogreška evaluacije točaka (de Boor, racionalno dijeljenje) i svjetske
  transformacije; σ̄_M je procjena kao u v5.1 (`SafeTessellation.SigmaUpper`). **Ukupna geometrijska tolerancija
  ≤ 0,01 mm se ne tvrdi.**
- **Izmjereno (empirija):** stvarni izlaz S1/S2/S3 (DXF i DWG) dH ≤ 0,005 mm.
- **Testovi W1:** T-S1–T-S8 (`R52SplineTessellationTests`), R-1–R-3 (`R53SplineRoundingTests`); RGD3 v3 (parovi sa
  splineom: certifikat poligona — jednostavnost egzaktno, orijentacija, Fréchet δ⁺ ≤ 0,05 mm, granica površine
  2δL + πδ² kao sekundarna provjera; `PolygonCertificate`, `PolygonCertificateTests`); ažurirani (B) testovi i snimka
  `dxf-characterization.json` (4 unosa) prema `artifacts/c6/w1/w1-biljeske.md`.
- **Odluka vlasnika (2026-10-19):** R-1 GO (numerička domena prikazanih izračuna ograde), R-2 GO (dopunjena racionalna
  ograda i dokaz, `artifacts/c6/w1/zaokruzivanje-analiza.md` §7–§10), R-3 GO (provjera stvarnih koraka; uvjetno na σ̄ i
  M). R-4, σ̄_M i ukupno jamstvo ≤ 0,01 mm: NO-GO / nedokazano. W2, W3 i commit: nisu odobreni. *[Dopuna 2026-10-23: W2, W3 i commit
  naknadno su odobreni i provedeni, vidi sljedeću natuknicu (2026-10-22) i commit 19b60ec; R-4 i σ̄_M dokumentirani su kao prihvaćeni
  numerički rizik (§16.20.13, §16.20.14); ukupno jamstvo ≤ 0,01 mm i dalje se ne daje. Gornji tekst opisuje stanje u trenutku zapisa.]*
- **Provedba W2–W4 (2026-10-22, vlasnik: GO W1 uz R-4 kao dokumentirani prihvaćeni rizik, GO W2/W3, commit nakon
  završnog gatea):** W2 — `CadConversionRules.Version` i oba `ConversionRulesVersion` 6 → 7, identiteti `@r7`,
  `PipelineVersion` 11; zaštitni testovi ažurirani. W3 — selektivni R0 blagoslov točno 6 crteža (grunf_boljenesto,
  grunf_hajduk, hajduk_210x210, sub_93x51, spline_closed, spline_wave; 12 zapisa + 6 redaka), ostalih 147 bajtno isto;
  `tools/bless-r0.ps1`: popis 6 datoteka i izuzeće samo `References/R3/dxf-characterization.json` iz provjere ulaza.
  Vrijeme (A/B u istoj sesiji, HEAD 4a1199c prema B1): najveći omjer medijana 1,414 (S2_rational.dwg) ≤ 1,5; grunf
  0,86–0,87. Završni gate: build i svi testovi zeleni, `.sln` i lock nepromijenjeni.

#### 16.20.12 B1-SAT — mjerenje (2026-10-23; vlasnik: GO samo za mjerenje i ovaj upis; bez promjene koda)

- **Predmet:** SAT intcurve u REGION entitetima i dalje ide kroz `SampleAdaptive` (odluka 2, 16.20.8); ovo je samo mjerenje.
- **Uzorak:** `tests/TestData/ByVendor/LUBANJA_sub_200x190.dxf` — 14 REGION entiteta, 24 intcurve (sve `nubs`, stupanj 3,
  4 kontrolne točke), 3054 izvezena segmenta REGION-a.
- **Metoda:** referentna krivulja iz SAT zapisa (vlastiti de Boor, 4001 točka); dH u oba smjera (krivulja → poligon i
  poligon → krivulja, segmenti čiji su oba kraja unutar 1e-6 mm od krivulje). `artifacts/c6/sat/` (`sat_intcurve.py`,
  `sat-rezultat.md`, `sat_intcurve.out.txt`).
- **Rezultat:** `SampleAdaptive` daje 63 segmenta po krivulji (B1 pravilo bi dalo 7–23). dH od 0,000050 do 0,000598 mm;
  **najveće izmjereno odstupanje 0,000598 mm** (intcurve 21), tj. ispod praga 0,005 mm.
- **Zaključak:** SAT intcurve ostaje na `SampleAdaptive` kao **dokumentirana, otvorena stavka**. Mjereno na jednoj
  datoteci (jedini SAT/REGION uzorak u TestData); to nije dokaz za opće SAT krivulje niti jamstvo tolerancije. Kod,
  testovi i R0 nisu mijenjani.

#### 16.20.13 R-4 — analiza pogreške evaluacije točaka (2026-10-23; vlasnik: GO samo za upis u plan; bez promjene koda)

- **Predmet:** pogreška |fl(C(u)) − C(u)| de Boorove evaluacije (`NurbsCurve.DeBoor`, `DeBoorRational`) i svjetske transformacije.
  Pogreška parametra ne ulazi ovdje (vrh leži na krivulji u stvarnom û; korake pokriva R-3).
- **Skicirana ograda** (u = 2⁻⁵³, M = najveća apsolutna koordinata lokalnih kontrolnih točaka, `artifacts/c6/r4/r4-prijedlog.md`):
  neracionalno ≤ 8·p·u·M; racionalno ≤ 16·p·u·M·(Wmax/Wmin) + u·M; svjetska transformacija ≤ 3u(|A|₁·M + |t|) po koordinati.
- **Empirijska provjera** (double naspram egzaktnog računa nad istim ulazima, `r4_evaluacija.py`):
  - neracionalno: 3120 otvorenih splineova iz TestData, 0 prekoračenja, najveći omjer izmjereno/ograda 0,24, najveća pogreška
    4,1e-13 mm;
  - racionalno (zasebna skupina, sintetički slučajevi p = 2–4, Wmax/Wmin do 1e6): 16 924 evaluacije, 0 prekoračenja, najveći
    omjer 0,061.
- **Opseg zaključka:** rezultati su empirijska potvrda samo u ispitanim slučajevima, ne dokaz ograde za sve ulaze. Izvod je
  skica (bez potpune indukcije po razinama) i pretpostavlja R-1, w > 0 i da JIT ne spaja množenje i zbrajanje (FMA) — ta
  pretpostavka nije provjerena. Periodički splineovi nisu ni izvedeni ni mjereni. σ̄_M i ukupna tolerancija ≤ 0,01 mm izvan su obuhvata.
- **Status:** R-4 ostaje prihvaćeni numerički rizik; ograda nije formalno dokazana i ne predstavlja dokaz ukupne geometrijske
  pogreške ≤ 0,01 mm. Kod, testovi, R0 i verzije pravila nisu mijenjani.

#### 16.20.14 σ̄_M — analiza (2026-10-23; vlasnik: GO samo za upis u plan; bez promjene koda)

- **Predmet:** `SafeTessellation.SigmaUpper` — gornja ocjena spektralne norme σ(M) linearnog dijela ukupne matrice; svjetsko
  odstupanje ≤ σ(M) · lokalno odstupanje. σ̄ = (Q̂ + R̂)(1 + 2⁻⁴⁸) + 4,5·10⁻¹³ · chainLinearNorm (`artifacts/c6/sigma/sigma-analiza.md`).
- **A (matematički dokazivo):** σ_max = Q + R egzaktno za svaku realnu 2×2 matricu, uključujući zrcaljenja.
- **B (skica uz mjerenje):** uz D6 pogreška izračuna Q̂, R̂ je do oko 6u i pokrivena je faktorom 1 + 2⁻⁴⁸, pa σ̄ ≥ σ(M̂), gdje je
  M̂ izračunata ukupna matrica kojom se točke transformiraju. Nije formalan dokaz. Mjereno: 2800 lanaca (dubina 1–32), σ̄/σ(M̂)
  min 1 + 4,5·10⁻¹³, bez slučaja < 1 (bez κ-člana min 1 + 3,3·10⁻¹⁵, također bez slučaja < 1).
- **C (inženjerska procjena):** M̂ ≠ M* (egzaktni umnožak pohranjenih faktora) zbog zaokruživanja kompozicije i cos/sin; razliku pokriva
  κ-član. Mjereno: bez κ-člana σ̄/σ(M*) min 1 − 1,0·10⁻¹³, s κ-članom min 1 + 4,5·10⁻¹³ (rezerva oko 4,5×). To je pomak/skala krivulje
  prema idealnom lancu, ne odstupanje tesselacije; vrijedi jednako za sve entitete.
- **Pretjerana ocjena:** u ekstremnim lancima (dubina do 32, jaka kraćenja) σ̄/σ do 6,8·10⁴ (samo više tetiva); u realističnim lancima ≈ 1.
- **Status:** dio C σ̄_M ostaje prihvaćeni numerički rizik; B nije formalno dokazan. Ukupna tvrdnja ≤ 0,01 mm se i dalje ne daje.
  Kod, testovi, R0 i verzije pravila nisu mijenjani.

#### 16.20.15 O-2 — DXF lukovi elipse s polarnim krajevima: mjerenje i odluka (2026-10-23; vlasnik: opcija 3, bez promjene koda)

- **Predmet:** DXF ELLIPSE sprema krajeve luka kao parametar t; netDxf ih izlaže kao polarne kutove (stupnjevi), a uvoz ih vraća u
  parametar `t = atan2(a·sin θ, b·cos θ)` (`CadConversion.ToParameter`). Povratna pretvorba pojačava grešku s ρ = a/b (F13).
  DWG put nije pogođen (čita izvorni parametar). Pune elipse nemaju krajeve (za njih ostaje samo O-1).
- **Mjerenje** (simulacija u double, `artifacts/c6/o2/o2_mjerenje.py`; nije formalan dokaz):
  - stvarni lukovi elipse u TestData (25 krajeva, ρ između 2,0 i 2,5): |Δt| ≤ 8,9·10⁻¹⁶ rad, greška pozicije kraja ≤ a·|Δt| ≤ 3,7·10⁻¹⁴ mm;
  - sintetički slučajevi (a = 1000 mm): greška linearna u ρ, približno 4,7·10⁻¹⁶·K mm, K = a²/b (ρ = 10⁶ → 5·10⁻⁷ mm; ρ = 10⁹ → 4,7·10⁻⁴ mm).
- **Ograničenja i preostali rizik:** simulacija ne pokriva netDxf-ovu vlastitu pretvorbu parametra u kut (δ_dir, vezano uz O-1), pa je
  ocjena donja (optimistična). Ograda iz teorema G / F13 je uvjetna (P3a, P3b, L1, L2 nisu zatvoreni). Domena D1–D5 ne ograničava ρ
  (b ≥ 10⁻⁶ mm): teorijski najgori slučaj (K do 10¹⁸ mm) nije pokriven mjerenjem ni ogradom; u rezanju lima nije očekivan.
- **Odluka vlasnika:** opcija 3 — dokumentirani prihvaćeni rizik; entiteti se i dalje uvoze v5.1 uzorkovanjem bez jamstva. Opcije
  provjere po entitetu (prag K) i čitanja izvornog parametra nisu odobrene (mijenjaju kod i pravila r8). O-1, T-P i pregled C6 r8
  ostaju otvoreni. Kod, testovi, R0 i verzije pravila nisu mijenjani.

#### 16.20.16 O-1 — netDxf izvedene vrijednosti ELLIPSE-a: mjerenje i odluka (2026-10-23; vlasnik: dokumentirani prihvaćeni rizik, bez promjene koda)

- **Predmet:** DXF put preuzima od netDxf 3.0.1 `MajorAxis`, `MinorAxis`, `Rotation`, `StartAngle`, `EndAngle` (`NetDxfCadReader`).
  DWG put čita izvorne vrijednosti (`CadEllipseAxisForm`) i O-1 ga ne pogađa.
- **Mjerenje** (`artifacts/c6/o1/`: izvoz netDxf vrijednosti u punoj preciznosti naspram izvornog zapisa čitanog ezdxf-om; empirijska potvrda,
  ne dokaz): 30 elipsi na najvišoj razini u 9 datoteka. Središte, velika os, mala os i rotacija bitovno su jednaki izvornom zapisu
  (razlika 0). Krajevi luka (polarni kut naspram kuta iz izvornih parametara) razlikuju se najviše 5,7·10⁻¹⁴ stupnjeva; odstupanja veća
  od 10⁻⁹ nema. Preostala razlika je istog oblika kao O-2 (pojačanje s ρ u `ToParameter`), vidi §16.20.15.
- **Ograničenja:** elipse unutar blokova nisu obuhvaćene izvozom i nisu izmjerene (`LUBANJA_VW` 4, `ellipse_in_block_2018` 1; uvoz ih čita
  preko INSERT-a). Normale različite od +Z i druge verzije netDxf-a nisu ispitane. Izvorni kod netDxf-a nije pregledan. Rezultat je
  empirijska potvrda za ispitani uzorak, ne dokaz za sve ulaze.
- **Odluka vlasnika:** pretpostavka P-n (netDxf vraća vrijednosti iz zapisa uz najviše zaokruživanje reda ulp) ostaje **prihvaćeni rizik**;
  mjerenje je podupire, ali je ne dokazuje. O-1 se ne zatvara kao matematički dokazana stavka. Čitanje izvornog DXF zapisa nije odobreno.
  O-2 ostaje zasebno zatvoren (§16.20.15). T-P i pregled C6 r8 ostaju otvoreni. Kod, testovi, pravila r8, identiteti i R0 nisu mijenjani.

#### 16.20.17 T-P — test pretpostavke P-s: mjerenje (2026-10-23; vlasnik: GO samo za upis u plan; bez promjene koda)

- **Predmet:** P-s (§16.19.5.1): |`Math.Cos`(x) − cos x| ≤ 2⁻⁵⁰ i |`Math.Sin`(x) − sin x| ≤ 2⁻⁵⁰ za binary64 x s |x| ≤ 128 rad, i za kutove
  rotacije. Domena je kontinuum, pa test samo traži protuprimjer; ne dokazuje P-s.
- **Mjerenje** (`artifacts/c6/tp/`: izvoz bitova `Math.Cos`/`Math.Sin` iz .NET-a, provjera mpmath referencom od 120 bita): 864 363 točke —
  rubovi domene ±128 i ±64 s okolinom od 16 ulp, okolina k·π/2 za k = −81…81 (±8 ulp), kutovi rotacije 0…360° (korak 0,5° i 0,001°,
  pretvoreni kao `DegToRad`), 400 000 slučajnih točaka u [−128, 128] i 100 000 u [−2π, 2π] (deterministički generator).
  Najveće odstupanje `Math.Cos` 9,4·10⁻¹⁷ (0,106 granice 2⁻⁵⁰), `Math.Sin` 8,5·10⁻¹⁷ (0,096 granice). Protuprimjera nema.
- **Ograničenja:** rezultat vrijedi samo za izmjerenu platformu (.NET 9.0.17, Windows 10.0.26200, X64) i odabrane točke; druge verzije
  runtimea, ARM i Linux nisu ispitani. Nije dokaz za sve x iz domene.
- **Status:** P-s ostaje prihvaćena pretpostavka o platformi; mjerenje je podupire, ali je ne dokazuje. T-P iz popisa obveznih testova
  (§16.19.9, stavka „nije provedeno“) je time proveden kao jednokratno mjerenje (artefakti u `artifacts/`), a ne kao automatizirani test
  u repozitoriju. Kod, testovi, pravila, identiteti i R0 nisu mijenjani. Pregled C6 r8 ostaje otvoren. *[Dopuna 2026-10-23: pregled C6 r8 je
  naknadno obavljen i zapisan u `C6-PROOF.md` (commit 1c6b6ff); F13 ostaje otvoren, Common v6 i C6 ostaju NO-GO. Gornji tekst opisuje
  stanje u trenutku zapisa.]*
