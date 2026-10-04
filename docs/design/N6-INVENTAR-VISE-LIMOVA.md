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

## 8. Odluke (redom)

### (1) Djelomični ishod — ZAKLJUČANO: a) novi ishod raspoređivača `Popuni`

- Novi EKSPLICITNI način raspoređivanja jednog lima (`Popuni`); postojeći FFD redoslijed; komad koji ne stane NE ruši
  raspored — označi se kao preostao, obrada nastavlja sljedećim; jedan prolaz po limu; deterministički; bez traženja
  najvećeg podskupa i bez backtrackinga.
- Rezultat eksplicitno nosi: smještene komade, preostale komade, ishod. Razlog preostalog je samo „nije stalo na ovaj
  lim" — što s ostatkom, odlučuje N6 (sljedeći lim / format).
- **Granica:** `Popuni` NIJE nova semantika postojećih operacija. Presloži lim, Rasporedi sve i Rasporedi odabrano
  ostaju sve-ili-ništa (C).
- „Ne stane na ovaj lim" ≠ „ne može se proizvesti".

### (2a) Redoslijed zaliha — ZAKLJUČANO: O1

Zalihe grupe se pokušavaju REDOM KOJIM POSTOJE U GRUPI (npr. A 2000×1000 ×2 → B 1500×1000 ×5 → C 2000×1500 ×0).
Ne uvodi se: najveći / najmanji prvi, cijena, površina, ostatak, „optimalni" izbor. Redoslijed je eksplicitna
projektna činjenica; veličina ili cijena bile bi skrivena proizvodna politika koja još nije definirana.

### (2b) Prijelaz formata — ZAKLJUČANO

```
dok (postoji još raspoloživih limova formata) I (Popuni(novi prazni lim) smjesti ≥ 1 komad)
    → zadrži format, sljedeći lim
ako Popuni(novi prazni lim) == 0
    → format je za OVAJ preostali skup iscrpljen → sljedeći format
```

Nema povratka na raniji format; prazan lim se ne materijalizira; nema praga iskorištenja; zadnji lim smije biti
djelomično popunjen; `Popuni` je jedini pokušaj (nema zasebnog „probe" rasporeda).

### (2c) Posljedica

„Format više ništa ne prima" = ne prima ništa od TRENUTNO preostalih komada — ne da je format loš ili trajno
neupotrebljiv. Skup preostalih samo se smanjuje, pa je prijelaz deterministički bez backtrackinga.

### (4) `Quantity = 0` — ZAKLJUČANO

Neograničena količina, ali NIJE poseban prioritet: poštuje isti redoslijed (A ×2, B ×5, C ×0 → C tek nakon A i B).
Limovi se ne materijaliziraju unaprijed: `Popuni C#1, C#2, …` dok `Remaining == 0` ili `Popuni` na praznom C limu
vrati 0 — tada N6 završava s tim formatom bez stvaranja praznog lima.

### (5) Postojeći limovi — ZAKLJUČANO: E1 + pravilo praznog lima

- **Postojeći lim s ≥ 1 placementom:** N6 ga NE dira (sadržaj, položaji, zaključavanja, `Placements`, nul-točka);
  njegovi komadi ulaze u `Placed` i smanjuju preostalu količinu. Granica: postojeći lim s komadima = korisnički
  raspored; novi lim = N6-ov raspored. E2 („Dopuni postojeće limove") može kasnije kao zasebna eksplicitna operacija.
- **Postojeći PRAZAN lim** (bez placementa) je raspoloživ za `Popuni` PRIJE stvaranja novog lima istog formata. Nije
  novi `NestedSheet`: zadržava `Id`, `SheetStockId`, `MachineId` i `WorkOrigin`; N6 mu dodaje placemente (normalna
  semantika redoslijeda); zaliha se NE troši ponovno (lim je već u `Materialized`).
- **Redoslijed unutar formata:** (1) postojeći limovi s komadima — ne diraj; (2) postojeći prazni limovi — `Popuni`;
  (3) novi limovi — `Popuni`, dok zaliha dopušta (`Quantity − Materialized`, gdje `Materialized` uključuje i prazne
  postojeće; `Quantity = 0` → bez ograničenja).
- Postojeći prazan lim na koji `Popuni` ne smjesti ništa ostaje kakav jest (prazan, nije obrisan) — njegovo postojanje
  je korisnička odluka.

### (6) Zaključani komadi — bez zasebne odluke

Posljedica (5): novi limovi nemaju zaključanih; postojeći limovi s komadima se ne diraju. Zaključani ostaju prepreke
samo na svom limu i nikad nisu N6 kandidati.

### (7) Komad koji nije raspoređen — ZAKLJUČANO: U1 (djelomičan ishod)

- Što stane → ostaje; što nije raspoređeno → `Unplaced`; nema rollbacka uspješnih limova.
- Dva semantički različita, STRUKTURIRANA razloga (u rezultatu, ne samo u poruci):
  - `DoesNotFitAnyFormat` — provjeren je SVAKI format koji je N6 smio pokušati prema pravilima zalihe, ne samo trenutni;
  - `StockExhausted` — konačna zaliha potrošena.
- Poruka je samo UI prikaz strukturiranog rezultata.
- **Posljedica za model (implementacija):** `UnplacedPart` danas nosi samo `PartId` + `Quantity` i sprema se u
  projekt (`NestingLayout.Unplaced`) — razlog traži proširenje modela i persistencije (mini-plan).

### (8) Ishod i povijest — ZAKLJUČANO

- Jedan N6 poziv = JEDAN korak povijesti: novi `NestedSheet`-ovi, placementi dodani na postojeće prazne limove,
  `Unplaced` i promjena potrošnje zalihe. Ctrl+Z vraća cijelu operaciju.

| situacija | rezultat |
|---|---|
| sve stane | commit |
| nešto ne stane ni na jedan format | djelomičan commit + `Unplaced` (`DoesNotFitAnyFormat`) |
| konačna zaliha potrošena | djelomičan commit + `Unplaced` (`StockExhausted`) |
| korisnik pritisne Prekini | 0 promjena |
| nepredviđena greška | 0 promjena |

- Djelomičan proizvodni ishod ≠ djelomičan prekid: prekid i greška nikad ne upisuju ništa.
- Poruka broji KOMADE (placemente), ne različite dijelove, npr. „Raspoređeno na 4 lima (2 nova, 2 popunjena prazna) –
  svih 37 komada." ili „… – 33 od 37 komada. Ostalo: 2 ne stanu ni na jedan format, 2 – zaliha potrošena."

### (9) Napredak i prekid — ZAKLJUČANO

Postojeći mehanizmi: priprema na UI dretvi, rad u pozadini, commit tek na kraju (jedan korak povijesti); napredak po
limu i komadu; token se provjerava između limova, NFP unutar para (C); Row bez tokena (izmjereno dovoljno brz);
zastarjeli rezultat se odbacuje; tijekom rada kontrole rasporeda zaključane. N6 ne uvodi novi mehanizam prekida —
samo propagira postojeći token do granice jednog lima.

### (10) `ShelfNestingStrategy` / `INestingService` — ZAKLJUČANO: T1

U N6.1 se ne diraju: bez migracije, bez brisanja DI registracije, bez prepisivanja testova, Shelf nije N6 backend.
N6 ide vlastitim putem (Row / NFP + `Popuni`). Uklanjanje je zasebna cleanup odluka nakon produkcijske potvrde N6.1.

### §7 Margine i razmak — ZAKLJUČANO (M1–M6)

Stanje danas: `NestingProfile` posla (`MarginFromEdge` 10, `SpacingBetweenParts` 5), bez editora u UI-ju; margina =
korisna ploha (Row / NFP IFP, ručni smještaj); razmak = Row, NFP (napuhavanje S/2, ključ, `EnsureCompatible`), ručni
smještaj, S1; `IsOutsideSheet` gleda rub LIMA. `TechnologySettings` danas ne nosi ni marginu ni razmak.

- **M1:** `EdgeMargin` i `PartSpacing` su svojstva konkretnog `NestedSheet` programa, ne `SheetStock`-a. Različiti
  limovi iste zalihe smiju imati različite vrijednosti. Postojeći projekti migriraju vrijednosti iz `NestingProfile`
  na postojeće limove. NFP rezultat izračunat za jedne vrijednosti nikad se ne koristi za druge (razmak je u ključu).
- **M2:** default iz biblioteke tehnologije (materijal + debljina, kao ADR-034) uz nova polja `EdgeMargin` i
  `PartSpacing`; bez odgovarajućeg zapisa fallback 10 / 5 mm. Nema paralelne tablice pravila.
- **M3:** jedna `EdgeMargin` za sva četiri ruba u N6.1; model ne smije onemogućiti četiri ruba kasnije.
- **M4:** `PartSpacing` — isto: default iz tehnologije, pripada limu, operater ga smije promijeniti; potpuno odvojeno
  od A `SimplificationToleranceMm`.
- **M5:** promjena ne pomiče postojeće komade; razmak ispod novog S → S1 amber; komad u novoj margini nije greška;
  nema automatskog preslagivanja („označiti, ne braniti").
- **M6:** NOVI lim: default (M2) → operater smije promijeniti pri pokretanju N6 → vrijednosti tog lima. POSTOJEĆI
  PRAZAN lim: njegove vlastite vrijednosti — N6 ih ne prepisuje (posljedica (5)).

## 9. Inkrementi

- **N6.0** — model i proces margina / razmaka, BEZ višelimenskog algoritma: vrijednosti na `NestedSheet`; migracija
  postojećih projekata; proširenje biblioteke tehnologija; default + fallback 10 / 5; operaterova promjena; Row / NFP /
  IFP / ručni smještaj / S1 čitaju vrijednosti konkretnog lima; NFP ključ i `EnsureCompatible` s vrijednostima lima;
  testovi starih projekata i postojećih placementa.
- **N6.1** — ~~jedna zaliha~~ → postojeći prazni limovi → novi limovi → `Popuni` → ~~`Unplaced`~~ (odluke (1)–(10)).
  **ZASTARJELO (2026-10-04, `N6-1-INVENTAR-POPUNI.md` D1, D3):** podjela „N6.1 jedna zaliha / N6.2 više formata" je
  u sukobu sa zaključanim (2b) i s definicijom `DoesNotFitAnyFormat` — **N6.1 obrađuje SVE formate grupe redom (O1)**.
  Preostalo + razlog nosi rezultat operacije; `NestingLayout.Unplaced` se ne piše.
- Kasnije: ~~N6.2 više formata~~ (već u N6.1 — N6.2 nema unaprijed određen sadržaj, definira se zasebno), E2
  „Dopuni postojeće limove", cleanup Shelfa.
