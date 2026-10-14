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
