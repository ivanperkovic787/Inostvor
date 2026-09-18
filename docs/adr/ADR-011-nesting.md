# ADR-011 — Nesting kao opći sustav (Sheet, Placement, Nesting Profile)

**Status:** prihvaćeno (odluka vlasnika projekta)
**Datum:** 2026-07-28
**Kontekst:** V2, nakon ADR-010 (Part-centrična backend domena).
**Izvedba:** vidi §Inkrementi na dnu — N1 napravljen 2026-09-14.

## Odluka

Nesting NIJE "algoritam koji slaže pravokutnike" nego domena. `Sheet` i `Placement`
postaju TRAJNI domenski objekti (ravnopravni s `Part`), algoritam je zamjenjiva
strategija odabrana kroz **Nesting Profile**, a sva V1 ograničenja su posljedica
odabrane strategije, ne arhitekture.

## Hijerarhija

```
Project ── Parts (definicije)          [izvor istine, persist]
        ── Sheets = SheetStock         [izvor istine, persist]
        ── NestingProfile              [izvor istine, persist — koji + kako]
        └─ NestingLayout               [ODLUKA korisnika, persist]
              └─ NestedSheet
                    └─ Placement
```

## 1. NestingLayout je PERSISTIRAN, ne cache

Za razliku od toolpatha (izveden), nesting raspored je KORISNIČKA ODLUKA i sprema se
u projekt od početka. Auto-raspored je početna vrijednost; nakon reotvaranja projekt
reproducira IDENTIČAN raspored. Zato `NestingLayout`, `NestedSheet`, `Placement` žive
u `Core.Model.Project` (izvor istine, JSON persist), a ne među izvedenim rezultatima.

## 2. Placement kao zaseban objekt + LockedByUser

```
Placement { Id, PartId, SheetId, Position, RotationDegrees, Mirror, BoundingBox, Status, LockedByUser }
```

- `Position` + `RotationDegrees` + `Mirror` = kompozitni transform (držani eksplicitno).
- `LockedByUser` od početka: budući Auto Nest NE pomiče ručno zaključane dijelove.
- `Status` (enum: Placed, Unplaced, Collision…) — proširiv.
- Bez promjene modela: collision/ručno pomicanje → `Status`/`Position`/`LockedByUser`;
  common-line/bridge/chain → ZASEBNI objekti na `NestedSheet` koji referenciraju
  `Placement.Id`; remnant → poseban tip lima.

## 3. Nesting Profile (kako se slaže) — analogno Technology/Machine

```
NestingProfile { Id, Name, StrategyId, MarginFromEdge, SpacingBetweenParts, AllowedRotations, Settings }
```

Shelf NIJE ugrađeni algoritam nego jedna vrijednost `StrategyId` unutar profila.
Profil nosi pravila (rub, razmak, dopuštene rotacije) i settings-bag za parametre
specifične strategiji. V1 = jedan profil (Shelf); arhitektura spremna za više bez
promjene modela. Projekt UGRAĐUJE aktivni profil (kao Technology/Machine).

## 4. Nesting Engine potpuno zamjenjiv

```
INestingStrategy.Nest(NestingInput) -> NestingLayout
NestingInput { NestingPart[] (PartId + Footprint(Aabb) + Quantity), SheetStock[], NestingProfile, LockedPlacements[] }
```

- Strategija je ČISTA GEOMETRIJA (otisci ulaze, raspored izlazi) → testabilna bez pipelinea.
- Registracija bez diranja jezgre: `INestingStrategyProvider` (obrazac `ICutOrderStrategy`/
  `IPostProcessorPlugin`). Nove strategije (Shelf → Guillotine → Skyline → Genetic → AI).
- Otisci (Aabb) se izvode iz geometrije dijela u zasebnom koraku (`NestingService`), ne
  u strategiji. Nesting radi nad Parts+Sheets, NE nad JobResult.

## 5. V1 opseg (posljedica strategije)

`ShelfNestingStrategy`: rektangularni bin-packing, rotacije 0°/90°, bez common-line/
bridge/remnant. Sve to je ŠTO Shelf podržava — buduće strategije proširuju bez modela/jezgre.

## 6. Report

`SheetUtilizationContributor : IReportContributor` čita `NestingLayout`: broj limova,
iskorištenost, otpad, (kasnije) ostatci, common/bridge/chain rezovi, vrijeme po limu.
Report model se ne mijenja; `ReportContext` raste aditivno (opcionalno nesting polje).

## 7. Smjer: tri biblioteke

Kao što danas postoji Technology Library, planiraju se tri paralelne biblioteke
(isti obrazac repozitorija + editora):
- **Technology Library** — kako se reže.
- **Machine Library** — čime se reže.
- **Nesting Library** — kako se slaže (`NestingProfile`).

## Sloj

- Persistirani domenski tipovi (`Placement`, `NestedSheet`, `NestingLayout`,
  `UnplacedPart`, `NestingProfile`, enumi) → `Core.Model.Project`.
- Ulazni/strategijski tipovi (`NestingPart`, `NestingInput`, `INestingStrategy`,
  `INestingStrategyProvider`) → `Core.Abstractions`.
- `ShelfNestingStrategy`, provider, `NestingService` → `Core.Services` (izlučivo u
  `Inostvor.Nesting` plugin modul kasnije bez preinake).

## Redoslijed (arhitektura → testovi → kod, bez UI-a)

Domenski model + `INestingStrategy`/provider → `ShelfNestingStrategy` + testovi (čista
geometrija) → `NestingService` (otisci) + testovi → `SheetUtilizationContributor`.

---

## Inkrementi izvedbe (UI i wiring, nakon 2026-09-14)

**Zatečeno stanje prije N1:** domenski model, ugovori, `ShelfNestingStrategy` i `NestingService` **postojali
su i bili registrirani u DI**, ali ih **nitko nije zvao** — nijedan poziv iz `Inostvor.ViewModels`. Motor je
bio napisan i mrtav. Uz to nije postojala nijedna komanda za dodavanje lima, pa čvor „Limovi" nikad nije ni
imao sadržaj.

### Odluke donesene uz N1 (Ivan, 2026-09-14)

**Ključ grupe = `Stroj · Materijal · Debljina`** („Manufacturing Group"). Pojam nije nov — XML dokumentacija
na `Part.Machine` ga je već imenovala. Stroj je u ključu **namjerno**: jednostrojnost lima (odluka uz nalaz
10.8, „lim ima jedan stroj") time prestaje biti provjera koju netko mora zvati i postaje **posljedica
grupiranja**. Dijelovi različitih strojeva fizički ne mogu završiti u istoj grupi.

**Lim nosi JEDNU tehnologiju** (odluka 2026-09-14, za poštovati od N2 nadalje).

Ključ grupe `Stroj · Materijal · Debljina` kaže koji dijelovi **smiju** na isti lim. Ne kaže da smiju dijeliti
tehnologiju — dva dijela iste grupe mogu legitimno nositi različite snimke (ADR-031: snimka je svetinja).
Za lim to ipak nije dovoljno, iz dva razloga različite težine:

- **Zajednički rez** (#96): jedan fizički potez proizvodi brid dvaju dijelova i može imati samo jedan recept.
  Kerf je pritom geometrijski — kod zajedničkog reza razmak dijelova JEST jedna širina reza, pa se s dva
  različita kerfa raspored ne može ni složiti. Zato ADR-012 i normalizira `SheetProgram` na **operacije**, a
  ne na parove dio-putanja: jedan rez pripada dvama dijelovima i nije svojstvo nijednog.
- **Plin i amperaža su FIZIČKE postavke izvora.** Provjereno u kodu: `Inostvor.Post` **nikad ne emitira**
  `Gas` ni `Amperage` — postoje u `TechnologySettings` i uređuju se u biblioteci, ali u G-kod ne idu.
  Dvije tehnologije s različitom amperažom na istom limu program bi mirno izrezao jednu za drugom, a nigdje
  u G-kodu ne bi pisalo da izvor treba prepodesiti nasred posla. Tiho krivi rez.

Razlike koje postprocesor DOISTA emitira (feed, visine, path rules) nisu problem — mijenjaju se između
rezova. Ako se ikad poželi iznimka od pravila „jedan lim, jedna tehnologija", uvjet je upravo taj: smiju se
razlikovati samo parametri koji izlaze u G-kod.

Napomena koja je nastala iz zabune u razgovoru, pa je vrijedi zapisati: **nesting NIKAD ne stvara putanju.**
`Part → CAM → Toolpath` po dijelu (ADR-016, na zahtjev), nesting samo slaže, pa `SheetProgram → Postprocesor
→ G-kod`.

**Lim NEMA stroj.** Lim je sirovina: materijal, debljina, širina, visina. Koji ga stroj reže određuju pozicije
koje na njega stanu. `SheetStock` zato ostaje nepromijenjen — prvotna sumnja da mu nedostaje `MachineId` bila
je promašena. „Ako lima nema na lageru, kreira se na licu mjesta" (N2).

**Nesting je treći `WorkspaceMode`**, ne panel u Jobu. Ulazi se komandom iz trake, neposredno prije „Single
Part mode" (položaj privremen do nalaza 10.7). Ne traži odabranu poziciju — nesting je operacija nad cijelim
poslom, pa nema pickera.

**Nesting je mjesto UREĐIVANJA, ne preglednik.** Sve što se ondje definira piše na `Part` i preživi spremanje;
u Single Partu je pozicija zatim već definirana. Dosljedno ADR-033 (`Part` je autoritet).

**Nedefinirane pozicije se VIDE**, odvojeno i sa **svim** razlozima nabrojanima („nema stroja · nema
debljine"), a ne samo prvim — inače operater popravi jedno pa dobije isti dio natrag.

### N1 — mod + grupiranje (napravljeno)

- `ManufacturingGroupKey/Group/Grouping` + `UnclassifiedPart` u Coreu; čista funkcija, deterministički
  redoslijed. Kriterij „klasificiran" je **isti kao gate G3** u `ReadyForGCodeEvaluator`, da Nesting i
  checklist spremnosti ne mogu tvrditi različito o istom dijelu.
- `WorkspaceMode.Nesting`, `IsNestingMode`, `EnterNestingModeCommand`, `NestingViewModel`.
- Osvježavanje ide kroz **postojeći** `JobViewModel.Reprocessed` — bez novog notification lanca.
- 12 testova; jezgra je `RazlicitStroj_RazliciteGrupe` — jedino mjesto koje bi primijetilo da stroj ispadne
  iz ključa i da jednostrojnost tiho nestane.
- **Izmjereno u aplikaciji:** na 20 pozicija pet grupa po debljini; na drugom projektu dvije grupe
  (Aluminij/Čelik, isti stroj i debljina) + jedna nedefinirana pozicija s razlogom „nema materijala".

**Dovršetak N1:** sličice pozicija (definirane s ispunom, nedefinirane samo obrisom), klik na poziciju i
desni klik → `Part Properties` kroz ADR-037 ruter.

#### Boja pozicije (odluka Ivan, 2026-09-14)

Svaka pozicija ima **svoju boju**, nedefinirane su **bez ispune**. Ista boja mora vrijediti i u popisu i
kasnije na limu — isti obrazac kao Lantekov „Color display".

Izvedba: `PartColor.For(Part.Id)` — **čista funkcija**, ne spremljeno polje. Time je boja identična u dva
prikaza koja se grade neovisno, preživi reotvaranje projekta i ne traži migraciju. Hash je ručni, jer
`Guid.GetHashCode()` nije stabilan između pokretanja procesa.

Boja **ne** zamjenjuje obris: obris i dalje nosi vrstu konture (vanjska / rupa / otvorena), boja govori
**koja je pozicija**. Dva podatka, dva kanala.

„Nasumično, samo ne bijelo": HSL s **fiksnim S = 62 % i L = 58 %** — po konstrukciji nema bijele ni
blijedih tonova, pa iznimka za bijelu nije potrebna. Varira samo nijansa, po zlatnom kutu.

**Za N2/N3 (još nije izvedeno):** kad se crta lim sa složenim pozicijama, **lim mora biti nijansu
svjetliji** od podloge, da obojene pozicije na njemu ostanu čitljive. Danas lim nigdje nije ispunjena
ploha — u Single Partu je samo `ReferenceFrame` obris — pa se ovo izvodi tek kad N2 uvede stvarni prikaz
lima.

### N2a — procjena površine + dodavanje limova (2026-09-15)

N2 je razdvojen: **N2a** daje limu postojanje (zaliha), **N2b** raspored na njemu.

**Procjena potrebne površine** stoji u zaglavlju grupe, neposredno uz „+ Dodaj lim", jer operater mora
imati osjećaj veličine PRIJE nego definira lim. Računa se kao `Σ (gabarit.Š × gabarit.V × količina)`.

Granice, odluka Ivana: procjena je **isključivo izvedeni UI podatak**. Ne sprema se u dokument, ne ulazi u
`NestingLayout`, ne određuje broj ni dimenzije limova, ne koristi se za iskorištenje, obračun ni algoritam.

**Zašto je gruba, i zašto to ne smeta.** Dvije sile idu suprotno: gabarit precjenjuje konkavne dijelove (u
okviru vilice ima više praznog nego materijala, a dobar nesting te šupljine popunjava), a razmak između
dijelova, rub lima i ostatak trake podcjenjuju. Koja prevlada ovisi o obliku, pa brojka **nije ni donja ni
gornja granica** — zato natpis nosi „~" i ne tvrdi smjer. Dodatno: `ShelfNestingStrategy` (jedino što imamo
za N5) slaže **pravokutnike, ne oblike**, pa nikad ne može biti bolji od zbroja gabarita; prednost konkavnih
oblika dolazi tek s *true-shape* nestingom, koji nije u planu.

Ispravak je jeftin i to je cijela poanta: ako ne stane, operater doda lim. **Uvjet koji iz toga slijedi za
N2b:** dodavanje ili povećanje lima ne smije značiti ponovno slaganje svega — već postavljene pozicije
ostaju gdje jesu (`Placement.LockedByUser` postoji upravo za to).

Rotacija iz Single Parta se **ne** uzima u obzir (neorotirani gabarit). Pozicije bez geometrije ne ulaze u
zbroj, ali se prijavljuju — inače bi brojka tiho lagala za cijeli dio. Brojevi se formatiraju `Invariant`
(decimalna točka), dosljedno s ostatkom sučelja; hrvatski format je zaseban prolaz kroz cijeli UI.

**Dodavanje lima:** materijal i debljina se **nasljeđuju iz grupe**, ne biraju — lim drukčijeg materijala ili
debljine toj grupi ionako ne može poslužiti, pa je ta greška nemoguća. Piše u `JobViewModel.Sheets`, koji već
ide u dokument kroz `ToDocument()`.

**Nalaz usput (popravljeno):** prljavost projekta bila je vezana isključivo na `JobViewModel.Reprocessed`.
Dodavanje lima ne reobrađuje posao, pa bi projekt ostao „čist" i lim bi se tiho izgubio pri zatvaranju —
isti kvar koji je nalaz 6.2 popravio za izmjene unutar dijela, samo drugim putem. Sada i
`Sheets.CollectionChanged` prlja projekt.

**Kvar uhvaćen u aplikaciji (popravljen isti dan):** natpis je brojao **zapise zalihe**, a ne **komade** —
jedan unos s količinom 2 pisao je „1 lim", dok je površina (4.00 m²) bila točna. Neslaganje se vidjelo samo
usporedbom dviju brojki u istom retku. `SheetStock` je unos u zalihu i nosi `Quantity`; broji se `Quantity`.

**Panel „LIMOVI"** pokazivao je materijal i golu debljinu („Čelik" / „5"), pa su dva lima istog materijala i
debljine a različitih dimenzija izgledala identično. Sada nosi materijal · debljinu · dimenzije · količinu, i
složen je **istim ključem kao grupe** (materijal → debljina, isti `Ordinal` komparator). Sortira se samo
PRIKAZ; `ProjectDocument.Sheets` zadržava redoslijed unosa.

**Limovi su zajednički među grupama** koje se razlikuju samo po stroju: lim nema stroj, pa mu se pridružuje
po materijalu i debljini. To je posljedica pravila „lim je sirovina", ne previd.

**Nalaz za N2b (otvoren):** `ProjectDocument.NestingLayout` postoji, ali ga `JobViewModel.ToDocument()` NE
piše i nitko ga ne čita — mrtvo polje. Placement napravljen u N2b ne bi preživio Spremi dok se to ne zatvori.

### N2b-1 — lim se vidi i pamti (2026-09-15)

**Varijanta A (odluka Ivana):** grupa ostaje kartica, klik na lim otvara canvas **preko cijelog radnog
prostora**, uz vlastiti „← Natrag". Razlog: ručno slaganje traži prostor, a trajna podjela ekrana bi kasnije
ograničavala nesting UI. „← Natrag" u gornjoj traci i dalje izlazi iz Nestinga u Job — dvije razine, dvije
tipke, nikad dvoznačno.

**Lim je SLOJ, ne kontura.** `ViewportLayers.Sheet` + `RenderScene.Sheet` (AABB u mm); renderer crta
ispunjeni pravokutnik **ispod svega**, nijansu svjetliji od podloge (`0x2D` na `0x1E`), s nešto svjetlijim
rubom. Dosad je lim u Single Partu bio pravokutna **kontura** ubačena u scenu, pa se iscrtavao linijom kao i
rez — a lim je podloga, ne rez.

`RenderScene.Bounds` uključuje lim. Bez toga bi Zoom Extents na praznom limu pao na zamjenski `(0,0,1,1)` i
lim bi bio izvan kadra — „nacrtan", a nevidljiv. Sloj je uključen po zadanom i bezopasan: crta se samo kad
scena nosi lim, pa Job, Single Part i sličice izgledaju točno kao prije.

`RenderScene.Sheet` je `init` svojstvo, ne parametar konstruktora: konstruktor je u `PublicAPI.Shipped` i ne
dira se.

**Materijalizacija:** `SheetStock` je ZALIHA, `NestedSheet` je STVARNI lim u rasporedu. Otvaranje lima stvara
`NestedSheet` ako ga za tu zalihu još nema — inače raspored ne bi imao sadržaja, pa ni što spremiti, a N2b-2
ne bi imao kamo spuštati pozicije. Idempotentno: ponovno otvaranje vraća postojeći. **Jedan lim po zalihi,
bez obzira na `Quantity`**; drugi fizički lim iste zalihe otvara se tek kad pozicije prestanu stajati (N2b-2).

**Mrtvo polje zatvoreno.** `ProjectDocument.NestingLayout` sada prolazi kroz `ToDocument()` i `LoadDocument()`.
Persistencija sama nije trebala ništa: `ProjectStore` serijalizira cijeli dokument, a `ProjectJson` je već
registrirao `AabbJsonConverter` s komentarom „za nesting rasporede (Placement.BoundingBox)" — format je bio
pripremljen unaprijed, samo ga nitko nije punio.

**Prljavost:** raspored, kao ni zaliha limova, ne prolazi kroz `Reprocessed` (nijedan CAM-ulaz se ne mijenja),
pa ima vlastiti `JobViewModel.NestingLayoutChanged`. Treći put u ovom nizu da izostanak notifikacije, a ne
pogrešna logika, gubi korisnikov rad.

**Otvoreni lim se zatvara kad ga nestane** iz aktualnog rasporeda (otvaranje drugog projekta) i pri svakom
ulasku u Nesting. Prikaz bez pokrića gori je od praznog prikaza.

#### Dorada nakon prvog smokea (Ivan, 2026-09-15)

**Panel „LIMOVI" uklonjen.** Limovi se vide u svojoj grupi, uz procjenu površine i gumb za dodavanje —
zaseban popis u desnom panelu bio je drugi prikaz istog podatka, na mjestu gdje ga nitko ne gleda i bez
konteksta grupe kojoj lim pripada. Zbirni `NestingViewModel.Sheets` ostaje (jedina projekcija cijele zalihe),
ali se više ne iscrtava u cjelini; njegov deterministički poredak time postaje ugovor projekcije, ne prikaz.

**Spajanje istih dimenzija.** Lim istog materijala, debljine I dimenzija nije novi lim nego još komada
postojećeg — zaliha bi inače rasla u duple retke koje operater mora zbrajati pogledom. `SheetStock.Id` se
pritom **čuva**, jer materijalizirani `NestedSheet` pokazuje na njega; zamjena novim Id-om osirotila bi
raspored. Neograničena zaliha (`Quantity == 0`) spojena s bilo čim ostaje neograničena.

**Jedna „← Natrag" tipka u kadru.** Dok je lim otvoren, gornja Nesting traka se skriva. Dvije tipke istog
imena jedna ispod druge nisu dvije razine nego dvoznačnost — operater ne zna koja ga kamo vraća. Na popisu
vodi u Job, na limu vodi na popis.

#### Traka pozicija + strojni kontekst lima (varijanta A, 2026-09-15)

**Lim pamti svoj stroj:** `NestedSheet.MachineId`. Zaliha nema stroj — lim je sirovina — ali stvarni lim u
rasporedu ga mora imati: na jednom limu smiju biti pozicije samo jednog stroja, a N4 po stroju bira
postprocesor. `Guid.Empty` = nevezan (stari raspored ili `ShelfNestingStrategy`, koji nema strojni kontekst);
takav lim po ključu ne odgovara nijednoj grupi, što je sigurno ponašanje.

**BEZ novog `GroupId`.** `ManufacturingGroupKey` već postoji i već je stabilan identitet — record s
vrijednosnom jednakošću. Materijal i debljina dolaze iz zalihe, stroj s lima; ključ se time rekonstruira.
UI koncept nije postao domena.

**Materijalizacija po `(SheetStockId, MachineId)`.** Ista zaliha otvorena iz dvije strojne grupe daje **dva**
lima u rasporedu. Svjesno plaćena cijena varijante A, izravna posljedica jednostrojnosti.

**Traka na dnu canvasa** prikazuje pozicije **grupe otvorenog lima**, ne sve pozicije tog materijala i
debljine. Isti `NestingTile` / `ThumbnailRenderer` / `PartColor.For(id)` kao u popisu — pozicija je u popisu,
u traci i (od N2b-2) na limu vizualno ista stvar.

**`N/M` = traženo / postavljeno**, pri čemu se postavljeno broji **po grupi**, kroz sve njene limove, ne po
pojedinom limu (odluka Ivana): operatera zanima koliko mu je još ostalo. Do N2b-2 je `M` uvijek 0.

**Kvar viđen u aplikaciji — zaliha je izgledala udvostručeno.** Nakon promjene stroja na dvije pozicije
nastale su dvije grupe istog materijala i debljine. Obje su ispisale punu zalihu kao svoju, pa su se dva lima
čitala kao četiri. Zaliha JEST zajednička i to se ne mijenja — lagao je prikaz. Natpis više ne kaže „Dodano"
(zvuči kao „dodano ovoj grupi") nego **„Zaliha"**, a grupa koja je s nekim dijeli to izričito piše
(`dijeli se s još N grupa`). Brojka je bila istinita po grupi, a neistinita za posao.

**OTVORENO (za N2b-2): nema evidencije potrošnje zalihe.** Zaliha kaže koliko limova ima, ali raspored ne
odbija potrošeno. Dvije grupe mogu materijalizirati lim iz iste zalihe s `Quantity = 1` i dobiti dva stvarna
lima — model to ne sprječava ni ne prijavljuje. Ne rješava se sada: koliko limova stvarno treba zna se tek
kad pozicije stanu na njih, dakle u N2b-2.

**Nije u N2b-1:** slaganje, hit-test, povlačenje, kolizije, pozicije na limu.

#### N2b-1 ZATVOREN — izmjereno (2026-09-15)

Build: 0 warning, 0 error. Testovi: **1556 prošlo, 0 palo** kroz 10 projekata
(Kernel 131 · Core 358 · Post 25 · Import.NetDxf 38 · Data 66 · Geometry 80 · Rendering 40 · Cam 210 ·
Integration 38 · ViewModels 570).

**Viđeno u aplikaciji**, ne zaključeno iz koda:
- Lim kao svjetlija ploha ispunjava kadar; mjerna traka `100 mm` (prije popravka notifikacije pisalo `200 m`)
- Traka pozicija: `2/0` po poziciji, boje iste kao u popisu grupa
- **Tri grupe istog materijala i debljine, različiti strojevi:** svaka piše istu zalihu uz
  `dijeli se s još 2 grupe`; lim otvoren iz dvije različite grupe daje **dvije različite trake**
- Save → zatvaranje → otvaranje: lim i raspored ostaju Sve to je N2b-2, uz granice
dogovorene unaprijed: pointer capture, `Placement.Position`, ista `PartColor.For(id)` kao u popisu, kolizije i
izlazak izvan lima **samo vizualno bez zabrane**, i `LockedByUser` se poštuje.

### N2b-2 — ručno slaganje (2026-09-15)

**Interakcija (odluka Ivana):** klik na poziciju u traci stavlja **jedan komad** na lim; pomicanje je zatim
**lijevi drag na canvasu**, po delta-principu (hvatište ostaje pod kursorom). Drag između trake i canvasa se
NE radi — traži cijeli WinUI drag-and-drop aparat za isti rezultat.

**Lijeva tipka je bila slobodna** (pan je na srednjoj i desnoj), pa nema arbitraže između pomicanja komada i
pomicanja pogleda. Gesta ide kroz novi `ICanvasPointerHandler`, **zaseban** od `ICanvasHost`: Job i Single
Part ga ne implementiraju i ponašaju se točno kao prije.

**Smještaj NIJE nesting.** Desno od zadnjeg, uz razmak 10 mm; ako ne stane u širinu — novi red iznad svega
postavljenog. Ako ni tada ne stane, komad se **svejedno postavlja** i odmah dobiva oznaku „izvan lima":
dogovor je da izlazak označavamo, a ne branimo. Automatsko slaganje ostaje N5.

**Kolizija je GABARITNA (AABB)** — svjesno prihvaćena aproksimacija. Za konkavne pozicije daje **lažne
uzbune**: dvije vilice lijepo uklopljene jedna u drugu bit će označene kao sudar iako se metal ne dodiruje.
Prihvatljivo jer oznaka ništa ne brani i ne dira G-kod. *True-shape se NE uvodi.*

**Boja:** svaki komad je vlastita grupa ispune (`RenderScene.FillGroups`) i nosi `PartColor.For(id)` — istu
koju ima u popisu i u traci. Problematičan komad dobiva crvenkastu ispunu: problem nadjačava identitet, a
obris i dalje nosi vrstu konture. Grupe su trebale postojati jer je konturni `Id` jedinstven samo unutar
jednog dijela — mapa po Id-u dala bi dvama različitim dijelovima istu boju.

**Delete se obrađuje na KORIJENU prozora, ne na canvasu.** `SkiaCanvas` nije obična kontrola i fokus mu nije
zajamčen, pa je tipka radila samo kad bi ga slučajno dobio — a `Canvas.Focus()` je postojao isključivo zbog
toga. Uvjet je sada STANJE (otvoren lim + odabran komad), ne fokus. Isto pravilo vrijedi svugdje gdje tipka
djeluje na stanje, a ne na element pod kursorom.

**Uklanjanje** ima gumb „Ukloni s lima" u traci lima **i** tipku Delete. Gumb postoji jer je desni klik
zauzet panom, a Delete traži fokus na canvasu; undo za placement ne postoji, pa ništa ne smije biti
jednosmjerno.

**Kvar viđen u aplikaciji — postavljanje preko količine.** Traka je pokazivala `12/23`: postavljeno 23 komada
pozicije koja se traži 12 puta. Brojka `N/M` bila je samo informacija, a mora biti i **granica** — inače
raspored tvrdi da treba rezati nešto što nitko nije naručio. Granica je **ukupna količina posla**, brojana
kroz sve limove grupe (ne po limu). Kad je dosegnuta, pločica u traci je zasivljena, pa se to vidi prije
klika umjesto da klik tiho ne napravi ništa. Nakon uklanjanja se opet smije postaviti — granica je količina,
ne jednokratna potrošnja.

#### Dorada nakon smokea N2b-2 (2026-09-16)

**Gesta je DVOSTUPANJSKA** (odluka Ivana): prvi klik na komad ga samo **označi** (naglašen vanjski obris),
drugi pritisak na već označen komad počinje povlačenje. Jednostupanjsko povlačenje značilo je da svaki dodir
komada odmah mijenja raspored. Postavljanje komada **ne označava** ga automatski — inače bi isto pravilo
ponekad označavalo, a ponekad pomicalo.

**ISPUNA JE UVIJEK BOJA POZICIJE.** Ranije je komad s problemom dobivao crvenu ispunu i time gubio identitet;
to krši pravilo „ista boja u popisu, u traci i na limu". Stanje sada nosi **obris**: crven = problem, svijetao
i deblji = odabran.

**Trzanje pri povlačenju — dva uzroka, oba u obnovi prikaza, ne u računici:**
1. Svaki pomak miša prepravljao je i **traku**, a njena obnova ponovno renderira svaku sličicu kroz Skiju.
   Pomicanje ne mijenja broj komada, pa se traka pri povlačenju više ne dira.
2. Host je slušao `OpenSheetPlacements.CollectionChanged`, a obnova te kolekcije je `Clear` + N dodavanja →
   N+1 punih obnova scene (svaka gradi AABB stablo nad svim konturama) po jednom pomaku. Sada ide **jedna**
   obavijest: `PlacementsChanged`.

**BUG: gabarit nije bio tamo gdje je dio.** Geometrija DXF-a ne počinje u ishodištu, a `Placement.Position`
je TRANSLACIJA — dio završi na `Position + Bounds`. Gabarit se računao kao da dio počinje u ishodištu, pa su
okvir za sudar i okvir za pogađanje mišem stajali drugdje nego sam dio: komadi uredno na limu prijavljivali
su „izvan lima", a klik je promašivao dio pod kursorom. Sada se cilja **kut gabarita**, a translacija se
izvodi iz njega; pri povlačenju se gabarit **pomiče zajedno** s translacijom, a ne preračunava iz nje.

**Treći uzrok „miče se lim": `SetScene` sam po sebi zove `ZoomExtents`.** Ispravno kad se mijenja PRIKAZANI
OBJEKT, pogubno dok operater vuče komad — scena se tada mijenja na svaki pomak, granice rastu čim komad
prijeđe rub lima, i pogled se sam odzumira pod rukom. Uveden je `SetSceneKeepingView` (zaseban naziv, jer je
`SetScene` u `PublicAPI.Shipped`). Uklapanje na otvaranju lima radi `MainWindow`, na prijelaz zatvoreno →
otvoreno.

**Pogađanje mišem ide po STVARNOM OBRISU** (GO Ivana, nakon dva smokea u kojima „lubanju teško hvata" i „za
brisanje treba kliknuti 2×" — isti uzrok: prvi klik je hvatao krivi komad).

Zaključan redoslijed:
1. **gabarit kao jeftini prefilter** — odbacuje očito promašene bez računanja,
2. **stvarni obris** — točka mora biti na METALU: unutar vanjske konture i izvan rupa (even-odd, isto pravilo
   kojim se komad i ispunjava, pa se pogađa točno ono što je nacrtano),
3. **zadnji postavljeni pobjeđuje** kad više komada stvarno sadrži točku.

Heuristika „najmanji gabarit pobjeđuje" je **uklonjena i ne vraća se**: pomagala je kad veliki komad guta
malog, a škodila obrnuto — klik na metal lubanje hvatao je mali kružić čiji okvir ondje slučajno prolazi.

**Granica:** ovo je POGAĐANJE MIŠEM. Kolizija ostaje gabaritna, bez promjene. Lukovi se uzimaju preko
krajnjih točaka segmenata (tetiva) — odstupanje je najviše sagitta segmenta, daleko ispod praga primjetnog
za miš.

#### Odluke nakon drugog smokea (Ivan, 2026-09-16)

**Kamera se tijekom povlačenja NE MIČE.** Bez auto-pana; ako komad izađe iz kadra, operater panira srednjom
ili desnom tipkom. `SetSceneKeepingView` je rješenje. Auto-pan uz rub kadra je odbijen kao novo ponašanje s
vlastitim ugađanjem (prag, brzina) koje lako postane nervozno.

**Crveno znači „PROVJERI", ne „greška".** Oznaka je gabaritna i na konkavnim oblicima daje lažne uzbune —
dvije vilice koje se lijepo uklapaju bit će označene. Nikada ne blokira postavljanje. Sučelje zato piše
„N za provjeru", a ne „N s problemom".

**Segmentni AABB (opcija B) se NE radi sada** — zajednička odluka. Kad dođu stvarna pravila slaganja
(minimalni razmak između pozicija, margina od ruba lima, razmak za hvataljke), provjera rasporeda mora
postati JEDAN koherentan mehanizam: sudar tada prestaje značiti „dodiruju se" i postaje „bliži su od
dopuštenog". Napraviti segmentni AABB sada značilo bi pisati istu stvar dvaput.

**OTVORENO (budući korak): pravila slaganja + provjera rasporeda, kao jedan korak.** Danas postoji samo
fiksni razmak od 10 mm pri automatskom smještaju, i on nije pravilo nego zgodna vrijednost.

#### Najskuplji nalaz N2b-2: gabarit je bio ZASTARJELI PODATAK (2026-09-16)

Simptom: lubanju nije bilo moguće označiti, a obična pozicija tražila je dva klika za brisanje. Uzrok sam
tražio **tri puta u kodu i tri puta promašio** — pogađanje je bilo ispravno.

Otkrilo ga je tek mjerenje u aplikaciji (privremeni ispis u HUD-u, otad uklonjen):

```
okvir [394..594 , 401..589]   crtež [294..494 , 306..495]
```

Okvir je bio pomaknut od crteža za točno pola veličine komada — dakle za minimum geometrije dijela, koja je
centrirana oko ishodišta. Formula je prethodnog dana bila ispravljena, ali **placementi spremljeni prije tog
ispravka nose stari okvir**. Kod je bio dobar, podaci nisu.

**Popravak nije nova formula nego uklanjanje razloga.** `Placement.BoundingBox` je IZVEDEN podatak
(„za koliziju/upite"), a izvedeni podatak koji se sprema može zastarjeti. Sada se gabarit **računa iz
geometrije** pri svakoj obnovi, istom transformacijom kojom se komad crta: okvir po definiciji ne može
odlutati od crteža, a stari projekti se sami izliječe — bez migracije.

**Pouka koja se ovdje plaća skupo:** kad simptom preživi tri popravka, uzrok najvjerojatnije nije u kodu koji
se popravlja. Mjerenje je trebalo doći prije trećeg nagađanja, ne poslije.

**Tvrde granice (Ivan):** bez automatskog nestinga, rotacije, undo/redo placementa, potrošnje zalihe,
promjene G-koda/postprocesora i true-shape kolizije.

#### N2b-2 ZATVOREN — izmjereno (2026-09-16)

Build: 0 warning, 0 error. Testovi: **1578 prošlo, 0 palo** kroz 10 projekata
(Kernel 131 · Core 358 · Post 25 · Import.NetDxf 38 · Geometry 80 · Cam 210 · Integration 38 ·
Rendering 40 · ViewModels 592 · Data 66).

**Viđeno u aplikaciji**, ne zaključeno iz koda:
- Lubanja se hvata PRVIM klikom na metal; klik u izrezanu kalotu ne hvata ništa
- Kamera potpuno mirna pri povlačenju, i preko ruba lima — mjerna traka ne mijenja vrijednost
- `✓ 12/12` uz zasivljenu pločicu kad je količina dosegnuta
- Brisanje nakon JEDNOG odabira, i gumbom i tipkom Delete
- Spremi → zatvori → otvori: komadi na svojim mjestima, a **stari okviri se sami isprave** (postojeći
  projekt nosio je placemente spremljene prije ispravka i lubanja je ondje sada pogodiva)

Otvaranje lima uklapa pogled (Extents) — namjerno: kamera se ne sprema, a prethodni pogled je najčešće bio
na drugom limu ili u Jobu. Pamćenje pogleda po limu je zaseban, sitan korak ako zatreba.

### N2c — svojstva lima (2026-09-16)

Dvije Ivanove potrebe: brza promjena dimenzije lima (500×500 → 500×600) i mjesto gdje se ta svojstva vide.

#### Odluka A1 — zaliha je JEDINI autoritet za dimenzije lima

`NestedSheet` više **ne nosi kopiju** `Width`/`Height` za lim iz zalihe. Dimenzije se uvijek razrješavaju
kroz `NestedSheetSize.Resolve(sheet, stock)`, koji ima točno dva slučaja i **nijedan skriveni fallback**:

| Slučaj | Izvor dimenzija |
|---|---|
| `SheetStockId != Guid.Empty` | `SheetStock.Width/Height` |
| `SheetStockId == Guid.Empty` (virtualni radni okvir, Single Part) | vlastita polja `NestedSheet` |
| zaliha obrisana | **`null`** — stanje je nevaljano i to se vidi |

Treći redak je bitan: obrisana zaliha **nije** razlog za vraćanje stare kopije. Izvještaj o iskorištenju takav
lim preskače, canvas ne crta plohu, a naslov piše „Lim bez zalihe". Bolje vidljivo nevaljano stanje nego
uvjerljiv, a netočan broj.

Ovo je ista pouka kao zastarjeli `Placement.BoundingBox` iz N2b-2, primijenjena prije nego što je zaboljelo:
**izvedeni podatak koji se persistira prije ili kasnije zastari.** Migracija nije potrebna — stara polja se
jednostavno prestaju čitati, a STJ ih pri učitavanju ignorira.

Prestali kopirati: `SinglePartLayoutFactory` (samo za stvarni lim), `ShelfNestingStrategy`,
`NestingViewModel.OpenSheetFor`. Virtualni okvir zadržava svoja polja — on nema zalihe iz koje bi čitao.

#### Odluka: rub lima ima PREDNOST pred komadom

Klik unutar **6 piksela** od obruba pripada limu i otvara svojstva. Tolerancija je definirana u screen-space
pikselima, a `NestingSheetHost` je dijeli s mjerilom kamere prije nego je preda ViewModelu — pogodna zona
ostaje jednako široka na svakom zumu. Prednost pred hit-testom komada je nužna: bez nje bi pozicija položena
uz rub trajno zaklonila jedini način da se lim otvori.

#### Odluka: uređivanje mijenja ZALIHU, i spaja (Ivan)

Promjena vrijedi za **svu količinu** te zalihe — mijenja se sirovina, ne pojedini komad lima. Ako nove
dimenzije već postoje kao zaseban zapis istog materijala i debljine, zapisi se **spajaju** i količine zbrajaju
(isto pravilo kao pri dodavanju). Preživi **zatečeni** zapis, jer na njega već mogu pokazivati materijalizirani
limovi u rasporedu; limovi se prebacuju na preživjeli.

> **Ispravljeno kasnije** — vidi „N2c correction": prva izvedba prebacivala je samo OTVORENI lim, što je
> ostavljalo siročad i moglo udvostručiti par `(SheetStockId, MachineId)`.

U svojstvima su samo `Width`, `Height`, `Quantity`. Materijal i debljina su **prikaz**: oni određuju kojoj
grupi lim pripada, pa bi njihova izmjena bila premještanje lima u drugu grupu, a ne promjena dimenzije.

Prihvaćena posljedica smanjenja lima (Ivan): komad može ostati izvan novog gabarita i dobiva samo indikator
„za provjeru". **Ništa se automatski ne pomiče.**

**Tvrde granice:** ne diraju se margine, minimalni razmak, rotacija, nesting, G-kod ni postprocesor.

#### N2c ZATVOREN — izmjereno (2026-09-16)

Build: 0 warning, 0 error. Testovi: **1588 prošlo, 0 palo** kroz 10 projekata
(Kernel 131 · Core 361 · Post 25 · Rendering 40 · Geometry 80 · Cam 210 · Import.NetDxf 38 ·
Data 66 · ViewModels 599 · Integration 38).

**Viđeno u aplikaciji**, ne zaključeno iz koda:
- Klik na rubnu crtu otvara svojstva; 500 × 500 promijenjen na 500 × 600 i ploha se odmah prekroji
- Naslov i HUD pišu razriješenu dimenziju (`Aluminij · 2 mm · 500 × 600 mm`), pozicije ostaju na mjestu
- Uređivanje na dimenziju koja već postoji SPOJILO zalihe: `500 × 600 mm · 3 kom`, a zaliha 0,90 m²
  (2 zatečena + 1 uređeni); otvoreni lim je prešao na preživjeli zapis i nije osirotio
- Save → zatvori → otvori: ploha se i dalje crta iz zalihe, iako je lim više ne nosi

**Tri zatečena testa prepisana** (svaki s komentarom zašto), jer im je ugovor promijenjen, a ne implementacija:
`ManufacturingReportTests` (izvještaj sada treba i `Project`), `NestingSheetCanvasTests`
(`sheet.Width` → razriješena ploha), `ProjectStoreTests` (round-trip bez upisanih dimenzija).

### N2d — rubber-band selekcija (2026-09-16)

#### Razvod hit-testova — tri kriterija koja se NE miješaju (Ivan)

| Radnja | Kriterij |
|---|---|
| Pojedinačni klik | **Stvarni obris** konture (true-shape, even-odd) |
| Rubber-band | **Gabarit** (AABB placementa) |
| Sudar / izvan lima | **Gabarit** (AABB) |

Klik mora pogoditi ono što operater vidi — otuda obris. Okvir se povlači preko desetaka komada i gabarit je
ondje i brz i očekivan (CAD konvencija). Sudar je već bio gabaritan i N2d ga ne dira.

#### Selekcija je SKUP, izvedeno je izvedeno

`SelectedPlacementIds` (`HashSet`) je **jedini autoritet**. `SelectedPlacementId` (jedini član ili `null`),
`HasSelectedPlacement` i `RemoveSelectionLabel` su iz njega **izvedeni**, a jedini pisač je privatni
`SetSelection`. Alternativa — lista uz zatečeni `Guid?` — dala bi dva izvora istine za isto pitanje, a takav
par se prvom greškom razilazi i više se ne može reći koji je točan.

Inventar prije koda pokazao je da je selekcija plitka: 19 mjesta, sva u jednom ViewModelu, jednom hostu i dva
retka `MainWindow`. **Nigdje u domeni, persistenciji, Single Partu ni G-kodu** — pa migracija nije curila
izvan UI sloja. Zato je i izvedena u dva koraka: prvo sam selekcijski model (ponašanje za jedan komad
nepromijenjeno, zatečeni testovi kao mreža), pa tek onda gesta.

#### Gesta: odluka o odabiru seli u `EndDrag`

Dvije promjene ugovora, obje neizbježne:

1. **`BeginDrag` vraća `true` i za pritisak u prazno.** Značenje povratne vrijednosti je iz „vučem komad"
   postalo „preuzmi pointer". Bez toga `CanvasView` ne uzima capture, poruke o pomaku ne stižu i okvir se
   tehnički ne može razvući.
2. **Odabir se odlučuje na otpuštanju**, ne na pritisku — jer ista točka pritiska može roditi i klik i okvir,
   a razlika se vidi tek po pomaku. `EndDrag` zato dobiva svjetsku točku.

Prag je **3 px**, u screen-spaceu kao i rub lima (6 px) — mjeri podrhtavanje ruke, ne udaljenost na limu, pa
mora biti jednak na svakom zumu. Pretvorbu u milimetre radi host, jer jedino on ima kameru.

Smjer se računa iz **ukupnog** pomaka od točke pritiska, ne iz zadnjeg: inače bi se Window i Crossing
izmjenjivali svaki put kad se ruka malo vrati unatrag.

**Rub lima** zadržava prednost, ali samo kod klika bez pomaka — čim se prijeđe prag, ista gesta postaje okvir.
Da rub hvata odmah, razvlačenje koje počinje uz rub (ili izvan lima, gdje je najprirodnije) otvaralo bi
svojstva umjesto da označi.

#### Grupni pomak

Pritisak na komad **koji je već u selekciji** odmah hvata cijelu grupu — drugi klik nema smisla kad je
selekcija već potvrđena okvirom. Delta se primjenjuje na **zapamćena polazišta** svakog komada, ne na trenutne
pozicije: inače bi se greške zbrajale kroz stotine poruka o pomaku miša i grupa bi se razišla.

Uklanjanje ide u **jednoj** obnovi rasporeda za cijeli skup — obnova po komadu značila bi N preslagivanja
scene i trake za jednu radnju, isti uzrok trzanja koji je N2b-2 već jednom riješio.

Gumb nosi brojku od dva komada naviše: `Ukloni s lima (3)`. Kod jednog bi `(1)` bio šum, kod nule je gumb
ugašen. Delete i gumb vode na **istu metodu** — to je izričito pokriveno testom, da im se kriterij ne razdvoji.

#### Prikaz

`RenderScene.SelectionRect` (uz `Sheet` i `FillGroups`, isti `init` obrazac), crta se **posljednji**, na
postojećem sloju `ViewportLayers.Selection`. Window je puna linija, Crossing isprekidana — bez te razlike
operater ne zna hoće li uhvatiti i ono što okvir samo dodiruje.

Okvir **namjerno ne ulazi u `RenderScene.Bounds`**: `Bounds` hrani Zoom Extents, pa bi se pogled preslagivao
dok se okvir razvlači — ista bolest koju je N2b-2 riješio prestankom uklapanja kamere usred povlačenja.

**Tvrde granice:** ne diraju se G-kod, tehnologija, postprocesor, nesting algoritam, rotacija, model kolizije
ni pravila razmaka. Čista manipulacija placementima.

#### N2d ZATVOREN — izmjereno (2026-09-16)

Build: 0 warning, 0 error. Testovi: **1603 prošlo, 0 palo** kroz 10 projekata
(Kernel 131 · Core 361 · Post 25 · Geometry 80 · Data 66 · Import.NetDxf 38 · Rendering 40 · Cam 210 ·
ViewModels 614 · Integration 38). Prije N2d: 1588 → **+15** (13 za okvir, 2 za selekcijski model).

**15 zatečenih poziva prepisano** zbog promjene ugovora (odabir iz `BeginDrag` u `EndDrag`): 11 u
`NestingPlacementTests`, 4 u `NestingSheetPropertiesTests`, svi kroz novu pomoćnu `Click(...)`. Jednom testu
promijenjeno je i ime i tvrdnja — `Povlacenje_KlikMimoKomada_NePreuzimaGestu` → `...PonistavaOdabir`, jer
„ne preuzima gestu" od N2d više nije istina; ono što je ostalo isto i što i dalje štiti jest da klik u prazno
poništava odabir.

Jedan test je pao na prvom prolazu — i pogreška je bila u TESTU, ne u kodu: očekivao je da Window okvir
(3..400, 50..500) uhvati komad (0..100, 0..100), koji u njemu nije cijeli. Pravilo je radilo točno.

#### Potvrđeno u aplikaciji (Ivan, 2026-09-16)

Svih sedam smoke točaka prošlo. Dvije bilješke iz stvarnog korištenja:

**Grupni pomak traži pritisak na METAL bilo kojeg označenog komada** — ne na prazninu unutar okvira selekcije.
To je posljedica razvoda, ne propust: pojedinačni pritisak ide po stvarnom obrisu i kad je selekcija grupna.
Ostavljeno tako namjerno — pritisak u prazninu i dalje mora moći **započeti novi okvir**, a da praznina hvata
grupu, iz selekcije se više ne bi moglo izaći okvirom.

**NALAZ (otvoren): undo/redo za placement.** Do sada je izostanak undo/redo bio zaključana granica i nije
smetao jer se radnje odnosile na jedan komad. S grupnim brisanjem šteta jedne pogreške naraste na N komada,
pa Ivan ga ovdje prvi put traži kao stvarnu potrebu. Ne radi se u N2d — bilježi se kao zaseban korak, jer
undo/redo nad rasporedom je vlastiti mehanizam (što je jedinica poništavanja, kako se slaže s postojećim
Undo/Redo posla), a ne dodatak gesti.

### A1 — potrošnja zalihe (2026-09-17)

Nalaz otvoren još u N2b-1: dvije strojne grupe mogu iz zalihe s `Quantity = 1` materijalizirati dva lima, i
nitko to ne prebroji. Raspored je mogao tvrditi da režeš limove kojih nemaš — a to bi se u N4 pretvorilo u
G-kod za nepostojeći materijal.

#### Jedan autoritet

`StockConsumption.Evaluate(layout, stock)` → `StockUsage(StockId, Materialized, Available)`. Sučelje i
Manufacturing Report čitaju **isti** rezultat; da svatko broji za sebe, zaglavlje grupe i izvještaj mogli bi
reći različitu stvar o istoj zalihi — a izvještaj je zadnja kontrolna točka prije rezanja.

Rezultat se **ne sprema**. Izvodi se iz `NestingLayout` + `SheetStock` pri svakoj obnovi, iz istog razloga
zbog kojeg dimenzije lima više ne stoje u `NestedSheet` (N2c) ni gabarit u `Placement` (N2b-2): treći broj koji
bilježi ono što se već zna iz druga dva prije ili kasnije zastari.

#### Pravila (Ivan, zaključano)

| | |
|---|---|
| `Quantity = 0` | **neograničeno**, ne „nema zalihe" — ne može se prekoračiti |
| prekoračenje | **Warning**, nikad iznimka ni zabrana otvaranja |
| lim bez zalihe (obrisana) | **zasebno** nevaljano stanje (N2c), ne miješa se s prekoračenjem |
| virtualni okvir (`Guid.Empty`) | nije zaliha, ne troši ništa |
| smanjenje `Quantity` ispod materijaliziranog | ništa se ne briše, ne premješta i ne popravlja — posljedica se izvede i pokaže |

**Nema tihog fallbacka** tipa „ako nema zalihe, samo napravi još jedan lim". Materijalizacija se ne zaustavlja
niti se sama ispravlja — samo postaje vidljivo da je raspored iznad raspoložive zalihe.

#### Gdje se vidi

Zaglavlje grupe uz „Zaliha …" (ondje operater odlučuje) i `NESTING_STOCK_OVER` u Manufacturing Reportu (ondje
se lovi prije rezanja). Na čipu lima stoji i znak za tu konkretnu zalihu. **Ne** u naslovu otvorenog lima —
ondje je prekasno.

Grupa je označena ako je **bilo koja** njezina zaliha prekoračena. Zaliha nema stroj, pa je zajednička s
drugim grupama (`SharedNote`) i prekoračenje može doći od lima otvorenog u susjednoj grupi — zato se broji po
zalihi, a ne po grupi.

#### Što nije dirano

`ShelfNestingStrategy` već poštuje `Quantity` u vlastitoj petlji, ali **nije wire-an** (N5). Namjerno ostaje
kakav jest, uz komentar koji upućuje na `StockConsumption`: mijenjati kod koji se ne izvršava znači riskirati
bez ijednog testa koji bi to primijetio. **Spajanje te dvije grane na isti izračun ide s N5.**

### N2c correction — merge ne smije razbiti invarijantu (2026-09-17)

A1 je otkrio nešto što nije bilo u potrošnji: zaglavlje je pokazivalo „Raspored traži 4 lima" uz **tri** grupe.
Mjerenje spremljenog projekta (13 limova) dalo je stvarni uzrok:

```
Duplicirani (SheetStockId, MachineId) parovi: 2
Limovi čija zaliha NE postoji (siročad):      4
```

#### Korijen — jedan propust, dvije posljedice

Merge u `ApplySheetProperties` brisao je zalihu A i prespajao **samo otvoreni lim**. Ali zalihu A koristi po
jedan lim za **svaki stroj**. Ostali su ostajali pokazivati na zapis kojeg više nema → **siročad**. A
prespojeni lim mogao je na zalihi B zateći lim istog stroja → **duplikat**.

Invarijanta koja je time padala i koju sada štitimo:

> Par **`(SheetStockId, MachineId)` je jedinstven** među limovima rasporeda, a svaki `SheetStockId` postoji
> među zalihama (ili je `Guid.Empty` = virtualni okvir).

#### Ugovor (Ivan, zaključano)

**CHECK-BEFORE-MUTATE.** Prvo se provjere SVI parovi, pa se tek onda išta mijenja. Da se provjeravalo usput,
odbijanje bi zateklo pola posla napravljenog — a netaknuto stanje je upravo ono što se štiti.

| A | B (isti stroj) | Ishod |
|---|---|---|
| prazan | prazan | ukloni A, ostaje B |
| pun | prazan | ukloni B, **prespoji A** (komadi ostaju) |
| prazan | pun | ukloni A, ostaje B |
| **pun** | **pun** | **merge odbijen — ništa se ne dira** |

Lim zalihe A **bez para** na B se jednostavno prespaja. To je ono što je prije nedostajalo.

Odbijanje se vraća kao `SheetPropertiesOutcome.RejectedSheetsInUse` — **povratna vrijednost, ne event**: odluka
je time testabilna bez ijednog mocka, a tekst poruke ostaje u App sloju (postojeći `IMessageService`).

#### Zatečena šteta se NE migrira

Stari projekti sa siročadima i duplikatima ostaju kakvi jesu. Razlika prema `BoundingBox`-u iz N2b-2, koji se
sam izliječio: ondje je bila **čisto izvedena geometrija**, ovdje je **raspored s korisničkim odlukama**.
Automatsko brisanje lima ili spajanje placementa pri učitavanju moglo bi obrisati komade koje je operater sam
postavio. Popravak je **preventivan**, ne retroaktivan.

`StockConsumption` se ne dira. Siročad već ne broji (to je zasebno stanje), duplikate broji — i to je točno,
jer oni stvarno postoje u rasporedu.

#### Izmjereno

Build: 0 warning, 0 error. Testovi: **1626 prošlo, 0 palo** → **+7** (svih sedam slučajeva iz ugovora).
Nijedan zatečeni test nije pao: `Uredivanje_NaPostojeceDimenzije_SpajaZalihe` i dalje vrijedi, samo sada
prolazi kroz novi put.

`MoveOpenSheetToStock` je **obrisan**, ne popravljen. Bio je uzrok po samoj svojoj definiciji — znao je samo
za otvoreni lim, a problem je bio u svim ostalima.

#### Izmjereno (2026-09-17)

Build: 0 warning, 0 error. Testovi: **1619 prošlo, 0 palo** (Core 371 · Kernel 131 · Post 25 ·
Import.NetDxf 38 · Geometry 80 · Cam 210 · Rendering 40 · ViewModels 620 · Integration 38 · Data 66).
Prije A1: 1603 → **+16** (8 za sam izračun, 2 za izvještaj, 6 za sučelje). **Nijedan zatečeni test nije
trebalo mijenjati** — potrošnja je nov, izveden podatak i ne mijenja nijedan postojeći ugovor.

Zamka koja se ponovila drugi put u istom danu: `FormattableString.Invariant($"…" + $"…")` ne prevodi se —
spajanje s `+` pretvara interpolirani niz u obični `string` i preopterećenje s handlerom nestane. Isti uzrok
kao raniji CS1620 kod `string.Create`. Formatiranje se izdvaja u zasebnu varijablu, nikad se ne lijepi.

### Vizualni popravak: odabir na problematičnom komadu (2026-09-17)

**Nalaz (Ivan, iz N2d smokea):** „ako je part izvan lima ili se preklapa s drugim, kontura je crvena, pa kad
se selektira samo malo promijeni intenzitet te se teško primijeti da je selektirana."

**Uzrok je odluka iz N2b-2**: problem i odabir su **dva nezavisna stanja**, a oba su bila gurnuta u **jedan
kanal** — boju obrisa, uz pravilo „problem je jači signal". Kad su istovremena, crveno je pobjeđivalo i odabir
je ostajao vidljiv samo kao razlika u debljini (2.5 px prema 3.5 px), koja se na ekranu ne razaznaje.

**Rješenje (odluka B):** `SceneFillGroup` dobiva **drugi, tanji obris** (`InnerOutlineColor`), nacrtan preko
vanjskog po istoj putanji. Svako stanje dobiva svoj kanal:

| Stanje | Vanjski obris | Unutarnji obris |
|---|---|---|
| uredan | — | — |
| odabran | svijetli 3.5 px | — |
| problem | crveni 2.5 px | — |
| **problem + odabran** | **crveni 4.0 px** | **svijetli 1.5 px** |

Ispuna se i dalje **ne dira** — ona je identitet pozicije i to pravilo stoji od N2b-2.

Pouka koja se ponavlja: **dva nezavisna stanja ne smiju dijeliti jedan vizualni kanal.** Prioritet („problem je
jači") rješava sukob samo prividno — jedno stanje jednostavno nestane.

### Bugfix: hit-test je gađao TETIVE, ne lukove (2026-09-17)

**Nalaz (Ivan):** „ova se pozicija ne da micati… klik hvata na više mjesta, nema pravila, klik klik dok ne
nabodeš." Dio: Xbox logo (`DXFPAR0104`), ⌀ 64.8 mm.

#### Uzrok

`ContainsPoint` je radio ray casting nad **krajnjim točkama segmenata**. Vlastiti komentar je to i pisao, uz
tvrdnju da je odstupanje „daleko ispod praga primjetnog". **Mjerenje je tu tvrdnju oborilo:**

```
Najveće odstupanje tetive od luka:   8.95 mm   (14 % veličine dijela)
Puni krug r = 32.38:  Start == End → tetiva duljine 0 → zraka ga NIKAD ne presijeca
```

Taj logo je **isključivo** lukovi i krugovi — nijedna ravna linija. Vanjski obris za hit-test **nije
postojao**, a X od dvanaest lukova bio je izobličen mnogokut od tetiva. Otud dojam nasumičnosti: ponegdje se
tetiva i luk slučajno poklope.

**Crtanje je cijelo vrijeme bilo točno** jer `SceneRenderer` ide kroz `DisplayTessellation`. Hit-test nije.
Dva različita prikaza iste geometrije — crtalo se jedno, pogađalo drugo.

Isti uzrok objašnjava i zašto **lubanja** nikad nije bila sasvim u redu: ona ima 1655 linija i 33 luka, pa
uglavnom pogađa i griješi baš oko lukova. U N2b-2 smo popravili zastarjeli `BoundingBox` i simptom se povukao
dovoljno da izgleda riješeno — nije bio.

#### Rješenje (odluke Ivana)

`Kernel.PointInPolygon.Contains(polyline, point, chordTolerance)` — even-odd nad geometrijom u kojoj su lukovi
**tesselirani** postojećom `Tessellation.TessellateArc`. Druga izvedba tessellacije se ne piše.

| Odluka | |
|---|---|
| Tolerancija | **fiksna 0.05 mm** — pogađanje geometrije je geometrijsko pitanje, ne vizualno; isti klik na istoj geometriji uvijek daje isti odgovor, bez obzira na zum |
| Mjesto | **Kernel**, uz `Tessellation` — nije nesting-specifično i ne smije ovisiti o View/App sloju |
| Opseg | općenito ispravno za `LINE`, `ARC` i `CIRCLE` — **bez posebnog slučaja za Xbox** |

Nisu dirani: `DrawnBounds` (koristi `segment.Bounds`, što je za luk već točan AABB), renderer, AABB kolizija.

#### Izmjereno i potvrđeno (2026-09-17)

Build: 0 warning, 0 error. Testovi: **1649 prošlo, 0 palo** → **+23** (11 u Kernelu po vrstama segmenata,
12 regresijskih nad stvarnim `DXFPAR0104`). Nijedan zatečeni test nije pao — `LINE` ponašanje je ostalo
identično, što je i bio uvjet.

U aplikaciji: Xbox se hvata **jednim klikom** na prsten sa svake strane i u sredini slova X. Dvostruki obris
radi — komad koji viri s lima, kad se označi, nosi crveni obrub s bijelom linijom unutra.

**Bilješka o testu koji je pritom pao:** regresijski razred u `Inostvor.Integration.Tests` tvrdio je da
sredina X-a nije metal, jer even-odd nad konturama iz `IntegrationChain` ondje daje paran broj presjeka. U
aplikaciji je metal. Razlika je u SKUPU kontura: `HitsMetal` radi nad
`PartItemViewModel.PreviewScene.Contours`, a test nad rezultatom `IntegrationChain`-a — to nije ista lista.
Tvrdnja o sredini zato NIJE pinana; ostalo je zapisano kao otvoreno pitanje uz test, jer bi pinanje fiksiralo
pogrešan skup. Pokriveno je ono što je izmjereno: prsten je pogodiv sa svake strane, izvan logotipa nema
metala.

#### Pouka

**Komentar koji tvrdi da je aproksimacija „ispod praga primjetnog" je hipoteza, ne mjerenje.** Ovaj je stajao u
kodu od N2b-2 i sam sebe opravdavao dok ga brojka nije oborila — 8.95 mm naspram „ispod praga".

Druga, skuplja: pri traženju ovog uzroka tri su puta zaredom donesena zaključka iz SLIKE umjesto iz mjerenja
(„u sredini se krakovi spajaju", „filtar je kriv", „pravilo ispune se razilazi"). Svaki je bio uvjerljiv i
svaki pogrešan. Jedan korisnikov klik razriješio ih je sva tri. **Kad postoji način da se stvar vidi u
aplikaciji, on ide PRIJE trećeg zaključka, ne poslije.**

### N3 — redoslijed rezanja među komadima na limu (2026-09-18)

#### Nalaz iz inventara

Redoslijed rezanja **već je postojao** — kao poredak liste `NestedSheet.Placements`, koju
`SheetProgramComposer` prolazi bez sortiranja. Ali nitko ga nije **odlučivao**: nastajao je kao redoslijed
kojim je operater klikao pločice u traci. Dva operatera s identičnim rasporedom dobila bi različit G-kod.

#### Odluka: autoritet ostaje lista, dodaje se kontrola

**`NestedSheet.Placements` je autoritet. `Placement.Order` se NE uvodi** — polje bi duplo zapisivalo ono što
lista već nosi, a to je greška koju je projekt platio dvaput (kopirane dimenzije lima u N2c, zastarjeli
gabarit u N2b-2). Redni broj koji operater vidi **izveden** je iz položaja u listi.

#### Model 1 — stabilan pomak po elementu

Svaki odabrani komad pomiče se **točno jedno mjesto**; međusobni poredak odabranih ostaje; neodabrani
popunjavaju ostatak u svom poretku. **Atomarno**: ako bi bilo koji prešao granicu, ne miče se nijedan.

```
A B C D,  odabrani {A, C}   →  natrag  →  B A D C  →  naprijed  →  A B C D
```

Razmatran je i „skupi pa pomakni" (blok se prvo komprimira). Odbijen jer bi kod nesusjednog odabira na prvi
klik odnio komad za dva mjesta i **ne bi bio poništiv vlastitom suprotnošću**. Budući da N3 namjerno nema
undo, reverzibilnost geste je jedina zaštita operatera.

**Nalaz iz pisanja testova:** nesusjedni odabir u aplikaciji **trenutno nije moguć** — rubber-band je jedini
način višestrukog odabira (N2d), a okvir od prvog do trećeg komada nužno obuhvaća i drugi. Model 1 i Model 2
razlikuju se, dakle, samo u slučaju koji operater danas ne može proizvesti. Model 1 svejedno vrijedi i
pokriven je, pa je ponašanje definirano prije nego Ctrl-klik jednom dođe.

#### Undo: namjerno NE u N3

`UndoCoordinator` snima isključivo na `JobViewModel.Reprocessed`, a `ReplaceSheet` (pomak, brisanje,
postavljanje) ga ne okida. **Nijedna placement operacija danas nije undoable.** Uvesti undo samo za redoslijed
značilo bi da je pomicanje komada i dalje nepovratno — nedosljedno. Undo/redo placementa ostaje zaseban nalaz
koji to rješava **za sve operacije odjednom**.

#### Smjer: gore = KASNIJE (Ivan, nakon smokea)

Prva izvedba slijedila je logiku popisa: ↑ = prema vrhu = manji redni broj. Smoke je pokazao da na canvasu
strelica neizbježno asocira na **smjer po limu**, ne na položaj u popisu. Odluka: **↑ = veći redni broj
(kasnije)**.

Posljedica koja se morala riješiti odmah: tipka `PageUp` je prvotno bila zaključana kao „prema početku
popisa", pa bi gumb i tipka radili suprotno. **Usklađeni su** — gumb i tipka su ista naredba, a operater ih ne
bira po mentalnom modelu nego po tome što mu je bliže ruci.

#### Izmjereno (2026-09-18)

Build: 0 warning, 0 error. Testovi: **1664 prošlo, 0 palo** → **+15** (13 za redoslijed, 1 round-trip poretka,
1 guard prema `SheetProgramComposer`u). Nijedan zatečeni test nije pao.

Potvrđeno u aplikaciji: brojevi 1..N na komadima, pomak jednog i bloka, granice ugašene, `Save/Open` čuva
poredak, povlačenje po limu ga ne dira.

#### Rupe koje je inventar pronašao, a nisu bile kvarovi

Nijedan zatečeni test nije provjeravao poredak s **više** placementa: svi round-trip testovi imali su jedan.
Dodana su dva guarda — round-trip s tri placementa, i provjera da `SheetProgramComposer` predaje operacije
točno u poretku `Placements`. Taj drugi je jedina veza N3 i N4: da ondje ikad uđe sortiranje, korisnikova
odluka ne bi stigla do stroja.

### Redoslijed inkremenata (Ivan, 2026-09-14)

| | Sadržaj |
|---|---|
| **N1** | priprema proizvodnog prostora — mod + grupe + nedefinirane pozicije **(napravljeno)** |
| **N2a** | procjena potrebne površine + dodavanje limova u zalihu **(napravljeno)** |
| **N2b-1** | lim kao svjetlija ploha na canvasu + persistencija `NestingLayout` **(napravljeno)** |
| **N2b-2** | **ručni** placement (hit-test, drag, kolizije vizualno) **(napravljeno)** |
| **N2c** | svojstva lima: klik na rub → dimenzije; popravak `NestedSheet` ↔ `SheetStock` **(napravljeno)** |
| **N2d** | višestruki odabir (gumeni okvir: Window + Crossing) + pomicanje skupine **(napravljeno)** |
| **N3** | redoslijed rezanja na razini lima |
| **N4** | `SheetProgram` → G-kod za cijeli lim |
| **N5** | automatsko slaganje |

Ručno prije automatskog je namjerno: daje upotrebljiv alat rano i tjera nas da odlučimo što je „ispravan
raspored" prije nego to zapiše algoritam. `ShelfNestingStrategy` već postoji i čeka N5 — ne koristi se prije.

### Što Lantek Expert Cut potvrđuje, a što namjerno NE preuzimamo

Lantek tretira nesting kao cijeli proizvodni korak: dijelovi → lim → raspored → tehnologija → redoslijed →
CNC. Kombinira automatsko, poluautomatsko i ručno slaganje, i sam predlaže ostatke iz skladišta.

**Potvrđuje:** stroj je dio proizvodnog konteksta (ne „neki lim, neki stroj"); ručno i automatsko slaganje su
ravnopravni, ne faze; raspored je trajan, ne rezultat jednog klika.

**Ne preuzimamo (svjesno):** Lantekova „Technology" sekcija drži razmake, lead-in/out, common cut,
micro-jointe i pre-cuts **na istom ekranu** kao nesting. Kod nas to već živi u CAM/Technology sloju
(ADR-031/040/043/045) i ondje ostaje. Držati ih zajedno samo zato što ih Lantek prikazuje zajedno bilo bi
miješanje slojeva koje cijela ova arhitektura izbjegava.

**Tvrda granica koja iz toga slijedi:** nesting proizvodi **raspored i normalizirane operacije**; putanja i
G-kod ostaju u postojećem CAM i postprocesorskom lancu. `Part → CAM → Toolpath` po dijelu, pa
`SheetProgram → Postprocesor → G-kod` po limu. **Nesting ne postaje drugi CAM.**
