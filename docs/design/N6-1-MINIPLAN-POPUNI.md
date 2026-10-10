# N6.1 — `Popuni`: mini-plan (bez koda, čeka GO)

Status: **mini-plan; implementacija čeka GO.** Datum: 2026-10-04. Podloga: `N6-1-INVENTAR-POPUNI.md` (zatvoren,
odluke D1–D6), `N6-INVENTAR-VISE-LIMOVA.md` §8 (1)–(10), M1–M6, N6.0 zatvoren.

## 1. Zaključane odluke

| | odluka |
|---|---|
| D1 | `Popuni` obrađuje SVE odgovarajuće `SheetStock` formate grupe, redom iz dokumenta (O1). Stara podjela „N6.1 jedna zaliha / N6.2 više formata" je zastarjela. |
| D2 | F1 — eksplicitni `Fill`. `Arrange` = postojeći sve-ili-ništa ugovor (C); `Fill` = novi djelomični ugovor. Bez zastavice / načina u `SheetArrangeInput`. Paritetni guard obavezan. |
| D3 | Rezultat operacije nosi preostalo + razlog; `NestingLayout.Unplaced` se NE piše. Trenutno neraspoređeno = Required − Placed. |
| D4 | Novi lim = N6.0 default (tehnologija → profil); postojeći prazan zadržava svoje; bez dijaloga. |
| D5 | Nevaljana geometrija → `InvalidGeometry`, 0 promjena. |
| D6 | `Popuni` na kartici grupe; čip po `NestedSheet.Id`; otvaranje po `Id`; nakon uspjeha otvara se prvi novi (ili prvi popunjeni) lim. |

**Tvrde granice:** Presloži lim / Rasporedi odabrano / Rasporedi sve se ne mijenjaju (C); prekid, greška i
zastarjelost = 0 promjena; jedan `Popuni` = jedan korak povijesti; limovi s ≥ 1 placementom se ne diraju (E1);
Shelf / `INestingService` se ne diraju (T1).

## 2. Core — ugovor jednog lima (`Fill`)

```
ISheetFillStrategy                       (novo sučelje, Row ga implementira)
  SheetFillResult Fill(SheetArrangeInput input)
INfpSheetFillStrategy : ISheetFillStrategy   (NFP; naslijeđeni Fill(input) odbija kao i Arrange — S3)
  SheetFillResult Fill(SheetArrangeInput input, INfpProvider provider,
                       IProgress<SheetArrangeProgress>? progress, CancellationToken token)

SheetFillResult
  Placements : IReadOnlyList<Placement>        smješteni kandidati (novi položaj / kut), u ULAZNOM poretku
  Remaining  : IReadOnlyList<RemainingPart>    PartId + Quantity (zbrojeno po dijelu, poredak ulaza)
  Outcome    : SheetFillOutcome                AllPlaced | Partial | NonePlaced
```

- **Zasebno sučelje, ne nova metoda na `ISheetArrangeStrategy`:** testni lažnjaci (`ISheetArrangeStrategy`) ostaju
  netaknuti (C); `Popuni` je dostupan samo kad razriješena strategija implementira `ISheetFillStrategy` (Row, NFP).
- **Dijeljena petlja (F1):** obje strategije izdvajaju postojeću FFD petlju u internu metodu s jednim parametrom
  „na neuspjeh: STANI (Arrange) / PRESKOČI (Fill)". `Arrange` poziva STANI i vraća točno današnje ishode
  (`PieceDoesNotFit` / `CannotArrangeAll` / `NoChange` / `Success`). `Fill`:
  - komad koji ne stane SAM (korak 1) → u `Remaining`, petlja nastavlja (nema `PieceDoesNotFit`);
  - komad bez kandidata → u `Remaining`, petlja nastavlja; Row: kursor reda se ne pomiče;
  - `NoChange` ne postoji (Fill radi nad novim komadima).
- **Stane li sam:** jedna zajednička Core funkcija (gabarit pod dopuštenim kutom unutar korisne plohe) — Row
  `StaneSam` i NFP IFP-provjera su ista provjera; izdvaja se bez promjene ponašanja (koriste je i strategije i
  orkestracija, §3.3).

## 3. Core — orkestracija (`SheetFillPlanner`, čista funkcija)

### 3.1 Ulaz (sastavlja VM na UI dretvi, nepromjenjiv)

- Preostalo po dijelu grupe: `Required − Placed` (svi limovi grupe), samo pozitivno, poredak dijelova grupe.
- Formati u redoslijedu dokumenta; po formatu: zaliha, broj dopuštenih NOVIH limova
  (`Available − Materialized`, `Materialized` iz `StockConsumption` — svi strojevi; `Available ≤ 0` = neograničeno;
  prekoračena zaliha = 0), postojeći PRAZNI limovi grupe te zalihe (u poretku rasporeda), predložak novog lima
  (`SheetStockId`, `MachineId`, `SheetNestingDefaults.Apply`).
- Per-lim ulaz raspoređivaču gradi isporučena funkcija (`Func<NestedSheet, IReadOnlyList<RemainingPart>,
  CancellationToken, SheetFillResult>`) — planer ne zna za geometriju, NFP ni VM.

### 3.2 Petlja (§8 (2b), (4), (5))

```
za svaki format redom:
    za svaki postojeći PRAZAN lim tog formata:   Fill → zapamti (i kad smjesti 0: lim ostaje prazan, netaknut)
    dok preostalo > 0 i (neograničeno ili ostaje novih):
        novi lim (default N6.0) → Fill
        ako smjesti 0 → odbaci lim, format je za preostali skup iscrpljen → sljedeći format
        inače zadrži lim
token: provjera prije svakog lima
```

Završetak je zajamčen (svaki zadržani novi lim smjesti ≥ 1).

### 3.3 Razlozi (po komadu koji ostane)

- `DoesNotFitAnyFormat` ⇔ dio ne stane SAM ni na jedan format grupe (plohom novog lima toga formata i plohama
  postojećih praznih limova).
- `StockExhausted` ⇔ stane sam na barem jedan format, ali nije smješten (konačna zaliha potrošena).
- **Preciznost (Hipoteza — molim potvrdu):** format s 0 preostale zalihe planer ne pokušava, ali ga UKLJUČUJE u
  provjeru „stane sam". Dio koji bi stao samo na takav format je `StockExhausted`, ne `DoesNotFitAnyFormat` — jer bi
  dodatna zaliha riješila problem, a druga dimenzija lima ne bi.

### 3.4 Rezultat (`FillOperationResult`)

`FilledSheets` (postojeći prazni s novim placementima), `NewSheets` (novi limovi s placementima, redom stvaranja),
`Placements` (svi novi, po limu), `Remaining` (PartId + Quantity + Reason), `Outcome`
(`AllPlaced | Partial | NothingPlaced`). Ništa se ne upisuje — rezultat je podatak.

## 4. VM — operacija `Popuni` (grupa)

1. **Priprema (UI dretva):** snimka `_job.NestingLayout`, zaliha (`_job.Sheets`), konture i Required dijelova grupe,
   raspoređivač (profil posla). Ako strategija nije `ISheetFillStrategy` → naredba nedostupna. Nema preostalog →
   poruka, 0 promjena.
2. **Rad (pozadina, isti `Task.Run` / generacija / faza / „Prekini" kao Presloži):** planer + per-lim funkcija:
   korisna ploha i razmak iz LIMA (N6.0), gabariti po dijelu i kutu iz snimke kontura. NFP: `ResolveVariants` +
   `CreateProvider` jednom PO RAZMAKU (limovi istog razmaka dijele izvor i keš parova); S7 (nevaljana geometrija) →
   `InvalidGeometry` prije ikakvog `Fill` (D5).
3. **Napredak:** „Popuni: lim k — komad i / N".
4. **Terminalni redoslijed (UI dretva):** Cancelled → Stale (raspored ili zaliha nije isti objekt kao u snimci;
   konture ili Required promijenjeni) → InvalidGeometry → `NothingPlaced` (poruka, 0 promjena) → commit.
5. **Commit:** JEDNA dodjela `_job.NestingLayout` (popunjeni prazni zamijenjeni po `Id`, novi limovi na kraj, ostali
   limovi netaknuti) + JEDAN `NotifyEditedWithoutReprocess("Popuni")` + `Refresh` (traka, zaliha). Zatim otvaranje
   prvog novog (inače prvog popunjenog) lima po `Id`.
6. **Poruka (projekcija rezultata, broji KOMADE):** npr. „Popunjeno: 4 lima (2 nova, 2 prazna popunjena) — svih 37
   komada." / „… — 33 od 37 komada. Ostalo: 2 ne stanu ni na jedan format, 2 — zaliha potrošena."

## 5. VM / App — limovi po `Id`

- `OpenSheet(Guid sheetId)` — otvara postojeći `NestedSheet` (grupa se izvodi iz `MachineId` + zalihe).
  `OpenSheetFor(group, stock)` ostaje kakav jest (materijalizira prvi lim zalihe ili otvara prvi postojeći) — C.
- Panel grupe: čip po `NestedSheet` (više limova iste zalihe: „1500 × 1000 · 1", „· 2"…); zaliha bez lima i dalje
  ima čip koji materijalizira (postojeći put). Gumb **Popuni** na kartici grupe uz „Dodaj lim"; onemogućen dok
  raspored traje i kad nema preostalog.

## 6. Testovi

**Postojeći:** svi C — Row (29), NFP (35), `NfpArrangeContractTests`, VM Presloži / Rasporedi sve / prekid / zaključavanje
/ Undo opisi, Shelf (T1), izvještaj, Data. `Arrange` testovi strategija su paritetni guard za izdvojenu petlju.

**Novi (Core):**
- `Fill` Row / NFP: sve stane → **isti raspored kao `Arrange`** (paritet, više fiksnih ulaza); komad koji ne stane sam
  → `Remaining`, ostali smješteni; komad bez mjesta → `Remaining`, sljedeći manji smješten; svi ne stanu →
  `NonePlaced`; poredak izlaza = ulaz; NFP: token prekida, napredak.
- Planer: prazni postojeći prije novih; novi lim koji smjesti 0 se odbacuje i prelazi se na sljedeći format; O1
  redoslijed; `Quantity = 0` (staje kad novi lim smjesti 0); zaliha dijeljena među strojevima (`Materialized` drugog
  stroja smanjuje dopušteno); prekoračena zaliha = 0 novih; razlozi (oba + rubni slučaj §3.3); determinizam;
  postojeći prazan lim zadržava vlastitu marginu / razmak / nul-točku / `Id`.

**Novi (VM):** jedan korak povijesti i Undo vraća sve; prekid / greška / Stale / InvalidGeometry = 0 promjena;
limovi s komadima netaknuti; poruke broje komade; otvaranje po `Id`; naredba nedostupna dok raspored traje.

**Smoke:** 52 DXF na malom formatu (npr. 1000 × 1000 ×2, pa 1500 × 1000 ×0) → više limova, prijelaz formata,
poruka; DXFPAR10 / DXFPAR11 slučaj (dio koji ne stane ni na jedan format + dio koji stane) → djelomičan commit s
oba razloga; Prekini usred → 0 promjena; Undo → stanje prije; Presloži / Rasporedi sve na novom limu ponašaju se kao
prije.

## 7. Redoslijed (nakon GO)

1. Core: izdvajanje petlje + `Fill` (Row, NFP) + paritetni testovi → **mali gate** (Arrange testovi nepromijenjeni).
2. Core: planer + razlozi + testovi.
3. VM: `Popuni` + `OpenSheet(Id)` + testovi.
4. App: gumb na kartici grupe, čipovi po limu.
5. Gate → smoke → zaključak.

## 8. Odluke nakon pregleda (2026-10-04)

§3.3 potvrđen bez izmjene: format s potrošenom zalihom se ne pokušava, ali sudjeluje u provjeri „stane sam"
(`StockExhausted` = rješivo dodatnom zalihom; `DoesNotFitAnyFormat` = ni dodatna količina postojećih formata ne
pomaže). Postojeći prazan lim se popunjava normalno (nije prepreka zalihe). Mini-plan zatvoren — GO.

## 9. Korak 1 — izdvojena petlja + `Fill` (čeka mali gate)

- **Core:** `SheetFill.cs` (`ISheetFillStrategy`, `INfpSheetFillStrategy`, `SheetFillResult`, `SheetFillOutcome`,
  `RemainingPart`); Row: petlja izdvojena u `Slozi(input, preskoci)` — `Arrange` = STANI (isti koraci i ishodi),
  `Fill` = PRESKOČI (kursor reda se ne pomiče); NFP: `Pretrazi(…, preskoci)` — `Arrange` isti, `Fill(input, izvor, …)`
  javno, `Fill(input)` odbija (S3); `SheetFillResults` (smješteni u ulaznom poretku istim izrazom kao `Arrange`,
  preostali zbrojeni po dijelu).
- **Testovi:** `RowSheetFillTests` (10), `NfpSheetFillTests` (8) — paritet Fill == Arrange kad sve stane (Row 5 skupova
  uključujući fiksni komad; NFP 3 skupa, pripremljeno i na zahtjev), djelomični ishodi, prazan ulaz, S3, token.
- **Mali gate:** svi postojeći testovi Row (29) / NFP (35) / ugovora / VM rasporeda nepromijenjeni i zeleni (C).
- **Mali gate PROŠAO:** **2504 / 0 / 0** (Core 682 → 700 = +18 novih; svi postojeći testovi nepromijenjeni i zeleni —
  `Arrange` Row / NFP ostao isti). Korak 2 (planer) može početi.

## 10. Korak 2 — `SheetFillPlanner` (čeka planer gate)

- **Core:** `SheetFillPlanner.Plan(group, layout, stock, remaining, sheetTemplate, fill, fitsAlone, newSheetId?,
  progress?, token)` — čista funkcija. Formati = zaliha istog materijala / debljine redom dokumenta; po formatu
  postojeći PRAZNI limovi grupe (i kad je zaliha potrošena), pa novi dok `StockConsumption` dopušta (razina
  `SheetStock`, svi strojevi; prekoračena = 0; `Available ≤ 0` = neograničeno); novi lim s 0 smještenih se odbacuje i
  prelazi se na sljedeći format; limovi s komadima se ne diraju; ugovor `fill` rezultata se provjerava (smješteno +
  preostalo = traženo, `SheetId`). Razlog: `fitsAlone` na predlošku svakog formata (i potrošenog) i na postojećim
  praznim limovima → `StockExhausted`, inače `DoesNotFitAnyFormat`. Bez geometrije, bez upisa, bez `Unplaced`.
- Tipovi: `FillOperationResult` (`FilledSheets`, `NewSheets`, `Placements`, `Remaining`, `Outcome`), `FillRemainder`,
  `FillRemainderReason`, `FillOperationOutcome`, `FillSheetProgress`.
- **Testovi:** `SheetFillPlannerTests` (21) — svih 12 točaka gatea + prazan lim bez ičega, vlastita ploha praznog lima
  u razlogu, `Quantity = 0` bez prioriteta, ugovor `fill`, prekid prije prvog lima, napredak.
- **Planer gate PROŠAO:** **2525 / 0 / 0** (Core 700 → 721 = +21; postojeći nepromijenjeni). Harness ispravak (B):
  CA1068 — token kao zadnji parametar u testnom `Scenarij.Planiraj`. Korak 3 (VM) može početi.

## 11. Korak 3 — VM `Popuni` (čeka VM gate)

- **Core (dodatak):** `SheetFit.FitsAlone(ploha, gabariti)` — „stane sam" za klasifikaciju razloga (isti izraz kao Row
  korak 1); strategije se ne mijenjaju.
- **VM (`NestingViewModel.Popuni.cs`):** `FillGroupAsync(group, token)` / `FillCommand` (+ `FillCancelCommand`,
  uključen u zajednički „Prekini"); `CanFillGroup` = raspoređivač podržava `ISheetFillStrategy` i nijedan raspored ne
  traje. Snimka na UI dretvi (raspored, zaliha, preostalo po grupi, Required, konture, gabariti po dijelu i kutu,
  tehnologije, profil); planer u `Task.Run`, `fill` = Row / NFP `Fill` s plohom i razmakom LIMA; NFP izvor jednom po
  razmaku; D5 kroz povezani token (bez posebne iznimke). Terminalno: Cancelled → Stale (raspored i zaliha referentno,
  konture, Required) → InvalidGeometry → NothingPlaced → commit (jedna dodjela, `NotifyEditedWithoutReprocess("Popuni")`,
  `Refresh`, `OpenSheetById` prvog novog / popunjenog). Poruka broji komade i razlikuje oba razloga. `Unplaced` se ne
  piše. `OpenSheetById(Guid)`; `OpenSheetFor` nepromijenjen.
- **Testovi:** `NestingFillGroupTests` (14).
- **VM gate PROŠAO:** **2539 / 0 / 0** (VM 916 → 930 = +14; postojeći nepromijenjeni). Usput CA1826 (indeks umjesto
  `FirstOrDefault` na listi limova) — bez promjene ponašanja. Korak 4 (App) može početi.

## 12. Korak 4 — App (čeka gate + smoke)

- **Kartica grupe:** gumb **Popuni** uz „+ Dodaj lim"; `GroupFillCommand` (App) razrješava grupu po indeksu u trenutku
  provjere / izvršenja i delegira isključivo na `NestingViewModel.FillCommand` (dostupnost se prosljeđuje — siv dok
  raspored traje). Bez nesting logike u App sloju.
- **Čipovi:** po MATERIJALIZIRANOM limu (`NestedSheet.Id`), redom rasporeda; više limova iste zalihe nosi „· 1",
  „· 2"…; klik → `OpenSheetById`. Zaliha bez lima te grupe zadržava stari čip → `OpenSheetFor` (nepromijenjen).
- **Skočni status s Prekini** dodan i na popis grupa (Popuni se pokreće bez otvorenog lima) — isti VM izvor
  (`ArrangeStatus`, `CancelArrangeCommand`, `DismissArrangeStatusCommand`).
- Gate koraka 4: **2539 / 0 / 0**.
- **Smoke (100x100.ino, Čelik 2 mm, NFP, 149 komada, 600 × 600):** Popuni → „Popunjeno limova: 4 (3 novih, 1 praznih
  popunjeno) - svih 149 komada", traka 36/36, 100/100, 13/13; čipovi po limu ispravni, klik otvara taj lim; **Undo**
  vraća stanje prije Popuni (potvrda korisnika); **Rasporedi sve** na praznom limu i dalje sve-ili-ništa („Komadi
  pojedinačno stanu, ali ne svi zajedno…"), bez promjene — C potvrđen. **Čeka:** oba razloga u poruci (DXFPAR10 /
  DXFPAR11), Prekini usred rada, Presloži lim na limu iz Popuni.
- **Smoke — prijelaz formata:** zaliha 600 × 600 ×2 pa 2000 × 1000 ×1, NFP: napredak „lim 2 - komad 44 / 102" vidljiv na
  popisu grupa (Popuni siv, Prekini dostupan); rezultat — ostatak (58 komada) na 2000 × 1000, traka 36/36, 100/100, 13/13.
- **Smoke — Presloži lim na limu iz Popuni** (2000 × 1000, margina 50 / razmak 15, NFP): „Lim je automatski raspoređen
  (58 komada)" — postojeći one-sheet put radi nad limom iz Popuni. Čipovi: „600 × 600 mm · 2 kom · 1", „· 2",
  „2000 × 1000 mm · 1 kom" — redom O1, otvaraju svoj lim.

## 13. Izmjena UI-ja nakon smokea (zahtjev korisnika, čeka GO)

Funkcionalno radi; korisnik traži drukčiji raspored sučelja (samo App + VM projekcija, Core / planer / VM semantika
`Popuni` netaknuti):
1. **Popuni** na traci OTVORENOG lima (ne na kartici grupe).
2. **Limovi grupe** u traci ispod alatne trake lima: „600 × 600 mm · **1**" (broj lima podebljan).
3. Platno prikazuje kliknuti lim; aktivni je istaknut.
4. Kartica grupe: čipovi opet po ZALIHI s ukupnom količinom (kao prije N6.1).
- Dopuna korisnika: „+ Dodaj lim" OSTAJE na kartici grupe (s njega se i dalje dodaje zaliha). Popuni odlazi s kartice na
  traku lima.
- **GO za §13 (2026-10-04), bez promjene semantike Popuni.** Dijalog redoslijeda zaliha → N6.2 (jednokratni izbor po
  pokretanju, početno O1, BEZ trajne postavke projekta).
- **Izvedba §13:** VM — `OpenGroupSheets` (`NestingSheetTab`: Id, „600 × 600 mm", broj po zalihi, aktivni), obnova pri
  promjeni otvorenog lima i trake pozicija; `FillOpenGroupCommand` (+ prekid u zajedničkom Prekini) = `FillGroupAsync`
  za grupu otvorenog lima. App — Popuni na traci lima uz Rasporedi sve; traka limova ispod alatne trake (broj podebljan,
  aktivni accent, klik → `OpenSheetById`); kartica grupe vraćena na čipove po zalihi + „+ Dodaj lim" (bez Popuni);
  uklonjen status s popisa grupa (Popuni se pokreće s lima). Testovi +3 (`NestingFillGroupTests`).
- **§13 djelomično:** Popuni na traci lima + kartica grupe po zalihi — U KODU. **Traka limova grupe ODGOĐENA:** svaka
  inačica (DataTemplate u MainWindow, zasebna kontrola, bez vezivanja, gumbi u kodu) ruši XamlCompiler (MSB3073, bez
  dijagnostike); build bez nje prolazi. Uzrok nije utvrđen. VM dio (`OpenGroupSheets`, `NestingSheetTab`, testovi) ostaje
  spreman. Zaseban zadatak: dijagnostika rušenja (Windows dnevnik / drugi WindowsAppSDK) pa traka.

## §14 Otvoreno nakon smokea (2026-10-04)

- **BUG — broj u listiću čipa kasni.** Redni broj lima (listić ispred dimenzija) pojavljuje se tek nakon spremanja
  projekta. **Dogovoreno ponašanje:** broj se mora pojaviti čim se s lima vratimo na ekran grupa i limova.
  **Hipoteza (neprovjereno):** `NestingView.Rebuild()` se okida samo na `Groups`/`Unclassified.CollectionChanged`;
  postavljanje komada na lim ne mijenja te kolekcije, pa se čipovi ne grade iznova dok ih nešto drugo (npr. spremanje)
  ne osvježi. Popravak tek nakon inventara okidača i GO.
- **Brisanje zalihe / Ukloni lim iz rasporeda** — u kodu (`NestingViewModel.Zaliha.cs`, desni klik na čip), čeka gate
  2549 i smoke. „Dodaj lim" postao vlastiti Undo korak (A).
- **Prazan lim** (samo otvoren) nema redni broj; ne briše se automatski (nosi N6.0 postavke).

## §15 ZATVORENO (2026-10-09) — gate 2554

Opaženi smoke (Ivan):
- Popuni preko svih formata grupe, napredak, Prekini (raspored netaknut, nema Undo koraka „Popuni", Popuni ponovno aktivan).
- Poruka s oba razloga (DXFPAR10: „ne stane ni na jedan format" + „zaliha potrošena"); gramatika „N nova / N prazan popunjen".
- Popuni samo nad praznim limovima grupe (prijelazno pravilo); Presloži lim za pojedini lim.
- Čipovi: lim s komadima = svoj čip s crvenim rednim brojem kroz grupu; prazni limovi zalihe = jedan čip bez broja.
- §14: povratak na grupe (`BackToGroups`) obnavlja grupe — broj vidljiv odmah.
- Desni klik na čip: Otvori lim · Ukloni lim iz rasporeda… · Obriši zalihu… (potvrda s opsegom, jedan Undo korak); Dodaj lim je Undo korak.
- Natrag fiksiran lijevo na traci lima (G-code desno).
- Grupna dodjela tehnologije u panelu Pozicije (samo isti materijal i debljina, jedan Undo korak).
- Upozorenje o manjku zalihe crveno.

Otvoreno izvan N6.1: traka limova (XamlCompiler), N6.2 dijalog redoslijeda zaliha, konačna semantika ponovnog Popuni,
čip „novi lim" uz zalihu bez praznih limova (traži VM).
