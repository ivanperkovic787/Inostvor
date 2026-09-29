# N5.4 korak 4.4 — mini-plan stvarne NFP pretrage (bez koda)

Podloga: `N5-4-INVENTAR-4-4.md`, `N5-4-S7-OPCIJE.md` §4 i §4.2 (S7, I1, I2 zaključani),
`N5-4-DIZAJN-SPAJANJE.md`. Oznake: **Prijedlog** (čeka potvrdu) · **Izvedeno** (slijedi iz
zaključanog) · **Činjenica** (iz koda/mjerenja).

Implementacija ide u **pet slojeva, svaki sa zasebnim GO i zatvaranjem na testovima**.

---

## 4.4a — Geometrija: rezultat s razlogom + okvirna varijanta (I2, I3)

**Ugovor (Core) — Prijedlog:**

```
enum NestingOutlineStatus { Outline = 0, BoundingFrame = 1, Unresolved = 2 }

sealed record NestingOutlineResult
  Status   : NestingOutlineStatus
  Polygon  : NestingPolygon?     — ne-null za Outline i BoundingFrame, null za Unresolved

INestingGeometryService.FromContours(...) → NestingOutlineResult      (umjesto NestingPolygon?)
```

- Tri stanja, točno ona koja 4.4 treba (I2). `Resolve` ostaje kakav jest (vraća `null` za sve
  osim jednog obrisa) — koriste ga samo mjerni testovi; dokumentacija dobiva uputu na `FromContours`.
- **Okvirnu varijantu gradi geometrijski servis**, ne producent — pravilo odabira vanjske konture
  ostaje na jednom mjestu.

**Okvirna varijanta (I3) — Izvedeno + Prijedlog:**

| pitanje | odgovor |
|---|---|
| okvir čega | `PlacementOrientation.Bounds(Placement{θ, Position=0}, contours)` — **ista funkcija** koja daje `OrientedBounds` za IFP. Okvir i IFP su tako po konstrukciji isti izvor |
| po kutu | okvir se računa iz kontura zakrenutih pod θ — **ne** zakreće se okvir od 0° |
| poligon | pravokutnik okvira → postojeći `Inflate(razmak/2)` → `Normalize` (Cam, privatni pomoćnici već postoje) |
| otisak | `NestingGeometryFingerprinter` dobiva drugi ulaz s **vlastitom oznakom formata** (npr. `inostvor.nesting.frame.v1`) nad **svim** konturama. Nikad se ne poklapa s otiskom obrisa |
| ključ | `(otisakOkvira, θ, razmak, tolerancija)` — rotacija i dalje zasebno polje |

**Testovi (Integration):** dvije vanjske konture → `BoundingFrame`, okvir poligona = `OrientedBounds`
± razmak/2 pod 0°, 90°, 37°; otisak okvira ≠ otisak obrisa bilo koje od kontura; nula `Outer` →
`Unresolved`; degeneriran → `Unresolved`; jedan obris → `Outline`, bitovno isto kao danas.
**Svjesno mijenjani postojeći testovi:** `NestingFromContoursTests` (povratni tip) — isti sadržaj
tvrdnji, samo kroz `.Polygon`; test „dvije vanjske konture → null" postaje „→ BoundingFrame".

---

## 4.4b — Producent koristi razlog

**Izvedeno:**

- `ResolveVariants`: `Outline` i `BoundingFrame` daju varijantu; `Unresolved` pod **bilo kojim**
  kutom → dio u `UnresolvedPartIds` (pravilo iz 4.1 ostaje).
- `UnresolvedPartIds` time sadrži **samo** degenerirane dijelove (I1).
- `PreparedNfpSet` se ne mijenja — okvirne varijante su obične varijante; skup ostaje potpun.

**Prikaz okvira (otvoreno iz S7 §4.1) — Prijedlog:** `NfpVariantResolution.FramePartIds` (samo
čitanje), da VM u statusu uspjeha može dodati „(N dijelova složeno po okviru)". Operater tako zna da
gustoća tih dijelova nije NFP gustoća. Ako se prikaz ne želi, polje se ne uvodi.

**Svjesno mijenjani testovi:** lažna geometrija u `PreparedNfpSetBuilderTests`,
`NfpArrangeContractTests`, `NestingNfpArrangeTests` (povratni tip `FromContours`).

---

## 4.4c — Novi ishod za degenerirani slučaj

**Prijedlog naziva prema obrascu `InvalidSheet`:** `SheetArrangeOperationOutcome.InvalidGeometry = 8`
— komentar istog oblika kao `Cancelled`/`Stale` (proizvodi ga samo operacija; nije član
`SheetArrangeOutcome`).

**Izvedeno:**

- VM korak 4 (nakon Cancelled i obje Stale provjere): `NotSupportedException` → `InvalidGeometry`,
  bez commita i koraka povijesti.
- Status imenuje dio i uzrok, npr. „Pozicija {id}: dio nema valjan vanjski obris za raspored.
  Lim nije promijenjen."
- **Svjesno mijenjan test:** `NerijesenDio_S7_…` → očekuje `InvalidGeometry` umjesto iznimke; ostale
  tvrdnje (0 parova, 0 pretrage, lim netaknut) ostaju.

---

## 4.4d — Stvarna NFP pretraga (I4)

`NfpSheetArrangeStrategy : INfpSheetArrangeStrategy` (Core.Services). Naslijeđena `Arrange(input)`
baca (S3). `Arrange(input, prepared)`:

### Ulaz i provjere — Izvedeno

1. `NfpArrangeContract.EnsureValid(input, prepared)`.
2. Prazni placementi → `NoChange`.

### Poredak komada — Prijedlog

- **Isti FFD ključ kao Row** (najveća stranica ↓, najmanja ↓, `Placement.Id`), iz `OrientedBounds`.
  Razlog: deterministički, izveden samo iz ulaza, i već zaključan testovima Row-a; nema mjerenja koje
  bi opravdalo drugi ključ. Ovo je **poredak obrade**, ne kriterij položaja — ne kopira se bottom-left.

### Pojedinačno stane — Izvedeno

- Za svaki placement: ako je IFP prazan pod svim dopuštenim kutovima → `PieceDoesNotFit(id)`,
  **prije** slaganja (isti redoslijed kao Row, jer je to trajni uzrok).

### Kandidatni prostor — Činjenica + Prijedlog

Spike generira: vrhove NFP-ova, vrhove IFP-a, presjeke NFP × NFP (`Generiraj`), dedup na rešetki
1e-4, sort **Y pa X**.

**Nalaz iz spikea:** nema presjeka **granica NFP-a s granicom IFP-a**. Bez njih se ne nalazi
položaj koji istodobno dodiruje rub korisne plohe i susjedni komad, ako vrh NFP-a leži izvan IFP-a
(tipično: drugi komad u redu uz donji rub). **Prijedlog:** kandidatni skup = spike + presjeci
NFP × rub IFP-a. Ovo je proširenje izmjerenog skupa i nije mjereno — mjeri se u 4.4e.

### Valjanost kandidata — Izvedeno iz zaključanog

- `t` unutar IFP-a uz ε = 0,02;
- za svaki NFP postavljenog komada (translatiran za njegov `Position`), preskočen AABB predfiltrom
  (`Aabb.Contains(t, 1e-3)`): odbijen ako je `MathUtil.PointInPolygon(nfp, t)` **i** udaljenost do
  prstena > ε. Neodređenost `PointInPolygon` na granici time ne utječe na odluku (`Forbids` se ne
  koristi).
- Generiranje presjeka NFP × NFP samo za parove čiji se okviri sijeku (predfiltar iz spikea).

### Kriterij izbora — Prijedlog

- Za svaki dopušteni kut, u **poretku preferencije** profila: najbolji valjani kandidat po
  **(Y, X)** — to je poredak koji spike već koristi (`Dedup` sortira Y pa X), dakle prvi prihvaćen.
- Između kutova: manji (Y, X); jednakost → raniji kut u preferenciji.
- Nijedan kut nema valjan kandidat → `CannotArrangeAll` (pojedinačno svi stanu).
- Obrazloženje: jedini kriterij koji je spike stvarno implicirao; deterministički; bez nemjerene
  heuristike (npr. minimalni okvir rasporeda). Drugi kriterij je moguć tek uz mjerenje.

### Izlaz — Izvedeno

- `Position = t` (obris je u okviru `Position = 0`), `RotationDegrees = θ`,
  `BoundingBox = OrientedBounds[(id, θ)] + t` (sirovi, kao Row).
- Originalni poredak placementa; `NoChange` po istom pravilu kao Row (položaj unutar `Eps`, isti kut).

**Testovi (Core, lažni `PreparedNfpSet` iz stvarnog producenta nad lažnom/stvarnom geometrijom):**
NFP smještaj bez preklapanja i s razmakom (provjera neovisna o pretrazi — Clipper presjek u
Integration); dodir ruba plohe bez razmaka/2; prazan IFP → `PieceDoesNotFit(id)`; nedostaje mjesta →
`CannotArrangeAll`; predfiltar ne mijenja rezultat (s/bez); drugi komad uz rub i susjeda nađen
(NFP × IFP presjek); determinizam (poredak placementa ne mijenja raspored); okvirni dio se slaže;
naslijeđena `Arrange(input)` baca.

---

## 4.4e — Registracija, izbor strategije, smoke i baseline (I5)

- **DI:** `NfpSheetArrangeStrategy` se registrira uz Row.
- **Činjenica:** ne postoji UI za izbor raspoređivača (`profile.Settings["arrange.strategy"]`);
  provider bez ključa daje Row. Postoji **obrazac** za izbor strategije redoslijeda rezanja
  (`CutOrderStrategies` + `SelectedCutOrderStrategyId`, ComboBox u `MainWindow.xaml`).
  **Otvoreno za GO 4.4e:** izbor kroz isti obrazac, ili drugi način — bez njega NFP u aplikaciji nije
  dostupan za smoke.
- **Produkcijski baseline (I5):** mjerni test iza `Kategorija=Mjerenje` — cijeli PRESLOŽI nad
  `sub` + `fi55` i jednim LUBANJA slučajem; zasebno vrijeme pripreme i pretrage. **Nijedna
  optimizacija** prije tog broja.
- **Smoke:** NFP raspored na stvarnom limu; prekid tijekom pripreme; dio s dva tijela; Undo.

---

## Izvan 4.4

Rupe kao prostor za druge dijelove (NFP je popunjen vanjski prsten), zrcaljenje, kvantizacija
necijelih kutova, paralelni predračun, AabbTree nad bridovima, trajni NFP keš.

## Za potvrdu prije GO 4.4a

1. Oblik `NestingOutlineResult` / `NestingOutlineStatus` i nazivi.
2. `InvalidGeometry` kao naziv novog ishoda.
3. `FramePartIds` + napomena u statusu — da ili ne.
4. Proširenje kandidata presjecima NFP × rub IFP-a.
5. Poredak komada (FFD kao Row) i kriterij (Y, X, pa preferencija kuta).
