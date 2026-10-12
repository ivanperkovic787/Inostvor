# C0.2 — Plan dopune testnog uzorka za DWG uvoz

Datum: 2026-10-11 · Status: 📝 plan, revizija 2 (bez koda) — vlasnik: GO za pripremu crteža i mjerenje; **proširenje spikea traži zaseban GO** · Povezano: ADR-047 §3 (T1–T6), `C0-1-ACADSHARP-READ-SPIKE.md` §11.

## 1. Cilj

Svaka značajka iz ADR-047 §3 završava kao **PROLAZ** (izmjereno na konturama) ili kao **izričito dokumentirano
ograničenje** s ponašanjem koje korisnik vidi (upozorenje ili odbijanje). Tiho preskakanje nije dopušten ishod.

## 2. Postojeća pokrivenost (C0.1b)

| Pokriveno | Nije pokriveno |
|---|---|
| DWG R14 (13), 2000 (1), 2007 (1), 2013 (2) | 2004, 2010, 2018+ |
| LINE, ARC, CIRCLE, LWPOLYLINE (bez bulgea i s njim), SPLINE | ELLIPSE, INSERT (blokovi), POLYLINE (stari 2D), proxy |
| Rupe i više kontura (do 46), otvorene konture | Zrcaljeni entiteti (normala −Z) |
| Jedinice Unitless i mm | Inči, cm, m |
| — | Crtež bez rezne geometrije; crtež samo s nepodržanim entitetima |

## 3. Potrebni crteži

Svaki crtež dolazi kao par **`ime.dwg` + `ime.dxf`** iz **istog** crteža, DXF u verziji **2000 ili novijoj** (ne R12 —
netDxf ga ne čita, vidi DXFPART0). Vlasnik ima AutoCAD LT 2013: može spremati DWG/DXF 2013, 2010, 2007, 2004, 2000.

| Oznaka | Sadržaj | DWG verzija | Što mjeri | Napomena |
|---|---|---|---|---|
| **B1** | Blok (npr. rupa Ø10 + utor) umetnut 3×: bez transformacije, rotiran 30°, skaliran 2× | 2013 | INSERT: točka, rotacija, uniformna skala | Osnova za blokove |
| **B2** | Isti blok zrcaljen (MIRROR) i s neuniformnom skalom (X=2, Y=1) | 2010 | Negativna skala, neuniformna skala (lukovi postaju elipse) | INOSTVOR upozorava `NONUNIFORM_SCALE` |
| **B3** | Ugniježđeni blok (blok u bloku, 2–3 razine), unutarnji entiteti na sloju „0" | 2004 | Kompozicija transformacija, nasljeđivanje sloja | |
| **B4** | Blok čija bazna točka nije (0,0) | 2013 | `BasePoint` u transformaciji | Česta greška u uvozima |
| **E1** | Puna elipsa + djelomična elipsa (luk elipse), zakrenute | 2013 | ELLIPSE | |
| **E2** | Elipsa unutar bloka koji je rotiran | 2010 | ELLIPSE + INSERT | |
| **M1** | Dio nacrtan pa zrcaljen naredbom MIRROR (lukovi i krugovi) | 2013 | Normala −Z na ARC/CIRCLE/LWPOLYLINE | |
| **M2** | (ako je moguće) entitet s proizvoljnom 3D normalom | bilo koja | Očekivano: preskočeno uz `UNSUPPORTED_NORMAL` | U LT-u teško napraviti — smije izostati, uz zabilješku |
| **U1** | Isti dio crtan u **inčima** (`INSUNITS` = Inches) | 2013 | Pretvorba ×25,4 | |
| **U2** | U **cm** ili **m** | 2010 | Pretvorba jedinica | |
| **U3** | Unitless (kontrola) | 2013 | Pretpostavka mm + upozorenje | Već pokriveno — samo potvrda |
| **N1** | Crtež samo s tekstom/kotama, bez rezne geometrije | 2013 | ADR-047 D6: odbijanje uvoza | Očekivano NE uvesti |
| **N2** | Crtež s rezom + HATCH, TEXT, DIMENSION, POINT | 2013 | ADR-047 D5: upozorenje s tipovima i brojem, rez nepromijenjen | |
| **N3** | Proxy objekt (iz drugog programa/vertikale) | bilo koja | Ponašanje ACadSharpa i upozorenje | LT ne stvara proxy — samo ako postoji stvarna datoteka |
| **N4** | Prazan crtež | 2013 | Odbijanje (D6) | |
| **V1** | Kombinirani dio (linije, lukovi, rupe, spline) spremljen kao **2004** | 2004 | Verzija AC1018 | Pokriva 2004 |
| **V2** | Isti dio spremljen kao **2010** | 2010 | Verzija AC1024 | Pokriva 2010 |
| **V3** | DWG **2018+** (AC1032) | 2018+ | Verzija AC1032 | LT 2013 ga ne može stvoriti — samo ako postoji vanjski izvor; inače izričito nepokriveno |
| **P1** | Stara 2D POLYLINE (heavy) s bulgeom | 2000 | POLYLINE (ne LWPOLYLINE) | Opcionalno |

Minimalni skup za konačnu odluku: **B1, B3, B4, E1, M1, U1, N1, N2, V1, V2** (10 parova). Ostalo je poželjno.

## 3a. Brz izvor parova iz postojećeg korpusa
Postojeći DXF-ovi u `tests/TestData` već sadrže većinu traženih značajki. Vlasnik ih može otvoriti u AutoCAD LT
2013 i spremiti kao DWG (2004/2010/2013); referenca je tada **originalni DXF**:
`Nested/blocks_3_levels.dxf` (B3), `Nested/insert_scale2_rot90.dxf` (B1), `Nested/insert_mirrored.dxf` (B2/M1),
`Nested/insert_nonuniform_scale.dxf` (B2), `Nested/insert_layer0_inherit.dxf` (B3 sloj), `Decorative/ellipse_full.dxf`
i `ellipse_arc.dxf` (E1), `Simple/units_inches_line4in.dxf` (U1 — poznata duljina 4 in = **101,6 mm**),
`Simple/units_unitless.dxf` (U3). Spremljeni DWG ide u novu mapu (npr. `tests/TestData/ByVendor/dwg dopuna/`);
originalni DXF se ne dira.

## 3b. Tri razine ocjene (ne miješati uspjeh spikea s uspjehom ACadSharpa)

| Razina | Pitanje | Dokaz | Ako ne prolazi |
|---|---|---|---|
| **1. Čitanje** | Učita li ACadSharp DWG i izloži li entitete (tip, broj, ključna svojstva — npr. INSERT: blok, točka, skala, rotacija; ELLIPSE: centar, os, omjer, parametri)? | Popis entiteta DWG = popis iz referentnog DXF-a (ACadSharp čita oba); bez iznimke. | Ograničenje **ACadSharpa**. |
| **2. Pretvorba** | Pretvori li spike izložene entitete u geometriju (transformacije, ugniježđenje)? | Spike prijavi pretvoreno / nepodržano / neuspjelo po tipu. | Ograničenje **spikea** — ne dokaz protiv ACadSharpa. |
| **3. Usporedba** | Odgovaraju li konačne konture referentnom DXF-u i poznatim dimenzijama? | Kriteriji §5. | Nalaz za importer (ograničenje ili greška). |

Izvještaj svaki crtež ocjenjuje na sve tri razine zasebno.

## 4. Postupak

1. Vlasnik izradi crteže (ili odobri postojeće) i stavi ih u `tests/TestData/ByVendor/` u **novu mapu** (npr.
   `dwg dopuna/`) — kupčeve datoteke izvan gita (`.gitignore`) ili izvan repozitorija.
2. Kopije u `spikes/C0-1-DwgReadSpike/ulaz/` (isti postupak kao do sada; izvornici se ne diraju, hash prije = poslije).
3. **Proširenje spikea (traži zaseban GO — promjena koda spikea):** put B danas pretvara samo LINE, ARC, CIRCLE,
   LWPOLYLINE, SPLINE. Za B/E/N skupine treba dodati INSERT (s transformacijama i ugniježđenjem), ELLIPSE,
   POLYLINE i jedinice iz zaglavlja, te izvještaj „preskočeno po tipu". Bez toga bi B i E crteži izašli kao
   „nepodržano" na strani B — što bi bilo točno izmjereno ograničenje spikea, a ne ACadSharpa.
4. Pokretanje: `dotnet run --project spikes\C0-1-DwgReadSpike -c Release`; rezultati u `izlaz/<vrijeme>/`.
5. Izvještaj: tablica po crtežu + razvrstavanje u četiri kategorije; za svaku T-odluku iz ADR-047 §3 jedan od
   ishoda: **PODRŽANO (izmjereno)** / **OGRANIČENJE (dokumentirano + upozorenje/odbijanje)**.

## 5. Kriteriji ishoda (postavljeni unaprijed)

**Neuniformna skala (B2) — potrebna je odluka vlasnika prije mjerenja.** Luk pod neuniformnom skalom postaje
eliptični luk. Današnji DXF uvoz ga ne aproksimira lukom ni kružnicom nego ga **teselira kao pravi eliptični luk**
(linijski segmenti unutar 0,01 mm, `SegmentTransform`) uz upozorenje `NONUNIFORM_SCALE`. Opcije za DWG (i jednako
za DXF):
- **(i) isto kao DXF danas:** točna eliptična geometrija teselirana unutar 0,01 mm + upozorenje (mjerljivo: Hausdorff
  prema analitičkoj elipsi);
- **(ii) odbiti cijeli dio** s porukom koja navodi blok i entitete;
- (iii) izostaviti zahvaćenu geometriju — **ne preporučuje se** (djelomičan dio).
Tiho približavanje lukom ili kružnicom nije dopušteno ni u jednoj opciji. Preporuka: (i), jer ne mijenja postojeće
DXF ponašanje i geometrija ostaje točna unutar tolerancije.

**Jedinice (U) — mjeri se apsolutno, ne samo DWG prema DXF-u.** Svaki U crtež ima **poznatu fizičku dimenziju**
(npr. kružnica promjera točno 1 in → očekivano Ø25,4 mm; linija 4 in → 101,6 mm). PROLAZ traži da i A i B daju
očekivanu dimenziju unutar 0,001 mm. **Unitless:** unaprijed utvrđeno (postojeće ponašanje DXF uvoza, kod pregledan):
pretpostavljaju se **milimetri** uz upozorenje `UNITLESS_ASSUMED_MM`; DWG uvoz mora dati isto.

**Negativni slučajevi — bez djelomičnog uvoza.**
- N1/N4: ishod uvoza je **odbijanje** (nema `ImportedEntity`, poruka); budući importer ne smije stvoriti ni prazan ni
  djelomičan `Part`. Spike mjeri razinu uvoza; provjera „nema `Part`-a" pripada regresijskim testovima importera
  (ADR-047 §6), ne spikeu.
- N2: rezna geometrija uparena s referencom **i** popis nepodržanih po tipu i broju (HATCH ×n, TEXT ×n, …).
- N3 (ako postoji stvarni proxy crtež): zabilježiti zasebno što je ACadSharp pročitao (razina 1) i što je spike
  preskočio ili odbio (razina 2).

| Skupina | PODRŽANO ako | Inače |
|---|---|---|
| B (blokovi) | razina 1 + 2 + 3 prolaze: sve konture uparene, Hausdorff ≤ 0,01 mm (≤ 0,05 mm za teselirano), isti broj kontura | Ako pada razina 1 → ograničenje ACadSharpa; ako pada samo razina 2 → ograničenje spikea (ne zaključuje se ništa o ACadSharpu). Budući importer: INSERT koji ne zna pretvoriti → **odbijanje dijela** ili izričito upozorenje s brojem — odluka vlasnika, nikad tiho |
| E (elipse) | Hausdorff ≤ 0,05 mm (teselirano) | Ograničenje + `UNSUPPORTED_ENTITY` |
| M (zrcaljenje) | iste konture kao DXF, isti smjer | Ograničenje + upozorenje |
| U (jedinice) | A i B daju poznatu fizičku dimenziju (±0,001 mm) | Ograničenje: uvoz uz `UNKNOWN_UNITS_ASSUMED_MM` ili odbijanje |
| N (bez reza / nepodržano) | N1/N4 odbijeni bez ijednog entiteta; N2 rez uparen + upozorenje s tipovima i brojem | Svako tiho ili djelomično prihvaćanje = **NE PROLAZI** |
| V (verzije) | isti kriterij kao C0.1b | Verzija postaje izričito nepodržana |

## 5a. Redoslijed (dogovoren s vlasnikom)
1. Priprema crteža — vlasnik odobrava postojeće uzorke (§3a) i priprema minimalnih 10 parova.
2. **Zaseban GO** za proširenje isključivo spikea: INSERT (s transformacijama i ugniježđenjem), ELLIPSE, stari
   POLYLINE, skriveni/zamrznuti slojevi i jedinice iz zaglavlja; izvještaj po tri razine (§3b).
3. Mjerenje — hash izvornika prije i poslije.
4. Izvještaj — za svaki test: izmjeren rezultat, ograničenje (s definiranim ponašanjem budućeg importera) ili
   nepokriveno.
5. Tek tada: dovršetak ADR-047 i zasebna odluka o produkcijskoj implementaciji.

Prolaz C0.2 potvrđuje samo **testirane** značajke i verzije — ne sve DWG datoteke ni sve mogućnosti ACadSharpa.

## 6. Što se ne radi u ovoj fazi

Produkcijski kod, glavno rješenje, postojeći testovi — bez promjena. DWG pisanje — NO-GO. Integracija — NO-GO do
pregleda ADR-047 i ovih rezultata.

## 7. Rezultati mjerenja (2026-10-12, izvještaj `izlaz/20261012-210240`)

Ukupno 33 crteža: **32 PROLAZ, 1 NEPOTVRĐENO, 0 NE PROLAZI**. Izvornici nepromijenjeni (SHA-256 prije = poslije)
za sve. ACadSharp 2.3.1-beta; spike izvan rješenja.

| Test | Verzija DWG | R1 čitanje | R2 pretvorba | R3 | Hausdorff | Ishod |
|---|---|---|---|---|---|---|
| B1 `insert_scale2_rot90` (+2018) | AC1027, AC1032 | ✔ | ✔ | PROLAZ | 0 | izmjereno |
| B2 `insert_nonuniform_scale` | AC1024 | ✔ | ✔ | PROLAZ | 0 (71 teseliranih segmenata, kao A) | izmjereno; vidi napomenu 2 |
| B3 `blocks_3_levels` | AC1018 | ✔ | ✔ | PROLAZ | 0 | izmjereno |
| B4 `insert_layer0_inherit` | AC1024 | ✔ | ✔ | PROLAZ | 0 | izmjereno |
| M `insert_mirrored` (+2018) | AC1027, AC1032 | ✔ | ✔ | PROLAZ, isti smjer | 0 | izmjereno |
| E1 `ellipse_full` | AC1018 | ✔ | ✔ | PROLAZ | 0 | izmjereno |
| E2 `ellipse_arc` | AC1024 | ✔ | ✔ | PROLAZ | 0 | izmjereno |
| U `units_inches_line4in` (+2018) | AC1027, AC1032 | ✔ | ✔ | PROLAZ, apsolutno 101,6 mm | 0 | izmjereno |
| U Unitless (R14 skup) | AC1014 | ✔ | ✔ | PROLAZ (×1 → mm) | 0 | izmjereno; vidi napomenu 3 |
| N1 `N1_bez_reza` (+2018) | AC1027, AC1032 | ≠ (napomena 4) | MTEXT, DIMENSION nepodržano | 0 rezne geometrije obje strane | — | izmjereno |
| N2 `N2_mjesovito` (+2018) | AC1027, AC1032 | ✔ | HATCH, MTEXT, DIMENSION ×1 nepodržano | PROLAZ (2 konture) | 0 | izmjereno |
| V R14 (DXFPAR10/11, DXFPART1–9, DXFPUNC0/1) | AC1014 | ✔ | ✔ | 12× PROLAZ (do 46 kontura) | 0 | izmjereno; vidi napomenu 1 |
| V R14 `DXFPART0` | AC1014 | — | ✔ (1 kontura) | NEPOTVRĐENO | — | referenca R12 netDxf ne čita |
| V 2000/2007/2013 (fi55, 4-2, 8-2, GROBNICA_15) | AC1015, AC1021, AC1027 | ✔ | ✔ | PROLAZ | ≤ 0,0011 | izmjereno |

**Napomene (ograničenja s definiranim ponašanjem budućeg importera):**
1. **R13/R14 — `Layer.IsOn` nepouzdan (ograničenje ACadSharpa).** Za uključen sloj 0 ACadSharp vraća `IsOn=False`
   uz boju +7; referentni DXF istog crteža: 70=0, 62=7. Prvo mjerenje zato je lažno preskočilo svu geometriju (12×
   NE PROLAZI). Spike za AC1012/AC1014 ignorira `IsOn`; zamrznuti slojevi se i dalje poštuju. Budući importer:
   isto pravilo + upozorenje; **isključeni (OFF) slojevi u R13/R14 nisu pokriveni** (nema crteža sa stvarno
   isključenim slojem).
2. **B2:** geometrija B identična A (teselirano), ali spike **ne emitira** `NONUNIFORM_SCALE` — ograničenje spikea.
   Odluka (i)/(ii) i dalje je na vlasniku; mjerenje podupire (i).
3. **Unitless:** B ne emitira `UNITLESS_ASSUMED_MM` (A da) — ograničenje spikea; budući importer mora emitirati.
4. **N1 razina 1 „≠":** ACadSharp kotu iz DWG-a čita kao `DimensionLinear`, iz DXF-a kao `DimensionAligned`. Nije
   rezna geometrija; ne utječe na ishod. Odbijanje dijela bez rezne geometrije (bez praznog `Part`-a) provjerava se
   regresijskim testom importera (ADR-047 §6), ne spikeom.

**Nepokriveno:** stari POLYLINE (2D/3D), N3 proxy objekti, N4, dinamički blokovi, proizvoljne 3D normale (osim −Z
zrcaljenja), isključeni slojevi u R13/R14, DWG R13 (AC1012) i 2004/2010 u kombinaciji sa svim značajkama. Prolaz
vrijedi samo za gore navedene značajke i verzije.

**Status: ZATVORENO (vlasnik, 2026-10-12)** uz gornja ograničenja. Odluke B2/T7/T8 i redoslijed F0 → R0 → R1 →
R2 → R3: ADR-047 §10.
