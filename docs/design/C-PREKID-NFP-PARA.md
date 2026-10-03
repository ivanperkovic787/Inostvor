# C — Prekid unutar izračuna NFP para (mini-plan, čeka GO)

Status: **mini-plan; bez koda.** Datum: 2026-10-03. Podloga: inventar C (razgovor nakon V2), V1 (zastoj, prekid se
nije odazvao 3 min), V2 (izvorni par grunf × DXFPART5 > 300 s; redak unije ≥ 1,5 s), V3 (s A najskuplji poziv izvora
~25 s), A zatvoren (`A-POJEDNOSTAVLJENJE-OBRISA.md`).

**Opseg:** isključivo prekid UNUTAR jednog izračuna NFP para i njegova propagacija. NE: N6, višelimenska semantika,
djelomični ishod raspoređivača, paralelizacija, novi keš, promjena algoritma NFP-a (četverokuti, blok-unija, izbor
vanjskog prstena ostaju bitno isti), Row (nema token — odluka N5.4), pretraga kandidata (token po kutu ostaje).

## 1. Put para danas (iz koda)

```
NfpSheetArrangeStrategy.Arrange        token: prije svakog kuta
 └ LazyNfpProvider.GetForbiddenTranslations (skupni)   token: prije izračuna nedostajućih
    └ Parallel.For (ParallelOptions.CancellationToken) ne pokreće NOVE parove; započeti se dovrše
       └ INestingCollisionService.GetForbiddenTranslations(stationary, moving)   ← NEMA tokena (javni ugovor)
          └ NestingCollisionService.Compute
             └ ClipperAdapter.MinkowskiDiffBlocks(pattern, path)                   ← NEMA provjere
                ├ MinkowskiDiffQuadRows: path × pattern četverokuta
                ├ unija po retku: Clipper.Union(redak)  (redaka = vrhova nepomičnog)
                └ stablasto spajanje: Clipper.Union(par)  (~log₂ redaka razina)
```

`Clipper.Union` je vanjska biblioteka — NE može se prekinuti iznutra. Najdublje sigurne točke su IZMEĐU njegovih poziva.

## 2. Zaključane točke

### 2.1 Granica prekida

U `ClipperAdapter.MinkowskiDiffBlocks(pattern, path, CancellationToken)` (internal, opcionalni token):
- **generiranje četverokuta:** provjera po retku (po vrhu nepomičnog);
- **unija po retku:** provjera PRIJE svakog `Clipper.Union(redak)`;
- **stablasto spajanje:** provjera PRIJE svakog `Clipper.Union(par)`.

Najveće čekanje nakon „Prekini" = jedan `Clipper.Union` + ono što je iznad para (pretraga do sljedeće provjere po kutu).
Dijeljenje retka u manje blokove radi finijeg odziva NIJE dio C — mijenja strukturu unije (N5.5 guard test) = promjena
algoritma. S A je redak grunfa ~14 ms (V2), pa se granulacija po retku očekuje dovoljnom; to potvrđuje mjerenje (2.9).

### 2.2 Atomski rezultat para

Prekid = `OperationCanceledException` iz `MinkowskiDiffBlocks` PRIJE povrata. `Compute` nikad ne vraća djelomičan
prsten; nema „djelomičnog" ishoda u tipu (ostaje `NfpRegion` ili iznimka).

### 2.3 Keš

- `NestingCollisionService`: upis u keš je NAKON `Compute` — prekinut par ne ulazi (danas tako, ostaje).
- `LazyNfpProvider`: upis u `_dohvaceni` tek nakon što su SVI nedostajući parovi koraka izračunati (korak 4) — prekid
  ne upisuje nijedan (danas tako, ostaje). Parovi istog koraka koji su do kraja izračunati ostaju samo u kešu
  kolizijskog servisa — to su potpuni, valjani NFP-ovi.

### 2.4 Propagacija

- `INestingCollisionService`: novo preopterećenje `GetForbiddenTranslations(stationary, moving, CancellationToken)` kao
  **default metoda sučelja** (zove postojeću bez tokena) — testni lažnjaci (5 datoteka) ostaju nepromijenjeni (C);
  PublicAPI stavka.
- `NestingCollisionService` implementira preopterećenje i predaje token u `MinkowskiDiffBlocks`; postojeća metoda bez
  tokena zove novu s `CancellationToken.None` (ponašanje isto).
- `LazyNfpProvider` (pojedinačni i skupni dohvat, slijedno i paralelno) i `PreparedNfpSetBuilder.PreparePairs` predaju
  token. `NfpSheetArrangeStrategy` već predaje token izvoru — bez izmjene. VM već hvata `OperationCanceledException`.

### 2.5 Prekid ≠ greška

- `LazyNfpProvider` paralelno: danas se `AggregateException` s TOČNO jednom unutarnjom razmata; kad se prekine više
  parova istodobno, dolazi `AggregateException` s više `OperationCanceledException` — to bi VM prikazao kao grešku.
  **Ispravak:** ako su SVE unutarnje iznimke `OperationCanceledException` → baca se jedna
  `OperationCanceledException(token)`. Ostale greške nepromijenjene.
- VM: postojeća poruka „Raspoređivanje je prekinuto. Lim nije promijenjen." (`Cancelled`) — bez crvenih oznaka i bez
  poruke o neuspjehu. Ne mijenja se.

### 2.6 Stanje projekta

Bez izmjene ugovora: raspoređivač ne mutira ništa, VM upisuje tek uz uspjeh (sve ili ništa, N5.11). Prekid → lim i
traka nepromijenjeni, bez koraka povijesti.

### 2.7 Test najskupljeg slučaja (Integration)

- Izvorni grunf (A isključen: `SimplificationToleranceMm = 0` → 22 778 vrhova) × DXFPART5 kroz produkcijski
  `NestingCollisionService` s tokenom; prekid nakon kratkog zakašnjenja (par traje > 300 s, V2).
- Dokaz da je prekid TIJEKOM izračuna: iznimka stiže dugo prije nego što bi par mogao završiti; vrijeme od prekida do
  iznimke se zapisuje (granica u testu velikodušna, broj se bilježi — ne odlučuje se unaprijed).
- Keš poslije prekida prazan (interni brojač unosa u kešu, samo za test).

### 2.8 Ostali novi testovi

- `ClipperAdapter.MinkowskiDiffBlocks` s ne-prekinutim tokenom = isti prsteni kao bez tokena (paritet).
- Već otkazan token → `OperationCanceledException` bez izračuna.
- `LazyNfpProvider` paralelno: više parova prekinuto istodobno (testni kolizijski servis) → jedna
  `OperationCanceledException`, ne `AggregateException`; ništa upisano u izvor.
- Postojeći testovi (uključujući N5.5 guard blok-unije i testove prekida N5.10) — C.

### 2.9 Mjerenje odziva (prije i poslije)

- **Prije koda:** mjerna sonda `C0` (samo test, `Kategorija=Mjerenje`) nad današnjim kodom: (a) izvorni par grunfa,
  prekid nakon 1 / 5 s — koliko traje do iznimke (očekivano: do kraja para, > 300 s → sonda ima tvrdi limit i bilježi
  „nije se odazvao"); (b) veliki lim (59 / 3, s A) — prekid u nekoliko trenutaka (npr. 10 / 30 / 60 s), vrijeme do
  iznimke.
- **Poslije:** ista sonda, iste točke.
- Kriterij prihvaćanja se određuje TEK iz brojki; ništa se ne zaključava unaprijed.
- Smoke u aplikaciji: `stvarno_veliki_file.ino`, Presloži lim, „Prekini" u nekoliko trenutaka — koliko se čeka, poruka,
  lim nepromijenjen.

## 3. Redoslijed

1. GO za C0 (sonda, mjerenje „prije").
2. GO za implementaciju (2.1–2.5) + testovi (2.7–2.8) → gate.
3. C0 „poslije" + smoke → zaključak.

## 4. Implementacija i zatvaranje (2026-10-03) — **C ZATVOREN**

- **Kod (C1):** `ClipperAdapter.MinkowskiDiffBlocks(..., CancellationToken)` — provjera po retku pri generiranju
  četverokuta, prije svake unije retka, prije svakog spajanja u stablu (nikad unutar `Clipper.Union`; algoritam isti);
  `INestingCollisionService` — preopterećenje s tokenom kao default metoda sučelja; `NestingCollisionService` (upis u
  keš tek nakon potpunog izračuna; interni `CachedPairs` za test); token kroz `LazyNfpProvider` i `PreparePairs`;
  `AggregateException` sa samim `OperationCanceledException` → jedan `OperationCanceledException`.
- **Testovi:** `NfpPrekidParaCTests` (5) — paritet s neotkazanim tokenom, otkazan token (adapter, servis bez upisa u
  keš), izvorni grunf prekid TIJEKOM para (keš prazan), više paralelnih parova → jedan prekid bez upisa. Postojeći C.
  Gate **2446 / 0 / 0**.
- **C0 prije → poslije** (`artifacts/nfp-spike/C0-ODZIV-PREKIDA-PRIJE.md` → `C0-ODZIV-PREKIDA.md`):

| scenarij | prije | poslije |
|---|---|---|
| 59 / 3 s A, prekid 10 s | 0,06 s | 0,25 s |
| 59 / 3 s A, prekid 30 s (usred grunf poziva) | 24,4 s | 0,26 s |
| 59 / 3 s A, prekid 60 s | 1,8 s | 0,04 s |
| izvorni grunf (bez A), prekid 1 s | > 60 s, nije opažen | 0,00 s |
| izvorni grunf (bez A), prekid 5 s | > 60 s, nije opažen | 58,5 s (jedna `Clipper.Union` retka ~22 778 četverokuta) |

  Svi ishodi: jedan `OperationCanceledException`, nijedan `AggregateException`.
- **Poznato ograničenje:** najdulje čekanje = jedna `Clipper.Union` retka. U produkciji obrisi > 2000 vrhova idu kroz
  A, pa se izvorni grunf ne javlja; vrlo složeni obrisi ispod praga mogli bi imati sporiju uniju retka. Finija
  granulacija (dijeljenje retka) mijenja strukturu unije — izvan C.
- **Smoke (aplikacija):** `stvarno_veliki_file.ino`, NFP Presloži lim, „Prekini" tijekom grunfa → „Raspoređivanje je
  prekinuto. Lim nije promijenjen.", poruka se pojavila odmah (opaženo trenutno), lim ostao prethodni (Row) raspored, bez oznaka. Pod debuggerom VS staje na
  „Exception User-Unhandled" (Just My Code) na novoj provjeri u `MinkowskiDiffBlocks` — očekivano, nije pad.
