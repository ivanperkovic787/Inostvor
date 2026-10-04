# N6.1 — `Popuni`: inventar (bez koda)

Status: **inventar ZATVOREN (2026-10-04); odluke D1–D6 zaključane — vidi `N6-1-MINIPLAN-POPUNI.md` §1.**
D1 = svi formati, D2 = F1, D3 = (b), D4 = default, D5 = kao danas, D6 = kartica grupe + čip / otvaranje po `Id`.
Prethodni status: inventar; mini-plan otvoren. Datum: 2026-10-04. Podloga: `N6-INVENTAR-VISE-LIMOVA.md` §8 (1)–(10),
§7 M1–M6, N6.0 zatvoren (`N6-0-MINIPLAN-MARGINE.md`), kod `main` 17c093f, gate 2486.
**Granica (Tvrda granica):** Presloži lim / Rasporedi odabrano / Rasporedi sve ostaju sve-ili-ništa (N5.11) — C.

## 0. Ključno pitanje: može li se raspoređivač zvati više puta bez mutiranja projekta?

**DA — potvrđeno iz koda.**

- `ISheetArrangeStrategy.Arrange(SheetArrangeInput)` je čista funkcija: ulaz je nepromjenjiv zapis (bez pristupa
  projektu, zalihi, VM-u — „zajamčeno tipovima"), izlaz su NOVI `Placement` zapisi (`izvorni with { … }`).
  `RowSheetArrangeStrategy` nema stanje; `NfpSheetArrangeStrategy` čita samo izvor NFP-ova.
- NFP izvor (`LazyNfpProvider`) drži vlastiti keš unutar jednog pokretanja; `NestingCollisionService` je procesni keš
  parova (singleton). Nijedno ne piše u projekt.
- VM danas: plan se sastavlja na UI dretvi (`PripremiRaspored`, snimka), raspoređivač radi u `Task.Run`, a JEDINO
  mjesto upisa je `PredajRaspored → ReplaceSheet → _job.NestingLayout = …` + `NotifyEditedWithoutReprocess` (jedan
  korak povijesti). Prekid i greška izlaze prije tog mjesta.

⇒ `Popuni` po više limova = petlja poziva nad snimkom u pozadini, akumulacija rezultata u memoriji, **jedan** upis na
kraju. Prekid / greška / zastarjelost = 0 promjena (§8 (8)) bez ikakvog rollbacka.

## 1. Ulazni model

| podatak | gdje | napomena |
|---|---|---|
| `Part.Id`, `Part.Quantity` (Required) | `JobViewModel.Parts` | `Quantity` je int; traka koristi `Part.Quantity`, ne uređivu UI vrijednost |
| Placed | `RebuildStrip`: broj placementa dijela na SVIM limovima grupe (isti `MachineId` + zaliha istog materijala i debljine) | `Manjak()` = Required − Placed, ali iz `OpenSheetParts` (traka OTVORENOG lima) |
| postojeći placementi | `NestingLayout.Sheets[].Placements` | redoslijed = redoslijed rezanja |
| `StockUsage` | `StockConsumption.Evaluate(layout, stock)`: `Materialized` = broj `NestedSheet` te zalihe u CIJELOM rasporedu (svi strojevi), `Available` = `Quantity` (≤ 0 = neograničeno) | jedini autoritet potrošnje; prekoračenje je nalaz, ne blokada |
| `Unplaced` | `NestingLayout.Unplaced: UnplacedPart(PartId, Quantity)` | VM ga danas NE puni; čita ga samo `ManufacturingReportBuilder` (zbroj); `SinglePartLayoutFactory` ga puni za virtualni SP raspored |

**Nalaz:** „preostalo" za `Popuni` mora biti po GRUPI (stroj · materijal · debljina), ne po otvorenom limu —
`Manjak()` je vezan uz traku otvorenog lima. Isti izračun (Required − Placed po grupi) treba izvesti iz grupe.

## 2. Stvaranje `NestedSheet`

- Danas jedini produkcijski put: `OpenSheetFor(group, stock)` — **jedan lim po (zaliha, stroj)**, idempotentno
  (`FirstOrDefault`). Novi lim dobiva `SheetNestingDefaults.Apply` (N6.0, D1).
- `Popuni` traži **više limova iste zalihe i stroja** → treba novi put stvaranja (isti `SheetNestingDefaults.Apply`,
  novi `Id`), koji NE ide kroz `OpenSheetFor`.
- **Posljedica za UI (nalaz):** čip lima u panelu (`NestingSheetChip(groupIndex, stockId, …)`) i `OpenSheetFor`
  adresiraju lim po ZALIHI, ne po `NestedSheet.Id` — drugi lim iste zalihe danas se NE MOŽE otvoriti. N6.1 mora dodati
  otvaranje po `Id` lima i čip po limu (ne po zalihi).
- Postojeći prazan lim (§8 (5)): ostaje `Id`, `SheetStockId`, `MachineId`, `WorkOrigin`, margina / razmak (M6);
  `Popuni` mu samo dodaje placemente.

## 3. Redoslijed zaliha i `Quantity = 0`

- Zalihe grupe = `MatchingSheets(key)` = `_job.Sheets` filtrirano, **u redoslijedu dokumenta** (O1). Panel limova
  sortira PRIKAZ (materijal, debljina) — ne smije se koristiti za redoslijed `Popuni`.
- Po formatu: (1) limovi s komadima — ne diraj; (2) postojeći prazni — `Popuni`; (3) novi dok `Available −
  Materialized > 0` ili `Available ≤ 0` (neograničeno); stop kad `Popuni(novi prazni) == 0`.
- **Završetak je zajamčen:** svaki novi lim smjesti ≥ 1 komad ili petlja tog formata staje; skup preostalih se samo
  smanjuje.
- **Opseg (otvoreno, vidi §13 D1):** `N6-INVENTAR` §9 kaže da je N6.1 = JEDNA zaliha, a više formata = N6.2 (pravila
  već zaključana). Petlja je ista; razlika je samo hoće li N6.1 prijeći na sljedeći format.

## 4. Rezultat `Popuni`

- **Po limu** (raspoređivač): `Placed` (novi `Placement` zapisi s položajem / kutom) + `Remaining` (Id-jevi kandidata
  koji nisu stali) + ishod. Danas `SheetArrangeResult` to ne može nositi (zaključano: `Placements` neprazna samo uz
  `Success`; `CannotArrangeAll` namjerno bez „krivca").
- **Po operaciji** (orkestracija): popis limova (novi + popunjeni prazni) s placementima, `Unplaced` po dijelu s
  razlogom, brojke za poruku (komadi, limovi novi / popunjeni).

## 5. Razlozi `DoesNotFitAnyFormat` vs `StockExhausted`

Izvedeno iz semantike petlje (bez dodatnog pretraživanja):
- Na PRAZNOM limu FFD smjesti barem prvi komad koji stane sam ⇒ `Popuni(prazan) == 0` ⇔ nijedan preostali komad ne
  stane sam na taj format (uz marginu i rotacije tog lima).
- Dakle, za komad koji na kraju ostane:
  - **`DoesNotFitAnyFormat`** ⇔ ne stane SAM ni na jedan format koji je `Popuni` smio pokušati;
  - **`StockExhausted`** ⇔ stane sam na barem jedan takav format, ali je konačna zaliha potrošena.
- Provjera „stane sam" već postoji u obje strategije (korak 1, `PieceDoesNotFit` prije slaganja) — u `Popuni` se ne
  vraća kao rani izlaz nego označava komad.
- Rubni slučaj: postojeći prazni limovi s VLASTITOM marginom (M6) su „format" s tom marginom — „stane sam" se računa
  po plohi lima na kojem se pokušalo.

## 6. Row / NFP — djelomičan rezultat bez promjene N5.11 naredbi

Obje strategije imaju istu strukturu: (1) „stane sam" za sve → inače `PieceDoesNotFit`; (2) FFD petlja
(`NestingPlacementOrder.Ffd`, internal) → prvi komad bez kandidata → `CannotArrangeAll`; (3) rezultat u izvornom
poretku. `Popuni` je ista petlja s drukčijim ponašanjem na neuspjeh (preskoči, zapamti, nastavi).

| varijanta | opis | + | − |
|---|---|---|---|
| **F1** | Novi eksplicitni ulaz u strategiju (npr. `Fill(input)` → `SheetFillResult { Placed, Remaining }`; NFP: `Fill(input, izvor, napredak, token)`), dijeli petlju s `Arrange` uz parametar „na neuspjeh: stani / preskoči" | odgovara odluci (1) „novi ishod raspoređivača"; jedan prolaz; isti FFD, isti kandidati, isti napredak / token; Row ostaje na svom putu reda | dira unutrašnjost obje strategije → potreban paritetni guard: `Arrange` bitno isti (postojećih 64 testova strategija C + novi paritet) |
| **F2** | Vanjska petlja u orkestraciji: po komadu u FFD poretku `Arrange(Placements = [komad], Fixed = dosad smješteni)` | strategije se ne diraju | Row s fiksnima ide drugim putem (R1b „od dna"), pa `Popuni` Row ≠ Row po redovima; `Fixed` ugovor traži kut višekratnik 90° (profil smije imati druge kutove); FFD poredak je internal pa ga VM mora prepisati; N poziva po limu (validacija fiksnih svaki put) |

**Preporuka (Hipoteza do mini-plana): F1.** Postojeći `Arrange` ostaje javno sve-ili-ništa; `Fill` je zaseban ulaz
(nije zastavica u `SheetArrangeInput`, da `Presloži` ne može slučajno dobiti djelomičan rezultat).

## 7. Margina / razmak po limu (N6.0)

- Korisna ploha i razmak dolaze s LIMA: novi lim → `SheetNestingDefaults.Apply` (tehnologija → profil); postojeći
  prazan → njegove vrijednosti (M6, ne prepisuju se).
- NFP: razmak je u `NestingGeometryOptions` i ključu → limovi različitog razmaka trebaju različite opcije i izvor
  (`ResolveVariants` + `CreateProvider` po razmaku); isti razmak → jedan izvor za sve limove (keš parova se dijeli).
- **Otvoreno (M6):** „operater smije promijeniti vrijednosti NOVOG lima pri pokretanju N6" — treba UI odluka (§13 D4).

## 8. Undo / povijest

- `UndoCoordinator` snima CIJELI dokument na `EditedWithoutReprocess`; jedan `NotifyEditedWithoutReprocess` = jedan
  korak. `ReplaceSheet` mijenja JEDAN lim — za `Popuni` treba upis cijelog `NestingLayout` (više novih limova +
  popunjeni prazni + `Unplaced`) jednom dodjelom i jednom obaviješću.
- Zaliha (`SheetStock`) se ne mijenja; potrošnja je izvedena iz rasporeda → Undo je automatski ispravan.

## 9. Prekid / zastarjelost

- Token: između limova (sve strategije), unutar NFP pretrage po kutu, unutar NFP para (C). Row nema token — prekid
  se opaža na granici lima (Row je brz, §8 (9)).
- Commit samo na UI dretvi nakon rada. Danas se zastarjelost provjerava za JEDAN lim (`ReferenceEquals` lima),
  konture (referentno) i manjak (M5). Za `Popuni`: **referentna jednakost cijelog `_job.NestingLayout` i
  `_job.Sheets` (zaliha)** + konture svih dijelova grupe + Required po dijelu. Konzervativno: svaka izmjena rasporeda
  tijekom rada → `Stale`, ništa se ne piše.
- S7 (`InvalidGeometry`) — dio bez valjanog obrisa: danas ruši cijelu operaciju. Za `Popuni` (otvoreno, §13 D5).

## 10. VM / UI

- Danas: traka otvorenog lima — Presloži lim, Rasporedi sve (N5.11 M5), izbor raspoređivača; panel grupa — čipovi
  limova, „Dodaj lim"; „Prekini" i status poruke dijele svi rasporedi (`IsArranging`, generacija, faza).
- `Popuni` je operacija GRUPE, ne otvorenog lima → prirodno mjesto: kartica grupe u panelu (uz „Dodaj lim"), s
  istim izborom raspoređivača (profil posla) i istim „Prekini" / statusom. Nakon uspjeha otvara se prvi novi lim.
- Nužno uz to: čip po `NestedSheet` i otvaranje po `Id` (§2).

## 11. Persistencija `Unplaced`

- `UnplacedPart { PartId, Quantity }` se sprema (izravna serijalizacija `ProjectDocument`). Za razlog: novo polje
  (npr. `UnplacedReason Reason`, enum s 0 = `Unspecified`) — stari projekti bez polja čitaju 0 → **bez migracije
  formata** (polje s default vrijednošću; v3 ostaje).
- **Otvoreno (§13 D3):** `Unplaced` je izvještaj ZADNJEG `Popuni` i zastari čim operater ručno doda / ukloni komad
  (preostalo = Required − Placed je uvijek izvedivo). Čuva se trajno (s pravilom kad se briše) ili samo u rezultatu
  / poruci?
- Čitač danas: `ManufacturingReportBuilder` (zbroj „neraspoređeno") — zastarjeli `Unplaced` bi tamo lagao.

## 12. Testovi — klasifikacija

| skup | sadržaj | kategorija |
|---|---|---|
| Core: `RowSheetArrangeStrategyTests` (29), `NfpSheetArrangeStrategyTests` (35), `NfpArrangeContractTests` | `Arrange` sve-ili-ništa | **C** (uz F1 to je paritetni guard) |
| VM: `NestingAutoArrangeTests`, `NestingNfpArrangeTests`, `NestingArrangeLifecycleTests`, `NestingLockTests`, `NestingUndoDescriptionTests`, `NestingArrangeStrategySelectionTests` | Presloži / Rasporedi sve / prekid / zastarjelost | **C** |
| Core: `ShelfNestingStrategyTests`, `NestingServiceTests`; Integration: `NestingServiceIntegrationTests` | Shelf (T1) | **C**, ne diraju se |
| Core: `ManufacturingReportTests`, `SinglePart*Tests` | `Unplaced` u izvještaju / SP | C (ako se doda razlog s defaultom) |
| Data: `ProjectStoreTests` | round-trip | C; novi test za razlog |
| **Novi** | Core: `Fill` Row / NFP (preskače, nastavlja, isti FFD; paritet `Fill` == `Arrange` kad sve stane); razlozi; orkestracija (prazni → novi → stop na 0; `Quantity = 0`; zaliha dijeljena među strojevima; E1 limovi s komadima netaknuti; M6); VM: jedan korak povijesti, prekid / greška / `Stale` = 0 promjena, poruke broje komade, otvaranje po `Id` | — |

## 13. Odluke za mini-plan

- **D1 — opseg:** N6.1 = jedna zaliha (prema §9; formati u N6.2) **ili** odmah svi formati grupe po O1 (petlja ista,
  pravila (2a)–(4) zaključana). Prijedlog: svi formati u N6.1 — inače se razlog `DoesNotFitAnyFormat` ne može
  pošteno izreći (vidio bi se samo jedan format).
- **D2 — djelomičnost u strategiji:** F1 (`Fill` kao zaseban ulaz, dijeljena petlja + paritetni guard) ili F2
  (vanjska petlja, strategije netaknute). Prijedlog: F1.
- **D3 — `Unplaced`:** (a) trajno u projektu s razlogom; brisanje pri sljedećem `Popuni` te grupe, a ručne izmjene ga
  ne diraju (izvještaj zadnjeg pokretanja), ili (b) samo rezultat operacije / poruka, model se ne širi, a izvještaj
  računa preostalo iz Required − Placed. Prijedlog: (b) za N6.1 — nema zastarjelog stanja; strukturirani razlog
  postoji u rezultatu operacije (§8 (7)), poruka ga prikazuje.
- **D4 — vrijednosti novih limova pri pokretanju (M6):** dijalog pri `Popuni` ili samo default (operater mijenja po
  limu nakon toga, bez preslagivanja). Prijedlog: default u N6.1, dijalog kasnije.
- **D5 — S7 / nevaljana geometrija jednog dijela:** cijela operacija `InvalidGeometry` (kao danas) ili taj dio u
  preostale. Prijedlog: kao danas — 0 promjena + poruka (greška ulaza, ne proizvodni ishod).
- **D6 — ulaz u UI:** kartica grupe (operacija grupe) uz čip po limu i otvaranje po `Id`.
