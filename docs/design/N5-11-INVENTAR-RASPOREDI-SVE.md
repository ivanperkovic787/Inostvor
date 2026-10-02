# N5.11 — INVENTAR: „Rasporedi sve" i „Rasporedi odabrano" (bez koda, bez odluke)

Status: **INVENTAR**. Datum: 2026-10-02. Ideja korisnika nakon N5.10-M.

Cilj:

- **Rasporedi sve** — `Partovi/količine → Arrange → Placementi`, bez ručnog `PlaceOnOpenSheet` kao preduvjeta;
- **Rasporedi odabrano** — `fiksni placementi → prepreke`, `odabrani → kandidati → Arrange`.

Inventar ne odlučuje o: djelomičnom rezultatu (a/b/c), API-ju, proširenju Row-a.

---

## 1. Četiri pojma — gdje danas žive

| pojam | gdje | stanje danas |
|---|---|---|
| **količina koju treba proizvesti** | `Part.Quantity` (domena, `int`); traka: `SheetStripItemViewModel.Required` | po DIJELU, za cijeli posao |
| **postojeći placement** | `NestedSheet.Placements` (lista = autoritet redoslijeda rezanja); `Placement.Id` = `Guid.NewGuid()` pri stvaranju | po LIMU; traka broji `Placed` **kroz sve limove grupe** (stroj + materijal + debljina) |
| **kandidat za nestiranje** | `SheetArrangeInput.Placements` — VM ga puni s **`sheet.Placements` cijelog otvorenog lima** | danas = svi placementi lima; pojam „kandidat" ne postoji odvojeno |
| **zaključan / fiksiran** | `Placement.LockedByUser` (ADR-011) postoji u modelu i ide u projekt, **ali ga nitko ne piše ni čita** u N5 putu; `SheetArrangeInput` ga namjerno ne vidi („ugovor: ništa nije zaključano", `N5-2-ARRANGE-INPUT.md` §3) | mrtvo polje (izričito označeno u `SheetArrange.cs`) |

Preostalo za proizvesti po dijelu = `Required − Placed` (traka to već prikazuje kao „8/3").

**Primjer iz pitanja — 10 komada A, 5 na limu, označim 2:** danas postoje samo „5 placementa na limu" i „5 koji
nisu nigdje" (razlika u traci). Odabir je skup `Placement.Id` na OTVORENOM limu (`SelectedPlacementIds`). Ništa u modelu
ne razlikuje „2 odabrana" od „3 neodabrana" osim trenutnog odabira u UI-ju — značenje „odabrano" dakle mora biti
definirano operacijom, ne modelom.

## 2. Ugovor raspoređivača danas (N5.2, zaključan)

- **„PRESLOŽI, ne NAPUNI"** (`ISheetArrangeStrategy` doc; `N5-2-ARRANGE-INPUT.md` §3: „dostupni komadi koji nisu
  na limu — operacija je PRESLOŽI, ne NAPUNI; dodavanje komada s liste je zasebna operacija s vlastitim ugovorom").
- Smije mijenjati samo `Position`, `RotationDegrees`, `BoundingBox`. Ne smije dodati ni izgubiti placement.
- **All-or-nothing** (oba raspoređivača): `CannotArrangeAll` / `PieceDoesNotFit` → nema rezultata.
- Izlazni redoslijed = ulazni (autoritet redoslijeda rezanja).
- VM nakon raspoređivača provjerava **invarijantu identiteta**: isti broj i isti skup `Placement.Id` kao na limu
  (`PredajRaspored`).
- Ulaz ne poznaje prepreke (fiksne komade).

**Posljedica za „Rasporedi sve":** ugovor raspoređivača NE mora se mijenjati ako VM kandidate (preostale količine)
preda kao NOVE placement zapise u ulaznoj listi — raspoređivač ih samo „presloži" s privremenih položaja. Mijenja se
VM invarijanta identiteta (ulaz = postojeći + novi kandidati) i ono što se upisuje. To NIJE ručni `PlaceOnOpenSheet`
niti međukorak na limu: kandidati postoje samo u ulazu i upisuju se tek uz uspjeh. (Zapisano kao opažanje, ne odluka.)

## 3. Row i NFP prema pojmu „kandidat"

**Row (`RowSheetArrangeStrategy`) — izmjereno iz koda, ne pretpostavljeno:**

- slaže **sve** ulazne placemente od praznog lima (`cursorX = usable.MinX`, `redY = usable.MinY`);
- po komadu samo **dva kandidata**: (kursor, tekući red) i (lijevi rub, novi red **iznad svega postavljenog**);
- sudar provjerava nad listom već postavljenih okvira (`Sudara(postavljeni, …)`).

Kad bi fiksni okviri ušli u `postavljeni`, sudar bi se ispravno detektirao, ali Row ne zna obići prepreku: komad koji
udari u fiksni otišao bi u novi red iznad SVIH fiksnih komada. Row je dakle vezan uz pretpostavku „svi su kandidati"
**u generiranju kandidata**, ne u provjeri sudara. Postojeći `ManualPlacement.NextFreeCorner` (N5.3) već zna
preskočiti zauzeto desno — moguća podloga, ne odluka.

**NFP (`NfpSheetArrangeStrategy.Slozi`):**

- `postavljeni` je lista `(varijanta, položaj)`; NFP para dolazi iz izvora (N5.10) i pomakne se za položaj;
- fiksni komad = unos u `postavljeni` PRIJE prvog kandidata (njegova varijanta pod njegovim kutom + njegov položaj).
  Parovi (fiksni × kandidat) računaju se na zahtjev kao i svi ostali — bez posebnog slučaja (isto što je predvidio
  `N5-DEFINICIJE.md` §4.3);
- otvoreno: fiksni komad izvan korisne plohe ili preklopljen s drugim — NFP to ne provjerava (ulazi kao prepreka kakva
  jest).

**Zajedničko:** `NestingPlacementOrder.Ffd` slaže samo ulazne placemente; fiksni u FFD ne bi smjeli ulaziti.

## 4. Što danas postoji za „napuni iz zalihe"

- `INestingService` + `ShelfNestingStrategy` (ADR-011): uzima dijelove i količine i zalihu, puni VIŠE limova,
  ima `NestingInput.LockedPlacements`. Registriran u DI, ali ga **VM ne zove** (izričito: „ne zove se
  `INestingService`"); N5.2 ga je svjesno zaobišao jer „ima vlastitu semantiku više limova, troši zalihu i pogrešno
  tretira pomak gabarita". Nije podloga bez zasebne odluke.

## 5. Limovi i zaliha

- `OpenSheetFor(group, stock)` otvara **jedan** `NestedSheet` po (zaliha, stroj): traži postojeći s istim
  `SheetStockId` i `MachineId`, inače ga stvara. Druga instanca istog lima danas **ne postoji kao radni tok**, iako ju
  model (`NestingLayout.Sheets`) ne zabranjuje.
- `SheetStock.Quantity` se prikazuje kao potrošnja (`StockUsage`, `IsOverConsumed`), ne kao broj `NestedSheet`-ova.
- Za varijantu (b) „ostatak na sljedeći lim" to znači: radni tok više instanci istog lima trenutno ne postoji.

## 6. Količina, `Placement.Id`, brisanje, odabir, Undo

| | danas |
|---|---|
| granica količine | `PlaceOnOpenSheet` odbija kad je `Placed ≥ Required` (po grupi) |
| `Placement.Id` | novi `Guid` pri stvaranju; nepromijenjen kroz raspored, povlačenje, Undo (snapshot dokumenta) |
| brisanje | `RemoveSelectedPlacement` — uklanja odabrane s lima u JEDNOJ promjeni; brojke u traci se vraćaju |
| odabir | skup `Placement.Id` otvorenog lima: klik, pojas (crossing/window), kontekstni izbornik; nema odabira u traci |
| Undo | `ReplaceSheet(..., description)` → `NotifyEditedWithoutReprocess` → JEDAN korak po potvrđenoj promjeni (raspored = „Automatski raspored lima") |
| redoslijed rezanja | lista placementa; raspoređivač ga čuva; novi placement danas ide na kraj (`PlaceOnOpenSheet`) |
| zastarjelost | async raspored odbacuje rezultat ako se lim (referenca) ili konture promijene tijekom rada |

## 7. Pitanja za odluku (nakon inventara)

1. **Opseg „Rasporedi sve":** samo preostale količine (`Required − Placed`), ili preostale + PRESLAGIVANJE svih već
   postavljenih na otvorenom limu? (Primjer: 10 A, 5 na limu → slažu se 5 novih oko 5 postojećih, ili svih 10?)
2. **Kad sve ne stane** (a) složi koliko stane, ostatak ostaje u traci; (b) ostatak na sljedeći lim — radni tok koji
   danas ne postoji (§5); (c) sve ili ništa (današnji ugovor). Utječe na ugovor raspoređivača (danas all-or-nothing).
3. **„Rasporedi odabrano":** odabrani = kandidati, neodabrani na istom limu = fiksne prepreke. Ostaje li `LockedByUser`
   mrtvo polje (fiksnost = trenutni odabir) ili postaje trajno svojstvo?
4. **Prepreke u ulazu raspoređivača:** novo polje `SheetArrangeInput` (npr. fiksni placementi s geometrijom) — za NFP
   prirodno, za Row traži nove kandidate oko prepreka (§3).
5. **Redoslijed rezanja** novih / preslaganih: novi na kraj (kao danas), preslagani zadržavaju mjesto?
6. **Undo:** jedan korak po naredbi (kao danas) — vjerojatno bez promjene.
7. **Fiksni komad izvan plohe ili preklopljen:** prepreka kakva jest, ili greška ulaza?
