# N5.10 — DIZAJN I MIGRACIJA: lijena predaja NFP-ova (revizija N5.4)

Status: **ZATVORENO — MIGRIRANO** (GO korisnika: varijanta A, zatim N5.10-M). Datum: 2026-10-02.
Podloga: `N5-10-INVENTAR-LIJENI-NFP.md`, P4b (`artifacts/nfp-spike/P4B-PAROVI-I-PARALELIZAM.md`).

## Revizija (na snazi od N5.10-M)

**N5.10 revidira N5.4 odluku o potpunoj eager pripremi NFP-a** (`N5-4-ODLUKA-PREDAJA.md`, definicija (a)).
Razlog: P4b je na stvarnom poslu (52 DXF-a) pokazao da pretraga koristi samo **24,5 %** pripremljenih parova
(2 652 od 10 816), a isti parovi izračunati na zahtjev daju **bit-identične obrise i identičan raspored**.

## Zaključana načela

1. **`ResolveVariants` ostaje eager.** Varijante i poligoni postoje prije pretrage; S7 (neriješen dio) se odlučuje
   prije pretrage, bez ijednog para.
2. **Pretraga dobiva apstrakciju dohvata, ne servis.** `Arrange` vidi samo `INfpProvider`; ne vidi
   `INestingCollisionService`, keš ni Clipper — granica iz N5.4 ostaje.
3. **Sinkrono u prvoj verziji.** Cijela operacija već radi u `Task.Run`.
4. **Token putuje `Arrange → provider → izračun`.** Prekid tijekom pretrage i tijekom izračuna para je stvaran prekid
   rada (granica: izračun para koji je počeo se dovrši — kao danas).
5. **Postojeći keš ostaje ispod providera.** `NestingCollisionService` (singleton, ključ po geometriji) je jedini
   keš; provider pamti samo već dohvaćene parove svog poziva (brojanje, bez ponovnog ulaska u servis).
6. **`PreparedNfpSet` se ne briše** dok novi put ne prođe gate; nakon toga zasebna odluka (ukloniti ili zadržati kao
   eager izvor/testni put).
7. **Jedna pretraga, ne dvije.** Pripremljeni skup i izvor na zahtjev su dva izvora istog ugovora; pretraga je ista
   metoda (`Slozi`).

Izvan opsega N5.10: Server GC, paralelizam, tolerancija luka napuhivanja, smanjenje alokacija.

## Izgrađeno (stanje nakon migracije N5.10-M)

| element | gdje | vidljivost |
|---|---|---|
| `INfpProvider` (`SpacingMm`, `Rotations`, `Variants`, `GetForbiddenTranslations(s, m, ct)`) | `Core/Abstractions/INfpProvider.cs` | **javno** |
| `SheetArrangeProgress(Done, Total)` — napredak komad k / N | `Core/Abstractions/SheetArrange.cs` | **javno** |
| `INfpSheetArrangeStrategy.Arrange(input, INfpProvider, IProgress<SheetArrangeProgress>?, ct)` — produkcijski put pretrage | `Core/Abstractions/SheetArrange.cs` | **javno** |
| `NfpSheetArrangeStrategy`: oba ulaza (izvor, pripremljeni skup) → ista `Slozi`; napredak (0, N), pa (k, N) po smještenom komadu; `CannotArrangeAll` bez (N, N); token prije svakog kuta i prije izračuna para | postojeća klasa | javno |
| `PreparedNfpSetBuilder.CreateProvider(resolution, expectedOptions)` — jedino mjesto provjere potpunosti i razmaka/tolerancije | postojeća klasa | **javno** |
| `NfpArrangeContract.EnsureValid(input, INfpProvider)` | postojeća klasa | **javno** |
| `LazyNfpProvider` (brojači `Requests`, `DistinctPairs`), `CreateLazyProvider` | `Core/Services` | `internal` |
| `PreparedNfpSet : INfpProvider` (eager izvor, zadržan; token ignorira) | postojeća klasa | eksplicitna implementacija |
| `InternalsVisibleTo Inostvor.Integration.Tests` | `Inostvor.Core.csproj` | — |

CA1716: član sučelja ne smije se zvati `Get` (ključna riječ u VB-u) — zato `GetForbiddenTranslations`, isto ime kao u
`INestingCollisionService`.

**ViewModel:** `ResolveVariants → S7 → CreateProvider → Arrange(input, izvor, napredak, token)`; `PreparePairs` se iz
VM-a više ne zove. Status: „Priprema geometrije…" (samo varijante), zatim „Raspoređivanje: komad k / N". Poruka prekida
za NFP je uvijek „Prekidam nakon trenutnog para…" (i tijekom pretrage se računaju parovi). `catch` blokovi nepromijenjeni.

## Gate i smoke

| provjera | rezultat |
|---|---|
| regularni gate | **2341 / 0 / 0** (Core 643, ViewModels 842) |
| Core (N5.10) | `IzvorNaZahtjev_*` (identičan rezultat, 64 → 12 parova, stvaran prekid, provjera razmaka, jedan izračun po paru), `Napredak_KomadPoKomad_OdNuleDoN`, `Napredak_CannotArrangeAll_BezZavrsnogIzvjestaja`, `CreateProvider_*`, `EnsureValid_NadIzvorom_*` |
| ViewModels — A (izričito) | `NfpUspjeh_JedanArrangeSIzvorom_JedanCommit` (parova unaprijed 4 → 0), `DioPoOkviru_…` (4 → 0), `PrekidTijekomIzracunaPara_…` (pretraga pozvana 0 → 1) |
| ViewModels — B / C | testne strategije dobile novi član (stari eager član baca: dokaz da VM ne ide starim putem); ostali nepromijenjeni. `PreparedNfpSetBuilderTests` nepromijenjeni — sada štite eager izvor |
| ViewModels — novi | `NapredakPretrage_KomadKodN`, `PrekidTijekomPretrage_Cancelled_BezCommita` |
| P4d (sub + fi55, K, D; 52 DXF-a) | identičan ishod, položaj, kut i okvir; 37,5 / 32,5 / 28,0 / **24,5 %** parova; 2,6× / 2,9× / 3,8× / **4,1×** |
| smoke 52 DXF-a (Ctrl+F5, lim 8000 × 3000) | **4 min 45 s** (prije ~18 min bez debuggera, ~43 min pod F5); „komad k / 52" vidljiv; svih 52 na limu |
| smoke prekid → ponovno | prekid radi; ponovno pokretanje znatno brže (keš servisa) |
| smoke katalog 800 × 800 | ~3 s, okvir **785 × 412 — isti** |

## Dodatak: hladni preslagivanje (paralelni izvor + Server GC)

GO korisnika (P4c NO-GO za paralelizam bio je vezan uz Workstation GC). Geometrija, tolerancije, Row i semantika
pretrage nepromijenjeni.

- `INfpProvider` dobiva skupni dohvat (parovi jednog koraka, poredak = poredak zahtjeva). Pretraga traži jedan skup po
  komadu i kutu. Pripremljeni skup slijedno; izvor na zahtjev (`CreateProvider`, produkcija) nedostajuće parove računa
  `Parallel.For` nad dretveno sigurnim kešom servisa, a zapisuje ih u poretku zahtjeva — raspored bit-identičan.
  `CreateLazyProvider` je zadano slijedan (postojeći testovi i P4d broje točno).
- Prekid: token prije izračuna; nakon prekida se novi parovi ne pokreću, započeti se dovrše; prekinuti skup se ne zapisuje.
- `Inostvor.App`: Server GC + Concurrent GC (cijena: veća potrošnja RAM-a).

| provjera | rezultat |
|---|---|
| gate | **2383 / 0 / 0** (Core 3× zaredom zelen) |
| P4e (Release, Server GC, 12 dretvi) | identičan ishod, položaj, kut, okvir i broj parova na sub + fi55, K, D i 52 DXF-a; 52 DXF-a 359 s → **80 s** (4,5×) |
| P4d | i dalje identičan |
| smoke 52 DXF-a, hladno (aplikacija) | **1 min 35 s** (prije 4 min 45 s) |

## Otvoreno (zasebne odluke)

- sudbina `PreparedNfpSet` (ukloniti ili zadržati kao eager izvor/testni put);
- izvan opsega N5.10: Server GC, paralelizam, tolerancija luka napuhivanja, alokacije (P4c);
- nova tema (ideja korisnika): „Rasporedi sve" jednom tipkom i „Rasporedi odabrano" — prvo inventar.
