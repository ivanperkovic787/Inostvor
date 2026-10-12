# INOSTVOR — plan faza (implementacijski roadmap)

Revizija: **2026-10-11 (d)** — dopuna (c): pravila uređivanja verzionirane DXF kopije u JOB-u (§2.4), nedvosmisleno
značenje spremanja (§2.5), izostavljene konture nakon izmjene (O17), „Spremi kao" odvojen od preusmjeravanja veze
(O19), dva paralelna kolosijeka G i CAD (§7), te što se predlaže zaključati sada (§3.2a). Zamjenjuje sve ranije revizije. Pregled stanja proizvoda je u `ROADMAP-V2.md`; oba dokumenta koriste iste oznake
faza, statusa i definicije dovršenosti (§1).

**Ništa ovdje nije odobreno za implementaciju samim time što je zapisano.** Ritam: inventar → mini-plan → GO → kod +
testovi → gate → ručni smoke → zatvaranje.

## Sažetak

1. **Pravilo geometrije (doneseno):** DXF/DWG = **gola geometrija** dijela. `.ino` / JOB = **proizvodni dio**
   (geometrija + tehnologija + ostali proizvodni podaci). JOB ima **vlastito stanje** geometrije svojih dijelova;
   izvorna datoteka na disku se **nikad ne mijenja automatski**.
2. **Spremanje geometrije iz JOB-a — tri neovisne radnje (§2.5):** (1) **Spremi u JOB** — mijenja samo JOB-ovu kopiju
   (zadano, sigurno); (2) **Spremi u izvornu DXF/DWG datoteku** — mijenja samo original, uz provjeru vanjskih izmjena;
   (3) **Spremi geometriju kao…** — nova datoteka; veza dijela na nju mijenja se **samo zasebnom odlukom**. Spremanje
   JOB-a (`.ino`) i vanjske datoteke su **odvojene radnje**. Ako je izvor izmijenjen izvan INOSTVOR-a nakon uvoza — upozorenje, nikad
   tiho prepisivanje.
3. **INOSTVOR CAD (doneseno):** zaseban radni prostor, funkcionalna i vizualna kopija **AutoCAD LT 2000/2002**
   (izbornici i alatne trake gore, alati lijevo, tamni model-space, svojstva desno, naredbeni redak dolje,
   SNAP/GRID/ORTHO/OSNAP), gumb **CAD**, povratak bez gubitka stanja. Vlastita implementacija.
4. **Dva konteksta CAD dokumenta:** (A) **samostalna datoteka** (Novi, Otvori, Spremi, Spremi kao — bez JOB-a);
   (B) **geometrija dijela u JOB-u** („Uredi" na dijelu) s tri radnje spremanja iz točke 2. Iz (A) postoji
   **Pošalji u aktualni JOB**.
5. **Postojeća arhitektura se koristi, ne duplicira:** JOB već sprema bajtove DXF-a u `.ino` i iz njih gradi dio
   (`PartGeometryResolver` → `NetDxfImporter`). Prijedlog: geometrija dijela u JOB-u je **JOB-ova vlastita kopija
   DXF dokumenta** + provenance izvora; CAD izmjena „Spremi u JOB" zapisuje novu verziju te kopije. Nema paralelnog
   modela geometrije za proizvodnju (odluka O1).
6. **Nalaz iz koda koji mijenja redoslijed:** prije prvog spremanja projekta JOB čita geometriju **izravno iz izvorne
   datoteke na disku**, a pri spremanju kopira njezin **trenutni** sadržaj; izvorna putanja se nakon spremanja ne čuva
   (P7, ❔ nije potvrđeno testom). To je u suprotnosti s pravilom iz točke 1 i rješava se **prije CAD-a** (faza G).
7. Redoslijed (§7): **dva paralelna kolosijeka** — **G** (zaštita i verzije geometrije u JOB-u: G1 → G2 → G3 → G5) i
   **CAD** (C0 + DWG spike → C1 → C2 → C3 → C4, samo nad **samostalnim** datotekama). Spajaju se u **C5** (Uredi dio iz
   JOB-a, tri spremanja, Pošalji u JOB), koji smije početi tek kad su G1–G3 i G5 zatvoreni. CAD tako ne čeka G, a nikad
   ne radi nad nezaštićenom geometrijom JOB-a. Zatim F2 → F5, TEXT, ostatak.

## 1. Zajedničke definicije

### 1.1 Oznake statusa (iste u `ROADMAP-V2.md`)
| Oznaka | Značenje |
|---|---|
| ✅ **Potvrđeno** | Kod u toku aplikacije + automatizirani test + zabilježen zeleni gate (+ smoke za UI). |
| 🟢 **Implementirano, slabije provjereno** | Kod postoji i koristi se; dokaz samo smoke ili djelomičan test. |
| 🟡 **Djelomično** | Postoji dio ili uži opseg. |
| 📝 **Predloženo** | Samo u ADR-u ili roadmapu. |
| ⬜ **Nije implementirano** | Zahtjev postoji, kod ne postoji. |
| ⚖️ **Odluka** | Čeka vlasnika. |
| 🔬 **Istraživanje** | Treba spike. |
| ❔ **Nije potvrđeno** | Dokaz nije pronađen ni opovrgnut; navedeno što bi ga potvrdilo. |

### 1.2 Definicija dovršenosti (DoD)
(1) kriteriji prihvaćanja ispunjeni; (2) novi automatizirani testovi + puni gate zelen (0 grešaka, 0 upozorenja), iz
stvarnog pokretanja; (3) ručni smoke za UI zapisan; (4) PublicAPI i dokumentacija usklađeni; (5) commit.
Format smije biti prikazan kao „spremiv" tek kad prođe §1.3.

### 1.3 Testovi kompatibilnosti formata
- **Round-trip u INOSTVOR-u:** otvori → spremi → otvori = isti entiteti (±1e-6 mm, lukovi ostaju lukovi, slojevi).
- **Vanjska provjera (ručna, zapisana):** datoteka se otvara bez poruke o oporavku u barem dva vanjska alata
  (DXF: npr. LibreCAD, QCAD; DWG: npr. ODA File Converter, DWG TrueView).
- **Bez tihog gubitka:** nemodelirani entiteti (HATCH, REGION, 3DSOLID, nepoznati) se prenose ili se prije spremanja
  prikazuje popis onoga što će se izgubiti (O15).

### 1.4 Izvor dokaza
Zadnji zabilježeni gate: **2586 prolaznih, 0 grešaka, 0 upozorenja** (2026-10-10, vlasnik). Pri izradi ove revizije
**nisu pokretani** build, testovi ni Git. Tvrdnje iz čitanja koda i testova (putanje uz tvrdnju). Podaci o knjižnicama
i licencama iz javnih izvora (2026-10-11) — potvrditi spikeom.

## 2. Model: gola geometrija, kopija u JOB-u, proizvodni dio

### 2.1 Pojmovi
| Pojam | Što je | Gdje | Tko ga mijenja |
|---|---|---|---|
| **Izvorna datoteka** | DXF/DWG (SVG) na disku — gola geometrija | Disk korisnika | Korisnik izvan INOSTVOR-a; INOSTVOR **samo** na izričito „Spremi u izvornu datoteku" |
| **Geometrija dijela u JOB-u** | JOB-ova vlastita kopija gole geometrije (prijedlog: DXF dokument u `.ino`) | `.ino` (+ radna kopija u sesiji) | Uvoz, „Spremi u JOB" iz CAD-a, „Pošalji u JOB" |
| **Provenance** | Izvorna putanja, format, hash izvora pri uvozu / zadnjem usklađivanju | `.ino`, uz dio ili izvor | Uvoz; uspješno „Spremi u izvornu datoteku" |
| **Proizvodni dio (`Part`)** | Geometrija iz JOB-a + tehnologija, količina, stroj, materijal/debljina, nul-točka, izostavljene konture | `.ino` | JOB / CAM |
| **Samostalni CAD dokument** | Interni CAD model otvoren iz datoteke ili nov | Memorija CAD radnog prostora | CAD; sprema se u datoteku |

### 2.2 Pravila (donesena, osim gdje je označen ⚖️)
1. Uvoz u JOB **odmah** stvara JOB-ovu kopiju geometrije; nakon uvoza JOB **ne čita** izvornu datoteku.
2. CAD izmjena dijela u JOB-u mijenja **samo** JOB-ovu kopiju („Spremi u JOB"). JOB ostaje nespremljen (`*`) dok se
   ne spremi `.ino`.
3. Tri radnje spremanja su **neovisne** (§2.5): nijedna ne izvodi drugu implicitno; „Spremi kao" ne preusmjerava vezu
   dijela bez zasebne odluke (O19).
4. Prije „Spremi u izvornu datoteku": usporedi trenutni hash datoteke na disku s hashom iz provenancea.
   - jednak → piši; provenance dobiva novi hash;
   - različit (izmijenjena izvana) → **upozorenje**: Prepiši (uz potvrdu) / Spremi geometriju kao… / Odustani;
   - datoteka ne postoji ili je nedostupna → ponudi Spremi geometriju kao…;
   - DWG izvor a DWG pisanje nije odobreno (F3) → ponudi Spremi kao DXF.
5. DXF/DWG ne nose INOSTVOR tehnologiju. Datoteka spremljena iz INOSTVOR-a uvozi se u bilo koji JOB kroz „Uvezi
   DXF/DWG/SVG…" kao novi `Part`; tehnologija prema postojećim pravilima (ADR-033/034/031: klasifikacija pri uvozu,
   kompatibilnost materijal + debljina). Ne traži se izvorni JOB.
6. Poslani/uvezeni dio se **ne** ažurira sam kad se izvorna datoteka ili samostalni CAD dokument promijeni.
   Ažuriranje je izričito (⚖️ O3: „Ponovno uvezi iz izvora" / „Pošalji ponovno").
7. Izmjena izvorne datoteke izvan INOSTVOR-a otkriva se najmanje u trenutku pravila 4; prikaz stanja „izvor
   promijenjen" u JOB-u je zasebna stavka (G4, ⚖️ O18).

### 2.3 Postojeće stanje u kodu (provjereno čitanjem)
- Geometrija DXF dijela gradi se **svaki put iz datoteke**: `Core/Services/PartGeometryResolver.ResolveDxf` →
  `_importer.Import(dxf.SourcePath)`; `PartProcessor.Process` zove resolver. Rezultat se kešira po fingerprintu
  (`CachingPartProcessor` u `Core/Services/PartFingerprintService.cs`; fingerprint = `DxfSourceId` + **Sha zapisan pri
  uvozu**).
- Pri uvozu: `JobViewModel.AddDxfPartCore` → `ProjectDxfSource.Create(FileName, filePath, sha)` — `SourcePath` je
  **izvorna putanja na disku**.
- Pri spremanju: `ProjectStore.SaveAsync` kopira bajtove iz `SourcePath` u `dxf/<FileName>` i u dokumentu zamjenjuje
  `SourcePath` imenom unosa — **izvorna putanja se ne čuva**. Pri učitavanju: raspakiranje u privremeni direktorij.
- Posljedica (P7, ❔): između uvoza i prvog spremanja JOB ovisi o izvornoj datoteci; ako se ona izvana promijeni,
  sljedeći promašaj cachea (npr. promjena tehnologije) učitava **novu** geometriju uz **stari** Sha, a spremanje
  kopira izmijenjeni sadržaj. Ako se datoteka obriše, obrada pada. Nakon spremanja izvorna lokacija je izgubljena —
  „Spremi u izvornu datoteku" danas ne bi znala kamo.
- Geometrija dijela danas se **ne može** mijenjati neovisno o DXF bajtovima; mijenjaju se samo nul-točka
  (`OriginOffset`), rotacija pripreme, izostavljene konture i proizvodni podaci.
- Dobro za iskoristiti: `.ino` već nosi bajtove DXF-a po izvoru; fingerprint po Sha; `UndoCoordinator` snima
  `DxfSources` i `Parts`.

### 2.4 JOB-ova kopija kao verzionirani DXF — je li dovoljna za uređivanje? (analiza za O1)
Zaključak iz čitanja koda: **da, uz invarijantu nepromjenjivih verzija.** Postojeći put (`ProjectDxfSource` →
`PartGeometryResolver` → `NetDxfImporter` → konture; fingerprint = `DxfSourceId` + Sha; `UndoCoordinator` snima
`DxfSources` i `Parts`) podnosi izmjenu geometrije ako se poštuje sljedeće:

1. **Verzija je nepromjenjiva.** „Spremi u JOB" nikad ne prepisuje postojeće bajtove. Zapisuje **novu** datoteku u
   radnu mapu sesije i **novi** `ProjectDxfSource` (novi Id, novi Sha); dio dobiva `DxfSourceId` nove verzije.
   Prepisivanje na mjestu bi razbilo Undo (stara snimka bi pokazivala na Sha koji više ne odgovara bajtovima).
2. **Fingerprint i cache:** novi `DxfSourceId` + Sha mijenjaju `PartProcessingFingerprint` → promašaj
   `CachingPartProcessor`-a i base-toolpath cachea → nova obrada i putanja. Stare stavke cachea ostaju valjane za
   stare verzije (nema ručne invalidacije).
3. **Undo/Redo:** „Spremi u JOB" = jedan korak `UndoCoordinator`-a (prijelaz `DxfSourceId` dijela). Undo vraća
   prethodnu verziju; datoteka stare verzije **mora ostati** u radnoj mapi do kraja sesije (ne briše se dok je
   dohvatljiva iz povijesti).
4. **Spremanje projekta:** danas `ProjectStore.SaveAsync` piše **sve** `DxfSources` (nema čišćenja). Dodaje se
   čišćenje: pišu se samo verzije na koje pokazuje neki dio; nereferencirane se ne pišu. Povijest Undo-a ionako ne
   preživljava zatvaranje projekta.
5. **Provenance ide uz dio, ne uz verziju:** izvorna putanja, format i hash izvora pri uvozu / zadnjem usklađivanju
   (G3) ostaju isti kroz sve JOB verzije, dok se ne promijene izričitom radnjom (Spremi u izvornu, Poveži s datotekom).
6. **Nesting:** promijenjena geometrija mijenja obris komada na limu; postojeći placementi ostaju, a sudar/izlazak se
   prijavljuje postojećim oznakama problema (bez automatskog preslagivanja).
7. **Granica vjernosti:** CAD model se puni iz JOB-ove kopije jednom po otvaranju i serijalizira jednom po „Spremi u
   JOB" — ne gomila se gubitak kroz ponovljene izmjene. Entiteti koje uvoz tesellira (SPLINE, ELLIPSE) ili ne modelira
   prije spremanja se prijavljuju (O15): spremanje ih zamjenjuje tesellacijom ili ih izostavlja — korisnik to vidi.
8. **Što ostaje otvoreno (🔬 u G5):** veličina radne mape kod mnogo izmjena; brzina netDxf pisanja na velikim crtežima.

Ako se u G5 pokaže da ovo ne vrijedi, alternativa je (b) iz O1 (entiteti u `project.json`) — tada uz novu migraciju.

### 2.5 Značenje spremanja u CAD-u (nedvosmisleno)
| Kontekst | Radnja | Mijenja | Ne mijenja | Napomena |
|---|---|---|---|---|
| Dio iz JOB-a | **Spremi u JOB** (zadano, Ctrl+S) | JOB-ovu kopiju (nova verzija, §2.4) | izvornu datoteku, druge JOB-ove, provenance | JOB postaje nespremljen (`*`) dok se ne spremi `.ino` |
| Dio iz JOB-a | **Spremi u izvornu DXF/DWG datoteku** | samo original na disku (uz provjeru §2.2 t. 4); provenance dobiva novi hash | JOB-ovu kopiju | Ako se želi i u JOB, to je zasebno „Spremi u JOB" (O19) |
| Dio iz JOB-a | **Spremi geometriju kao…** | novu datoteku | original, JOB-ovu kopiju, vezu dijela | Nakon spremanja nudi se zasebno: **Poveži dio s ovom datotekom** (mijenja samo provenance) |
| Samostalni dokument | **Spremi / Spremi kao** | datoteku dokumenta | ništa u JOB-u | — |
| Samostalni dokument | **Pošalji u aktualni JOB** | JOB (novi dio ili, prema O3, zamjena) | dokument i njegovu datoteku | — |

CAD u kontekstu dijela iz JOB-a prikazuje **dva neovisna stanja**: „nije spremljeno u JOB" i „nije spremljeno u
datoteku". Zatvaranje s nespremljenim u JOB pita Spremi u JOB / Odbaci / Odustani; nespremljeno u datoteku se samo
navodi (datoteka je nepromijenjena, ništa se ne gubi).

## 3. Odluke

### 3.1 Donesene
| Odluka | Izvor |
|---|---|
| Pravilo gole geometrije i JOB-ove kopije (§2.2 točke 1–6). | Vlasnik, 2026-10-11 (c) |
| Tri radnje spremanja geometrije iz JOB-a; spremanje JOB-a i vanjske datoteke odvojeno; zadano „Spremi u JOB". | Vlasnik, 2026-10-11 (c) |
| Izvorna datoteka se ne prepisuje tiho; izvana izmijenjena → upozorenje. | Vlasnik, 2026-10-11 (c) |
| CAD = funkcionalna i vizualna kopija AutoCAD LT 2000/2002, gumb CAD. | Vlasnik, 2026-10-11 |
| CAD je izvor geometrije, ne CAM; rezultat je običan `Part`. | ADR-039 I1 + vlasnik |
| Uređivanje nad internim CAD modelom; DXF/DWG su formati datoteke, ne posrednik svake izmjene. | Vlasnik, 2026-10-11 |
| Samostalni CAD dokumenti od prve funkcionalne CAD faze; dva toka (Otvori u CAD-u / Uvezi u JOB) + Pošalji u JOB. | Vlasnik, 2026-10-11 (b) |
| DWG se ne prikazuje kao spremiv bez prolaska §1.3; SVG nije nativni format spremanja. | Vlasnik, 2026-10-11 (b) |
| G-kod nije izvor istine. TEXT je izvor geometrije; stencil mostići zasebno prihvatljivi. | Vlasnik |

### 3.2 Čekaju vlasnika
| # | Odluka | Blokira | Opcije → preporuka |
|---|---|---|---|
| O1 | Oblik JOB-ove kopije geometrije | G2, G5, C5 | (a) **verzionirani DXF u `.ino`** uz invarijantu nepromjenjivih verzija (§2.4) — postojeći put, bez novog modela. (b) entiteti u `project.json` (novi `PartSourceKind`) — paralelni put do kontura i nova migracija. → ✅ **(a) DONESENO 2026-10-11** (vlasnik, nakon G5: 2629/0). |
| O2 | Identitet izvora u `.ino` | G1 | Unos po Id-u (`dxf/<Id>.dxf`), `FileName` samo za prikaz, migracija starih → **da**. |
| O3 | Ažuriranje dijela iz izmijenjenog izvora | C5, G4 | Izričito „Ponovno uvezi iz izvora" / „Pošalji ponovno" s izborom zamijeni (isti `Part.Id`, tehnologija, količina) ili novi dio → **da, bez automatike**. |
| O4 | Tehnologija nakon izmjene TEXT-a | T3 | Ostaje → **da**. |
| O5 | Stencil mostići, prag oštrog kuta | T5 | ≥ 150° unutarnji kut; širina iz tehnologije. |
| O6 | Zadana strategija lima u profilu | R2 | Da, „red po red". |
| O7 | Izostavljena rupa u nestingu (ručno postavljanje) | B2 | Metal — **proizvodna odluka, nije donesena**. |
| O8 | Naziv stroja u naslovu grupe | B1 | Iz biblioteke + oznaka razlike. |
| O9 | Desni klik u CAD-u | C2 | Enter/kontekst; pan srednjom tipkom (samo CAD). |
| O10 | Undo | C1, C5 | Samostalni CAD dokument: vlastita povijest. Uređivanje dijela iz JOB-a: povijest CAD sesije za pojedine naredbe; „Spremi u JOB" = **jedan korak JOB-a**. |
| O11 | TEXT ↔ CAD | T | TEXT nakon C5; T1 ranije. |
| O12 | DXF/DWG knjižnica | C1, F2 | Spike: netDxf (MIT, DXF 2000–2018) + ACadSharp (MIT, beta) za DWG; procijeniti ACadSharp za oba. |
| O13 | DWG spremanje | F3 | Samo ako AC1018 i AC1032 prođu §1.3; inače samo čitanje + Spremi kao DXF. ODA SDK (komercijalan, godišnja članarina) zasebna odluka; LibreDWG (GPLv3) se ne preporučuje. |
| O14 | SVG knjižnica i mjerilo | F4 | Uvoz putanja s potvrdom mjerila; knjižnica nakon provjere licence (Svg.Skia MIT, ovisnosti dijelom MS-PL) ili vlastiti parser. |
| O15 | Nemodelirani entiteti pri spremanju | C1 | Prenositi; inače popis prije spremanja. Nikad tihi gubitak. |
| O16 | DWG/SVG uvoz u JOB | F5 | **DWG odlučeno (2026-10-12, ADR-047 §10.2):** JOB čuva izvorne DWG bajtove (`ProjectDxfSource.Format`), izmjena geometrije stvara DXF verziju. SVG otvoreno. |
| O17 | Izostavljene konture nakon izmjene geometrije | C5 | Činjenica iz koda: `ContourBuilder` dodjeljuje Id redom (`nextId++` po sloju i lancu), pa svaka izmjena može pomaknuti Id-eve **i nepromijenjenih** kontura. Opcije: (a) poništiti sve uz upozorenje; (b) **preslikati po geometrijskom potpisu** — kontura čiji se normalizirani potpis (vrsta, zatvorenost, gabarit, duljina, vrhovi zaokruženi na toleranciju) nalazi u novoj geometriji ostaje izostavljena; izostavljene konture koje su promijenjene ili obrisane navode se korisniku. → **(b)**; (a) samo ako se potpis pokaže nepouzdanim (test u C5a). |
| O18 | Prikaz „izvor promijenjen" u JOB-u | G4 | Provjera hasha pri otvaranju projekta i na zahtjev; samo oznaka + naredba „Ponovno uvezi" (O3); nikad automatski. |
| O19 | Odnos tri radnje spremanja | C5 | Revidirano prema vlasniku: radnje su **neovisne** (§2.5) — „Spremi u izvornu" ne piše u JOB, „Spremi kao" ne mijenja ni JOB ni vezu; „Poveži dio s ovom datotekom" je zasebna radnja. → **neovisne**. |

### 3.2a Što se predlaže zaključati sada, a što ne
- **Predlaže se za odobrenje sada (omogućuje G1–G4 i spike):** O2 (identitet po Id-u); pravila §2.2 i §2.5; O18
  (samo oznaka, bez automatike); O19 (neovisne radnje); smjer O1(a) uz uvjet potvrde u G5.
- **Ostaje otvoreno do svoje faze:** O3 (ponovni uvoz/slanje — prije G4/C5c), O17 (u C5a uz test potpisa), O10 (C1),
  O12/O13 (nakon DWG spikea), O14 (F4), O15 (C1), O16 (F5), O9 (C2), O4/O5/O11 (T), O6 (R2), O7/O8 (B).

### 3.3 Istraživanja (🔬)
R-1 trošak Undo snimki (JOB i CAD); R-2 XamlCompiler (P4) i velik CAD XAML; R-3 DXF R12; R-4 DXF/DWG knjižnice
(verzije, entiteti, lukovi, blokovi, bulge, nepoznati entiteti, stabilnost beta paketa, licenca; javno: ACadSharp MIT,
2.3.x-beta, DWG pisanje označeno za AC1014/1015/1018/1024/1032, preporuka AC1018, ranije upozorenja o oporavku
datoteke; netDxf MIT, DXF 2000–2018, ne čita REGION/SURFACE/3DSOLID); R-5 jednolinijski fontovi; R-6 kolizija leadova
sa susjednim komadima; R-7 SVG podskup i mjerilo.

### 3.4 Tijekom implementacije
Imena, raspored projekata, ikone (vlastite vektorske), aliasi izvan obveznog popisa, boje tamnog model-spacea,
tolerancije u pikselima, zadana DXF verzija spremanja (prijedlog AutoCAD 2000/2004).

## 4. Polazno stanje (provjereno čitanjem koda)

| Područje | Status | Dokaz |
|---|---|---|
| Model dijela | ✅ | `Core/Model/Project/Part.cs`: `PartSourceKind { Dxf, Shape }`. |
| Gradnja geometrije DXF dijela | ✅ (iz datoteke) | `PartGeometryResolver.ResolveDxf` → `IDxfImporter.Import(SourcePath)`. |
| Kopija DXF-a u `.ino` | ✅ uz rizike P5, P7 | `ProjectStore.SaveAsync`/`LoadAsync`; `ProjectStoreTests.RoundTrip_DokumentIDxfBajtoviOcuvani`. |
| Izvorna putanja nakon spremanja | ⬜ | `SourcePath` zamijenjen imenom unosa pri spremanju. |
| Neovisnost JOB-a o izvornoj datoteci prije prvog spremanja | ❔ (vjerojatno ne) | P7. |
| Mijenjanje geometrije dijela neovisno o DXF bajtovima | ⬜ | Nema puta osim zamjene izvora. |
| Fingerprint i cache | ✅ | `PartFingerprintService.Compute`, `CachingPartProcessor`; `PartFingerprintTests`. |
| Undo/Redo JOB-a | ✅ | `UndoCoordinator`; `UndoCoordinatorTests`. |
| Nespremljene izmjene (projekt) | ✅ | `ProjectSession.IsDirty`, `UnsavedChangesChoice`. |
| JOB uvoz DXF-a | ✅ | `MainViewModel.OpenDxfAsync` → `JobViewModel.AddDxfPart` (dedup po Sha) + klasifikacija. |
| DXF čitanje / stariji DXF | ✅ 2000+ / ⬜ | `NetDxfImporter`; `NetDxfImporterCurveAndInvalidTests.R12_JasnaGreskaBezIznimke`. |
| DXF pisanje geometrije | 🟡 | Samo `NetDxfMarkerExporter`. |
| DWG, SVG | ⬜ | — |
| Radni prostori, canvas, odabir | ✅ | `WorkspaceMode`; `CanvasView`; `ContourSelection`; `SceneRenderer`. |
| Izostavljanje kontura | ✅ | `Part.ExcludedContourIds`; `ContourSelectionTests`. Nesting kolizija ih ne poznaje (P2). |
| Redoslijed rezanja dio/lim | ✅ | `CutOrderStrategyTests`, `SheetCutOrderStrategyTests`; nema zadane strategije lima u profilu. |
| Postprocesori | ✅ Mach3, EC300 · 🟢 UCCNC | golden `mach3_*.tap`, `ec300_basic.tap`; UCCNC bez golden. |
| Nesting | ✅ | N5, N6.0, N6.1. |
| ADR-037 „Uredi" | 🟡 | `PartModuleContextMenu.cs`: `IsEnabled = false`. |
| CAD, TEXT, mostići | 📝 | ADR-039 (PROPOSED). |

## 5. Otvoreni problemi
| # | Problem | Stanje | Rješava |
|---|---|---|---|
| P1 | Stari naziv stroja u naslovu grupe | `ManufacturingGrouping.DisplayName` nad snimkom. | B1 (O8) |
| P2 | Ručno postavljanje u izostavljenu rupu | `PlacedMetal.From` ne poznaje `ExcludedContourIds`. | B2 (O7) |
| P3 | N6.2 dijalog | Nije započet. | B3 |
| P4 | XamlCompiler / traka limova | MSB3073; rizik i za CAD XAML. | B4 / R-2 |
| P5 | Kolizija imena DXF izvora u `.ino` | Unos po `FileName`; raspakiranje s `overwrite: true`. ❔ bez testa. | G1 |
| P6 | Kolizija leadova sa susjednim komadima | Kod nije pronađen. | R3 |
| P7 | **JOB ovisi o izvornoj datoteci do prvog spremanja; izvorna putanja se gubi spremanjem** | §2.3. ❔ bez testa. | G2, G3 |

## 6. Faze

Svaka faza: **cilj · implementira se · nije dio · ovisnosti/rizici · KP · T (automatizirano) · S (smoke) · zatvaranje ·
otključava**.

### G — vlasništvo i identitet geometrije u JOB-u (prije CAD-a)
Temelj za pravilo iz §2: bez njega „Spremi u JOB" i „Spremi u izvornu datoteku" nemaju na čemu stajati.

> **Stanje 2026-10-11:** G1–G4 ✅ zatvoreni — gate 2608 prolaznih / 0 palih, ručni smoke uredan (izvor izmijenjen, obrisan, spremi/otvori bez originala, stari projekt). Kod: `Data/Project/ProjectStore.cs`
> (unos `dxf/<id>/<ime>`, raspakiranje po izvoru, stari duplikati redom), `Data/Project/DxfWorkingCopyStore.cs`
> (radno spremište sesije s bravom), `Core/Model/Project/GeometryProvenance.cs` + `Part.Provenance`,
> `Core/Services/SourceChangeDetector.cs`, `ViewModels/JobViewModel.cs` (`AddDxfPartCore`, `CheckSources`),
> `PartItemViewModel` (oznaka izvora), `App/Controls/PropertiesView.xaml` (Izvor + Provjeri izvor).
> Testovi: `Data.Tests/GeometryIdentityTests.cs`, `ViewModels.Tests/JobGeometryOwnershipTests.cs`.
> Izvan opsega G4: „Ponovno uvezi iz izvora" (čeka O3).
>
> **G5 (2026-10-11):** ✅ zatvoren — gate 2629 prolaznih / 0 palih (+21 G5 testova); ručni smoke nema (nema UI-a do C5). `JobViewModel.ReplacePartGeometry` + `IDxfWorkingCopyStore.Write`;
> `ToDocument` piše samo referencirane izvore (čisti dokument, nikad disk). Odluke: **D1** zamjena briše sve
> `ExcludedContourIds` i vraća broj (O17 slučajevi pripremljeni u testu, bez preslikavanja); **D2** nul-točka i
> rotacija ostaju; **D3** placement ostaje, bez preslagivanja. Provjereno čitanjem: `Placement.BoundingBox` je
> spremljeni izvedeni podatak — prikaz, pogađanje, izlazak s lima, kolizija, redoslijed rezanja i okvirni odabir
> čitaju okvir preračunat iz trenutnih kontura (`NestingViewModel` „GABARIT SE IZVODI IZ GEOMETRIJE"); spremljeni
> okvir je samo zamjena za dio bez geometrije. Zato se pri zamjeni ne ažurira; test `D3_…` to potvrđuje.
> Layer-2 ključ (`SinglePartFingerprint.ToolpathValidity`) sadrži CAM otisak → nova verzija ga invalidira.
> Atomarnost: zapis i hash prije izmjene; pad obrade → povrat zapisa dijela i izvora, bez koraka povijesti.
> Testovi: `ViewModels.Tests/JobGeometryVersionTests.cs`. **O1(a) prihvaćen kao konačna odluka (vlasnik, 2026-10-11).** C0 DWG istraživanje: `docs/design/C0-DWG-SPIKE.md`.

- **G1 — jedinstveni identitet izvora (P5, O2).** Unos po Id-u, migracija starih projekata.
  KP: dva DXF-a istog imena/različitog sadržaja nakon spremi/učitaj daju ispravne dijelove; stari `.ino` se otvara.
  T: `ProjectStoreTests` (isto ime, različit sadržaj; stari format). S: dva istoimena DXF-a iz dvije mape.
- **G2 — JOB-ova kopija pri uvozu (P7, O1).** Uvoz odmah kopira bajtove u radnu kopiju sesije; resolver čita samo
  kopiju; spremanje kopira iz nje. KP: izmjena ili brisanje izvorne datoteke nakon uvoza ne mijenja dio ni prije ni
  poslije spremanja; Sha uvijek odgovara stvarno korištenim bajtovima. T: uvoz → izmijeni izvor na disku → promijeni
  tehnologiju (promašaj cachea) → geometrija nepromijenjena; isto nakon spremanja; brisanje izvora.
- **G3 — provenance izvora.** Spremaju se izvorna putanja, format i hash pri uvozu (i pri zadnjem usklađivanju).
  KP: nakon spremi/učitaj provenance je dostupan; stari projekti bez provenancea → „izvor nepoznat" (bez greške).
  T: round-trip; stari format.
- **G4 — stanje „izvor promijenjen" (O18).** Provjera hasha na zahtjev / pri otvaranju; samo oznaka; naredba „Ponovno
  uvezi iz izvora" prema O3. KP: izmijenjen izvor → oznaka; JOB se ne mijenja dok korisnik ne potvrdi. T: hash razlika;
  ponovni uvoz čuva `Part.Id` i tehnologiju (ako „zamijeni").
- **G5 — verzije geometrije u JOB-u (bez CAD-a; O1 potvrda).** API zamjene geometrije dijela novim DXF bajtovima prema
  §2.4: nova nepromjenjiva verzija, novi `DxfSourceId`, jedan korak Undo-a; čišćenje nereferenciranih verzija pri
  spremanju projekta. KP: zamjena → nova putanja (promašaj cachea); Undo vraća staru geometriju i staru putanju (stara
  datoteka postoji); Redo; spremi/učitaj sadrži samo referencirane verzije; tehnologija, količina i `Part.Id` ostaju.
  T: zamjena; Undo/Redo nakon zamjene; čišćenje pri spremanju; fingerprint prije/poslije; placement na limu dobiva
  oznaku problema ako novi obris izlazi ili se sudara. 🔬 veličina radne mape i brzina pisanja.
- **Nije dio G:** CAD (G5 se ispituje kroz API i testove). **Otključava:** C5, F5.

### B — zatvaranje nestinga (paralelno)
B1 naslov grupe (O8) · B2 izostavljena rupa u nestingu (O7, tek nakon odluke) · B3 N6.2 dijalog · B4 traka limova
(R-2; **prije C2 ako se kvar pojavi u CAD XAML-u**). KP/T: VM test grupe s neusklađenom snimkom; `PlacedMetal` test;
planer sa zadanim redoslijedom; zelen build s trakom.

### C0 — arhitektura CAD-a, formata i granice CAD ↔ JOB (⚖️)
> **DWG uvoz — stanje 2026-10-12:** C0.1b i C0.2 zatvoreni (C0.2: 32 PROLAZ, 1 NEPOTVRĐENO). Odluke B2 (i), T7 (a),
> T8 (`Inostvor.Import.Common`) prihvaćene — ADR-047 §10. Sljedeće: F0 (fingerprint) → R0 → R1 → R2 → R3, svaka
> uz zaseban GO. Produkcijska integracija i DWG pisanje: NO-GO.
- **Implementira se:** ADR (novi broj) + spike R-4 (izolirani test-projekt).
- **Sadržaj ADR-a:** model iz §2 (pojmovi, pravila, vlasništvo); interni CAD model (LINE, ARC, CIRCLE, LWPOLYLINE s
  bulgeom, slojevi); dva konteksta dokumenta (samostalni / dio u JOB-u) i njihove naredbe spremanja; tri radnje
  spremanja i provjera izvana izmijenjenog izvora (§2.2 t. 4); „Pošalji u JOB"; Undo (O10); izostavljene konture
  nakon izmjene (O17); O19; nemodelirani entiteti (O15); desni klik (O9); matrica formata:

  | Format | Otvori u CAD-u | Spremi iz CAD-a | Uvezi u JOB | Spremi u izvornu iz JOB-a |
  |---|---|---|---|---|
  | DXF 2000–2018 | C1 | C1 | postoji → F5 | C5 |
  | DXF R12 / entities-only | F6 | kao DXF 2000+ | F6 | kao DXF 2000+ uz upozorenje o promjeni verzije |
  | DWG AC1015–AC1032 | F2 | samo ako F3; inače Spremi kao DXF | F5 | samo ako F3; inače ponuditi Spremi geometriju kao DXF |
  | SVG | F4 (novi crtež) | izvoz F4b, nije nativno | F5 | ne (SVG izvor → Spremi geometriju kao DXF) |

- **KP:** ADR prihvaćen; spike izvještaj (§1.3 po knjižnici i verziji); O1, O3, O10, O12, O13, O15, O17, O19 donesene
  ili izričito odgođene s posljedicom. **Ovisnosti:** G1–G3 mogu ići paralelno s C0. **Otključava:** C1.

### C1 — CAD jezgra: model dokumenta i DXF datoteka (bez UI-ja)
- **Implementira se:** interni model; dokument (Novi, Otvori DXF, Spremi, Spremi kao DXF; dirty; vlastiti Undo);
  entiteti → konture (`ContourBuilder`); učitavanje iz JOB-ove kopije dijela i zapis natrag u nju (bez UI-ja); O15.
- **KP:** round-trip po tipu entiteta; postojeći DXF iz `TestData` otvori → spremi → otvori bez gubitka modeliranih
  entiteta; dirty i Undo; dio iz JOB-a učitan u model i zapisan natrag daje iste konture.
- **T:** round-trip; dirty; Undo/Redo; O15 (datoteka s HATCH-om); model ↔ JOB-ova kopija.
- **Ovisnosti:** C0, G2 (za kopiju dijela). **Otključava:** C2.

### C2 — CAD radni prostor (AutoCAD LT 2000/2002) s datotečnim naredbama
- **Implementira se:** `WorkspaceMode.Cad`, gumb CAD, povratak bez gubitka stanja; izbornici (File, Edit, View,
  Insert, Format, Tools, Draw, Dimension, Modify, Help; neimplementirano vidljivo onemogućeno) i trake Standard,
  Object Properties; lijevo Draw/Modify; tamni model-space (`CanvasView`), UCS, zoom, pan srednjom tipkom, ZOOM
  Extents; desno Properties (čitanje); naredbeni redak s poviješću (`ZOOM`, `PAN`, `REGEN`, `ERASE`, `U`, `REDO`,
  `NEW`, `OPEN`, `QSAVE`, `SAVEAS`, `CLOSE`; Enter/razmak ponavlja; Esc); statusna traka SNAP/GRID/ORTHO/OSNAP
  (F9/F7/F8/F3; GRID i SNAP funkcionalni u C2); odabir klik/Ctrl/Window/Crossing; naslov s `*` i upit Spremi / Ne
  spremaj / Odustani za samostalni dokument.
- **Nije dio:** crtanje, uređivanje osim ERASE, kontekst „dio iz JOB-a" (C5).
- **Rizik:** R-2 — ljuska u zasebnim `UserControl`-ima, build nakon svakog dijela.
- **KP:** raspored iz Sažetka; New/Open DXF/Save/Save As/Close rade sa stvarnim datotekama; upozorenje na nespremljeno;
  zoom/pan/extents; naredbeni redak; GRID/SNAP; ERASE + U; povratak čuva stanje projekta.
- **T:** VM naredbenog retka; datotečne naredbe s dirty; prekidači; ERASE + Undo; navigacija u/iz CAD-a.
- **S:** novi crtež → spremi → zatvori → otvori; DXF iz `TestData`; F3/F7/F8/F9; povratak u Nesting na isti lim.

### C3 — unos koordinata i pomagala
`x,y`, `@x,y`, `@d<kut`; ORTHO; OSNAP (krajnja točka, sredina, centar, presjek; zatim okomica, tangenta); SNAP/GRID
korak. KP: pravokutnik 100×50 tipkovnicom točan na 1e-6 mm; hvatanje neovisno o zumu. T: parser, OSNAP, ORTHO.

### C4 — naredbe crtanja
LINE, PLINE (s lukom), CIRCLE, ARC, RECTANGLE (aliasi L, PL, C, A, REC); jedna naredba = jedan korak CAD Undo-a.
KP: očekivani entiteti; spremi/otvori ih čuva. T: geometrija po naredbi; Undo; round-trip. S: pločica s rupama → DXF → vanjski alat.

### C5 — CAD ↔ JOB (prvi upotrebljiv CAD; ključna faza pravila iz §2)
- **C5a — „Uredi" dio iz JOB-a u CAD-u** (ADR-037 stavka se omogućuje). Geometrija dolazi iz JOB-ove kopije; izbornik
  File u tom kontekstu nudi radnje iz §2.5 i **Zatvori**; dva neovisna stanja nespremljenog. „Spremi u JOB" koristi G5.
  KP: „Spremi u JOB" mijenja samo kopiju u JOB-u (isti `Part.Id`, tehnologija, količina; putanja ponovno); izostavljene
  nepromijenjene konture ostaju izostavljene, promijenjene/obrisane se navode (O17b); izvorna datoteka nepromijenjena
  (hash isti); JOB nespremljen dok se ne spremi `.ino`; jedan korak JOB Undo-a vraća prethodnu geometriju.
  T: kopija promijenjena, izvor netaknut; Undo; fingerprint i ponovna putanja; preslikavanje izostavljenih kontura po
  potpisu (dodana nova rupa — stare izostavljene ostaju; izostavljena rupa pomaknuta — prijavljena).
- **C5b — vanjsko spremanje i zaštita izvora.** Pravilo §2.2 t. 4, §2.5, O19. KP: „Spremi u izvornu" ne mijenja JOB-ovu
  kopiju; izvor neizmijenjen → piše se, provenance dobiva novi hash; izvor izmijenjen izvana → upozorenje (Prepiši uz
  potvrdu / Spremi geometriju kao / Odustani), bez pisanja dok korisnik ne potvrdi; izvor nedostupan → Spremi kao;
  DWG bez F3 → ponuda DXF-a; „Spremi geometriju kao…" ne dira original, JOB ni vezu; „Poveži dio s ovom datotekom"
  mijenja samo provenance. T: svaka grana (hash jednak / različit / datoteka nedostaje / DWG bez F3); JOB-ova kopija
  nepromijenjena nakon opcija 2 i 3; povezivanje samo na izričitu radnju.
- **C5c — Pošalji u aktualni JOB** iz samostalnog dokumenta: odabir → JOB-ova kopija (O1a) + provenance (datoteka
  dokumenta ako postoji); bez JOB-a onemogućeno s porukom i ponudom; „Pošalji ponovno" prema O3. KP: dio s tehnologijom,
  putanjom, G-kodom i nestingom; dokument se ne mijenja.
- **C5d — kružni tok kroz datoteku.** Geometrija spremljena „Spremi geometriju kao…" iz JOB-a A uvozi se u JOB B kroz
  uvoz (danas DXF; F5 za ostale) kao novi `Part`, tehnologija po postojećim pravilima. KP: bez pristupa JOB-u A.
  T: integracijski.
- **S:** uvesti DXF → Uredi → Spremi u JOB → original nepromijenjen → Spremi u izvornu → izmijeniti original izvana →
  Spremi u izvornu → upozorenje → Spremi geometriju kao → uvesti u drugi JOB.
- **Ovisnosti:** **G1, G2, G3, G5 zatvoreni** (tvrdi uvjet — CAD nikad ne piše u nezaštićenu geometriju JOB-a), C4.
  **Otključava:** F, T, C6+.

### F — formati
- **F2 — DWG otvaranje** (R-4, O12): u CAD-u i kao izvor za uvoz. KP: DWG (AC1015, AC1018, AC1024, AC1027, AC1032 gdje
  postoje) = isti entiteti kao njihov DXF izvoz (±1e-6 mm); nepodržana verzija → poruka; spremanje nudi samo DXF dok
  F3 ne prođe. T: parni testovi DWG↔DXF.
- **F3 — DWG spremanje** (O13): samo uz prolazak §1.3 za AC1018 i AC1032 (uključujući vanjsku provjeru bez oporavka);
  inače DWG = samo čitanje, alternativni tok „otvori DWG → uredi → spremi kao DXF". Vrijedi i za „Spremi u izvornu" iz JOB-a.
- **F4 — SVG uvoz** kao novi crtež (O14, R-7); **F4b — SVG izvoz** (razmjena).
- **F5 — „Uvezi DXF/DWG/SVG…" u JOB-u** (O16): objedinjena naredba; DWG/SVG → JOB-ova DXF kopija + provenance izvornog
  formata; klasifikacija i tehnologija kao danas. KP: svaki format daje ispravan dio; spremi/učitaj. T: po formatu.
- **F6 — DXF R12 / entities-only** (R-3). KP: `DXFPAR10.DXF`, `New.dxf` iz `TestData` = konture nakon spremanja u
  DXF 2000. T: usporedba; `ByVendorRegressionTests`.

### C6–C10 — ostatak CAD-a
C6 gripovi, LAYER, uređivanje svojstava (isključen sloj se ne šalje u JOB) · C7 MOVE, COPY, ROTATE, MIRROR, SCALE ·
C8 OFFSET, TRIM, EXTEND, FILLET, CHAMFER, JOIN, EXPLODE, BREAK (pravokutnik + FILLET r5 = zatvorena kontura s 4 luka) ·
C10 kote i napomene (ne ulaze u geometriju dijela; spremaju se u DXF kao kote). *(C9 i C11 iz ranijih revizija su
ukinuti: DXF je u C1/C2, „Uredi" dio je C5a.)*

### T — TEXT (na CAD temelju)
T1 font → konture (usluga; smije ranije; SkiaSharp `SKFont.GetTextPath` je u `Rendering`/`App`, ne u Core) · T2 TEXT u
CAD-u + „Pretvori u konture" → Pošalji u JOB / Spremi u JOB · T3 ponovno uređivanje (`TextSource`, O4) · T4 provjera
rezivosti · T5 stencil mostići (zasebno; O5; procjena 3–6 dana za sans fontove — iz čitanja koda, nije dokaz) · T5b
povezivanje slova · T6 ručni mostić (C6) · T1b jednolinijski fontovi (R-5). KP T1: „O A B D P Q R 0 4 6 8 9" sa
stvarnim unutarnjim konturama, zatvorene, visina ±0,1 mm, više redaka, linearno skaliranje. KP T5: nema nepovezanih
otoka; širina u min/max; nijedan most na oštrom kutu; rezultat prolazi pipeline.

### R — proizvodna pravila
R1 redoslijed na stvarnom stroju (zapisnik) · R2 zadana strategija lima u profilu (O6) · R3 kolizija leadova sa
susjednim komadima (R-6).

### D — završno povezivanje i demo
End-to-end: uvoz DXF/DWG → Uredi u CAD-u → Spremi u JOB → lim → G-kod; samostalni crtež → Pošalji u JOB; „Spremi
geometriju kao" → uvoz u drugi JOB; UI prolaz, onboarding, prazna stanja, regresija, R1, primjeri, demo, installer.

## 7. Ovisnosti i redoslijed

```
Kolosijek G:   G1 ─► G2 ─► G3 ─► G5 ─────────────┐   (G4 nakon G3, neovisno)
                                                 ▼
Kolosijek CAD: C0 (+DWG spike) ─► C1 ─► C2 ─► C3 ─► C4 ─► C5 (a,b,c,d) ─┬► F2 ─► F3(O13)
               (samo samostalne datoteke; JOB se ne dira do C5)
                                               ├► F5 (Uvezi DXF/DWG/SVG) ◄─ F2, F4
                                               ├► T2 ─► T3, T4 ─► T5
                                               └► C6 ─► C7 ─► C8 ─► C10
T1 ranije · F4/F4b, F6 paralelno · B1–B4 paralelno (B4 prije C2 ako treba) · R paralelno · D na kraju
```

**Predloženi redoslijed (⚖️ potvrda):**
1. **Paralelno:** kolosijek G (**G1 → G2 → G3 → G4**, zatim **G5**) i kolosijek CAD (**C0** = ADR, dizajn ekrana i
   zaseban DWG spike → **C1 → C2 → C3 → C4**). CAD do C4 otvara i sprema samo samostalne datoteke (koje korisnik
   izričito otvori), nikad geometriju dijela u JOB-u — zato ne čeka G.
2. **C5** — tek kad su G1, G2, G3 i G5 zatvoreni: CAD ↔ JOB, tri radnje spremanja, zaštita izvora (prvi upotrebljiv
   CAD za JOB). Pravilo: **CAD nikad ne radi nad nezaštićenom geometrijom JOB-a ni nad izvornom datotekom dijela bez
   provjere §2.2 t. 4.**
3. **F2 → F5** — DWG otvaranje i objedinjeni uvoz; **F3** samo uz dokaz.
4. **T1 → T5**, **F4, F6**, **C6 → C10**.
7. **B, R** paralelno; **D** na kraju.

**Obrazloženje:** C5 je mjesto gdje se pravilo gole geometrije pretvara u korisničke radnje; da bi bilo sigurno, JOB
mora imati vlastitu, identificiranu, verzioniranu kopiju s provenanceom (G1–G3, G5) prije nego CAD ijednom zapiše
geometriju dijela. Do tada CAD napreduje nad samostalnim dokumentima, pa G nije usko grlo. Korištenje
postojećeg DXF puta za JOB-ovu kopiju (O1a) izbjegava paralelni model i drugu migraciju. DWG čitanje i objedinjeni
uvoz dolaze odmah nakon prvog upotrebljivog CAD-a jer su stvarni ulazi; DWG pisanje ovisi o dokazu kompatibilnosti.
