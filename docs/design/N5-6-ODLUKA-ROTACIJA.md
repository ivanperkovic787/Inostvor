# N5.6 — ODLUKA: rotacijska deduplikacija NFP parova se NE uvodi

Status: **PRIHVAĆENO** (GO korisnika). Datum: 2026-09-30. Mjerenje: `artifacts/nfp-spike/N5-6-ROTACIJA-MJERENJE.md`
(`NfpRotationDedupMeasurementTests`, trait `Mjerenje`, jedno pokretanje, NFP parovi računani C1-om).

---

## 1. Odluka

Produkcijska deduplikacija parova zajedničkom rotacijom — par (A@θa, B@θb) kao rotacija para
(A@θa+90°, B@θb+90°), prepoznat po ključu (otisak nepomičnog, otisak pomičnog, Δ = θb − θa u [0°, 360°)) —
**se ne uvodi**. `PreparedNfpSet`, ključ, keš i producent ostaju nepromijenjeni.

## 2. Razlozi (izmjereno)

| skup | ukupno | priprema / pretraga | `PotentialSavedPairTime` | gornja granica dobitka |
|---|---|---|---|---|
| sub + fi55 (16 kom) | 2,8 s | 37 % / 63 % | 0,06 s | ≤ 2,2 % |
| K — katalog (40 kom) | 30,5 s | 17 % / **83 %** | 1,2 s | ≤ 3,9 % |
| D — DXFPAR (9 kom) | 46,4 s | **89 %** / 11 % | 10,4 s | ≤ 22,4 % (1,29×) |

- Uz `[0°, 90°]` redundantno je **točno 25 %** parova (3 klase od 4 kombinacije po paru dijelova) — u sva tri skupa.
- `PotentialSavedPairTime` je suma IZMJERENIH vremena redundantnih parova — **gornja granica**, ne ostvarena
  optimizacija: pretpostavlja besplatnu i valjanu rotaciju već izračunatog NFP-a.
- **K** (najvažniji praktični slučaj) troši 83 % vremena u pretrazi; deduplikacija tu ne može pomoći.
- Deduplikacija bi tražila **promjenu semantike `PreparedNfpSet`** (izvedeni, rotirani NFP-ovi umjesto izračunatih).
- **Rotirani NFP nije dokazano siguran** na potrebnoj razini (rešetka Clippera nakon napuhivanja; nije mjereno).

Cijena (arhitektonska promjena + novi dokaz valjanosti) nije opravdana dobitkom od najviše 2–22 %.

## 3. Uvjeti za ponovno otvaranje

- dopuštena **četiri kuta** `[0°, 90°, 180°, 270°]` — tada je redundantno 75 % parova (4 klase od 16 kombinacija);
- ili priprema ponovno postane dominantan trošak na praktičnim poslovima.

U oba slučaja: prvo dokaz valjanosti rotiranog NFP-a (mjerenje prema stvarnom presjeku, kao C″), pa tek onda
promjena `PreparedNfpSet`.

## 4. Što ova odluka ne pokriva

- Simetrija samog oblika (krug pod 0° i 90°) — druga os, geometrijska; mjerena u N5.5 (`N5-5-DUPLICIRANJE.md`).
- Sljedeća tema: **inventar pretrage** (`Arrange`), jer je na K dominantan trošak.
