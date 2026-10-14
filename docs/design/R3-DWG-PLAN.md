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
- **Slojevi:** adapter predaje sirove atribute (`IsOn`, `IsFrozen`, verziju datoteke). Pravilo „R13/R14: `IsOn` se ne koristi" živi u `CadConversion` (ADR §10.3).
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
