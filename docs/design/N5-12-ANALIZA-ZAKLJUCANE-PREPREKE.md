# N5.12 — ANALIZA: slaganje oko zaključanih prepreka (bez koda)

Status: **ZATVORENO — R1 ugrađen, R2 nije potreban.** Datum: 2026-10-02. Podloga: N5.11 (M1 Row `SmjestiOkoFiksnih`, NFP fiksni u
početnom skupu postavljenih), smoke 52 DXF s 4 zaključana (39 i 32 usred lima).

## 1. Kako danas radi (iz koda, ne pretpostavka)

**Row s fiksnima** (`RowSheetArrangeStrategy.SmjestiOkoFiksnih`, samo kad `Fixed` nije prazan):

1. Kursor ide udesno po tekućem redu; na sudaru skoči na „desni rub sukobljenog + razmak" (`SljedeciX`) — prepreku
   u redu PRESKAČE, red se nastavlja iza nje.
2. Kad red nema mjesta, novi red počinje na `y = max(MaxY svih okvira koji sijeku pojas tekućeg reda) + razmak`.
3. Ako ni tada ne stane — `null` → `CannotArrangeAll`.

**NFP s fiksnima:** fiksni su od početka u skupu postavljenih; svaki kandidat ide na najnižu pa najljevlju
dopuštenu točku (Y, X) u IFP-u minus NFP-ovi. Prepreka je za NFP samo još jedan obris — nema pojma „reda".

## 2. Primjeri i očekivano ponašanje

Zajedničko: razmak S = 5 mm, margina 10 mm, kutovi [0°, 90°].

### P1 — zaključana PREČKA preko cijele visine

Lim 1000 × 600 (korisna ploha 10..990 × 10..590). Zaključan pravokutnik 100 × 580 na x = 400..500, y = 10..590
(siječe cijelu korisnu visinu). Kandidati: 10 kvadrata 150 × 150.

| | danas | očekivano |
|---|---|---|
| Row, red 1 (y = 10) | x = 10, 165 → sudar s prečkom → preskok na 505, 660, 815 → **5 komada** | isto |
| Row, red 2 | pojas reda siječe i prečku (MaxY = 590) → `y = 595` → iznad plohe → **CannotArrangeAll** | red 2 na `y = 165`, opet 5 komada → **svih 10 stane** |
| NFP | (Hipoteza, nije izmjereno) svih 10 stane, lijevo i desno od prečke | svih 10 stane |

**Nalaz:** Row danas za ovaj slučaj javlja „ne stane", iako ima mjesta za 3 reda po 5 komada. Uzrok je pravilo 2:
visoka prepreka u pojasu reda „gura" novi red iznad sebe. To nije pitanje kvalitete nego **lažni neuspjeh**.

### P2 — zaključani BLOK usred lima, viši od reda

Lim 1000 × 1000. Zaključan blok 300 × 300 na x = 350..650, y = 350..650. Kandidati: 24 kvadrata 100 × 100.

| | danas | očekivano |
|---|---|---|
| Row, redovi ispod bloka | normalni redovi (blok ne siječe pojas) | isto |
| Row, prvi red čiji pojas siječe blok | komadi lijevo od bloka, preskok, komadi desno | isto |
| Row, sljedeći red | `y = max(MaxY u pojasu) + S` = **vrh bloka + 5** → traka pokraj bloka (visine ~200 mm) ostaje **prazna** | sljedeći red na najnižoj „stepenici" (vrh reda + S) → traka pokraj bloka se puni |
| NFP | (Hipoteza) puni oko bloka | puni oko bloka |

### P3 — opažanje iz smokea (52 DXF, 39 i 32 zaključani usred lima)

NFP je ispravan (bez preklopa), ali je gornji dio lima ostao rjeđi. To **nije** greška prepreka nego posljedica
pravila „najniže pa najljevije" uz FFD: veliki komadi zauzmu donje zone oko prepreka, mali popune što ostane.
Zasebna tema (kvaliteta NFP-a), izvan ove analize.

## 3. Mogućnosti

- **R1 (prijedlog) — Row: sljedeći red na najnižoj stepenici.** Umjesto `max(MaxY) + S` uzeti **najmanji**
  `MaxY + S` među okvirima koji sijeku pojas, a koji je > y; ponoviti dok ne stane ili dok nema okvira u pojasu.
  Rješava P1 (lažni neuspjeh) i P2 (prazna traka). Mijenja SAMO put s fiksnima (`SmjestiOkoFiksnih`); bez
  zaključanih se ne zove — rezultat ostaje identičan (regresijski uvjet N5.11). Cijena: više prolaza po komadu
  (zanemarivo za Row).
- **R2 — NFP-first:** kad postoje zaključani, Row ostaje „ispravno, ne optimalno", a operater se upućuje na NFP.
  Ne rješava lažni neuspjeh u P1 — Row bi i dalje javljao „ne stane" kad stane.
- **R1 + R2:** R1 ispravlja Row da ne laže; NFP ostaje put kvalitete (kako je i danas zapisano u N5.11).

**Preporuka (Preferencija): R1**, uz P1 i P2 kao testove Row-a (očekivano gore) i iste primjere kao provjeru NFP-a
(potvrditi hipoteze iz tablica mjerenjem, ne pretpostavkom).

## 4. Odluka i rezultat

- **Odluka korisnika:** P1/P2 kao gore; **R1** (ne R1 + R2); NFP samo izmjeriti.
- **R1:** `SmjestiOkoFiksnih` — sljedeći red na `min(MaxY + S)` okvira u pojasu. Novi testovi
  `P1_PreckaPrekoCijeleVisine_SviKomadiStanu`, `P2_BlokUsredLima_TrakaPokrajBlokaSePuni`; postojeći Row testovi C
  (put bez fiksnih se ne dira). Gate **2404 / 0 / 0**.
- **NFP mjerenje** (`N512_NfpNaPrimjerimaPrepreka_Mjerenje`, `artifacts/nfp-spike/N5-12-NFP-PREPREKE.md`; testni
  razmak 4): P1 — Success, 4 lijevo + 6 desno od prečke, dvije razine (0 i 154 = 150 + razmak), udaljenost do prečke
  točno razmak; P2 — Success, 7 komada u traci pokraj bloka, 0 iznad bloka, udaljenost do bloka točno razmak.
  **NFP nema analogni problem → R2 se ne uvodi.**

## 5. (Izvorno) odluke za korisnika

1. Je li očekivano ponašanje u P1 i P2 ispravno definirano?
2. R1, R2 ili R1 + R2?
3. Gate za R1: P1/P2 testovi Row-a; svi postojeći Row testovi C (put bez fiksnih se ne dira); NFP P1/P2 kao
   mjerenje (bez promjene NFP-a); smoke s prečkom i blokom.
