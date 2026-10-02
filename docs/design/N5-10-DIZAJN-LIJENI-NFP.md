# N5.10 — DIZAJN: lijena predaja NFP-ova (revizija N5.4 u tijeku)

Status: **DIZAJN + TESTNI PUT** (GO korisnika: varijanta A). Produkcijski put (VM) nije migriran. Datum: 2026-10-02.
Podloga: `N5-10-INVENTAR-LIJENI-NFP.md`, P4b (`artifacts/nfp-spike/P4B-PAROVI-I-PARALELIZAM.md`).

## Revizija (stupa na snagu tek nakon gatea i migracije)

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

## Testni put (izgrađeno)

| element | gdje | vidljivost |
|---|---|---|
| `INfpProvider` (`SpacingMm`, `Rotations`, `Variants`, `Get(s, m, ct)`) | `Core/Abstractions/INfpProvider.cs` | `internal` |
| `PreparedNfpSet : INfpProvider` (token ignorira — ništa ne računa) | postojeća klasa | eksplicitna implementacija |
| `LazyNfpProvider` (samo nad potpunim razrješenjem; token prije izračuna para; brojači `Requests`, `DistinctPairs`; `EnsureCompatible`) | `Core/Services/LazyNfpProvider.cs` | `internal` |
| `PreparedNfpSetBuilder.CreateLazyProvider(resolution)` | postojeća klasa | `internal` |
| `NfpArrangeContract.EnsureValid(input, INfpProvider)` — javna metoda za `PreparedNfpSet` delegira na nju | postojeća klasa | `internal` |
| `NfpSheetArrangeStrategy.Arrange(input, INfpProvider, ct)`; javni `Arrange(input, prepared)` → ista `Slozi(…, CancellationToken.None)` | postojeća klasa | `internal` |
| `InternalsVisibleTo Inostvor.Integration.Tests` | `Inostvor.Core.csproj` | — |

Javni API (`PublicAPI.*.txt`) se ne mijenja.

## Gate (prije migracije)

- Core: `IzvorNaZahtjev_IstiRezultatKaoPripremljeniSkup` (predfiltar ON/OFF; ishod, položaj, kut, okvir; kontakt na
  razmaku), `IzvorNaZahtjev_RacunaSamoZatrazeneParove` (64 → 12, servis točno 12 puta),
  `IzvorNaZahtjev_PrekidTijekomPretrage_BacaINeRacunaDalje`, `IzvorNaZahtjev_PogresanRazmak_BacaBezIzracuna`,
  `IzvorNaZahtjev_PonovljeniZahtjev_JedanIzracunIstiObris`.
- Integracija (mjerenje): `P4d_NaZahtjevProtivPripremljenog` (sub + fi55, K, D), `P4d_VelikiPosao` (52 DXF-a).

## Otvoreno (nakon gatea)

- migracija `NestingViewModel.PripremiIRasporedi` na izvor na zahtjev;
- mjera napretka (komadi / zahtjevi / faze) — nakon mjerenja ponašanja broja zahtjeva;
- revizija testova koji štite potpunost (`Potpunost_…`, `Dohvat_NePozivaKolizijskiServis`) — revidirati, ne brisati;
- sudbina `PreparedNfpSet`;
- dopuna `N5-4-ODLUKA-PREDAJA.md` uputom na ovu reviziju.
