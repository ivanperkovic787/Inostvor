# N5.5 — ZAKLJUČAK: trošak pripreme NFP-a i C1 kao produkcijski izračun

Status: **ZATVORENO.** C1 (unija po blokovima) je produkcijska implementacija `NestingCollisionService`.
Datum: 2026-09-30. Odluka i dokazi: `N5-5-ODLUKA-C1.md`.

---

## 1. Tijek teme

| korak | pitanje | ishod | artefakt |
|---|---|---|---|
| mjerenje troška | gdje je trošak pripreme: vrhovi, parovi, simetrija? | self-par patološki skup (DXFPAR 0103 × 0103: 1101 s); redukcija N4 ulazi u razmak (prodor = Hausdorff, do 0,099 mm) | `N5-5-TROSAK-PRIPREME.md` |
| dijagnostika krug50 | zašto krug50@0/@90 nisu ekvivalentni? | artefakt kriterija (poravnanje po min okviru); ispravljeno na težište | `N5-5-KRUG50.md` |
| dupliciranje | koliko parova je suvišno? | K 400 → 256 (translacija) → 136 (+ zajednička rotacija); D 100 → 81 → 57; duplikata po `PartId` 0 | `N5-5-DUPLICIRANJE.md` |
| spike C | je li usko grlo jedna globalna unija? | DA: C1 27× / 65× / 661×, gate C0 čist, validnost 1681/1681 | `N5-5-SPIKE-C.md` |
| C′ | C1 kroz svih 100 parova D | 53–58 s; ≈ 318× na parovima s poznatim ref; rupe tri vrste | `N5-5-SPIKE-C-PRIM.md` |
| C″ + mikro-gate | smjer neslaganja, ref topologija, otoci, listići | 0 opasnih; velike rupe = stvarna topologija (ref ih ima); listići/otoci = artefakti ≤ 0,001 mm izvan | `N5-5-SPIKE-C-SEK.md` |
| integracija I1–I4 | C1 u `NestingCollisionService` | ugovor, ključ, keš, API nepromijenjeni; 8 guard testova | ovaj dokument |

## 2. Produkcijska promjena (I1–I3)

- `ClipperAdapter.MinkowskiDiffBlocks` — C1 prenesen 1:1 iz spikea (bez promjene matematike, tolerancije,
  normalizacije ili izbora vanjskog prstena). `ClipperAdapter.MinkowskiDiff` nepromijenjen, referenca za testove.
- `NestingCollisionService.Compute` → `MinkowskiDiffBlocks` → postojeći `Outer` → postojeći keš / `NfpRegion`.
- Bez zastavice, bez fallbacka, bez detekcije: jedan produkcijski algoritam.
- **Guard** `NfpMinkowskiBlocksGuardTests` (Integration, svakodnevni prolaz): (a) četverokuti + jedna unija
  identični Clipperu; (b) vanjski prsten produkcije ≤ 0,002 mm od reference; (c) 0 opasnih točaka za džep i
  sadržavanje.

Gate: **2287 / 0 / 0** (2279 + 8 guardova), build bez upozorenja.

## 3. C1 baseline (uz povijesni)

`sub_93x51` × 8 + `fi55` × 8, lim 2000 × 1000, razmak 5, [0°, 90°]. Jedno pokretanje.

| | N5.4 — povijesni (jedna unija, `N5-4-BASELINE.md`) | **N5.5 — C1** (`N5-5-BASELINE-C1.md`) |
|---|---|---|
| parovi (16 NFP) | 3119 ms (195 ms/par) | **738 ms (46 ms/par)** |
| pretraga | 1586 ms | 2047 ms (isti kod — šum) |
| ukupno | 4730 ms | **2810 ms** |
| preklapanje / najmanji razmak | 0 mm² / 4,996 mm | 0 mm² / 4,996 mm |
| okvir rasporeda | 1257,5 × 55 mm | **1257,5 × 55 mm** (isti raspored) |

Povijesni baseline NIJE dobiven C1-om i ostaje nepromijenjen.

## 4. Smoke (stvarna aplikacija, raspoređivač „Po obrisu (NFP)")

| # | slučaj | prije C1 | **C1** | rezultat |
|---|---|---|---|---|
| 1 | 5 stvarnih DXF dijelova, 9 kom, lim 2000 × 500 | ~45 s/par, procjena ~75 min | **~40 s** | valjan: bez preklapanja, unutar plohe |
| 2 | katalog, 37 kom, lim 800 × 800 | ~2 min | **~20 s** | valjan: okvir 785 × 412 mm |
| 3 | 36 kom, lim 600 × 600 | ~15 s, okvir 589 × 369 | **~10 s** | **okvir 589 × 369 — isti rezultat** |

NFP raspoređivač je time s „praktično neupotrebljiv nad stvarnim DXF dijelovima" (`N5-4-ZAKLJUCAK.md` §3)
postao upotrebljiv. Row ostaje zadani raspoređivač — promjena zadanog je zasebna odluka.

## 5. Otvoreno / sljedeće (nije dio C1)

- **Rotacijska deduplikacija** — sljedeća tema, zasebno (`N5-5-DUPLICIRANJE.md`: K 400 → 136, D 100 → 57 na
  geometrijskoj razini; egzaktno gotovo ništa, pa bi ključ morao prepoznati rotaciju drukčije nego danas).
- **Hipoteza (nije izmjereno):** u smokeu 2 (~20 s) veći dio vremena sada vjerojatno troši pretraga, ne priprema.
  Prije optimizacije — izmjeriti fazu po fazu.
- Guard (b) prag 0,002 mm drži se na odabranim parovima; najveći izmjereni Hausdorff na cijelom D je 0,0024 mm.
  Proširenje guarda na te parove traži izričitu odluku o pragu.
- Brojač „za provjeru" u panelu lima (smoke: 9 kom · 8 za provjeru; 37 kom · 20 za provjeru) — **nije regresija C1**
  (utvrđeno iz koda i povijesti, ne pretpostavljeno):
  - brojač postoji od N2, prije C1 (`abda0d7` 2026-09-16; tekst „za provjeru" od `ac6f216` 2026-09-22);
  - `NestingSheetHost` broji `PlacedPartViewModel.HasProblem = HasCollision || IsOutsideSheet`;
  - `HasCollision` je AABB (gabaritna) provjera: `BoundingBox.Intersects` s okvirom bilo kojeg drugog komada
    (`NestingViewModel`);
  - NFP i C1 u toj provjeri uopće ne sudjeluju;
  - NFP raspoređivač samo čini prirodnim da se gabariti preklapaju dok se stvarni obrisi ne preklapaju (Row slaže
    po gabaritima, pa se ondje to ne vidi);
  - riječ je o poznatom UX ograničenju NFP prikaza, ne o grešci raspoređivanja.

  Zasebna buduća tema: `HasCollision` treba procjenjivati prema stvarnom obrisu, a ne prema `BoundingBox`, kako bi
  „za provjeru" predstavljao stvarnu geometrijsku koliziju. Ovo nije dio N5.5/C1.
- LUBANJA-klasa još nije provjerena s C1 (u N4 LUBANJA × LUBANJA nije završio ni nakon 122 s).
- **B** (reducirana konvolucija) — arhivirana alternativa. Redukcija obrisa N4 — ne uvodi se.
- Iz N5.4 ostaje: N5.3 (`NextFreePosition`), dio unutar rupe/džepa drugog dijela, zrcaljenje, token u pretrazi.
