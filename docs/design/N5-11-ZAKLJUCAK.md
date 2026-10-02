# N5.11 — ZAKLJUČAK: Presloži lim · Rasporedi odabrano · Rasporedi sve

Status: **ZATVORENO** (M1–M5: gate i smoke po inkrementu). Datum: 2026-10-02.
Podloga: `N5-11-INVENTAR-RASPOREDI-SVE.md`, `N5-11-MINIPLAN.md`.

Dokument odvaja **odluke N5.11** (semantika koju je korisnik zaključao) od **usputnih nalaza i popravaka**
(implementacijske greške i performanse otkrivene tijekom rada). Sve brojke su IZMJERENE; procjene nisu navedene.

---

## 1. Odluke N5.11 (zaključana semantika)

| operacija | kandidati | fiksni | redoslijed rezanja |
|---|---|---|---|
| **Presloži lim** (M3; bivši „Rasporedi") | svi nezaključani | zaključani | nepromijenjen |
| **Rasporedi odabrano** (M4) | odabrani ∩ nezaključani | svi ostali (neodabrani + zaključani) | nepromijenjen |
| **Rasporedi sve** (M5, odluka b) | postojeći nezaključani + NOVI za preostale količine | zaključani | postojeći nepromijenjeni, novi na kraj |

Zajedničko svim trima:

- **Sve ili ništa** (opcija c): neuspjeh ne mijenja lim ni traku i ne stvara korak povijesti.
- **`Placement.Id` i mjesto u listi** postojećih se ne mijenjaju; mijenjaju se samo položaj i kut kandidata.
- **Jedan korak povijesti** po uspješnoj operaciji („Automatski raspored lima", „Raspored odabranih", „Rasporedi sve").
- **`LockedByUser`** je trajno svojstvo (sprema se u projekt). Ograničava SAMO automatske raspoređivače — ručno
  povlačenje je dopušteno. Zaključavanje ima prednost pred odabirom.
- **Neispravan fiksni** — izvan lima, u metalnom preklopu ili dodiru (H3) s drugim fiksnim, ili pod kutom koji nije
  višekratnik 90° — je greška ulaza `SheetArrangeOperationOutcome.InvalidFixedPlacement`, otkrivena PRIJE
  raspoređivača i prije bilo kakve mutacije. Fiksni u pojasu margine NIJE greška.
- Bez zaključanih komada „Presloži lim" daje identičan rezultat kao prije N5.11.

Odluke po inkrementima:

- **M1** — `SheetArrangeInput.Fixed` (javno); NFP fiksne stavlja u početni skup postavljenih; Row preskače zauzeto
  udesno i novi red otvara iznad komada koji sijeku tekući red; rezultat sadrži samo kandidate.
- **M2** — fiksni u STVARNOJ orijentaciji: `NfpVariantKey` i `NestingGeometryKey` dobivaju `Mirror` (zadano `None`);
  varijanta fiksnog istim `PlacementTransform` lancem kao prikaz i gabarit (gate jednog lanca).
- **M3** — (a) zrcaljeni kandidati zadržavaju zrcaljenje i traže zrcaljenu NFP varijantu (`AdditionalVariants`);
  naredbe Zaključaj/Otključaj (paleta); lokot uz redni broj; gumb „Presloži lim".
- **M4** — „Rasporedi odabrano" u paleti komada; odabir ostaje na istim komadima.
- **M5** — odluka b: sve što nije zaključano smije se presložiti. Manjak = `Required − Placed` iz stanja prije
  operacije; novi komadi postoje samo u ulazu i upisuju se tek uz uspjeh; gumb u traci (ne ovisi o odabiru).
  Dostupnost: barem jedan nezaključani postojeći ILI barem jedna preostala količina.

## 2. Usputni nalazi i popravci (nisu nova semantika)

| nalaz | uzrok | popravak | izmjereno |
|---|---|---|---|
| napredak „komad k / N" s fiksnima prelazio N | brojio je i fiksne | broji samo kandidate | smoke 52 DXF, 4 zaključana: „komad 9 / 48" |
| zrcaljeni nezaključani kandidat s nezrcaljenim NFP obrisom (od N5.4) | ključ kandidata bez `Mirror` | dio M3 (odluka a) | smoke: 37 zrcaljen, bez preklopa |
| hladni „Presloži lim" spor | parovi NFP-a na zahtjev slijedno; Workstation GC (P4c: 68 % u GC-u) | skupni dohvat + paralelni izračun nedostajućih parova u poretku zahtjeva; Server GC u aplikaciji | **P4e 52 DXF: 359 s → 80 s (4,5×), identičan rezultat** na 4 skupa + 52 DXF; **smoke hladno 4 min 45 s → 1 min 35 s** |
| otvaranje lima s grunfom ~49 s | H3 kolizija: presjek granica svaki segment sa svakim | `AabbTree` indeks segmenata kao prefiltar, isti konačni test istim redoslijedom; stari algoritam kao referenca za paritet | **mjereno 49,2 s (kolizija 48,7 s) → < 1 s** (smoke ~0,8 s) |
| „Prekini" u skočnom statusu bez učinka kod „Rasporedi odabrano" | paleta je light-dismiss i ostajala otvorena — prvi klik ju je samo zatvarao | „Rasporedi odabrano" zatvara paletu | smoke: prekid prvim klikom |
| „Presloži lim" siv nakon „Rasporedi sve" na praznom limu | dostupnost se nije javljala pri promjeni broja komada | dostupnost sve tri operacije prati obnovu lima | smoke + test |
| status rasporeda u traci rezan / „Prekini" izvan vidljivog dijela trake | uska traka | skočni status na dnu platna (napredak, Prekini, ×); poruka pripada limu | smoke |

## 3. Testovi (A / B / C)

- **A (namjerno promijenjena semantika):** u M2 `Fiksni_IzvanUgovora_Baca` (preimenovan; 45° i isti Id bacaju).
  Ostali inkrementi bez A.
- **B (samo kostur):** preimenovanje `FixedVariants` → `AdditionalVariants` u testovima (M3); opcionalni parametri
  `NestingLockTests.Build(postavljeno)` i `NestingUndoDescriptionTests.Create(sRasporedom)` (M5) — zadane vrijednosti
  iste kao prije.
- **C:** svi ostali postojeći testovi nepromijenjeni.
- **Novi (izbor):** Row/NFP `Fiksni_*`; lanac fiksne varijante (Integration); zrcaljeni kandidat (Core);
  `NestingLockTests` (zaključavanje, Presloži lim, InvalidFixedPlacement, margina, ručno povlačenje, M4 odabrano,
  M5 rasporedi sve, dostupnost); Undo/Redo zaključavanja i „Rasporedi sve"; paritet H3 (rubni slučajevi + 3 000
  nasumičnih parova); paralelni izvor (skupni = pojedinačni, isti raspored, prekid); mjerna proba P4e.

## 4. Gate po koracima

| korak | gate |
|---|---|
| M1 | 2349 / 0 / 0 |
| M2 | 2359 / 0 / 0 |
| M3 | 2377 / 0 / 0 |
| hladni preslagivanje + skočni status | 2383 / 0 / 0 (Core 3× zaredom zelen) |
| poruka pripada limu | 2384 / 0 / 0 |
| H3 indeks | 2386 / 0 / 0 |
| M4 | 2391 / 0 / 0 |
| **M5 (završno N5.11)** | **2398 / 0 / 0** |

## 5. Smoke (aplikacija)

- M3: bez zaključanih katalog 800 × 800 → **785 × 412** isti; zaključani 1, 34, 35 ostaju; ručno povlačenje
  zaključanog; 37 zrcaljen + 180° zaključan — ostalo oko njega; zrcaljeni nezaključani bez preklopa; izvan lima i
  preklop zaključanih → poruka, lim nepromijenjen; margina nije greška; Undo/Redo zaključavanja; lokoti preživljavaju
  spremanje; 52 DXF s 4 zaključana → „komad k / 48".
- M4: 30 odabranih oko 8 neodabranih; zaključani odabrani stoji; paleta se zatvara; „Prekini" prekida; Ctrl+Z jedan korak.
- M5: prazan lim → 41 komad, traka 6/6, 1/1; 6 zaključanih + 35 novih oko njih; prevelika količina → „ne svi
  zajedno", lim i traka nepromijenjeni; Undo vraća lim i traku; „Presloži lim" dostupan odmah nakon.
- LUBANJA/grunf: hladni raspored ~1 min; otvaranje lima < 1 s.

## 6. Poznata ograničenja i otvoreno

- Kvaliteta slaganja oko fiksnih je „ispravno, ne optimalno" (Row); fiksni usred lima lome redove i kod NFP-a.
- Row put nakon „Prekini" ne piše „Prekidam…" (Row nema token; zaključano u N5.4).
- Izvan N5.11, zasebni koraci: poruka za „bez promjene" i brisanje statusa na Undo/Redo (GO dan), Delete u job
  modu (GO dan), `.tap` datoteke u `artifacts/sheetcam-repro` bez iznimke u `.gitattributes`, sudbina
  `PreparedNfpSet`, tolerancija luka napuhivanja (mijenja geometriju), S1 (povreda razmaka).
