# N5.13 — ANALIZA R1b: Row s preprekama ponovno koristi niže zone (bez koda)

Status: **ZATVORENO — R1b ugrađen** (puna definicija, promjena C prihvaćena). Datum: 2026-10-03. Podloga: N5.12 (R1), smoke 800 × 3000 s okomitom zaključanom
prečkom (Row: nakon jednog preširokog komada svi manji završe iznad prečke, desna strana uz dno ostaje prazna).

**Cilj je uzak:** Row s fiksnim preprekama treba ponovno iskoristiti dostupne niže zone koje njegov kursor više ne
doseže. NIJE cilj da Row bude optimalan — put kvalitete ostaje NFP.

## 1. Uzrok (iz koda)

`RowSheetArrangeStrategy` drži JEDAN kursor `(cursorX, redY)` kroz sve kandidate: svaki sljedeći komad kreće od mjesta
gdje je stao prethodni, a `redY` samo raste. Kad jedan komad mora iznad prepreke (širi je od slobodnih zona uz nju),
kursor ode gore i ne vraća se — sve niže zone ostaju nedostupne svim kasnijim komadima.

## 2. Prijedlog R1b — točna definicija

Samo kad `Fixed` nije prazan (put `SmjestiOkoFiksnih`); put bez fiksnih (`Smjesti`) se ne dira.

Za SVAKI kandidat, istim FFD redoslijedom kao danas:

1. **Razine** = { `usable.MinY` } ∪ { `o.MaxY + S` : o ∈ postavljeni (fiksni + već smješteni kandidati) },
   bez duplikata (Eps), samo one za koje `y + minVisina ≤ usable.MaxY`, **uzlazno**.
2. Za svaku razinu, odozdo: isto skeniranje udesno kao danas — kreni od `usable.MinX`, probaj sve dopuštene rotacije
   (`Proba`), na sukobu skoči na `SljedeciX` (desni rub sukobljenog + S). Prvo mjesto koje stane = smještaj.
3. Ako nijedna razina nema mjesta → `null` → `CannotArrangeAll` (sve ili ništa, kao danas).

„Najniže moguće Y" znači: najniža razina iz popisa 1 na kojoj skeniranje 2 nađe mjesto. Razina je **iscrpljena**
kad skeniranje dođe do desnog ruba plohe bez smještaja (`SljedeciX` nema sukoba ili je x izvan plohe).

Kursor se više ne prenosi između kandidata (u putu s fiksnima). Smješteni komad se nikad ne pomiče.

## 3. Zahtjevi korisnika (1–7) — kako ih R1b zadovoljava

| # | zahtjev | odgovor |
|---|---|---|
| 1 | P1/P2 isti | P1 (jednaki kvadrati uz prečku) i P2 (blok): odozdo-slijeva za jednake komade daje isti redoslijed mjesta kao kursor → **iste pozicije** (ručno provjereno; bit će test). Isto vrijedi za postojeće `Fiksni_*` testove (`PreskaceUdesno` → 115, `NoviRedIznadPresijecajucih` → 55). |
| 2 | mali komadi pune donju desnu zonu | primjer A |
| 3 | nema eksplozije pokušaja | razina ≤ m + 1 (m = broj postavljenih); na razini svaki skok prelazi desni rub barem jednog okvira u pojasu → ≤ k skokova (k = okviri u pojasu). Po kandidatu O(m · k), ukupno O(n · m · k) — konačno i bez petlje. Za Row zanemarivo, ali **mjeriti** (prijedlog: 400 kvadrata + 1 fiksni, vrijeme zapisati). |
| 4 | Row bez `Fixed` nepromijenjen | `Smjesti` se ne dira; postojeći Row testovi C. |
| 5 | redoslijed kandidata isti | FFD isti; mijenja se samo odabir pozicije; rezultat u ulaznom poretku kao danas. |
| 6 | nema ping-ponga | svaki kandidat jednom prolazi razine uzlazno i staje na prvom mjestu; smješteni se ne pomiču; nema iteracije među kandidatima. Ulazak u „popunjenu zonu" je samo neuspjela proba (sudar), ne vraćanje. |
| 7 | definicija stepenica i iscrpljenosti | §2. |

## 4. Primjeri (razmak S = 5, kutovi [0°], korisna ploha od (0, 0))

### A — jedna visoka prečka, jedan preširok komad

Ploha 980 × 580. Fiksna prečka 100 × 400 na x = 390, y = 0. Kandidati: W 600 × 150 (FFD prvi), zatim 8 × 100 × 100.

| | W | mali komadi |
|---|---|---|
| R1 (danas) | uz prečku ne stane ni lijevo (0..385) ni desno (495..980) → razina 405 → (0, 405) | kursor nastavlja iza W na y = 405 → **svih 8 iznad prečke**, zona uz prečku prazna |
| R1b | isto (0, 405) | razina 0: lijevo 0, 105, 210 (3), desno 495, 600, 705, 810 (4) → 7; razina 105: lijevo 0 → **svih 8 uz prečku** (MaxY ≤ 400) |

Očekivano (test): svih 8 malih ima `MaxY ≤ 400`; W na (0, 405).

### B — dvije prepreke različitih visina

Ploha 1000 × 600. Fiksni O1 100 × 200 na x = 300; O2 100 × 450 na x = 600 (oba od y = 0). Kandidati: W 700 × 100
(FFD prvi), zatim 12 × 90 × 90.

| | W | mali komadi | ishod |
|---|---|---|---|
| R1 (danas) | razina 0 i 205 ne stane → 455 → (0, 455) | kursor na (705, 455): 3 komada; sljedeći red = min(vrhova u pojasu) + S = 550 → 550 + 90 > 600 | **CannotArrangeAll — lažni neuspjeh** (ispod ima mjesta za svih 12) |
| R1b | isto (0, 455) | razina 0: lijevo 0, 95, 190 (3), između O1 i O2 405, 500 (2), desno 705, 800, 905 (3) → 8; razina 95: još 4 | **Success**, prostor između prepreka iskorišten |

Očekivano (test): Success; barem 2 mala komada između O1 i O2 (`MinX ≥ 405`, `MaxX ≤ 595`).

### C — prepreka nevažna za dio rasporeda (promjena Row ponašanja s fiksnima)

Ploha 500 × 500. Fiksni 50 × 50 u kutu (450, 450). Kandidati (FFD): A 300 × 100, B 300 × 100, C 150 × 100, D 150 × 100.

| | A | B | C | D | najviši MaxY |
|---|---|---|---|---|---|
| R1 (danas) | (0, 0) | (0, 105) | (305, 105) | (0, 210) | 310 |
| R1b | (0, 0) | (0, 105) | **(305, 0)** | **(305, 105)** | **205** |

**Ovo je stvarna promjena ponašanja:** čim postoji ijedan fiksni komad, Row s R1b slaže „odozdo-slijeva po razinama"
i kasniji manji komad ulazi u prazninu na kraju ranijeg reda — iako prepreka s tim nema veze. Rezultat je ispravan i
niži (205 < 310), ali **pozicije se razlikuju od R1**. Bez fiksnih (zahtjev 4) ništa se ne mijenja.

## 5. Mogućnosti

- **R1b kako je definiran** — jednostavno i dosljedno pravilo za Row s fiksnima; mijenja pozicije i u slučajevima
  poput C (uvijek ispravno, obično niže).
- **R1b ograničen** (prvo kursor, razine odozdo tek kad kursor ne nađe mjesto u tekućem redu) — manje odstupa od R1,
  ali i dalje mijenja C (D ide na (305, 0)), a pravilo postaje teže za objasniti i testirati.
- **Ne raditi R1b** — Row s preprekama ostaje „ispravno, ne optimalno"; primjer B ostaje **lažni neuspjeh** Row-a,
  operater koristi NFP.

**Nalaz B mijenja sliku:** R1b nije samo kvaliteta — kursor Row-a i uz R1 može javiti „ne stane" kad mjesta ima.

## 6. Odluka i rezultat

- **Odluka korisnika:** A, B, C ispravni; **puni R1b** (ne ograničeni, ne „prepusti NFP-u"); promjena C prihvaćena
  kao namjerna semantička promjena Row-a s fiksnima (invarijanta: valjano i determinističko, ne „isto kao prije").
- **Kod:** `SmjestiOdDna` zamjenjuje `SmjestiOkoFiksnih` (uključujući R1); `Smjesti` (bez fiksnih) nepromijenjen.
- **Testovi:** `R1b_A_*`, `R1b_B_*` (funkcionalni dokaz — nema lažnog „ne stane"), `R1b_C_*` (MaxY 205),
  `R1b_RedoslijedIIdentitetiNepromijenjeni`; P1/P2 i `Fiksni_*` C. Gate **2408 / 0 / 0**.
- **Mjerenje (informativno, Release):** 400 × 100 × 100 + prečka — **561 ms** (R1b); isto bez fiksnih — 1,8 ms
  (kursor, nepromijenjen). R1b je ~300× skuplji od kursora, ali ispod sekunde za 400 komada; bez praga, bez
  optimizacije dok se ne pokaže kao usko grlo.
- **Smoke:** 800 × 3500, okomita zaključana prečka, Row — mali komadi pune obje strane prečke od dna; iznad prečke
  samo preširok komad 39.

## 7. (Izvorno) odluke za korisnika

1. Jesu li A, B i C dobro postavljeni i očekivanja ispravna?
2. R1b, ograničeni R1b ili ništa (NFP)?
3. Prihvaća li se promjena C (pozicije Row-a s fiksnima mogu se razlikovati od R1 i kad prepreka nije relevantna)?
4. Gate za R1b (ako GO): A, B, C kao testovi; P1/P2 i `Fiksni_*` nepromijenjeni (C); Row bez fiksnih C; mjerenje
   vremena 400 kvadrata + 1 fiksni (bez praga u gateu — brojka se zapisuje).
