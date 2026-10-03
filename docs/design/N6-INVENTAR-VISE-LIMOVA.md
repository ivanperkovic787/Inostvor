# N6 — INVENTAR: raspoređivanje na više limova prema zalihi (bez koda)

Status: **inventar; odluke otvorene.** Datum: 2026-10-03. Podloga: kod (`main`, gate 2441), N5.11 zaključak.

Cilj teme (korisnik): „ovaj lim popuni koliko možeš, zatim nastavi na sljedećem", dok tražena količina nije
raspoređena; `Quantity = 0` = neograničeno. Redoslijed SLAGANJA (deterministički algoritam) ostaje odvojen od
redoslijeda REZANJA (`NestedSheet.Placements` / cut order).

## 1. Model (što postoji)

| tip | što nosi | napomena |
|---|---|---|
| `SheetStock` | Id, materijal, debljina, širina, visina, `Quantity` (0 = neograničeno) | zaliha = sirovina, BEZ stroja |
| `NestedSheet` | Id, `SheetStockId`, `MachineId`, `Placements` (= redoslijed rezanja), `WorkOrigin`, `Utilization` | fizički lim u rasporedu; dimenzije iz zalihe (`NestedSheetSize.Resolve`) |
| `NestingLayout` | `Sheets`, `Unplaced` (`UnplacedPart`: PartId + Quantity), `NestingProfileId` | `Unplaced` postoji u modelu, **VM ga danas ne puni** |
| `Placement` | PartId, SheetId, Position, rotacija, zrcaljenje, `LockedByUser` | zaključavanje po komadu, dakle po limu |
| `StockUsage` / `StockConsumption` | po zalihi: `Materialized` (limova u rasporedu) i `Available`; `IsUnlimited`, `IsOverConsumed` | JEDINI autoritet potrošnje; prekoračenje je NALAZ, ne blokira; „tihi fallback" ne postoji |

**Grupa** = `ManufacturingGroupKey` (stroj · materijal · debljina). Zalihe grupe = sve `SheetStock` s istim
materijalom i debljinom (`MatchingSheets`, točna usporedba). Limovi grupe = `NestedSheet` s istim `MachineId` i
zalihom iz tog skupa.

**Količine po dijelu:** `Required = Part.Quantity`; `Placed` = broj placementa dijela na SVIM limovima grupe
(`RebuildOpenSheetParts`). „Manjak" (N5.11 M5) = Required − Placed.

## 2. Operacije danas (VM, N5.11)

- Limovi se otvaraju RUČNO: „Dodaj lim" (zaliha s dimenzijama i količinom), otvaranje lima po zalihi.
- **Presloži lim / Rasporedi odabrano / Rasporedi sve** rade nad JEDNIM otvorenim limom. Sve ili ništa: kad ne
  stane sve → „Komadi pojedinačno stanu, ali ne svi zajedno na ovaj lim", ništa se ne mijenja. **Nema prelijevanja.**
- Raspoređivači: Row (gabaritni, R1b s preprekama) i NFP (A od N5.x), FFD redoslijed (najveća stranica ↓),
  zaključani = fiksne prepreke, jedan korak povijesti, „Prekini" (token po kutu — vidi C).

## 3. Stara infrastruktura (`INestingService` / `ShelfNestingStrategy`, ADR-011 V1)

- Registrirana u DI (`App.xaml.cs`), **ne poziva je nijedan VM** (komentar u `NestingViewModel`).
- Već radi „novi lim kad ponestane": za svaku zalihu redom, `while (ostalo && (Quantity <= 0 || made < Quantity))`
  pakira lim; lim bez ijednog komada → sljedeća zaliha; ostatak → `Unplaced`.
- **Zašto nije upotrebljiva kakva jest:**
  - gabaritni shelf, ne Row/NFP; ne zna za fiksne prepreke (zaključani se samo prosljeđuju);
  - radi nad CIJELIM projektom, ne po grupi (stroj · materijal · debljina); limovi dobivaju `MachineId = Empty`
    (po ključu ne pripadaju nijednoj grupi);
  - `Footprint` ide kroz `Resolve` (bez nul-točke — N5.4 nalaz), a ne kroz `PartResult.Contours`;
  - njeno pravilo zalihe je druga izvedba onoga što živi u `StockConsumption` (komentar A1: spojiti „kad se
    strategija stvarno uključi").
- **Što je upotrebljivo kao uzor:** petlja „zaliha po zaliha, lim po lim, dok ima ostatka i dok zaliha dopušta" i
  `Unplaced` kao rezultat za ono što nigdje ne stane. Testovi postoje (`ShelfNestingStrategyTests`,
  `NestingServiceTests`, `NestingServiceIntegrationTests`).

## 4. Što bi N6 mogao iskoristiti

- Jedan-lim raspoređivač (Row/NFP) kao korak: N5.11 već ima „Rasporedi sve" = postojeći nezaključani + novi za
  manjak, s fiksnima kao preprekama. N6 ga može zvati iterativno s „koliko stane" umjesto „sve ili ništa".
- **Ali:** raspoređivači danas vraćaju sve ili `CannotArrangeAll` — ne znaju „smjesti koliko možeš". NFP smješta
  komad po komad (FFD) i zna koji ne stane; Row isto. „Djelomični" ishod bi bio NOVA semantika raspoređivača
  (ili vanjska petlja koja traži najveći podskup — skupo). Ovo je glavna tehnička odluka N6.
- `StockConsumption` za brojanje i provjeru zalihe; `Unplaced` za preostalo.

## 5. Odluke potrebne prije mini-plana

1. **Djelomični lim:** novi ishod raspoređivača „smješteno X, preostalo Y" (FFD redom, preskoči što ne stane i
   nastavi) ili vanjska petlja nad postojećim „sve ili ništa".
2. **Redoslijed zaliha** u grupi s više formata (npr. A 2000×1000 ×2, B 1500×1000 ×5, C 2000×1500 ×0): redom
   unosa, po veličini, po cijeni, operater bira?
3. **Prijelaz formata:** kad na formatu ništa više ne stane — prijeći na sljedeći; smije li se vratiti?
4. **`Quantity = 0` uz više formata:** neograničena zaliha bi „pojela" sve — je li zadnja u redu ili ravnopravna?
5. **Postojeći limovi:** prvo popuniti praznine na već otvorenim (s njihovim zaključanim komadima) ili samo novi?
6. **Zaključani komadi:** samo prepreke na svom limu (kao danas) — potvrditi.
7. **Komad koji ne stane ni na jedan format:** `Unplaced` + poruka; operacija uspijeva djelomično ili ne uspijeva?
8. **Ishod i povijest:** jedan korak povijesti za cijelu operaciju; poruka (npr. „3 lima, 37 / 37" ili
   „4 komada nisu stala").
9. **Trajanje i prekid:** svaki lim je puni raspored (veliki lim 3 min 47 s) → napredak po limu; prekid mora biti
   odzivan (C prije N6 koda).
10. **Sudbina `ShelfNestingStrategy` / `INestingService`:** ostaviti, zamijeniti ili ukloniti (zasebna odluka).

## 6. Prijedlog inkremenata (za kasniji mini-plan)

- **N6.1:** jedna zaliha u grupi, novi limovi, „popuni koliko stane pa sljedeći", `Quantity` konačan ili 0,
  ostatak → poruka (i `Unplaced` ako se odluči).
- **N6.2:** više formata (pravilo redoslijeda iz odluke 2–4).
- **N6.3:** postojeći otvoreni limovi (odluka 5).
- Preduvjet: **C** (prekid unutar izračuna para).

## 7. Preduvjet prije N6 implementacije: model margina (zapisano za kasnije, nije otvoreno)

Odluka korisnika: **rub lima (EdgeMargin) i razmak među komadima (PartSpacing) su svojstva konkretnog programa
rezanja / nestinga, NE `SheetStock`-a.** `SheetStock` opisuje fizičku zalihu. Program ima vrijednosti koje operater
smije mijenjati, s početnim defaultom prema debljini.

**Stanje danas (iz koda):** obje vrijednosti žive u `NestingProfile` posla (`MarginFromEdge` = 10, `SpacingBetweenParts`
= 5), jedan profil za cijeli posao; VM ih čita pri rasporedu (IFP, NFP opcije, ručni smještaj). Nema defaulta po
debljini ni vrijednosti po limu / programu.

**Treba definirati prije N6 koda:**
1. default EdgeMargin prema debljini;
2. smije li operater promijeniti EdgeMargin za konkretan program;
3. jedna vrijednost za sva četiri ruba ili L / R / T / B zasebno;
4. default i operaterova vrijednost PartSpacing;
5. što se događa s postojećim placementima nakon promjene margine / razmaka;
6. kako se vrijednosti prenose na sve limove u N6.

**Ne miješati:** proizvodni PartSpacing nije isto što i A-ov interni `SimplificationToleranceMm = 0,1 mm`
(konzervativno pojednostavljenje nesting obrisa, `A-POJEDNOSTAVLJENJE-OBRISA.md`).
