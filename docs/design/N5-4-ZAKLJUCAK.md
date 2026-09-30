# N5.4 — ZAKLJUČAK: NFP raspoređivač otvorenog lima

Status: **ZATVORENO** funkcionalno, uz izričito ograničenje (§3). Datum: 2026-09-30.

---

## 1. Što je isporučeno

| korak | sadržaj | commit |
|---|---|---|
| §0 | NFP keš po otisku geometrije, ne po `PartId` | — (N5.4 §0) |
| 2 | `FromContours` iz razriješenih kontura, rotacija kroz `PlacementTransform` | — |
| 3 | `PreparedNfpSet` + producent (token, napredak, potpun skup) | — |
| 4.1 | producent u dvije faze (`ResolveVariants` → `PreparePairs`), bez djelomičnog skupa | `6343bf8` |
| 4.2 | `INfpSheetArrangeStrategy`, `NfpArrangeContract`, imenovana tolerancija | — |
| 4.3 | VM tok: DI, faze, generacija, dispatcher, zastarjelost kontura (2a) | `f32c438` |
| 4.4a | `FromContours` s razlogom; okvirna varijanta i zaseban otisak | `8d6d3f5` |
| 4.4b | producent koristi razlog (okvir za više tijela) | `de1c416` |
| 4.4c | `SheetArrangeOperationOutcome.InvalidGeometry` | `1e3c880` |
| 4.4d | `NfpSheetArrangeStrategy`, zajednički FFD poredak, predfiltar | `098ff23` |
| 4.4e | DI + birač u profilu posla (korak povijesti + dirty), baseline | `16e2030` |

Gate: **2279 / 0 / 0**, build bez upozorenja.

## 2. Smoke (stvarna aplikacija)

| # | provjera | rezultat |
|---|---|---|
| 1 | birač vidljiv, Row zadani i nepromijenjen | ✓ |
| 2 | NFP raspored do kraja: bez preklapanja, unutar korisne plohe | ✓ — lim 600 × 600, 36 kom, ~15 s |
| 3 | prekid tijekom pripreme: poruka, zatim „prekinuto", lim netaknut | ✓ (debugger se zaustavlja na očekivanom OCE-u — artefakt Just My Code, ne greška) |
| 4 | dio s više tijela po okviru | pokriveno testovima (nema DXF-a za smoke) |
| 5 | Undo rasporeda i izbora raspoređivača | ✓ |
| 6 | izbor prlja projekt; preživi spremanje i ponovno otvaranje | ✓ |

**Usporedba na istom limu (600 × 600, 36 kom):** Row 580 × 400 mm, NFP 589 × 369 mm — NFP
**−31 mm visine (~8 %)**, jer koristi stvarni obris (krugovi i trake u prazninama).

## 3. OGRANIČENJE — stvarni DXF dijelovi

- Produkcijski baseline (`N5-4-BASELINE.md`): `sub` + `fi55`, 16 NFP-ova, **~195 ms/par**, cijeli
  raspored 4,7 s.
- Smoke s pet stvarnih DXFPAR dijelova (10 varijanti → 100 parova): **~45 s/par**, procjena ~75 min.
- Uzrok (poznat iz N4): stvarni obrisi nakon napuhivanja imaju mnogo vrhova, a trošak para raste
  ≈ (n·m)^1,5. LUBANJA × LUBANJA bez redukcije u N4 nije završio ni nakon 122 s.
- Broj parova ovisi o broju **različitih dijelova × kutova** (v²), ne o broju komada.
- **Drugi smoke, samo kataloški oblici** (lim 800 × 800, 37 kom, ~10 različitih oblika × [0°, 90°] →
  ~20 varijanti → ~400 parova): **~2 min**, rezultat valjan (bez preklapanja, unutar plohe). Dakle i uz
  jednostavne oblike trošak raste s **v²** — nije samo pitanje broja vrhova.
- Opažanje (nije mjereno): osno simetrični oblici (krug, prsten, šesterokut) pod 0° i 90° daju istu
  geometriju, ali različit ključ — parovi se računaju dvaput.

**Posljedica:** NFP je arhitekturno ispravan, ali nad stvarnim DXF dijelovima trenutno
**praktično neupotrebljiv**. Row ostaje zadani — ta odluka sprečava da operater naleti na to slučajno.

## 4. Sljedeća tema — trošak pripreme (nužna)

Dvije neovisne osi troška, obje izmjerene u smokeu:

| os | uzrok | primjer |
|---|---|---|
| **vrhovi po paru** | stvarni DXF obrisi, napuhivanje | DXFPAR ~45 s/par |
| **broj parova (v²)** | različiti dijelovi × kutovi; definicija (a) računa sve uređene parove | 10 kataloških oblika → ~400 parova, ~2 min |

Obje se prvo MJERE (bez promjene produkcije); tek onda odluka koja os i kojim redom.

### 4.1 Os vrhova — redukcija obrisa

Iz N4 postoji mjerenje: DP ε 0,05 + tolerancija luka 0,10 → LUBANJA 886 → 323 točke, Hausdorff
0,0998 mm, par 28–56 s. Redukcija namjerno nije u produkcijskom lancu.

Prvi korak (inventar/mjerenje, bez koda u produkciji):

1. broj vrhova i vrijeme para za stvarne DXFPAR dijelove — prije i poslije redukcije;
2. odstupanje od proizvodne geometrije (Hausdorff) i kako ono ulazi u razmak (redukcija smije
   samo **povećati** obris, nikad zadirati u razmak);
3. tek onda odluka o politici i mjestu redukcije u lancu (ključ otiska mora nositi politiku).

### 4.2 Os broja parova — kandidati za mjerenje (ne odluke)

- simetrija: ista geometrija pod različitim kutom → isti NFP (ključ bi to morao prepoznati po
  geometriji, ne po kutu);
- raspodjela vremena po parovima: koji parovi dominiraju (krug × krug? veliki × veliki?);
- definicija (b) (samo parovi koje strategija stvarno traži) ostaje dopuštena kao optimizacija
  konkretne strategije (`N5-4-ODLUKA-PREDAJA.md`) — ali tek uz mjerenje.

## 5. Poznata ograničenja koja ostaju izvan N5.4

- dio unutar rupe drugog dijela (NFP je popunjen vanjski prsten);
- zrcaljenje; kvantizacija necijelih kutova;
- kriterij (Y, X) puni lim odozdo — gustoća ovisi o tom kriteriju; drugi kriterij tek uz mjerenje;
- pretraga nema token (prekid tijekom pretrage samo odbacuje rezultat);
- N5.3: ručno postavljanje (`NextFreePosition`) gleda samo zadnji komad i koristi fiksni razmak.
