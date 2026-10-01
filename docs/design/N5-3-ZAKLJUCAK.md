# N5.3 — ZAKLJUČAK: ručni smještaj komada (`ManualPlacement.NextFreeCorner`)

Status: **ZATVORENO** (N5.3a → N5.3b → N5.3c → N5.3e → N5.3d smoke). Commit `f72d52d`. Datum: 2026-10-01.

---

## 1. Problem: stara `NextFreePosition`

Ručno dodavanje jednog komada na otvoreni lim (`NestingViewModel.PlaceOnOpenSheet`) koristilo je privatnu
`NextFreePosition` u ViewModelu. Bila je namjerno trivijalna, ali u stvarnom radu krivo se ponašala:

- **sidro je bio zadnji komad u listi** (`placed[^1]`), a lista nosi **redoslijed rezanja**. Nakon promjene
  redoslijeda (N3) novi komad je skakao uz komad koji je zadnji po rezanju, gdje god on bio na limu;
- **razmak fiksno 10 mm** (`PlacementGapMm`), neovisno o `NestingProfile.SpacingBetweenParts`;
- **bez margine od ruba**: prvi komad u (0, 0), novi red na X = 0;
- **pohranjeni okvir** (`Placement.BoundingBox`) umjesto okvira iz geometrije, pa je zastarjeli okvir kvario
  smještaj;
- **bez provjere sukoba** desno od sidra: provjeravala se samo širina lima, pa se novi komad mogao preklopiti s
  višim komadom iz nižeg reda.

## 2. Odluke (N5.3b)

| # | Odluka | Oznaka |
|---|---|---|
| 1 | Cilj je **ispravnost** jednog ručnog smještaja, ne nester (`N5-DEFINICIJE.md` §0.1). | Dogovoreno ponašanje |
| 2 | Margina i razmak iz profila: `MarginFromEdge`, `SpacingBetweenParts`; 10 mm više nije hardkodiran. | Dogovoreno ponašanje |
| 3 | Smještaj je **gabaritni (AABB)**, ne po stvarnom metalu (`PlacedMetal`). | Dogovoreno ponašanje |
| 4 | Komad se postavlja pod **0°**. | Dogovoreno ponašanje |
| 5 | Okviri prepreka **iz geometrije** (`PlacementOrientation.Bounds`), pohranjeni okvir samo kao rezerva. | Dogovoreno ponašanje |
| 6 | **Geometrijsko sidro**: najveći `MinY`, kod izjednačenja najveći `MaxX`. | Dogovoreno ponašanje |
| 7 | Algoritam živi u **Coreu** kao `ManualPlacement.NextFreeCorner`; ViewModel samo priprema ulaz. | Dogovoreno ponašanje |
| 8 | Ne dira se: `HasCollision`, `IsOutsideSheet`, Row, NFP, prostorni indeks. | Tvrda granica |
| 9 | Ograničenje pojasa margine prihvaćeno: `IsOutsideSheet` gleda lim, ne korisnu plohu. | Dogovoreno ponašanje |

## 3. Implementacija

### 3.1 Core: `ManualPlacement.NextFreeCorner`

`src/Inostvor.Core/Services/ManualPlacement.cs`, javni API:
`NextFreeCorner(Aabb usable, IReadOnlyList<Aabb> obstacles, double width, double height, double spacing) → Point2`
(donji lijevi kut okvira novog komada). Tolerancija `Tolerance.Geometric` (1e-6).

1. **Prazan lim** → kut korisne plohe `(usable.MinX, usable.MinY)`.
2. **Geometrijsko sidro reda**: prepreka s najvećim `MinY`, kod izjednačenja s najvećim `MaxX`. Ne ovisi o
   redoslijedu liste, dakle ni o redoslijedu rezanja.
3. **Desno od sidra**, u njegovom redu: `x = anchor.MaxX + s`, `y = anchor.MinY`. Dok je kandidat u sukobu s nekom
   preprekom, a stane u širinu, pomiče se na `max(o.MaxX + s)` preko svih sukobljenih (x strogo raste, pa petlja
   završava).
4. **Red je pun** (ili red sidra ne stane po visini) → **novi red iznad svega postavljenog**:
   `(usable.MinX, max(usable.MinY, max(o.MaxY) + s))`.
5. **Prelijevanje (N5.3e)**: kad sidro već viri iznad gornjeg ruba korisne plohe, red sidra je zona
   prelijevanja i kandidat se provjerava samo po širini i donjem rubu. Komadi koji ne stanu na lim slažu se u
   redove širine lima iznad lima, a ne u jedan stupac. Nikad ne žrtvuje mjesto na limu: novi red bi ionako bio
   iznad sidra, dakle i on izvan plohe.

**Sukob** s preprekom = okviri nisu razmaknuti barem `s` ni na jednoj osi. Razmak **točno** `s` je dopušten.
Negativan razmak tretira se kao 0.

### 3.2 Korisna ploha, margina, razmak (ViewModel)

`NestingViewModel.NextFreeCorner(sheet, width, height)` (privatna):

- `margin = max(0, profile.MarginFromEdge)`, `spacing = max(0, profile.SpacingBetweenParts)`;
- korisna ploha = `OpenSheetBounds` umanjen za marginu na sve četiri strane (otporno na lim manji od dvostruke
  margine: degenerirana ploha, bez rušenja);
- prepreke = okviri postavljenih komada iz geometrije (`PlacementOrientation.Bounds(p, contours) ?? p.BoundingBox`).

Uklonjeni su `NextFreePosition` i `PlacementGapMm`.

### 3.3 AABB semantika

Smještaj traži **konzervativan prazan pravokutnik**: rupe i udubine se ne koriste, praznine ispod se ne
popunjavaju. Namjerno se razlikuje od `HasCollision` (stvarni metal, H3). Smještaj nikad ne proizvede preklapanje
okvira pa ni metala; oznaka „za provjeru" ostaje autoritet za ono što operater kasnije povuče.

### 3.4 Kad nema mjesta

Dogovor **„označiti, ne braniti"**: komad se uvijek postavi (kandidat novog reda ili red prelijevanja), a
`IsOutsideSheet` ga označi „za provjeru". Klik nikad ne „ne napravi ništa".

## 4. Testovi

### 4.1 Core: `ManualPlacementTests` (16)

Prazan lim; desno od sidra uz točno razmak; nulti i negativan razmak; sidro = najviši red; sidro ne ovisi o
redoslijedu liste; zauzeto desno od sidra se preskače; susjed na točno razmaku nije sukob; pun red → novi red;
nema mjesta → kandidat novog reda; degenerirana ploha; red sidra prenizak → novi red. N5.3e: prelijevanje prati
širinu lima; pun red prelijevanja → novi red; komad širi od plohe → novi red; razmak i preskakanje vrijede i u
redu prelijevanja.

### 4.2 ViewModels: kategorije A/B/C

| Kategorija | Značenje | Testovi |
|---|---|---|
| **A** | Mijenjaju se na novu semantiku (margina 10, razmak 5) | `NestingPlacementTests`: PrviKomad (10, 10), KadNeStaneUSirinu (X 10), GeometrijaIzvanIshodista_GabaritPratiDio |
| **B** | Harness prikovan na staru geometriju (`MarginFromEdge = 0`, `SpacingBetweenParts = 10`), provjere netaknute | `NestingPlacementTests` (5 testova), `NestingCutBoundsTests`, `NestingCutOrderStrategyTests`, `NestingSheetPropertiesTests`, `NestingSelectionBandTests` |
| **C** | Nepromijenjeni | ostali |

Novi ViewModel testovi: zastarjeli pohranjeni okvir ne kvari smještaj; zadnji u redoslijedu rezanja nije sidro;
zauzeto desno od sidra se preskače. Svaki ima eksplicitnu provjeru preduvjeta.

## 5. Prvi gate je bio crven: tri uzroka

Nakon N5.3c ViewModels je pao. Nijedan pad nije bio u novom algoritmu, nego u pripremi testova. Svaki je
razvrstan u jedan od tri uzroka prije bilo kakvog popravka:

1. **Priprema kroz `nesting.OpenSheet = …` se odbacuje.** `Refresh()` ponovno čita lim iz `job.NestingLayout`.
   Jedan novi test je pao, a dva su prolazila **naprazno** (priprema nije stigla do koda). Isti obrazac imao je i
   postojeći `ZastarjeliOkvirURasporedu_IspravljaSeIzGeometrije`, što je postojeći problem s harnessom.
   **Popravak (P1)**: pomoćnik `ZamijeniKomade` priprema kroz `job.NestingLayout`. Novi testovi dobili su
   provjeru preduvjeta. Stari test promijenio je samo pripremu, bez promjene namjere i provjera.
2. **Testovi raspoređivača očekuju `Success`, a dobiju `NoChange`.** Ručni smještaj sada za jednake komade
   daje isti raspored kao Row, pa raspoređivač nema što promijeniti. **Popravak (P2)**: u harnessima AutoArrange,
   NfpArrange, ArrangeLifecycle i ArrangeStrategySelection komadi se nakon postavljanja namjerno pomaknu
   (+40, +30) kroz `job.NestingLayout` (pomoćnik `NamjernoNepravilno`, s komentarom). `PlaceOnOpenSheet` usred
   lifecycle testova (izmjena lima / Undo tijekom rada) nije diran, jer je ondje izmjena sama predmet testa. U
   StrategySelection pomak je prije `Reset()`, pa je polazno stanje povijesti. Provjere nisu mijenjane.
3. **Propuštena B kategorija.** `NestingSelectionBandTests` računa s komadom u ishodištu (pojas uz rub lima).
   **Popravak (P3)**: profil prikovan na staru geometriju.

Nakon P1–P3: **2320 / 0 / 0**, bez neobjašnjenog crvenog.

## 6. Konačni gate

Nakon N5.3e (+4 Core testa): **2324 / 0 / 0**, build 0 upozorenja.

| Projekt | Testovi |
|---|---|
| Kernel | 142 |
| Core | 628 |
| Geometry | 80 |
| Rendering | 43 |
| Import.NetDxf | 38 |
| Cam | 218 |
| Post | 100 |
| Data | 76 |
| Integration | 159 |
| ViewModels | 840 |

## 7. Smoke (N5.3d)

Profil: margina 10, razmak 5. Lim 600 × 600 i manji limovi, stvarni dijelovi (lubanje, kvadratne ploče, krugovi,
utori).

| Točka | Rezultat |
|---|---|
| 1 — prazan lim | ✓ prvi komad oko 10 mm od ruba, razmaci oko 5 mm, novi red oko 5 mm iznad najvišeg komada, na lijevom rubu |
| 2 — redoslijed rezanja | ✓ novi komad sjeda uz geometrijsko sidro, ne uz zadnji po rezanju |
| 3 — zauzeto desno od sidra | ✓ komad 4 povučen gore postao je sidro; novi komad preskočio je vrh lubanje i sjeo 5 mm desno od njezinog okvira |
| 4 — Undo / Redo / količina | ✓ |
| 5 — pun lim | ✓ komad se postavi i označi, bez rušenja |
| N5.3e — prelijevanje | ✓ redovi širine lima iznad lima, svi označeni; komad koji ne stane u red ide u novi red |

**Zabuna oko margine.** Zelena isprekidana linija u nestingu je **gabarit reza** (`CutBoundsColor` u
`SceneRenderer`), ne rub lima. Natpis uz nju su dimenzije tog gabarita. Mjereno od ishodišta (rub lima),
margina je oko 10 mm.

## 8. Poznata ograničenja (svjesno prihvaćena)

- **Pravokutni gabariti**: komad koji bi metalom stao uz konkavni oblik (npr. desno od komada, uz uži dio
  lubanje) ne stane po okviru, pa se preskače (smoke točka 3).
- **Praznine se ne popunjavaju**: novi red je uvijek iznad svega postavljenog; prostor iznad nižih komada u
  prethodnom redu ostaje prazan.
- **Pojas margine**: komad u pojasu margine nije označen, jer `IsOutsideSheet` gleda lim, ne korisnu plohu.
- **Samo 0°** pri ručnom dodavanju.

Za gusto slaganje postoje raspoređivači (Row, NFP), ručni smještaj nije zamjena za njih.
