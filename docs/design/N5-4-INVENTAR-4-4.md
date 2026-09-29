# N5.4 korak 4.4 — inventar za stvarnu NFP pretragu (samo čitanje)

Ništa nije mijenjano. Bez koda, bez dizajna. Činjenice iz postojećeg koda, ugovora i mjerenja.
Oznake: **[I]** postoji u produkciji · **[T]** postoji samo u testovima/mjerenjima · **[N]** ne postoji.

Zaključano prije ovoga: odluka A (IFP iz sirovog okvira), 1a (`INfpSheetArrangeStrategy`),
2a (zastarjelost kontura), S3, S5, S7 (`N5-4-S7-OPCIJE.md` §4).

---

## 1. Ulaz u pretragu

| podatak | izvor | [ ] | napomena |
|---|---|---|---|
| korisna ploha | `SheetArrangeInput.UsableSheetBounds` | I | margina **već odbijena** u VM-u (`PripremiRaspored`); raspoređivač je ne vidi |
| razmak | `SheetArrangeInput.SpacingBetweenPartsMm` | I | u NFP-u već u obrisima; `NfpArrangeContract` provjerava jednakost sa skupom |
| kutovi | `AllowedRotationsDegrees` | I | cijeli stupnjevi, [0, 360), bez duplikata, **poredak preferencije** profila; skup ih ima uzlazno |
| placementi | `Placements` | I | zatečeni redoslijed = autoritet redoslijeda rezanja; izlaz mora biti u istom poretku |
| `PartId` | `Placement.PartId` | I | veza placement → varijanta `(PartId, kut)` |
| `Position` | `Placement.Position` | I | translacija ishodišta dijela; obris iz `FromContours` je u okviru `Position = 0`, pa je translacija kandidata **izravno** `Position` |
| `OrientedBounds` | `[(PlacementId, kut)]` | I | sirovi okvir, `Position = 0`, egzaktni lukovi; uloga u NFP-u: IFP i izlazni `BoundingBox` |

Row izlaz postavlja `Position`, `RotationDegrees` i `BoundingBox` = sirovi okvir na limu
(`RowSheetArrangeStrategy.cs:124-129`); ostala polja placementa se ne diraju.

---

## 2. Generiranje kandidata

| što | gdje | [ ] |
|---|---|---|
| kandidati = vrhovi NFP-ova ∪ vrhovi IFP-a ∪ presjeci granica NFP × NFP | `NestingSearchAabbTests.Generiraj` (`:170-204`), kopija u `NestingSearchScalingTests` | T |
| presjeci | `Presjeci` → `LineLineIntersection.TryIntersect` (Kernel) | T nad I primitivom |
| deduplikacija | rešetka (`Kvant`, `Grid`) + sort Y pa X (`Dedup`, `:313-332`) | T |
| AABB predfiltar pri generiranju | par NFP-ova se preskače ako se okviri ne sijeku, margina `1e-3` | T; `Aabb.Intersects(o, tol)` je I |
| AABB predfiltar pri validaciji | NFP se preskače ako mu okvir ne sadrži kandidata, `Aabb.Contains(p, tol)` | T; primitiv I |
| validacija | kandidat u IFP-u (± ε) i nije strogo unutar ijednog NFP-a: `DoPrstena(nfp, t) > ε && Unutra(nfp, t)` → odbijen | T |
| ε = 0,02 mm | konstanta `Eps` u testovima | T; izmjereno ≈ 0,01, izabrano 0,02 (`N5-EPSILON.md`) |
| `NfpRegion.Forbids` | Core | I, ali **zaključano kao neupotrebljivo za kandidate** (`PointInPolygon` nedefiniran na granici) |
| udaljenost točke do prstena | `MjernaGeometrija.DoPrstena` (T); produkcijski `LineSeg.DistanceTo(Point2)` | kompozicija I primitiva |

**Što je izmjereno:** generiranje + validacija kandidata za **jedan novi komad** protiv N postavljenih,
`sub_93x51` + `fi55`, `[0°, 90°]`, mreža 150 mm; N = 1…16; skup s filtrom identičan baselineu.
**Što nije:** cijeli PRESLOŽI (komad po komad), gušće pakiranje, LUBANJA-klasa u pretrazi, izbor
kandidata (kriterij), rotacija novog komada kroz sve kutove u jednom koraku.

**Ništa od generiranja, predfiltra ni validacije ne postoji u `src/`.**

---

## 3. NFP dohvat

- Ključ: `PreparedNfpSet.Get(NfpVariantKey stationary, NfpVariantKey moving)`,
  `NfpVariantKey = (PartId, kanonski kut)` [I].
- **Bez izračuna:** skup nema referencu na kolizijski servis; promašaj je
  `InvalidOperationException` [I]. `NfpArrangeContract.EnsureValid` na ulazu jamči da svaki
  `(placement.PartId, kut ulaza)` postoji [I] — nakon toga je promašaj greška pretrage, ne ulaza.
- **Self-pair `(A, A)`** je u skupu [I, test potpunosti] — kopije istog dijela.
- **Redoslijed:** poredak je zaključan i nije simetričan (`INestingCollisionService`): nepomični =
  već postavljen, pomični = onaj koji se postavlja. NFP je u koordinatama translacije **pomičnog**.
  Obris = `MinkowskiDiff(moving, stationary)` (`NestingCollisionService.Compute`).
- **Translacija:** `NFP(A na p, B) = NFP(A, B) + p` — izmjereno i korišteno u spikeovima [T].
- **Vanjski prsten, popunjen:** rupa NFP-a se namjerno ignorira (`NfpRegion`), dakle **dio unutar
  rupe drugog dijela nije moguć** — postojeće ograničenje, ne pitanje 4.4.
- Testovi orijentacije/članstva NFP-a: `NfpClarificationTests` (gate) [I].

---

## 4. IFP

- Odluka A: **sirovi** `OrientedBounds[(PlacementId, kut)]` + `UsableSheetBounds` (margina već
  odbijena); razmak **ne** ulazi prema rubu — isto kao Row („prema rubu lima razmaka nema",
  `N5-4-INVENTAR.md:174`) [ugovor zaključan, izvedba N].
- IFP za pravokutnu plohu je okvir translacija:
  `[usable.Min − raw.Min, usable.Max − raw.Max]`; prazan kad je raw veći od plohe u bilo kojoj osi.
- **Koordinatni sustav:** i `OrientedBounds` i obris varijante nastaju iz iste `PlacementTransform`
  uz `Position = 0` (`PlacementOrientation.Bounds`, `NestingGeometryService.Orient`) — isti okvir,
  test `OkvirObrisa_OdgovaraPlacementOrientation` [I].
- **Razlika od spikeova:** sva tri mjerenja računala su IFP iz **napuhanog** obrisa — to nije
  proizvodni ugovor (odluka A).

---

## 5. Fallback po okviru (S7: više tijela)

| pitanje | činjenica |
|---|---|
| gdje u pipelineu | faza varijanti (`ResolveVariants`) — to je jedino mjesto gdje dio dobiva varijante; `PreparePairs` i skup rade samo nad varijantama |
| razlika od NFP varijante | poligon = pravokutnik okvira **orijentiranih kontura** pod kutom θ, napuhan za razmak/2. **Okvir zakrenutih kontura ≠ zakrenuti okvir** — mora se računati po kutu, ne rotirati |
| što postoji | `PlacementOrientation.Bounds` (okvir svih kontura pod kutom, egzaktni lukovi) [I, Core]; `NestingGeometryService.Inflate`/`Normalize` [I, Cam, private]; `ClipperAdapter.InflateClosed` [I, Cam] |
| otisak | danas `NestingGeometryFingerprinter.Of(outer)` hashira **jednu** vanjsku konturu, format `inostvor.nesting.geometry.v1` [I] |

**Provjera tvrdnje „okvirni i geometrijski otisak ne smiju dijeliti NFP" — potvrđena:**
keš je po `(otisak, kut, razmak, tolerancija)` × 2. Kad bi okvirna varijanta dobila otisak koji
se može poklopiti s otiskom obrisa nekog drugog dijela (npr. hash jedne od svojih vanjskih kontura),
isti ključ bi nosio dva različita poligona (pravokutnik naspram obrisa) → singleton keš bi vratio
pogrešan NFP. Otisak okvira mora zato biti iz **drugog formata** (vlastita oznaka formata) i pokriti
**sve** konture koje okvir obuhvaća.

---

## 6. Gdje se gubi „više tijela" naspram „degenerirano"

`NestingGeometryService.Build` vraća isti `null` iz **četiri** grane:

| # | grana | S7 razred |
|---|---|---|
| 1 | nema nijedne `ContourKind.Outer` konture | **nije pokriveno odlukom S7** — vidi niže |
| 2 | više od jedne `Outer` | više tijela → okvir |
| 3 | tessellirani poligon < 3 točke | degenerirano |
| 4 | napuhivanje vrati `null` ili < 3 točke | degenerirano |

**Nalaz — grana 1 nije u odluci S7.** Dio čije su sve konture `Open` (ili samo `Hole`/`Unclassified`)
ima segmente, pa **prolazi** VM ranu provjeru („nema mjerljivu geometriju" hvata samo dio bez
segmenata), a `FromContours` vraća `null`. Nije ni „više tijela" ni „degeneriran obris" u smislu
odluke. Treba ga eksplicitno svrstati prije dizajna.

**Najmanja promjena ugovora (kandidati, bez izbora):**
- povrat s razlogom umjesto golog `null` (npr. zapis ili enum uzroka uz rezultat);
- zasebna metoda klasifikacije uzroka, uz nepromijenjen `FromContours`;
- producent sam broji `Outer` konture prije poziva (Core zna `ContourKind`) — bez izmjene Cam
  ugovora, ali time Core duplicira pravilo odabira vanjske konture.

`Resolve` ima isti `null` i istu dokumentaciju — promjena mora ostati konzistentna s njim.

---

## 7. Degenerirani slučaj — točka i tok

- **Točka:** VM `ArrangeOpenSheetAsync`, korak 4 nakon `await` (poslije Cancelled i obje Stale
  provjere) — danas `NotSupportedException` s „S7" [I].
- **Nosač:** `RadRasporeda.Nerijeseno` (VM-privatno) + `NfpVariantResolution.UnresolvedPartIds` [I].
  Nakon fallbacka za više tijela, u `UnresolvedPartIds` ostaju samo degenerirani (i grana 1, ovisno o
  odluci).
- **Enum:** `SheetArrangeOperationOutcome` — `Success=0 … Cancelled=6, Stale=7`; novi član ide na
  kraj (8), s komentarom istog oblika kao `Cancelled`/`Stale`; `PublicAPI.Unshipped` Core.
- **Commit/undo:** kao `Cancelled`/`Stale` — nema `ReplaceSheet`, nema koraka povijesti, lim netaknut.
- `PredajRaspored` mapira samo ishode raspoređivača; novi ishod ne prolazi kroz njega (isti obrazac
  kao `Stale`).

---

## 8. Semantika rezultata pretrage (postojeća)

| ishod | Row danas | NFP ekvivalent (činjenica, ne dizajn) |
|---|---|---|
| `PieceDoesNotFit(id)` | `StaneSam` — okvir ne stane na praznu plohu ni pod jednim kutom, provjera **prije** slaganja (`:69-75`) | IFP prazan za sve dopuštene kutove |
| `CannotArrangeAll` | nijedan kandidat ni pod jednim kutom nakon što su pojedinačno svi stali (`:95-100`) | skup valjanih kandidata prazan za komad koji pojedinačno stane |
| `NoChange` | položaji unutar `Eps` i isti kutovi (`:117-132`) | ista usporedba izlaza |
| `Success` | puni raspored u originalnom poretku | isto |

**Prazan skup kandidata:** na praznoj plohi vrhovi IFP-a su uvijek kandidati kad IFP nije prazan;
prazan skup dakle znači ili prazan IFP (→ `PieceDoesNotFit`) ili da su svi kandidati zabranjeni
(→ `CannotArrangeAll`). Nijedan novi ishod osim zaključanog degeneriranog slučaja nije potreban.

`SheetArrangeResult` tvornice i invarijante (`Placements` samo uz `Success`, `FailedPlacementId`
samo uz `PieceDoesNotFit`) [I] vrijede i za NFP.

---

## 9. Performanse

| izmjereno | vrijednost | izvor |
|---|---|---|
| NFP par, LUBANJA-klasa | 28–56 s (≈2× rasipanje) | `ZAKLJUCAK-N4.md` |
| NFP par, sub/fi55 | ~0,1–0,8 s | isto |
| kandidati po komadu | ~453–469, linearno do N = 16 | `ZAKLJUCAK-N5-4.md` §2 |
| generiranje + validacija, jedan komad, N = 16, s filtrom | 1,69 s (sub + fi55, mreža 150 mm) | §3 |
| po relevantnom paru | ~18,9 ms, O(v²) segmenata | §4 |

**Nije izmjereno:** cijeli PRESLOŽI (procjena ~13 s za 16 komada je iz tablice, ne mjerenje),
gušći raspored, LUBANJA u pretrazi. **Produkcijski baseline ne postoji.**

**Usporedivo s mjerenjima:** faza pripreme = zbroj N4 cijena parova (v² NFP-ova); faza pretrage po
koraku = spike `N5-4-PRETRAGA-AABB.md` uz isti ulaz. Mjerni testovi su iza traita
`Kategorija=Mjerenje` i mogu dobiti produkcijski pandan istim obrascem.

Nijedna optimizacija (AabbTree nad bridovima, paralelni NFP) nije opravdana bez tog baselinea.

---

## 10. Testna površina

**Postojeći testovi koje stvarna implementacija mora zadržati zelenima:**
- `RowSheetArrangeStrategyTests` (16) — Row ugovor;
- `NestingAutoArrangeTests` (11) — sinkroni put, Row;
- `NestingArrangeLifecycleTests` (6) — async, prekid, Stale;
- `NestingNfpArrangeTests` (8) — VM NFP tok; **test S7 (`NerijesenDio_S7_…`) svjesno se mijenja**
  jer privremena iznimka nestaje;
- `PreparedNfpSetBuilderTests` (19), `NfpArrangeContractTests` (5), `PreparedNfpSetIntegrationTests`;
- `NestingGeometryServiceTests`, `NestingGeometryIdentityTests`, `NestingFromContoursTests`,
  `NfpClarificationTests`, `NestingTransformIdentityTests`, `NestingRotationIdentityTests`.

**NFP testovi koji već postoje:** članstvo/dodir/mali razmak (`NfpClarificationTests`), identitet i
keš po otisku, rotacija i okvir obrisa, potpunost i determinizam skupa.

**Minimalni novi testovi (popis područja, ne dizajn):**
- NFP smještaj: rezultat bez preklapanja i uz razmak ≥ zadanog (provjera nezavisna od pretrage);
- AABB predfiltar: isti skup kandidata s filtrom i bez (tvrdnja iz spikea, sad nad produkcijom);
- IFP: dodir ruba korisne plohe dopušten, bez razmaka/2; prazan IFP → `PieceDoesNotFit(id)`;
- fallback više tijela: dio s dvije vanjske konture slaže se po okviru; otisak okvira ≠ otisak obrisa;
- degenerirani ishod: novi član enuma, nema commita ni koraka povijesti;
- nedostajući NFP ključ: greška ugovora, ne izračun (već djelomično pokriveno u 4.2);
- determinizam: isti ulaz → isti raspored, neovisno o poretku placementa;
- cancel/stale: kroz postojeći 4.3 lifecycle, sa stvarnom NFP strategijom.

---

## 11. Sažetak nalaza koji traže odluku prije mini-plana

| # | nalaz |
|---|---|
| I1 | **Grana „nema vanjske konture" nije u odluci S7** (§6) — svrstati: okvir, degenerirano, ili postojeći rani ishod |
| I2 | Najmanja promjena ugovora za razlikovanje uzroka `null` — tri kandidata (§6) |
| I3 | Okvirna varijanta: okvir se računa **po kutu** iz kontura, otisak u **vlastitom formatu** (§5) |
| I4 | Kriterij izbora kandidata (npr. bottom-left) i poredak komada **ne postoje nigdje** — ni u spikeu, ni u produkciji; to je stvarni dizajn 4.4 |
| I5 | Produkcijski baseline performansi ne postoji; cijeli PRESLOŽI nikad nije izmjeren (§9) |
