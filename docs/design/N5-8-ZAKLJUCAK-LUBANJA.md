# N5.8 — ZAKLJUČAK: LUBANJA kroz produkcijski C1

Status: **ZATVORENO** (L1). Datum: 2026-10-01. Mjerenje: `artifacts/nfp-spike/N5-8-LUBANJA-C1.md`
(`NfpLubanjaC1Tests`, trait `Mjerenje`, jedno pokretanje). **Produkcija nije mijenjana.**

---

## 1. Pitanje

C1 (`N5-5-ODLUKA-C1.md`) je dokazan na DXFPAR i katalogu. LUBANJA (`LUBANJA_VW_200x190.dxf`) je najteži poznati,
jako konkavan obris: u N4 par LUBANJA × LUBANJA sa starom jednom Clipperovom unijom **nije završio ni nakon 122 s**, pa
je izostavljena iz baselinea 4.4e. Radi li produkcijski C1 put i na njoj? Stari referentni put se nije pokretao.

## 2. Nalazi

**Varijante:** 720 sirovih vrhova → **886 / 888** napuhanih (0° / 90°), status `Outline`.

**Parovi kroz produkcijski C1** (`NestingCollisionService`):

| par | C1 | N4 (jedna unija) |
|---|---|---|
| **LUBANJA × LUBANJA 0/0** | **1,4 s** | nije završio ni za 122 s (C1 > 86× brži) |
| LUBANJA × LUBANJA 0/90 | 1,5 s | — |
| LUBANJA × utor / utor × LUBANJA | 0,13 / 0,48 s | — |
| LUBANJA × sub / sub × LUBANJA | 0,13 / 0,17 s | — |

**Validnost prema stvarnom presjeku** (mreža 41×41 + uzorci uz rub ±0,005 / 0,02 / 0,1 mm, 6 parova):
**0 opasnih točaka od 13 908** (i 0 konzervativnih).

**Cijeli tok** — 3 × LUBANJA + 12 × utor 60×15 + 2 × sub, lim 1500 × 500, kutovi [0°, 90°]:

| faza | vrijeme |
|---|---|
| varijante | 11 ms |
| parovi — **36 NFP-ova** | **8,4 s** (233 ms/par) |
| `Arrange` | **0,7 s** |
| ukupno | 9,1 s |

Neovisna provjera na STVARNIM proizvodnim konturama (C1 NFP → položaj → stvarna geometrija): **17 / 17** postavljeno,
preklapanje **0 mm²**, najmanji razmak **4,996 mm** (zadano 5), 0 komada izvan plohe.

## 3. Opažanja (ne odluke)

- Za posao s lubanjama priprema je ~92 % vremena; četiri self-para lubanje (0/0, 0/90, 90/0, 90/90) nose ~6 od 8,4 s.
  Rotacijska deduplikacija uklonila bi samo jedan od njih (~1,4 s) — u skladu s odlukom N5.6; ne otvara se.
- Topologija NFP-a (npr. 103 rupe kod LUBANJA × utor) samo je opisana, nije razvrstana po veličini; prema C″ to su
  vjerojatno mikro-listići blok-unije. Ugovor čita samo vanjski prsten, a valjanost (0 opasnih) to potvrđuje.

## 4. Posljedice

- **Trajni guard:** LUBANJA × LUBANJA dodana je kao slučaj (c) u `NfpMinkowskiBlocksGuardTests` (0 opasnih točaka),
  svakodnevni prolaz. Stvarni trošak u test-suiteu (izmjereno): slučaj LUBANJA × LUBANJA **~2 s** (DXFPAR slučajevi
  ~0,2 s); Integration.Tests 159 testova u 10 s, unutar dosadašnjeg raspona 8–12 s. Gate **2292 / 0 / 0**.
- **Aplikacijski smoke:** nije obavezan (NO-GO); L1 je potvrda kroz produkcijski C1 tok. Moguća zasebna runtime
  potvrda: isti posao (3 + 12 + 2), ukupno vrijeme, bez preklapanja.
- C1 time vrijedi i na najtežoj poznatoj konkavnoj geometriji, ne samo na dosadašnjim uzorcima.
