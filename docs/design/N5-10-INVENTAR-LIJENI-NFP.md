# N5.10 — INVENTAR: lijeni NFP (bez koda, bez odluke)

Status: **INVENTAR**. Datum: 2026-10-02. Podloga: P4 / P4b / P4c (`artifacts/nfp-spike/P4-*.md`, `P4B-*.md`,
`P4C*.md`).

Nalaz koji motivira inventar (P4b, Release, bez debuggera): na poslu od 52 DXF-a priprema računa svih
**10 816** parova (17,8 min), a `Arrange` zatraži točno **2 652 (24,5 %)**; isti parovi računani samo na
zahtjev daju bit-identične obrise i identičan raspored.

Inventar ne odlučuje o: nazivu lijenog API-ja, sudbini `PreparedNfpSet`, proširenju keša, sinkronom ili
asinkronom računanju. Server GC i tolerancija luka napuhivanja **nisu** dio ovog zahvata.

---

## 1. `PreparedNfpSet`

**Gdje i kako se gradi.** Isključivo `PreparedNfpSetBuilder` (Core), u dvije faze:

1. `ResolveVariants(input, ct)` — za svaki dio i kut `INestingGeometryService.FromContours` → `NfpVariantResolution`
   (varijante, poligoni, neriješeni dijelovi). Jeftino (P4: 0,1 s za 104 varijante).
2. `PreparePairs(resolution, progress, ct)` — dvostruka petlja `foreach stationary in variants / foreach moving in
   variants` → `INestingCollisionService.GetForbiddenTranslations(...)` za **svih v² uređenih parova**, uključujući
   dio sa samim sobom. Token se provjerava između parova, napredak se javlja po paru.

Konstruktor `PreparedNfpSet` je `internal`; nema drugog mjesta koje ga stvara.

**Što znači „potpun".** Definicija (a) iz `N5-4-ODLUKA-PREDAJA.md`: *svi uređeni parovi varijanti*. Doc komentar:
„Nikad djelomičan", „`NfpCount` = Variants.Count²", „nastaje samo nad POTPUNIM razrješenjem".

**Tko ga čita i pod kojim pretpostavkama.**

| čitač | što čita | pretpostavka |
|---|---|---|
| `NfpArrangeContract.EnsureValid` (ulaz u `Arrange`) | `SpacingMm`, `Rotations`, `Variants` | razmak i kutovi se slažu; svaki placement ima varijantu pod svakim kutom. **Parove ne provjerava.** |
| `NfpSheetArrangeStrategy.Arrange` | samo `Get(stationary, moving)` (jedno mjesto, §5) | svaki zatraženi par postoji; promašaj = `InvalidOperationException` |
| `NestingViewModel.PripremiIRasporedi` | `EnsureCompatible(options)` | razmak i tolerancija skupa = očekivani |
| sonde/testovi | `Get`, `NfpCount`, `Variants` | potpunost (v²) |

**Može li se semantički zamijeniti djelomičnim/lijenim skupom bez promjene rezultata?** Po izmjerenom: **da, za
rezultat.** `Arrange` čita isključivo `Get`, a P4b pokazuje da isti obris dobiven na zahtjev daje identičan raspored
(gate). Ne vrijedi bez promjene **ugovora**: „potpun", „nikad djelomičan", „Get nikad ne računa" i `NfpCount = v²`
su izričite tvrdnje u kodu i testovima (§2).

## 2. S3 invarijanta

Riječ je o dva povezana pravila iz N5.4:

- **S3:** NFP raspoređivač se nikad ne izvršava bez pripremljenog skupa;
- **predaja (a):** pretraga ČITA gotov skup — „nema skrivenog CPU rada", „token ostaje na pravom mjestu",
  pretraga ne zna za Clipper, keš, otkazivanje ni napredak (`N5-4-ODLUKA-PREDAJA.md`, „Zašto" 1–3).

**Gdje je provedeno:**

| mjesto | provedba |
|---|---|
| `INfpSheetArrangeStrategy` (doc) | naslijeđeni `Arrange(input)` je nedopušten; jedini put je `Arrange(input, prepared)` |
| `NfpSheetArrangeStrategy.Arrange(input)` | baca `InvalidOperationException` |
| `NestingViewModel.ArrangeOpenSheet()` (sinkroni) | baca za `INfpSheetArrangeStrategy` |
| `NestingViewModel.ArrangeOpenSheetAsync` | baca ako je NFP strategija razriješena, a producent nije registriran |
| `PreparedNfpSet` | ne drži `INestingCollisionService` — dohvat **strukturno** ne može računati |
| `PreparedNfpSet.Get` | promašaj = greška ugovora |

**Guardovi/testovi:**

- Core: `NfpSheetArrangeStrategyTests.NaslijedenaArrange_Baca`; `PreparedNfpSetBuilderTests`:
  `Potpunost_SviUredeniParoviUkljucujuciDioSamSaSobom`, `Promasaj_JeInvalidOperationException`,
  **`Dohvat_NePozivaKolizijskiServis`**, `Skup_JeNepromjenjiv`, `PreparePairs_NepotpunoRazrjesenje_BezNapretkaIBezIzracuna`,
  `Prekid_NakonNParova_TocnoNIzracunaIBezSkupa`, `Prekid_PrijePocetka_NulaIzracuna`, `Napredak_OdNuleDoUkupnogKorakomJedan`;
  `NfpArrangeContractTests` (razmak, kut, varijanta).
- ViewModels: `NestingNfpArrangeTests.SinkroniPut_NfpStrategija_Baca`, `NfpStrategijaBezProducenta_Baca`,
  `NfpUspjeh_JedanArrangeSaSkupom_JedanCommit`, `PrekidTijekomParova_Cancelled_TekuciParSeDovrsi`,
  `ZakasnjeliNapredak_NePrepisujeTerminalniStatus`.

**Što bi lijena varijanta morala promijeniti (bez odluke kako):**

1. Pravilo „Get nikad ne računa" — lijeni dohvat po definiciji računa promašeni par. To je **izravna revizija
   odluke predaje (a)**, ne samo implementacije. Test `Dohvat_NePozivaKolizijskiServis` i `Potpunost_…` bi se
   mijenjali (izričito, kategorija A).
2. Ako izračun ulazi u tok `Arrange`, pretraga postaje mjesto dugog rada → treba joj token (danas ga
   `ISheetArrangeStrategy` nema; prekid tijekom pretrage samo odbacuje rezultat).
3. S3 u užem smislu („nikad bez pripreme") može ostati: priprema varijanti (`ResolveVariants`, S7) ostaje prije
   pretrage; mijenja se samo trenutak izračuna PAROVA.

**Opažanje (nije prijedlog):** postoji i međurješenje koje NE dira predaju (a). Skup potencijalno potrebnih parova
poznat je prije pretrage iz FFD poretka: za dio i ispred dijela j u FFD-u, svi kutovi × svi kutovi. Za 52 dijela
s [0°, 90°] to je 4 · 52 · 51 / 2 = **5 304 (49 %)** — eager, potpun „za ovaj poziv", ali 2× manje od v².
Mana: orkestracija bi morala znati FFD poredak (`NestingPlacementOrder` je `internal` u Core), što veže pripremu
uz unutarnju logiku strategije. Točnih 2 652 traži znanje o izabranom kutu, dakle prepletanje s pretragom.

## 3. Napredak i prekid

| što | gdje |
|---|---|
| izvor posla | `PreparePairs` — `progress.Report(new NfpPreparationProgress(done, total))` po paru; `total = v²` poznat unaprijed |
| prijenos na UI | `NestingViewModel.NapredakPripreme` → `_dispatcher.Enqueue(PrikaziNapredak)` → `ArrangeStatus = "Priprema geometrije: x / y parova"`; zaštita generacijom i fazom (`PripremaNfp` → `Trazenje` u `UdjiUTrazenje`) |
| vlasnik tokena | naredba `AutoArrangeAsync` (`[RelayCommand(IncludeCancelCommand = true)]`, CommunityToolkit) → `ArrangeOpenSheetAsync(ct)` → `Task.Run(..., ct)` → `ResolveVariants(ct)`, `PreparePairs(ct)` |
| tko token NE vidi | `Arrange` (nema parametar), `INestingCollisionService`, Clipper |
| prekid tijekom pripreme | tekući par se dovrši, zatim `OperationCanceledException` → `Cancelled`, poruka „Raspoređivanje je prekinuto. Lim nije promijenjen.", skup ne nastaje. **Izračunati parovi ostaju u singleton kešu** (sljedeće pokretanje u istoj sesiji ih ne računa ponovno) |
| prekid tijekom pretrage | pretraga se ne prekida; rezultat se odbacuje u terminalnom koraku |

**Treba li mijenjati UI ili samo izvor posla:**

- Faze danas: *Priprema geometrije: x / y parova* → *traženje*. Uz lijeni izračun faze se **prepliću** (par se
  računa kad ga traži komad k), pa poruka „x / 10 816 parova" više ne opisuje posao.
- Ukupan broj traženih parova poznat je unaprijed samo kao gornja granica (|kutova| · N(N−1)/2 za različite dijelove,
  manje uz ponovljene dijelove i rani prekid `CannotArrangeAll`). Prirodna mjera napretka postaje *komad k / N*.
- Dakle: mijenja se **izvor** napretka i vjerojatno **tekst/mjera** napretka; mehanizam (dispatcher, generacija,
  zaštita faze, prekid naredbom) može ostati. Odluka nakon inventara.

## 4. `NestingCollisionService` i keš

| svojstvo | stanje |
|---|---|
| ključ | `(NestingGeometryKey Stationary, NestingGeometryKey Moving)`; `NestingGeometryKey` = otisak vanjske konture (nerotirane) + kut + razmak + tolerancija tesselacije. **Bez `PartId`** (N5.4 §0) |
| lifetime | DI `AddSingleton` (`Inostvor.Cam.ServiceCollectionExtensions`) → živi koliko aplikacija; **bez izbacivanja**, raste s brojem različitih geometrija |
| thread-safety | `ConcurrentDictionary`; pojedinačni `TryGetValue` i upis su sigurni |
| poznata utrka | `TryGetValue` → `Compute` → `_cache[key] = …` nije atomarno: dva paralelna promašaja istog ključa oba računaju (rezultat isti, rad dvostruk). `CacheHits` / `CacheMisses` nisu atomarni. Doc: „sinkronizacija se uvodi tek ako paralelni predračun postane odluka" |
| tko radi get-or-compute | samo `GetForbiddenTranslations`, a zove ga samo `PreparePairs` |
| uloga prema N5.4 | „keš ostaje **samo mehanizam predračuna**, ne dio ugovora prema pretrazi" |

**Može li lijeni NFP koristiti postojeći keš?** Tehnički da: get-or-compute je već ondje i ključ je ispravan (po
geometriji, ne po dijelu). Nije pogrešno miješanje odgovornosti AKO lijeni sloj ostane *iznad* servisa (servis
i dalje samo računa i pamti). Postalo bi miješanje kad bi pretraga izravno vidjela servis/keš — upravo ono što je
predaja (a) uklonila („implicitna predaja kroz keš singletona"). Utrka je irelevantna dok je izračun slijedan;
postaje relevantna tek uz paralelizam (zasebna odluka).

## 5. `Arrange`

**Točno mjesto dohvata.** `NfpSheetArrangeStrategy.Arrange(input, prepared)`, petlja FFD:

```
foreach placement in NestingPlacementOrder.Ffd(input)
  foreach kut in input.AllowedRotationsDegrees
    if Ifp(...) is null → continue            // komad ne stane pod tim kutom → bez dohvata
    nfpovi = postavljeni.Select(q => Pomaknut(prepared.Get(q.Kljuc, (placement.PartId, kut)), q.Polozaj))
```

To je **jedini** `Get` u strategiji (redak ~165). Ulazna provjera `EnsureValid` parove ne dira.

**Koje parove može zatražiti.** `(nepomični = već postavljena varijanta pod IZABRANIM kutom, pomični = trenutni dio
pod svakim dopuštenim kutom s nepraznim IFP-om)`. Posljedice:

- par dijela sa samim sobom samo ako je količina ≥ 2;
- nikad par (kasniji u FFD-u kao nepomični, raniji kao pomični);
- nepomični samo pod jednim kutom po komadu;
- `CannotArrangeAll` prekida petlju → manje parova;
- izmjereno (P4b): 2 652 = |kutova| · N(N−1)/2 za 52 različita dijela, 0 parova sa samim sobom.

**Može li lijeni provider dati isti rezultat za svaki zatraženi par?** Da, ako računa istim putem: isti
`NestingPolygon` iz `ResolveVariants` (isti `Outline`, isti ključ) → isti `GetForbiddenTranslations` → isti
`NfpRegion`. P4b: 2 652 + 10 816 ponovno izračunatih obrisa, **0 razlika** (bit-identično), raspored identičan.

**Gdje se pretpostavlja da je svaki par već prisutan:**

- `PreparedNfpSet.Get` — promašaj baca;
- `PreparedNfpSet` doc i `NfpCount` („točno Variants.Count²");
- `PreparedNfpSetBuilderTests.Potpunost_…`, `Dohvat_NePozivaKolizijskiServis`;
- `NestingViewModel` faze: sav posao prije `UdjiUTrazenje`; poruka napretka u parovima od v²;
- `N5-4-ODLUKA-PREDAJA.md` (arhitekturna odluka, „Definicija skupa — što je potpun").

`Arrange` sam ne pretpostavlja potpunost — pretpostavlja samo da `Get` vrati obris.

---

## 6. Shema

**Danas**

```
naredba AutoArrangeAsync ──(token: RelayCommand)──► ArrangeOpenSheetAsync
   │  Task.Run (pozadinska dretva)
   ▼
ResolveVariants ──────────► NfpVariantResolution
   │  compute: INestingGeometryService.FromContours      cancellation: token (prije/poslije)
   ▼
PreparePairs (svih v²) ───► PreparedNfpSet (potpun, nepromjenjiv)
   │  compute: NestingCollisionService.GetForbiddenTranslations (Clipper, slijedno)
   │  cache:   NestingCollisionService (singleton, po NestingGeometryKey)
   │  cancellation: token između parova (PreparedNfpSetBuilder)
   │  progress: PreparedNfpSetBuilder → IProgress → dispatcher → ArrangeStatus „x / v² parova"
   ▼
EnsureCompatible (VM) ──► Arrange(input, prepared) ──► SheetArrangeResult
                             compute: nema (samo Get)
                             cache:   nema
                             cancellation: nema (rezultat se odbacuje nakon)
                             progress: nema (faza „traženje")
```

**Kandidat** (oblik toka, ne API)

```
naredba ──(token)──► Task.Run
   ▼
ResolveVariants ──────────► varijante + poligoni (S7 ostaje ovdje)
   │  compute: FromContours        cancellation: token
   ▼
Arrange ──(traži par)──► NFP provider ──(promašaj)──► compute missing pair ──► NfpRegion ──► Arrange
   │                        cache:  ? (postojeći singleton iza providera, ili lokalni za poziv)
   │                        compute: isti GetForbiddenTranslations
   │                        cancellation: ? (provider / Arrange — danas nitko u pretrazi)
   │                        progress: ? (po komadu k / N, ili po izračunatom paru)
   ▼
SheetArrangeResult (isti kao danas — P4b)
```

Otvorena pitanja označena s „?" su upravo odluke nakon inventara: vlasnik tokena unutar pretrage, mjera napretka,
koji keš, sinkrono ili asinkrono, sudbina `PreparedNfpSet` i revizija predaje (a).
