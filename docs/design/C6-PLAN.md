# C6-PLAN — plan Common v6, verzije v1–v6 (doslovni zapis, nacrt r3, 2026-10-18)

> **Status:** nacrt r3 za pregled vlasnika, nije commitan. r3 mijenja samo §0–§1.3, prema pregledu vlasnika od 2026-10-17/18. Povijesni tekst v1–v6 u §2 je nepromijenjen. Ovaj dokument **samo zapisuje** već predane verzije plana i već donesene odluke vlasnika, kako bi neovisni pregledavatelj imao stabilan izvor. **Ne mijenja specifikaciju.**
> Common v6: **NO-GO za implementaciju**; R3-D19 c i javna distribucija na čekanju.

## 0. Kako čitati

- **Povijesni tekst.** Verzije v1–v6 u §2 su doslovan tekst kako je predan vlasniku u razgovoru (2026-10-17). Jedine izmjene su dvije: naslovi su spušteni za dvije razine (`#` → `###`) da stanu u ovaj dokument, a uklonjeni su razmaci na kraju redaka. Povijesni tekst se **nikad ne prepravlja**; korekcije se bilježe samo u §1.
- **Prvenstvo (r3).** Kasnija verzija plana dopunjuje ili zamjenjuje dijelove ranijih. Prihvaćeni kasniji dokaz (`docs/design/C6-PROOF.md`) može utvrditi da je **određena** ranija tvrdnja netočna. To ne vrijedi kao opće pravilo da dokaz automatski nadjačava plan. Svaka takva tvrdnja izričito je navedena u §1.3, sa svojim trenutačnim statusom i referencom. Ako tvrdnja u §1.3 nije navedena kao korigirana, to još ne znači da je dokazana; status dokaza je u C6-PROOF.
- **Oznake statusa povijesnih tvrdnji u §1.3 (r3):**
  - **NETOČNO** — tvrdnja je pogrešna (npr. pogrešna konstanta ili broj);
  - **NEDOKAZANO** — tvrdnja može biti točna, ali navedeni tekst je ne dokazuje;
  - **NADJAČANO** — kasnija verzija ili dokaz zamjenjuje postupak ili obrazloženje; raniji tekst ne mora biti pogrešan (npr. konzervativna granica);
  - **NIJE IMPLEMENTIRANO / NIJE PROVJERENO** — plan opisuje test, meta-test ili postupak koji u prototipu ne postoji, pa se ne smije čitati kao izvršena provjera.
- **Tri razine ne smiju se miješati:** (1) matematički dokaz u C6-PROOF; (2) pravilo zapisano u planu; (3) provjera koja stvarno postoji u prototipu (`artifacts/c6/certifier_prototype.py`). Ispravan dokaz ne znači da je implementacija ili meta-test provjeren. Nadjačana rečenica ne znači da je svaka njezina tvrdnja bila pogrešna.
- **Oznake kriterija.** Povijesne verzije koriste E1–E4, E1′–E4′ i P1–P4 (v5, v6). One se ne prepravljaju. U C6-PROOF r7 kriteriji nose oznake **KE1′–KE4′** i **KP1–KP4** (C6-PROOF §1), a P1–P3 tamo označavaju samo pretpostavke iz §2 dokaza.
- **Ostali izvori:**
  - dokazi i njihovi statusi: `docs/design/C6-PROOF.md` (r7);
  - ugovor certifikatora: `docs/design/R3-DWG-PLAN.md` §16.18 (commit `c93cce4`);
  - dokazni paket: `artifacts/c6/MANIFEST.txt`;
  - obvezni skup: `tests/TestData/CommonV6/` (commit `76aad36`).

## 1. Registar

### 1.1 Pravila registra (prema pregledu vlasnika, 2026-10-17)

1. Svaka odluka ima zaseban status:
   - **PRIHVAĆENO**;
   - **UVJETNO PRIHVAĆENO**;
   - **OTVORENO**;
   - **NO-GO**.
2. Uz uvjetnu odluku piše konkretan uvjet zatvaranja. Dok uvjet nije ispunjen, odluka nije zatvorena.
3. GO za matematički dokaz ne podrazumijeva GO za implementaciju.
4. GO za dokument ne podrazumijeva GO za izmjenu koda, testova, skupa, manifesta ili ugovora §16.18.
5. Ispravljeni cos β′ = 2059/2941 (v6) ostaje zabilježen kao povijesna korekcija. Formula iz v5 se ne vraća.

Stupac „Izvorni tekst" prenosi formulaciju vlasnika iz razgovora od 2026-10-17/18. Ondje gdje piše „doslovno", jedine izmjene su LaTeX zapis pretvoren u Unicode simbole (npr. \(10^6\) → 10⁶) i izostavljene oznake koda oko riječi. Ondje gdje piše **„Sažetak (nije citat)"**, izvorni tekst nije dostupan ili nije prenesen; tada se navode samo provjerljivi podaci (hash, commit). Ako se status i izvorni tekst razilaze, mjerodavan je izvorni tekst. „Načelno prihvaćam" i „prihvaćam uz uvjet" upisani su kao UVJETNO PRIHVAĆENO.

### 1.2 Odluke vlasnika

| Oznaka | Izvorni tekst | Status | Uvjet zatvaranja / stanje uvjeta |
|---|---|---|---|
| Common v6 | Doslovno: „Common v6 ostaje NO-GO za implementaciju." | **NO-GO** (implementacija) | Zasebna odluka vlasnika nakon zatvaranja dokaznih pitanja. |
| C6-a | Doslovno: „Jednoliki korak po parametru, uz uvjet da se dokaže za stvarnu transformaciju." | **UVJETNO PRIHVAĆENO** | Dokaz za stvarnu transformaciju. U točnoj aritmetici je dokazano (C6-PROOF §7, A1). Za izračunatu aritmetiku (σ̂, N u binary64) je **OTVORENO**, pa uvjet **nije ispunjen**. |
| C6-b | Doslovno: „Prihvaćam kao zaštitnu granicu. Prekoračenje mora dati eksplicitnu grešku, nikad tiho narušavanje tolerancije." | **PRIHVAĆENO** (kao pravilo; implementacija NO-GO) | Napomena (r3): unutar podržanog raspona (σA ≤ 10⁶ mm) najveći N pune elipse je ≈ 22 200, pa je granica od 65 536 samo zaštita (§1.3, v1). |
| C6-c | Doslovno: „Prihvaćam: 0,01 mm u svjetskim koordinatama, nakon jedinica i svih transformacija." | **PRIHVAĆENO** | — |
| C6-d (v1) | Doslovno: „Zasad ne prihvaćam konkretnu formulu ε = 0,999·tol − 2·10⁻⁶ bez dodatnog obrazloženja numeričke pogreške." | **NIJE PRIHVAĆENO** (zamijenjeno u v2) | — |
| C6-d (v2) | Doslovno: „Načelno prihvaćam ε = tol − 2·10⁻⁶, ali tek nakon potvrde da su sve komponente pogreške stvarno obuhvaćene." | **UVJETNO PRIHVAĆENO** | Potvrda svih komponenti pogreške. **Uvjet nije ispunjen:** N1–N5, N7, A2 u binary64 i σ̂ su OTVORENO; N6 iz v3 je NETOČAN za ρ ≫ 1, a ispravna granica (teorem F13) je samo uvjetno dokazana; odluka F13 (III) je otvorena (redak ispod). |
| C6-e | Doslovno: „Prihvaćam zaštitu na DXF putu; neispravan entitet treba završiti kao DEGENERATE_ENTITY, bez iznimke koja prekida uvoz cijelog crteža." | **PRIHVAĆENO** (kao pravilo; implementacija NO-GO) | — |
| σ (v2 §1) | Doslovno: „Prihvaćam formulu σ_max = Q + R, uz definicije i dokaz iz §1. Test prema SVD-u ostaje obvezan." | **PRIHVAĆENO** (formula σ_max); test je obveza buduće implementacije | Napomena (r3): tvrdnja v2 o σ_min = \|Q − R\| je NEDOKAZANA u v2 i Common v6 je ne koristi (§1.3). |
| Raspon (v2 §2(c)) | Doslovno: „Načelno prihvaćam obje granice od 10⁶ mm. Prekoračenje mora dati dijagnostički razlog DEGENERATE_ENTITY, bez tihe degradacije." | **UVJETNO PRIHVAĆENO** | Dijagnostički razlog `DEGENERATE_ENTITY` pri prekoračenju; provjerava se u implementaciji (NO-GO). |
| Cache (v2 §5) | Doslovno: „Prihvaćam jednokratnu invalidaciju spremljenih putanja i potvrda odstupanja, pod uvjetom da se operateru jasno objasni posljedica i da se izvorni projektni podaci ne izgube." | **UVJETNO PRIHVAĆENO** | Objašnjenje operateru i bez gubitka podataka; provjerava se u implementaciji (NO-GO). |
| O1 | Doslovno: „Prihvaćam samo kao privremenu, izričito uvjetnu pretpostavku za implementaciju. Testiranje milijun argumenata nije dokaz P3." Dopuna, doslovno: „Odluka: zasad zadržati uvjetno jamstvo; P3 ostaje OTVORENO." | **UVJETNO PRIHVAĆENO** (kao pretpostavka); P3 je **OTVORENO** | Utvrditi ogradu za konkretno okruženje (C6-PROOF §2.1, P3a i P3b) ili ograničiti jamstvo na dokazano okruženje. **Izvor provjeren (r3):** pregled vlasnika plana v3, 2026-10-17 (zapis razgovora, 19:08 UTC), tablica „Odluke o O1–O4" i zaključak, doslovno: „O1–O4 prihvaćam uz navedene uvjete, ali implementacija ostaje NO-GO." |
| O2 | Doslovno: „Prihvaćam mjerenje teselacije u odnosu na M̂, T̂, ali globalnu pogrešku sastavljanja transformacije treba zasebno prikazati. To nije isto što i bezuvjetno jamstvo prema idealnoj geometriji izvornog CAD-a." | **UVJETNO PRIHVAĆENO** | Pogreška sastavljanja prikazuje se zasebno. Dodatni uvjet iz istog pregleda, doslovno: „Međutim, tvrdnja da je pogreška sastavljanja transformacije ograničena na približno 32·10⁻¹⁵ relativno pri dubini 32 mora imati vlastito obrazloženje." Stanje: tablica §2(c-bis) ima status „procjena (nedokazana)" (v5); procjena iz v3 je NEDOKAZANA (§1.3), pa taj uvjet **nije ispunjen**. **Izvor provjeren (r3):** pregled vlasnika plana v3, 2026-10-17 (zapis razgovora, 19:08 UTC), tablica „Odluke o O1–O4" i zaključak, doslovno: „O1–O4 prihvaćam uz navedene uvjete, ali implementacija ostaje NO-GO." |
| O3 | Doslovno: „Prihvaćam granice \|start\|, \|end\| ≤ 64π i \|RotationDeg\| ≤ 720, uz eksplicitnu provjeru prije uzorkovanja." | **UVJETNO PRIHVAĆENO** | Eksplicitna provjera prije uzorkovanja (implementacija). **OTVORENO:** na koje se jedinice granica odnosi kod polarnih granica u stupnjevima (C6-PROOF §2.1, F1; vidi H-θ). **Izvor provjeren (r3):** pregled vlasnika plana v3, 2026-10-17 (zapis razgovora, 19:08 UTC), tablica „Odluke o O1–O4" i zaključak, doslovno: „O1–O4 prihvaćam uz navedene uvjete, ali implementacija ostaje NO-GO." |
| O4 | Doslovno: „Prihvaćam internu testnu ulaznu točku i vremenski cilj, ali test mora biti stvarno neovisan u matematičkom smislu, a ne samo koristiti drugi kod za iste pretpostavke." | **UVJETNO PRIHVAĆENO** | Matematička neovisnost certifikatora; neovisni pregled je **OTVORENO**. Vremenski cilj nije izmjeren za C# (§1.3, v4). **Izvor provjeren (r3):** pregled vlasnika plana v3, 2026-10-17 (zapis razgovora, 19:08 UTC), tablica „Odluke o O1–O4" i zaključak, doslovno: „O1–O4 prihvaćam uz navedene uvjete, ali implementacija ostaje NO-GO." |
| Ugovor §16.18 | Doslovno: „GO za formulaciju pravila 2, točka 2: „kartom s najmanjom najvećom udaljenošću krajeva" (min-max)." Commit, doslovno: „GO za commit isključivo izmjene `docs/design/R3-DWG-PLAN.md`." (commit `c93cce4`) | **PRIHVAĆENO** (formulacija) | Svaka promjena §16.18 (npr. F3, F9, KE/KP) zahtijeva zaseban GO. |
| Skup v6b | **Sažetak (nije citat):** vlasnik je odabrao smještaj A i dao potvrdu za commit nakon zelene provjere; izvorni tekst potvrde nije prenesen. SHA-256 `daaf06e71a5e489e37dfe5683dcc9a2c745412d641115fed8854e5a88f3f1ce9`, commit `76aad36`. | **PRIHVAĆENO**; nepromjenjiv | Ne mijenja se. Novi skup (v6c) dobiva novi hash i zasebnu odluku. |
| F1 | Doslovno: „GO za pripremu plana, ne za izmjenu prototipa." / „proširiti prototip na polarni način i izraditi novi skup v6c s novim hashom. v6b ostaje netaknut." / „ne proširujemo prototip niti započinjemo C# implementaciju dok ne zaključamo ugovor i otvorene pretpostavke." / „Novi skup mora obuhvatiti stvarnu proizvodnu putanju, a ne samo sintetičke primjere." / „Novi skup mora sadržavati i slučajeve u kojima je normiranje intervalnim korijenom neodlučivo te slučajeve oko semantičkih granica." / „Treba dokazati da polarni način predstavlja istu geometriju i isti smjer luka kao ulazni DXF entitet, ne samo da prototip daje isti rezultat kao neki uzorak." | **UVJETNO PRIHVAĆENO** (samo priprema plana); proširenje prototipa i C# su **NO-GO** | (r3) Prototip ostaje nepromijenjen dok se ne zaključe ugovor i relevantne pretpostavke. Plan za v6c mora: pokriti stvarnu proizvodnu putanju; uključiti neodlučive slučajeve normiranja i semantičke granice; dokazati istu geometriju i isti smjer luka; navesti ulaze, očekivane ishode i način usporedbe. Budući test mora obuhvatiti stvarni produkcijski put, oba smjera Hausdorffove udaljenosti, pokrivanje i slučajeve NEDOKAZANO. GO postoji samo za pripremu plana i ugovora testa. Tek nakon pregleda plana traži se zaseban GO za promjenu ili proširenje prototipa. |
| F3 | Doslovno: „GO za pripremu prijedloga ugovora." / „Prihvaćam da se parametri prototipa fiksiraju u ugovoru 16.18, ako je cilj da C# i Python daju usporedive ishode." / „Za promjenu §16.18 još nema GO-a." | **UVJETNO PRIHVAĆENO** — načelo i priprema prijedloga; izmjena §16.18 je **NO-GO** | (r3) Tri razine: (1) načelo: parametri se fiksiraju ugovorom ako se traže usporedivi ishodi Pythona i C#; (2) dopušteno: priprema prijedloga izmjene §16.18 (max_depth = 40, početne podjele E = 64 i P = 4, mreža 33 i 70 koraka zlatnog reza) kao parametara determinističnosti, a ne uvjeta sigurnosti; (3) nije dopušteno bez zasebnog GO-a: izmjena samog ugovora. Determinističko i usporedivo ponašanje Pythona i C# navodi se kao **cilj**. Parametri prototipa i promjene §16.18 ostaju **prijedlog** dok se zasebno ne odobre. |
| F13 (III) | Doslovno: „Smjer (a) + (b) i dalje mi se čini razumnim, ali to nije isto što i prihvatiti dokaz i proračun kakvi su sada zapisani." | **OTVORENO** | Odluka između (a) zaštite prije uzorkovanja, (b) preraspodjele rezerve i (c) veće preciznosti (C6-PROOF §2.4, III), nakon ispravka tablice (r5) i preciziranja k₁, R_dop i konzervativnog računanja provjere. |
| H-θ | Doslovno: „H-θ ostaje otvoren dok se ne utvrdi stvarni raspon kutova koji dolaze iz netDxf-a." | **OTVORENO** | Utvrditi stvarni raspon polarnih kutova iz netDxf-a i jedinice granice iz O3. |
| L1, L2 | Doslovno: „F13 (I): prihvaćam kao dokazano uvjetno, uz P1, P3a, P3b, (L1) i (L2)." / „H-θ, (L1), (L2), F2 te implementacijska jamstva ostaju neriješeni." | **OTVORENO** (kao pretpostavke) | (L1) podizanje kutova i raspon u kodu; (L2) preklapanje lukova (dovoljan uvjet F13-6). Povezano s F2. |
| KE/KP u §16.18 | Doslovno: „Treba promijeniti sve reference, uključujući §3.6, §6.1, F6 i ugovor 16.18 gdje se te oznake koriste." / „Sam ugovor §16.18 ostaje nepromijenjen dok ne odobriš zasebnu izmjenu." | **OTVORENO** (izmjena §16.18 NO-GO bez zasebnog GO-a) | U C6-PROOF r7 oznake su razjašnjene preslikavanjem (C6-PROOF §1). Preimenovanje u samom §16.18 je zasebna odluka. |
| F9 (terminologija) | Doslovno: „Odluka da se već commitani §16.18, README.md i MANIFEST.txt ne mijenjaju bez zasebnog GO-a također je ispravna." | **OTVORENO** (izmjena NO-GO bez zasebnog GO-a) | Naziv „donja granica" u §16.18, `tests/TestData/CommonV6/README.md` i `MANIFEST.txt` čitati kao empirijsko mjerenje. Pri ispravku se skup v6b i njegov hash ne mijenjaju. |
| P3 (smjer) | Doslovno: „Ne pokretati razvoj vlastitih sin, cos i atan2 algoritama bez zasebnog odobrenja." | **NO-GO** (vlastite funkcije) | Zaseban projekt i zasebna odluka. |
| Neovisni pregled | Doslovno: „Odobravam neovisni pregled od strane drugog pregledavatelja koji nije autor prototipa ni ovog dokaznog nacrta." | **PRIHVAĆENO** (odluka); pregled je **OTVORENO** (nije proveden) | Zaseban dokument pregledavatelja s potvrđenim tvrdnjama, protuprimjerima i otvorenim pitanjima. |
| C6-PROOF | Doslovno: „§3.4 r3 — matematički prihvaćen" / „C6-PROOF — formalno prihvaćanje cijelog dokumenta još nije dano" / „R7 prihvaćam kao dokumentacijsku reviziju za nastavak pregleda, uz granice koje si naveo." | **OTVORENO** (cijeli dokument) | (r3) Stanje u r7, sažetak evidencije (nije novo prihvaćanje): **matematički prihvaćeno** — leme S i V (V za p < q; slučaj p = q dodan u r7), K1, K2-E i K2-P (§3.4 r3), teoremi E, P i H (matematički dio), granica B̄ = 17/4·‖K′‖_F, matematički dio §5; **uvjetno prihvaćeno** — F13 (I) uz P1, P3a, P3b, L1 i L2, F13-6, F13 (II) kao uvjetne posljedice; **dokumentacijski prihvaćeno** — r7 za nastavak pregleda; **OTVORENO** — P1, P2, P3, F13 kao cjelina, H-θ, L1, L2, H-a do H-c (sukladnost s kodom, uključujući `pieces` i `choose_chart`), F1, F2, F3, F4, F7, F10 i neovisni pregled. To nije GO za implementaciju ni prihvaćanje cijelog dokumenta. |
| R3-D19 c, javna distribucija | Doslovno: „R3-D19 c i javna distribucija ostaju na čekanju." | **NO-GO** | Zasebna faza. |

### 1.3 Verzije: sadržaj, kasnije korekcije i stanje u prototipu (r3)

Povijesni tekst v1–v6 u §2 nije mijenjan. Ovdje su za svaku verziju navedene tvrdnje koje su kasnije korigirane, sa statusom prema §0 i referencom na mjerodavni kasniji izvor. Popis obuhvaća nalaze pregleda §2 od 2026-10-17/18.

| Verzija | Sadržaj | Kasnije korekcije i status povijesnih tvrdnji |
|---|---|---|
| v1 | inventar, prvi dokaz, algoritam, testovi, R0, verzioniranje, opseg | **NETOČNO:** prag za 65 536 segmenata „otprilike 870 m" (§3) — točno ≈ 8,7 km (σA > 8,7·10⁶ mm); u rasponu σA ≤ 10⁶ mm najveći N pune elipse ≈ 22 200 (zaštitna granica, C6-b). **NEDOKAZANO / NADJAČANO:** „krajevi točno u t₀ i t₁" (§2) — ne vrijedi kao jamstvo za polarni put pri ρ ≫ 1 (C6-PROOF §2.4, F13); „d_H ≤ ε_N" (§2) — ne uključuje brisanje vrhova ni numeriku (dopunjeno u v2 i v3). **NADJAČANO:** ε = 0,999·tol − 2·10⁻⁶ (→ v2, C6-d); neovisni test Newton/Lipschitz i tvrdnja da je izmjerena vrijednost „zajamčena gornja granica" (§4) odnose se na napuštenu metodu (→ v4). |
| v2 | σ = Q + R s dokazom, dokaz za gotovu poliliniju (a)–(d), ε = tol − 2·10⁻⁶, neovisni test v2, verzioniranje, R0 | **NEDOKAZANO:** σ_min = \|Q − R\| (§1) — koraci 1–5 dokazuju samo σ_max; formula nije opovrgnuta, a Common v6 je ne koristi. **NADJAČANO:** δ_n ≤ 2·10⁻⁸ i višak 0,98·10⁻⁶ (§2(c), §3) → v3 (δ_n ≤ 5·10⁻⁸); „raspon pogrešan za ≈ 10⁻¹⁴ rad" (§2(c)) ne vrijedi za polarni put pri ρ ≫ 1 (F13); test §4 (Newton/Lipschitz, dodatak 10⁻⁹) → v3, v4. |
| v3 | pretpostavke P1–P3, podržani raspon, tablice A1–A2 i N1–N7, test u binary64 intervalima | **NEDOKAZANO:** P3 „provjerava … kao dokaz" — testiranje 10⁶ argumenata je empirijski pokazatelj, ne dokaz; P3 za Atan2 nije dobro definiran jednim rasponom (→ P3a, P3b, C6-PROOF §2.1); P2 „pogreška svake operacije jednaka ili manja" — tvrdi previše (C6-PROOF §2.3 ograničava na granice oblika γ_n·Σ\|·\|); procjena O2 „≤ 32·10⁻¹⁵ pri dubini 32" — neobrazložena (v4 daje 7,5·10⁻⁹; v5: „procjena (nedokazana)"); „C6-d potvrđen" i rezerva 0,94·10⁻⁶ (§3) — uvjetno, ovisi o N1–N7 i A2 (OTVORENO). **NETOČNO:** N6 za ρ ≫ 1 (C6-PROOF §2.4, teorem F13; uvjetno). Ostali retci N1–N5 i N7 nisu ovime osporeni; i dalje su skice (OTVORENO). **NADJAČANO:** test §4 → v4. |
| v4 | certifikator u točnoj racionalnoj aritmetici, Machin, sin/cos, karte, kriteriji, §2(c-bis) | **NEDOKAZANO:** širina π „ispod 10⁻⁶⁰" (§4.2) za postupak zaokruživanja nakon svake operacije (W2; C6-PROOF §5.2: < 2,6·10⁻⁵⁹); posljedično i širina r < 10⁻⁵⁸ (§4.3; za W2 < 2·10⁻⁵⁷); širina nije uvjet sigurnosti. **NIJE IMPLEMENTIRANO / NIJE PROVJERENO:** meta-test „355/113 − ε" (§4.2) — nije valjan uvjet (ε nije definiran, 355/113 > π) i ne postoji u prototipu; procjena trajanja 20–40 s nije izmjerena za C# (Python: 3–46 s po slučaju); polarni način (§4.3) specificiran, nije prototipiran (F1); dubina 60 i interval 2⁻⁶⁰ razlikuju se od prototipa (dubina 40, podjele 64 i 4; F3). **NADJAČANO:** obrazloženje „pogrešan k nije opasan jer \|r\| ≤ 1" i monotoni korak 3 (§4.3) → v5 (svaki cijeli k valjan, Lipschitzova enklozija); četiri karte ±53,13°, 1 + u_x ≥ 1,4, s₀ ∈ [−0,45; 0,45] (§4.4) → v5, v6 (σ* = 0,42, pet karata, trostruka pripadnost); granica 17/4 preko \|θ″\| ≤ 1,28 — valjana i konzervativna, zadržana radi kompatibilnosti s prototipom i skupom v6b (točni maksimum 4, C6-PROOF §4); §2(c-bis) „stroga" → v5 „procjena (nedokazana)". |
| v5 | kvadrantna tablica s dokazom, relativni kut, karte j = 0…4, K1, K2, leme S i V, kriteriji E i P | **Poboljšanja (zadržana):** svođenje argumenta za svaki cijeli k, Lipschitzova enklozija bez monotonosti, relativni kut luka, leme S i V, kriteriji E i P s ostatkom rem; status dokaza je u C6-PROOF r7. **NETOČNO:** cos β′ = 0,7008/1,1764 (§4.4) → v6: 2059/2941; posljedica „1 + c ≥ 1,59" također nije valjana. **NADJAČANO:** pravilo komada za j = jΦ − 1 („pripadnost potvrđena") i dokaz K2 → v6 (VANI) i C6-PROOF r3 (K2-E, K2-P); nestrogo pravilo karte 4 („sin Φ ≤ 0") i odbacivanje kod Φ = π → v6 (hi(sin Φ) < 0; Φ = π dopušten); obrazloženje „granica B … jer je \|s\| ≤ 0,42 < ½" je nepotpuno — C6-PROOF §4 dokazuje B globalno, a ograničenje komada je zasebna provjera (A4). **NIJE IMPLEMENTIRANO:** „meta-test … na ručno izračunatim primjerima" (§4.5) ne postoji u prototipu. |
| v6 | Taylor stupnjevi, interval x, cos β′ = 2059/2941, K1 provjera, trostruka pripadnost, jΦ, komadi, K2, E1′/E4′/P4′, B̄ | **Izmjene plana (zadržane):** ispravak cos β′ = 2059/2941, intervalni ulaz x, trostruka odluka UNUTRA/VANI/NEODLUČIVO, preciziranja E1′, E4′, P4′ i B̄. To su izmjene matematičkog plana, **ne dokaz da je produkcijski certifikator implementiran i provjeren**. **NIJE IMPLEMENTIRANO:** meta-test preklapanja enklozija za n = 25 i n = 30 (§4.3) ne postoji u prototipu. **Postoji u prototipu:** provjera 2059·11764 = 2941·8236 (`assert`, redak 149). **NADJAČANO:** obrazloženje „jer granica B vrijedi samo za \|s\| ≤ ½" (§4.4) — B vrijedi globalno (C6-PROOF §4); provjera \|s_Φ\| ≤ ½ ostaje kao (A4) radi ograničavanja komada; dokaz K2 (točke 2, 4, 5) → C6-PROOF r3 (K2-E, K2-P), koji je mjerodavan za pokrivanje i podskup. **Poseban slučaj:** tablica komada traži da je karta jΦ − 1 VANI i ne navodi iznimku za punu elipsu; prototip za **punu elipsu** provjeru preskače, što je opravdano (3π/2 + β′ < 2π; C6-PROOF F8, K2-P točka 3). Iznimka vrijedi samo za punu elipsu, ne općenito. **Preširoko:** „pripadnost toj karti uvijek odlučiva" (K1, rezerva ≈ 0,0070048) odnosi se samo na pripadnost najbliže karte; odabir jΦ i dalje može dati NEDOKAZANO. Kriteriji E1′, E4′, P4′ u C6-PROOF r7 nose oznake KE1′, KE4′, KP4 (§0). Dopune: ugovor §16.18; C6-PROOF r7. |

### 1.4 Zahtjevi koji se čuvaju i opseg jamstva (r3; nisu nove odluke)

Ovo nisu nove odluke vlasnika, nego zahtjevi iz pregleda koji se ne smiju izgubiti pri budućim revizijama ili implementaciji.

**Pokrivanje i kriteriji (K1, K2, E, P):**

- Pokrivanje luka ne smije imati praznina. E-komadi (smjer elipsa → P̂) moraju biti **nadskup** luka, a P-komadi (smjer P̂ → elipsa) **podskup** luka (C6-PROOF §3.4, K2-E i K2-P).
- Ishod NEODLUČIVO pri pripadnosti karti **nikad** se ne koristi kao dokaz ni za UNUTRA ni za VANI.
- Kriteriji KE i KP (E i P) provjeravaju se nad **cijelim intervalima** (gornje granice iz enklozija), nikad samo nad srednjim vrijednostima.

**Transformacija i opseg jamstva:**

- §2(c-bis) ostaje **procjena (nedokazana)**.
- Jamstvo teselacije odnosi se isključivo na geometriju definiranu izračunatim M̂ i T̂ (O2). Ne prikazuje se kao bezuvjetno jamstvo prema idealnoj CAD geometriji; pogreška sastavljanja transformacije je zaseban problem.
- Izraz „bezuvjetan test" u v3 i v4 smije značiti samo da certifikator ne ovisi o P1 i P3, i to samo ako je to doista osigurano odabranom aritmetikom. Ne znači da su time dokazane pretpostavke o ulaznim podacima, CAD semantici (F2), potpunosti pokrivanja ni ispravnosti implementacije (H-a do H-c, neovisni pregled).

**Kontrola promjena:** ovaj dokument je dokumentacija, a ne implementacijski GO. Statusi „Common v6 NO-GO", „R3-D19 c na čekanju" i „javna distribucija NO-GO" ne mijenjaju se bez zasebne, izričite odluke vlasnika.

## 2. Verzije (doslovno)

---

<!-- v1: doslovni tekst -->

### Common v6 — točnost aproksimacije elipse: inventar i plan

Ovo je samo inventar i plan: kod nije mijenjan, commita nema. Brojke u tablicama izračunao sam u Pythonu po istim formulama; stvarne vrijednosti dat će mjerni test u gateu.

#### 1. Inventar

**Gdje se elipsa danas aproksimira.** Sve ide kroz jednu funkciju, `CadConversion.SampleEllipse`. Isti kod koriste DXF i DWG. Funkcija dijeli raspon parametra t na jednake korake i bira broj koraka iz polumjera b²/a.

**Tri nalaza u postojećem kodu:**

1. **Formula koraka je pogrešna.** Korak je izveden kao kut na zakrivljenosti, a koristi se kao korak parametra t. Na krajevima velike osi odstupanje zato raste otprilike s (a/b)². Kod omjera osi 1 formula je točna, pa krug iz elipse izlazi dobro.
2. **Tolerancija se primjenjuje u lokalnim jedinicama crteža, ne u milimetrima.** Pretvorba jedinica i transformacija INSERT-a (mjerilo) primjenjuju se tek nakon uzorkovanja. Elipsa 2×1 inča zato odstupa 0,92 mm, a blok umetnut u mjerilu 2 dvostruko više od lokalnog odstupanja.
3. **Gornja granica od 4096 segmenata šutke ruši toleranciju** za vrlo velike elipse, bez ikakvog upozorenja.

**Izmjereno, sada i s v6:**

| Elipsa | Sada: segmenata / najveće odstupanje (mm) | v6: segmenata / najveće odstupanje (mm) |
|---|---|---|
| `ellipse_full` 30×15 | 61 / 0,040 | 122 / 0,0099 |
| `ellipse_arc` 40×16, luk 0–π | 29 / 0,058 | 71 / 0,0098 |
| luk iz LUBANJA i sub_93x51, 42×20,5 | 16 / 0,039 | 32 / 0,0097 |
| `ellipse_in_block`, mjerilo 2 | 25 / **0,117** | 87 / 0,0098 |
| `ellipse_ratio1`, krug r 25 | 112 / 0,0098 | 112 / 0,0098 |
| 100×10 | 23 / **0,93** | 223 / 0,0099 |
| 1500×1000 | 574 / 0,023 | 861 / 0,0100 |
| 2×1 inča | 16 / **0,92** | 159 / 0,0099 |

#### 2. Matematičko jamstvo

**Što se mjeri.** Mjeri se dvostrana Hausdorffova udaljenost između gotove polilinije P i pravog luka elipse E, u svjetskim koordinatama u mm, nakon pretvorbe jedinica, INSERT-a i zrcaljenja normale. Dvostrana znači dvije stvari: svaka točka polilinije je blizu neke točke elipse, i svaka točka elipse je blizu neke točke polilinije. To nije pogreška samo u točkama uzorka, nego udaljenost cijelih krivulja.

**Oznake.** Luk elipse u svijetu zapisujem kao γ(t) = M·(C + R·(a·cos t, b·sin t)) + T, za t ∈ [t₀, t₁]:

- M je linearni dio ukupne transformacije;
- σ = ‖M‖₂ je njezina najveća singularna vrijednost (najveće povećanje u bilo kojem smjeru);
- T je translacija, a R rotacija osi elipse;
- vrhovi polilinije su pᵢ = γ(tᵢ), gdje je tᵢ = t₀ + i·Δ i Δ = (t₁ − t₀)/N.

**Lema.** Neka je f dvaput derivabilna i f(α) = f(β) = 0. Tada za svaki t u [α, β] vrijedi |f(t)| ≤ (t−α)(β−t)/2 · max|f″| ≤ (β−α)²/8 · max|f″|. To je standardni ostatak linearne interpolacije.

Lema se prenosi na vektore. Neka je e(s) = γ(s) − Lᵢ(s), gdje je Lᵢ duljina pᵢpᵢ₊₁ parametrizirana linearno po s. Za proizvoljni t* uzmem jedinični vektor u = e(t*)/|e(t*)| i funkciju f(s) = ⟨e(s), u⟩. Ona je nula u oba kraja intervala, a |f″| = |⟨γ″, u⟩| ≤ |γ″|. Lema zatim daje |e(t*)| ≤ Δ²/8 · sup|γ″|.

**Gornja granica za |γ″|.** Vrijedi γ″(t) = −M·R·(a·cos t, b·sin t). Odatle |γ″| ≤ σ·max(a, b). Uzimam max(a, b) jer ulaz ne mora jamčiti b ≤ a.

**Zaključak.** Za svaki t vrijedi |γ(t) − Lᵢ(t)| ≤ ε_N, gdje je ε_N = Δ²·σ·max(a, b)/8. Iz toga slijede obje strane:

- svaka točka elipse ima točku polilinije udaljenu najviše ε_N;
- svaka točka polilinije ima točku elipse udaljenu najviše ε_N.

Dakle Hausdorffova udaljenost je najviše ε_N, i to upravo za mjeru definiranu gore.

**Broj segmenata.** Biram N = max(8, ⌈(t₁−t₀)·√(σ·max(a, b)/(8ε))⌉). Iz toga slijedi ε_N ≤ ε. Granica vrijedi i za lukove preko nule, za pune elipse, za neujednačeno mjerilo i za zrcaljenje.

**Usklađenost sa stvarnom implementacijom:**

- **Brisanje gotovo istih točaka.** Postojeći `BuildSampledSegments` briše točku bližu od 10⁻⁶ prethodnoj zadržanoj. Sve izbrisane točke leže unutar 10⁻⁶ od zadržane, pa se granica pogorša za najviše 10⁻⁶ (argument nejednakosti trokuta, u planu ga zapisujem u cijelosti).
- **Zaokruživanje.** Pogreške računanja s pomičnim zarezom (izračun točaka, transformacija, σ) iznose oko 10⁻¹⁰ mm za koordinate do 10⁵ mm.
- **Krajevi.** Prva i zadnja točka računaju se točno u t₀ i t₁, a ne zbrajanjem koraka.
- **Ciljna vrijednost.** Uzimam ε = 0,999·tol − 2·10⁻⁶. Uz ta dva dodatka ukupna udaljenost ostaje najviše tol (0,01 mm).

#### 3. Algoritam

- **Jednoliki korak po parametru s gornjom granicom iz dokaza (preporuka C6-a).** Adaptivna podjela je također dokaziva, ali ima više rubnih slučajeva. Dobit je mala: današnje elipse imale bi otprilike dvostruko manje segmenata. Može se dodati kasnije.
- **Funkcija dobiva matricu transformacije.** σ se računa stabilnom formulom σ = √(E²+H²) + √(F²+G²), bez oduzimanja bliskih brojeva.
- **Rubni slučajevi:**
  - Pune elipse dobivaju zatvarajuću točku.
  - Postojeće pravilo za os kraću od 10⁻⁶ ostaje (lokalno, pa se ponašanje ne mijenja).
  - Nekonačna vrijednost na DXF putu postaje `DEGENERATE_ENTITY`; zasad nema zaštite.
  - Ako bi za toleranciju trebalo više od 65 536 segmenata, entitet postaje `DEGENERATE_ENTITY` s razlogom, umjesto da tiho prekrši toleranciju. Za punu elipsu to se događa tek iznad otprilike 870 m.
  - Ako je ε ≤ 0, postavke su neispravne i pretvorba javlja jasnu grešku.

#### 4. Testovi

**Novi (tip A), u Common-u:**

- **Bijela kutija.** N točno po formuli, uključujući σ za mjerilo 25,4, mjerilo 2, nejednako mjerilo (3; 0,5) i zrcaljenje.
- **Neovisna mjera Hausdorffa, provjera ≤ tol.** Najbliža točka na elipsi računa se Newtonovom metodom s ogradama, ne preko parametra. Gusto uzorkovanje svake duljine i luka ima strogi Lipschitzov ostatak, pa je izmjerena vrijednost zajamčena gornja granica. Kombinacije:
  - omjeri osi 1; 0,5; 0,1; 0,01; 0,001;
  - poluos a od 0,05 do 20 000;
  - rotacije osi 0°, 37° i 90°;
  - luk pun, od 0 do π, preko nule i vrlo kratak.
- **Granični slučajevi:** krajevi točno na t₀ i t₁, zatvaranje, smjer, determinizam, granica od 65 536 segmenata, nekonačne vrijednosti na DXF putu.

**Regresija.** DWG i DXF i dalje moraju biti jednaki (T-C2 na svih 13 parova elipsa). Cijeli lanac do G-koda (E-T6) mora prolaziti. Mjerni test ispisuje odstupanje prije i poslije za svaku elipsu u R0 datotekama i crtežima iz D15. Vrijednost „prije" računa se iz postojećih R0 zapisa, a ne iz koda.

#### 5. R0 reference

Mijenjaju se točno **4 datoteke**:

- `ByVendor/LUBANJA_sub_200x190.dxf`: 8 elipsa (još 4 su u bloku koji nije umetnut, pa se ne mijenjaju);
- `ByVendor/sub_93x51.dxf`: 8 elipsa;
- `Decorative/ellipse_arc.dxf`: 1 elipsa;
- `Decorative/ellipse_full.dxf`: 1 elipsa.

Ne mijenjaju se:

- `LUBANJA_VW`: elipse su samo u neumetnutom bloku;
- datoteke u mapama `dwg dopuna` i `examples dwg dxf`: one nisu dio R0.

**Postupak (kao kod E1):**

1. Gate A: R0 smije pasti **samo** na te 4 datoteke, a sve razlike moraju dolaziti od entiteta tipa ELLIPSE (to provjerava skripta). Bilo koja druga razlika znači STOP.
2. Izvještaj o razlikama: broj segmenata i izmjereno odstupanje prije i poslije, za svaku elipsu.
3. Selektivni blagoslov samo tih datoteka (`tools/bless-r0.ps1 -Only …`).
4. Potvrda da je ostalih 176 datoteka bajtno nepromijenjeno. U `git diff` smije biti točno 8 `.gz` zapisa i `baseline.tsv`.

**Rizik.** Testovi rasporeda (nesting/NFP) koriste `sub_93x51` i `LUBANJA_sub` i mogu imati fiksirane brojeve. Ako padnu, to je STOP s analizom. Pragove ne labavim.

#### 6. Verzioniranje

- **Common pravila v5 → v6**, s komentarom u povijesti verzija.
- **netDxf i AcadSharp `ConversionRulesVersion` 5 → 6**, pa identiteti postaju `DXF:netDxf@r6+3.0.1` i `DWG:ACadSharp.a2@r6+3.8.0`. Oznaka adaptera ostaje `a2`, jer se adapter ne mijenja.
- **Posljedica za cache:** svaki CAD dio dobiva novi otisak i jednom se ponovno obradi, pa stara geometrija nigdje ne ostaje.
- **Ponovljivost:** isti ulaz i ista verzija daju isti izlaz; to provjeravaju R0 test determinizma i novi test.
- **Prije GO-a provjeravam** kako se ponaša projekt čija izvorna DXF datoteka više ne postoji.

#### 7. Opseg i gate

**Dopuštene datoteke:**

- `CadConversion.cs`;
- `NetDxfImporter.cs` i `AcadSharpImporter.cs` (samo verzija);
- jedna nova datoteka testova u Common-u;
- testovi identiteta i verzije: `ArchitectureTests`, `R3cIdentityAndArchitectureTests`, `R3eRouterTests`, `R3eAppPipelineTests`;
- R0 golden: 8 `.gz` i `baseline.tsv`;
- plan `docs/design/C6-ELIPSA-TOLERANCIJA-PLAN.md`.

Ništa drugo se ne dira: ni SPLINE, ni ArcFitter, ni Core, ni sln, ni lockovi.

**GO uvjeti:**

- build bez upozorenja i grešaka;
- novi testovi zeleni;
- R0 razlike samo u 4 datoteke i samo na elipsama;
- puni gate dvaput, T-C2 i E-T6 zeleni;
- publish-check i `git diff --check` prolaze;
- opseg točno kako je navedeno.

#### Napomene izvan opsega

- **Krajnja točnost reza nije 0,01 mm.** Nakon uvoza slijede prilagođavanje lukova (tolerancija 0,01) i kerf offset (0,01), koji se zbrajaju.
- **SPLINE ima isti problem s jedinicama crteža** (inčni crteži). To je zaseban nalaz za posebnu fazu.

#### Odluke za tebe

- **C6-a:** jednoliki korak (preporuka) ili adaptivna podjela?
- **C6-b:** granica od 65 536 segmenata, a iznad nje `DEGENERATE_ENTITY`?
- **C6-c:** tolerancija u svjetskim milimetrima, uključujući jedinice crteža i INSERT?
- **C6-d:** ε = 0,999·tol − 2·10⁻⁶?
- **C6-e:** zaštita od nekonačnih vrijednosti na DXF putu?

R3-D19 c i dalje čeka. Kad odobriš, plan zapisujem u `docs/design/C6-ELIPSA-TOLERANCIJA-PLAN.md`.

---

<!-- v2: doslovni tekst -->

### Common v6 — dopunjeni inventar i plan (verzija 2)

Kod, testovi, R0 reference i verzije nisu dirani; ovo je samo plan. Sve brojke ponovno sam izračunao (Python) točno po formulama opisanima niže.

#### 1. Formula za σ je točna — u prošloj verziji nisu bile definirane oznake

Prigovor je opravdan u jednom dijelu: nisam napisao što znače E, F, G i H, pa formula nije bila provjerljiva. Sama formula daje točno najveću singularnu vrijednost, a ne samo gornju granicu.

**Definicija.** Za linearni dio transformacije M = [[m₁₁, m₁₂], [m₂₁, m₂₂]]:

- E = (m₁₁ + m₂₂)/2
- F = (m₁₁ − m₂₂)/2
- G = (m₂₁ + m₁₂)/2
- H = (m₂₁ − m₁₂)/2
- Q = √(E² + H²), R = √(F² + G²)

**Tvrdnja.** σ_max(M) = Q + R, a σ_min(M) = |Q − R|.

**Dokaz.**

1. M se rastavlja na S + K, gdje je S = [[E, −H], [H, E]] i K = [[F, G], [G, −F]].
2. S je rotacija pomnožena s Q, pa svaki vektor duljine 1 preslika u vektor duljine Q.
3. K je zrcaljenje pomnoženo s R, pa svaki vektor duljine 1 preslika u vektor duljine R.
4. Zato je |Mv| ≤ |Sv| + |Kv| = Q + R za svaki jedinični v.
5. Jednakost se postiže: rotacija pomakne kut vektora v s θ na θ + α, a zrcaljenje na β − θ. Za θ = (β − α)/2 oba rezultata imaju isti smjer i duljine se zbrajaju.

**Provjera na primjerima.**

| Matrica | E, F, G, H | Q + R | Stvarni σ_max |
|---|---|---|---|
| Jedinična | E = 1, ostalo 0 | 1 | 1 |
| Zrcaljenje diag(−1, 1) | F = −1 | 1 | 1 |
| diag(2; 0,5) | E = 1,25, F = 0,75 | 2 | 2 |
| Rotacija × 3 | — | 3 | 3 |

Na 100 000 slučajnih matrica (mjerila 10⁻³ do 10³) najveća relativna razlika od SVD-a iz numpyja je 8,6·10⁻¹⁶. Formula je stabilna jer ne oduzima bliske brojeve. U plan ulaze ova definicija, dokaz i test usporedbe sa SVD-om.

Tablice iz prošle verzije koristile su ovaj σ (1, 2 i 25,4). Ponovno su izračunate s novim ε u §3; razlike su male.

#### 2. Dokaz za gotovu poliliniju

**Mjera.** Mjeri se dvostrana Hausdorffova udaljenost d_H(P̂, E), gdje je:

- **E** luk elipse kako ga Common prima: središte, poluosi, kut, parametri od t₀ do t₁, zajedno s cijelom matricom (jedinice, ugniježđeni INSERT-ovi, zrcaljenje normale);
- **P̂** polilinija sa **stvarno spremljenim** vrhovima, nakon uklanjanja gotovo jednakih točaka.

**(a) Idealna interpolacija.** Krivulja u svijetu je γ(t) = M·(C + R_α·(a·cos t, b·sin t)) + T. Njezina druga derivacija je γ″ = −M·R_α·(a·cos t, b·sin t), pa je |γ″| ≤ σ·max(a, b).

- Ova granica ne ovisi o predznaku determinante, pa vrijedi i za neujednačeno mjerilo i za zrcaljenje.
- Koristim max(a, b) jer ulaz ne mora jamčiti b ≤ a.
- Ako se matrica primjenjuje na redak umjesto na stupac, mijenja se samo transpozicija, a singularne vrijednosti ostaju iste.

Iz leme o linearnoj interpolaciji (dokaz u prošloj verziji) slijedi da idealna polilinija P od E odstupa najviše ε_N = Δ²·σ·max(a, b)/8, u oba smjera.

**(b) Uklanjanje gotovo jednakih točaka.** Funkcija `BuildSampledSegments` briše vrh bliži od g = 10⁻⁶ (`Tolerance.Geometric`) zadnjem zadržanom vrhu p. Neka su p, d₁ … d_m, q uzastopni vrhovi, gdje su d₁ … d_m izbrisani, a q prvi sljedeći zadržani.

- Svi izbrisani vrhovi leže u kugli polumjera g oko p. Kugla je konveksna, pa i cijeli lanac p–d₁–…–d_m leži u njoj, dakle na udaljenosti manjoj od g od točke p na novoj duljini pq.
- Duljine d_m q i pq imaju zajednički kraj q, a druga se krajnja točka razlikuje za manje od g. Točke s istim udjelom duž duljine zato se razlikuju za manje od g, u oba smjera.
- Zatvarajuća duljina: ako se izostavi jer je < g, praznina je < g i vrijedi isti argument.

Zaključak: d_H(P_nakon, P_prije) ≤ g, a po nejednakosti trokuta za Hausdorffovu udaljenost ukupna je granica ε_N + g.

**(c) Numerička pogreška.** Uvodim izričit podržani raspon: |koordinata u svijetu| ≤ 10⁶ mm i σ·max(a, b) ≤ 10⁶ mm. Elipsa izvan tog raspona daje `DEGENERATE_ENTITY` s razlogom; nikad ne prolazi bez jamstva.

- **Parametar.** t₀ se prvo svede na [0, 2π), pa je |tᵢ| < 4π. Pogreška u t je najviše 3u·4π ≈ 4,2·10⁻¹⁵ (u = 1,11·10⁻¹⁶ je preciznost dvostruke točnosti). Pomak točke je najviše σ·max(a, b)·4,2·10⁻¹⁵ ≤ 4,2·10⁻⁹ mm.
- **Računanje točke.** cos i sin, poluosi, rotacija, središte i matrica zajedno su najviše 10 operacija. Standardna granica je γ₁₀ = 10u/(1 − 10u) ≈ 1,11·10⁻¹⁵ puta zbroj apsolutnih veličina, a taj zbroj je najviše 3·10⁶. Ukupno ≤ 3,3·10⁻⁹ mm.
- **Krajevi luka.** Raspon parametra pogrešan je za najviše oko 10⁻¹⁴ rad, pa se krajevi pomaknu za najviše 10⁻⁸ mm.
- **Pomaknuti vrhovi.** Svaka točka spremljene duljine konveksna je kombinacija njezinih vrhova, pa je od idealne duljine udaljena najviše koliko i najveći pomak vrha.
- Ukupno je numerički doprinos δ_n ≤ 2·10⁻⁸ mm.

**(d) Konačni rezultat.** d_H(P̂, E) ≤ ε_N + g + δ_n ≤ ε_N + 1,02·10⁻⁶.

#### 3. C6-d: rezerva sada izvedena iz koda

- **Rezerva.** ε = tol − 2·10⁻⁶. Pokriva g = 10⁻⁶ (konstanta iz koda) i δ_n ≤ 2·10⁻⁸, uz višak od 0,98·10⁻⁶. Faktor 0,999 iz prošle verzije je uklonjen jer nije imao opravdanje.
- **Broj segmenata.** N = max(8, ⌈(t₁ − t₀)·√(σ̂·(1 + 10⁻¹²)·max(a, b)/(8ε))⌉). Faktor (1 + 10⁻¹²) pokriva pogrešku izračunatog σ̂ (manje od 10u) i zaokruživanje korijena.
- **Ograničenja.** Postavka s tol ≤ 2·10⁻⁶ je neispravna konfiguracija i javlja jasnu grešku pri pretvorbi; to nije stvar jednog entiteta. Ako bi trebalo N > 65 536, entitet dobiva `DEGENERATE_ENTITY` s razlogom (C6-b).

**Nove brojke** (granica je iz dokaza, „mjereno" je procjena gustim uzorkovanjem):

| Elipsa | σ | N | Granica ε_N (mm) | Mjereno (mm) |
|---|---|---|---|---|
| `ellipse_full` | 1 | 122 | 0,00995 | 0,00994 |
| `ellipse_arc` | 1 | 71 | 0,00979 | 0,00978 |
| luk iz LUBANJA i sub_93x51 | 1 | 32 | 0,00969 | 0,00969 |
| `rot37_wrap` | 1 | 58 | 0,00989 | 0,00988 |
| `in_block`, zrcaljen Y = −1 | 1 | 61 | 0,00995 | 0,00993 |
| `in_block`, mjerilo 2 | 2 | 87 | 0,00978 | 0,00977 |
| `ratio1` | 1 | 112 | 0,00983 | 0,00983 |
| 100×10 | 1 | 223 | 0,00992 | 0,00992 |
| 1500×1000 | 1 | 861 | 0,00999 | 0,00999 |
| 2×1 inča | 25,4 | 159 | 0,00992 | 0,00992 |

Granica je praktički dostignuta, jer je najveća zakrivljenost na krajevima velike osi. To potvrđuje da je i oštra.

#### 4. Neovisni test s dokazanom gornjom granicom

Test sam računa idealnu krivulju γ iz parametara entiteta i matrice. Od implementacije uzima samo spremljene vrhove P̂. Pridruživanje vrhova parametrima iz dokaza ne koristi.

**Smjer elipsa → P̂ (prilagodljiva podjela intervala).** Za interval [u, v]:

1. q_u i q_v su najbliže točke od P̂ točkama γ(u) i γ(v). Računaju se zatvorenom formulom (točka–duljina) nad svim duljinama.
2. **Ako su q_u i q_v na istoj duljini:** linearni put ℓ od q_u do q_v leži na P̂, a druga derivacija razlike γ − ℓ jednaka je γ″. Zato je gornja granica UB = max(|γ(u) − q_u|, |γ(v) − q_v|) + (v − u)²·σ̂·max(a, b)/8.
3. **Inače:** udaljenost do P̂ je Lipschitzova s konstantom σ̂·max(a, b), pa je UB = (f(u) + f(v) + σ̂·max(a, b)·(v − u))/2.
4. Ako je UB ≤ tol, interval je prihvaćen; inače se dijeli na pola. Ako dubina prijeđe 60, test pada kao „nedokazano".

Pokrivenost svih t prihvaćenim intervalima dokazuje sup ≤ max UB.

**Smjer P̂ → elipsa.** Za svaku duljinu provodi se prilagodljiva podjela po udjelu λ duž nje:

1. Za krajnje točke traži se najbliži parametar τ: početak je najbolja od 64 točke na luku, zatim najviše 30 Newtonovih koraka, uz ograničenje na [t₀, t₁]. Newton se zaustavlja kad je |Δτ| < 10⁻¹⁵ ili kad više nema poboljšanja.
2. **Bilo koji τ daje valjanu gornju granicu** udaljenosti, pa test ne ovisi o tome je li Newton konvergirao.
3. UB = max(|x_u − γ(τ_u)|, |x_v − γ(τ_v)|) + (τ_v − τ_u)²·σ̂·max(a, b)/8. Opravdanje: x je linearan po λ, τ se uzima linearno između τ_u i τ_v, a luk je unutar [t₀, t₁] neprekinut.

**Rezultat.** Svaka granica dobiva dodatak 10⁻⁹ za zaokruživanje unutar podržanog raspona. Test provjerava da je d_H_UB = max(oba smjera) ≤ tol. Očekivana granica za većinu kombinacija je oko 0,0099, osim N = 8 za vrlo male elipse.

**Kombinacije:**

- omjeri osi 1; 0,5; 0,1; 0,01; 0,001;
- poluos a od 0,05 do 20 000;
- rotacije osi 0°, 37° i 90°;
- luk pun, od 0 do π, preko nule i vrlo kratak;
- transformacije: jedinična, jedinice 25,4, INSERT u mjerilu 2, neujednačeno mjerilo (3; 0,5) uz rotaciju 30°, zrcaljenje po X i po Y, ugniježđeni INSERT, normala −Z;
- slučaj sa stvarnim uklanjanjem gotovo jednakih točaka.

**Uz to:**

- N točno po formuli;
- σ jednak SVD-u na nasumičnim matricama;
- krajevi luka točno na t₀ i t₁, zatvaranje, smjer, determinizam;
- granica od 65 536 segmenata, podržani raspon koordinata i nekonačne vrijednosti na DXF putu daju `DEGENERATE_ENTITY`, a ostatak crteža se normalno uveze (C6-e).

#### 5. Verzioniranje: zatvorene provjere

- **Ista geometrija i tolerancija u oba puta.** I DXF i DWG prolaze isti `CadConversion.MapEntity` → `SampleEllipse`, s istom matricom. Oba importera u aplikaciji koriste `ImportSettings.Default`. Tolerancija nije dio identiteta, ali je u produkciji uvijek zadana.
- **Promjena identiteta invalidira cache.** `PartFingerprintService` u otisak dijela upisuje redak identiteta (`import=…@r6…`). O tom otisku ovise spremljeni cache putanja (`PartToolpathCache.FindValid`) i `CacheKey`. Promjenom r5 → r6 prestaju vrijediti svi CAD dijelovi, i DXF i DWG.
- **Projekt bez izvorne datoteke.**
  - Geometrija se nikad ne sprema: `PartGeometryResolver` svaki put ponovno uvozi iz `SourcePath`.
  - Otisak koristi spremljeni SHA izvora, pa se može izračunati i bez datoteke.
  - Posljedica v6: takav projekt više nema važeću spremljenu putanju. Ponovna obrada javlja postojeću jasnu grešku „DXF import neuspješan", a ne tihi stari rezultat. Gubitka podataka nema.
- **Nuspojava koju moraš prihvatiti: potvrde odstupanja.** `DeviationAcknowledgedFingerprint` također ovisi o otisku, pa se potvrde operatera o odstupanju jednom poništavaju i treba ih ponovno dati. Isto se već dogodilo za DWG kod promjene a1 → a2.
- **Ponovljivost.** Isti ulaz i ista verzija daju isti izlaz; to provjeravaju R0 test determinizma i novi test.

#### 6. R0: obnova bez prikrivanja

Mijenjaju se točno 4 datoteke: `LUBANJA_sub_200x190`, `sub_93x51`, `Decorative/ellipse_arc` i `Decorative/ellipse_full`.

Format zapisa omogućuje automatsku provjeru. L1 sadrži retke `entity` (indeks, tip, sloj, handle, broj segmenata) i `seg` (vezan uz indeks entiteta). Skripta u gateu prije blagoslova provjerava:

- R0 pada **samo** na te 4 datoteke;
- u L1 se razlikuju **samo** retci `entity` i `seg` entiteta tipa ELLIPSE; upozorenja, slojevi, jedinice i svi ostali entiteti moraju biti bajtno isti;
- u L2 su broj kontura, njihove vrste i zatvorenost isti. Svaka promijenjena kontura od stare odstupa najviše koliko su odstupali stara i nova aproksimacija zajedno (≤ 0,07 mm), a ta se udaljenost mjeri.

Bilo koje drugo odstupanje znači STOP. Tek tada slijedi selektivni blagoslov (`-Only` za te 4 datoteke), zatim provjera da je ostalih 176 datoteka bajtno isto, i na kraju `git diff` u `Golden/` s točno 8 `.gz` datoteka i `baseline.tsv`.

#### 7. Opseg i gate

Nepromijenjeno od prošle verzije (§7). Dodaje se samo ovo:

- skripta za provjeru R0 razlika (u mapi `artifacts`, ne commita se);
- novi `DEGENERATE_ENTITY` razlozi za podržani raspon i za granicu od 65 536 segmenata;
- svođenje t₀ na [0, 2π).

#### Odluke za tebe

1. **σ:** prihvaćaš li točnu formulu σ_max = Q + R s gornjim dokazom i testom prema SVD-u?
2. **C6-d:** ε = tol − 2·10⁻⁶ prema §2 i §3?
3. **Podržani raspon:** |koordinata u svijetu| ≤ 10⁶ mm i σ·max(a, b) ≤ 10⁶ mm, a izvan njega `DEGENERATE_ENTITY`?
4. **Nuspojava:** jednokratno poništenje potvrda odstupanja i spremljenih putanja za sve CAD dijelove?

Common v6 ostaje NO-GO, R3-D19 c čeka, a javna distribucija je NO-GO.

---

<!-- v3: doslovni tekst -->

### Common v6 — dopuna plana, verzija 3 (§2(c), §3, §4)

Kod, testovi, R0 reference i verzije nisu dirani.

**Nalaz koji mijenja postavljanje dokaza.** .NET ne dokumentira točnost funkcija `Math.Sin`, `Math.Cos` i `Math.Atan2`. Zato:

- implementacijsko jamstvo može biti samo **uvjetno**, uz izričito navedenu pretpostavku o tim funkcijama;
- neovisni test zato mora biti **bezuvjetan**: ne smije koristiti te funkcije, ne smije dodavati „procijenjeni" iznos za zaokruživanje i, ako ne uspije dokazati granicu, mora javiti „NEDOKAZANO" (crveno), a ne zeleno.

#### §2(c) — razdvojene pogreške

##### Pretpostavke (izričite)

- **P1.** .NET koristi IEEE 754 binary64 sa zaokruživanjem na najbliže za `+ − × ÷` i `Math.Sqrt` (RyuJIT na x64/ARM64 koristi SSE2/AVX ili NEON, bez proširene x87 preciznosti). Oznaka u = 2⁻⁵³ je relativna preciznost jedne takve operacije.
- **P2.** JIT ne spaja `a*b+c` sam od sebe u FMA. Kad bi to i radio, pogreška svake operacije bila bi jednaka ili manja, pa granice ostaju valjane.
- **P3 (nije dokumentirana).** Za |x| ≤ 72π apsolutna pogreška funkcija `Math.Sin`, `Math.Cos` i `Math.Atan2` je ≤ 2⁻⁵⁰ ≈ 8,9·10⁻¹⁶. To je oko 4 ulp (ulp je razmak između susjednih brojeva s pomičnim zarezom); uobičajene implementacije postižu ≤ 1 ulp. P3 se ne može dokazati bez vlastite implementacije trigonometrije (vidi odluku O1). Test u §4 provjerava P3 na 10⁶ argumenata kao dokaz, ali ne i kao jamstvo.

##### Definicija jamstva (dopuna)

Mjeri se d_H(P̂, Ê), gdje je Ê = M̂·(C + R_α·(a·cos t, b·sin t)) + T̂ za t na luku. Oznake:

- **M̂ i T̂** su izračunata transformacija koju Common primjenjuje i na sve ostale entitete crteža.
- **C, a, b, α, t₀ i raspon** točne su realne vrijednosti iz zapisa, gdje je α = RotationDeg·π/180.

Pogreška sastavljanja transformacije (M̂ u odnosu na točan M) zajednička je cijelom crtežu: crte i lukovi pomiču se jednako kao elipsa. Zato je ona zasebna, globalna veličina (procjena ≤ 32·10⁻¹⁵ relativno pri dubini 32) i ne ulazi u tvrdnju o teselaciji. To je odluka O2.

##### Podržani raspon (izvan njega: `DEGENERATE_ENTITY` s razlogom)

- σ̂·(|C| + max(a, b)) ≤ 10⁶ mm
- |T̂| ≤ 10⁶ mm
- |start|, |end| ≤ 64π
- |RotationDeg| ≤ 720

##### Algoritamske pogreške (točna aritmetika; dokazano u v2)

| # | Izvor | Granica |
|---|---|---|
| A1 | Linearna interpolacija | ε_N = Δ²·σ·max(a, b)/8 ≤ ε, uz N prema §3 |
| A2 | Brisanje vrhova bližih od g | ≤ g·(1 + 3u), jer je i sama izračunata udaljenost zaokružena; g = 10⁻⁶ je konstanta iz koda |

##### Aritmetičke i bibliotečne pogreške (po vrhu, u svijetu, A_max = σ̂·max(a, b) ≤ 10⁶)

| # | Izvor | Uvjet | Granica (mm) |
|---|---|---|---|
| N1 | Svođenje parametra: najviše 32 perioda × \|2π − Tau\| ≤ 4,44·10⁻¹⁶, plus 6u·4π za tᵢ i raspon. Ukupno δt ≤ 2,3·10⁻¹⁴ rad | P1 | A_max·δt ≤ 2,3·10⁻⁸ |
| N2 | cos i sin od tᵢ | P3 | 2·10⁶·2⁻⁵⁰ ≤ 1,8·10⁻⁹ |
| N3 | α: pretvorba stupnjeva u radijane (\|α\| ≤ 4π, 3u·4π) i cos/sin(α) | P1, P3 | ≤ 4,8·10⁻⁹ |
| N4 | Produkti lokalne točke i dodavanje središta | P1 | ≤ 5,5·10⁻¹⁰ |
| N5 | Primjena M̂ i T̂: 2 množenja i 2 zbrajanja po koordinati | P1 | γ₃·2·10⁶ ≤ 6,7·10⁻¹⁰ |
| N6 | Samo DXF put: polarni kut → t (pretvorba, cos/sin, atan2) | P1, P3 | A_max·4·10⁻¹⁵ ≤ 4·10⁻⁹ |
| N7 | Duljina koraka: stvarni [t̂ᵢ, t̂ᵢ₊₁] ≤ Δ + 2δt. Δ je odozdo ograničen na 2,8·10⁻⁴ kad N nije 8; kad je N = 8, ε_N je zanemarivo malen | P1 | ε_N·3,3·10⁻¹⁰ ≤ 3,3·10⁻¹² |

Pomaknuti vrhovi pomiču svaku točku duljine najviše za najveći pomak vrha (konveksna kombinacija). Ukupno **δ_n ≤ 3,5·10⁻⁸; u proračunu koristim 5·10⁻⁸**.

#### §3 — C6-d potvrđen (formule i tablice nepromijenjene)

**Ukupna granica.** d_H(P̂, Ê) ≤ ε + 3,3·10⁻¹² + g·(1 + 3u) + 5·10⁻⁸ ≤ (tol − 2·10⁻⁶) + 1,06·10⁻⁶ < tol. Pod pretpostavkama P1–P3 i unutar podržanog raspona preostaje 0,94·10⁻⁶ rezerve.

**Broj segmenata.** N = max(8, ⌈raspon·√(σ̂·(1 + 10⁻¹²)·max(a, b)/(8ε))⌉), uz ε = tol − 2·10⁻⁶. Pogreška izračunatog σ̂ je ≤ γ₆ ≈ 6,7·10⁻¹⁶, a pogreška izračuna N ≤ γ₄. Oba su pokrivena faktorom (1 + 10⁻¹²).

Algoritam i ε se ne mijenjaju, pa brojke u tablicama iz v2 vrijede.

#### §4 — neovisni test, bezuvjetan

##### Aritmetika

- Intervalna aritmetika u binary64 s **vanjskim zaokruživanjem**: nakon svake operacije donja granica pomiče se `Math.BitDecrement`, a gornja `Math.BitIncrement`. Zbog P1 rezultat zaokružen na najbliži broj udaljen je najviše pola ulpa od točnog, pa interval sigurno sadrži točnu vrijednost.
- **Bez `Math.Sin`, `Math.Cos` i `Math.Atan2`.** Vlastite intervalne funkcije sin, cos i atan računaju se Taylorovim redom stupnja 25 s Lagrangeovim ostatkom, nakon svođenja argumenta. π je interval [3,141592653589793; 3,1415926535897936], dva susjedna binary64 broja.
- Intervalna knjižnica dobiva meta-test na točnim racionalnim brojevima (`BigInteger`): na 200 argumenata interval mora sadržavati točnu vrijednost.

##### Referentna krivulja

- Zadaje se točnim vrijednostima iz zapisa i istim M̂ i T̂ koje koristi implementacija. Test ih predaje preko interne točke ulaza `SampleEllipseWorld(ellipse, matrix)`, koju koristi i `MapEntity`.
- **Semantičke odluke** (puna elipsa, prazan luk) test preuzima iz dokumentiranih pravila. Ako je ulaz unutar 10⁻⁹ od praga takve odluke, rezultat je **NEDOKAZANO**.

##### Smjer elipsa → P̂

Prilagodljiva podjela [t₀, t_kraj_gornja]. Pokrivanje i nešto izvan luka je sigurno, jer samo dodaje uvjete.

- Za interval [u, v] uzmem kutije koje sigurno sadrže γ(u) i γ(v). Kvadrat udaljenosti do duljine je konveksna funkcija, pa je njegova gornja granica maksimum po kutovima kutije, izračunat egzaktno u intervalnoj aritmetici.
- **Ista duljina za oba kraja** (bilo koja, ne nužno najbliža): UB = max(d_u, d_v) + (v − u)²·M_γ/8. Ovdje je M_γ dokazana gornja granica za σ·max(a, b). Korijene računam kao `Math.Sqrt`, pa provjeravam (s·(1 + 2⁻⁴⁰))² ≥ vrijednost u intervalnoj aritmetici.
- **Različite duljine:** UB = (d_u + d_v + M_γ·(v − u))/2 (Lipschitz).
- **Uvjet prihvaćanja** provjerava se bez korijena: d² ≤ (tol − ostatak)², gdje je tol točna binary64 vrijednost postavke.

##### Smjer P̂ → elipsa

Prilagodljiva podjela svake duljine, uključujući zatvarajuću, po udjelu λ duž duljine.

- τ na krajevima bira heuristika: najbolja od 64 točke, zatim Newton, najviše 30 koraka. **Bilo koji τ daje valjanu gornju granicu**, pa višestruki najbliži parametri i neuspjela konvergencija ne mogu dati lažno zeleno, nego samo dodatno dijeljenje ili NEDOKAZANO.
- Uvjet: τ mora biti unutar luka, provjereno na donjoj granici kraja luka.
- UB = max(|x_u − γ(τ_u)|, |x_v − γ(τ_v)|) + (τ_v − τ_u)²·M_γ/8.

##### Ishodi

- **PROŠLO:** svi intervali u oba smjera su prihvaćeni. Pokrivanje je potpuno, pa je dokazano d_H ≤ tol.
- **NEDOKAZANO (crveno, s porukom):** dubina dijeljenja veća od 60, interval uži od 10⁻¹² ili semantička nejasnoća.
- **Nema dodataka za zaokruživanje**, jer su sve vrijednosti enklozije (intervali koji sigurno sadrže točnu vrijednost). Dodatak od 10⁻⁹ iz v2 je uklonjen.

##### Posebni slučajevi

- **Vrlo kratki lukovi** idu istim postupkom.
- **Brisanje vrhova** ne treba posebnu obradu, jer test mjeri stvarni P̂.
- **Višestruki najbliži parametri:** vidi gore.

##### Opseg i trajanje

- Certificirani skup: oko 30 slučajeva (omjeri osi, veličine do N ≈ 3000, lukovi, sve transformacije, oba načina zadavanja granica luka).
- Procjena: oko 100 do 200 izračuna po segmentu, oko 1 µs po izračunu, što daje ≤ 60 s.
- Širi skup ide brzim testom koji ne certificira, samo kao informacija.
- Posebni test provjerava P3 na 10⁶ argumenata u odnosu na intervalnu enkloziju.

#### Odluke za tebe

- **O1:** prihvaćaš li uvjetno implementacijsko jamstvo uz P3 (preporuka)? Druga mogućnost je vlastita sin/cos funkcija s dokazanom granicom, što je veći opseg.
- **O2:** tvrdnja o teselaciji relativno prema izračunatoj zajedničkoj transformaciji M̂ i T̂, uz zasebno navedenu globalnu pogrešku sastavljanja transformacije?
- **O3:** dopunjeni podržani raspon: |start|, |end| ≤ 64π i |RotationDeg| ≤ 720?
- **O4:** interna točka ulaza `SampleEllipseWorld` za test, te certificirani test do 60 s u gateu?

Common v6 ostaje NO-GO, R3-D19 c je na čekanju, a javna distribucija je NO-GO.

---

<!-- v4: doslovni tekst -->

### Common v6 — dopuna plana, verzija 4 (certifikacija §4 i transformacija §2(c-bis))

Kod, testovi, R0 reference i verzije nisu dirani. Algoritam teselacije i formule iz §3 se ne mijenjaju, pa tablice vrijede.

**Promjena pristupa testu.** Test u v3 trebao je intervalne sin, cos i atan u svakoj točki uzorka, s binary64 aritmetikom i usmjerenim zaokruživanjem. Taj pristup zamjenjujem jednostavnijim i strožim:

- Test radi isključivo s **točnim racionalnim brojevima** (`BigInteger`). Ne oslanja se ni na P1 ni na P3.
- Transcendentne funkcije računa **samo na tri ulazne vrijednosti**: dvije krajnje točke parametra i kut α.
- Krivulju uzorkuje **racionalnom parametrizacijom kružnice**, bez ijedne trigonometrijske funkcije.

#### §4.1 Aritmetika testa

- **Brojevi.** Svaka vrijednost je zatvoreni interval [lo, hi] čije su granice racionalni brojevi. Ulazi iz binary64 (vrhovi P̂, M̂, T̂, zapis elipse) točni su racionalni brojevi m·2^e, pa su intervali na početku širine 0.
- **Operacije** (točno u racionalnim brojevima):
  - zbrajanje: [a, b] + [c, d] = [a + c, b + d];
  - oduzimanje: [a, b] − [c, d] = [a − d, b − c];
  - množenje: [min, max] od četiri produkta krajeva, pa su predznaci obrađeni bez posebnih slučajeva;
  - kvadriranje: [0, max(a², b²)] ako interval sadrži 0, inače [min, max] kvadrata;
  - dijeljenje: samo ako djelitelj ne sadrži 0, kao množenje s [1/d, 1/c]; inače rezultat je **NEDOKAZANO**.
- **Kontrola veličine brojeva.** Nakon svake operacije donja granica zaokružuje se prema dolje (floor), a gornja prema gore (ceil), na nazivnik 2²⁰⁰. Novi interval sadrži stari, pa sadrži i točnu vrijednost.
- **Korijen** (samo ondje gdje treba): za v ≥ 0 tražim racionalni r takav da je, točno izračunato, r² ≥ v (gornja granica), odnosno r² ≤ v (donja granica). Ako takav broj ne postoji ili se provjera ne može izvesti, rezultat je NEDOKAZANO.
- **Usporedbe** (≤, uvjeti prihvaćanja) su točne racionalne usporedbe. Uvjet „ide li X sigurno ispod granice" znači hi(X) ≤ granica.

Kako je svaka operacija točna ili proširena prema van, svaki interval sigurno sadrži točnu realnu vrijednost. To slijedi indukcijom po operacijama.

#### §4.2 π bez upisanih znamenaka

π se računa Machinovom formulom: π = 16·arctan(1/5) − 4·arctan(1/239).

- Red arctan(x) = Σ (−1)ᵏ x^{2k+1}/(2k+1) za 0 < x < 1 ima članove koji alterniraju i strogo padaju. Zbroj prvih n članova i zbroj prvih n + 1 članova zato omeđuju pravu vrijednost.
- Za 1/5 uzimam 90 članova, a za 1/239 30 članova; širina je ispod 10⁻⁶⁰.
- Interval za π dobiva se intervalnim množenjem i oduzimanjem iz §4.1.
- Ugrađen je i meta-test: interval mora sadržavati poznatu racionalnu aproksimaciju 355/113 − ε... Ovo je samo dodatna provjera, ne dio dokaza; dokaz je sam postupak.

#### §4.3 sin i cos u ulaznim točkama

Ulaz je točan racionalni x (binary64 parametar ili α = RotationDeg·Π/180, gdje je Π interval za π).

1. **Svođenje argumenta.**
   - k = najbliži cijeli broj od x/(π/2), računat iz sredine intervala Π. Pogrešan k nije opasan: dokaz zahtijeva samo da je |r| ≤ 1.
   - r = x − k·Π/2, računano intervalno. Za k ≥ 0 to je [x − k·hi(Π)/2, x − k·lo(Π)/2], a za k < 0 granice zamijene mjesta.
   - Provjera: ako nije |lo(r)|, |hi(r)| ≤ 1, rezultat je NEDOKAZANO.
   - Unutar podržanog raspona (|x| ≤ 72π) širina r je najviše |k|·širina(Π)/2 < 10⁻⁵⁸.
2. **Taylorov red.** Za svaki krajnji racionalni broj ρ intervala r:
   - S_n(ρ) = Σ_{k=0}^{25} (−1)ᵏ ρ^{2k+1}/(2k+1)!, i analogno C_n za kosinus;
   - Lagrangeov ostatak |R| ≤ |ρ|^{53}/53! za sin i |ρ|^{52}/52! za cos (sve derivacije su po apsolutnoj vrijednosti ≤ 1). Za |ρ| ≤ 1 to je manje od 10⁻⁶⁸;
   - enklozija je [S_n − R̄, S_n + R̄], točno izračunata i zatim zaokružena prema van.
3. **Od krajeva do cijelog intervala.** Na [−1, 1] sin je rastuća, pa je sin(r) ⊆ [sin(lo), sin(hi)]. cos je parna i opada na [0, 1]:
   - ako r sadrži 0, cos(r) ⊆ [min(cos lo, cos hi), 1];
   - inače se uzimaju granice monotonog dijela.
4. **Kvadrant.** Prema k mod 4, sin(x) i cos(x) jednaki su ±sin r ili ±cos r. To su točne zamjene, s promjenom predznaka i zamjenom granica intervala.

**Polarni način zadavanja luka (DXF).** Za polarni kut θ parametar t zadovoljava (a·cos t, b·sin t) ∥ (cos θ, sin θ). Zato je u(t) = (b·cos θ, a·sin θ)/|(b·cos θ, a·sin θ)|. Za to treba samo sin i cos od θ (iz koraka 1–4) i korijen iz §4.1. Funkcija atan nije potrebna.

#### §4.4 Referentna krivulja

**Zapis krivulje.** Ê = { c_w + K·u : u na jediničnoj kružnici, u sektoru luka }. Pri tome je:

- K = M̂·R_α·diag(a, b), interval 2×2 matrica;
- c_w = M̂·C + T̂.

**Racionalna parametrizacija i četiri karte.**

- u(s) = ((1 − s²)/(1 + s²), 2s/(1 + s²)), za s ∈ [−½, ½] i kut θ(s) = 2·arctan s.
- Karta k (k = 0, 1, 2, 3): u = J^k·u(s), gdje je J = [[0, −1], [1, 0]] točna racionalna rotacija za 90°. Karta pokriva kutove kπ/2 ± 53,13°, pa se susjedne karte preklapaju.
- Prijelaz između karata je točan racionalni broj: s′ = u_y/(1 + u_x) za točku J⁻¹·u(s).
- Unutar karte kut raste sa s, pa luk ide u smjeru suprotnom od kazaljke sata, isto kao parametar t.

**Krajevi luka.** Iz enklozije u(t₀) dobivam s₀ = u_y/(1 + u_x), intervalno. Ovdje je 1 + u_x ≥ 1,4, pa nema dijeljenja nulom. Karta se bira tako da je s₀ unutar [−0,45; 0,45]; ako to nije moguće, rezultat je NEDOKAZANO.

- Puna elipsa pokriva sve četiri karte.
- Luk preko nule prelazi karte redom.
- Ako se enklozije krajeva preklapaju, raspon je nejasan (blizu 0 ili 2π) i rezultat je NEDOKAZANO.

**Granica druge derivacije (neovisna o dokazu implementacije).** Neka je θ(s) = 2·arctan s. Tada je θ′ = 2/(1 + s²) ≤ 2 i |θ″| = 4|s|/(1 + s²)², što za |s| ≤ ½ iznosi najviše 1,28 (funkcija raste do 1/√3 > ½).

- Iz u″ = θ″·(−sin, cos) − θ′²·(cos, sin) slijedi |u″|² = θ″² + θ′⁴ ≤ 1,6384 + 16 < (17/4)².
- Dakle |d²γ/ds²| ≤ B = (17/4)·‖K‖, gdje je ‖K‖ ≤ ‖K‖_F gornja granica iz §4.1 (Frobeniusova norma po apsolutnim granicama elemenata).

Implementacijska granica σ·max(a, b) i jednoliki korak po t ovdje se **nigdje ne koriste**.

#### §4.5 Prihvaćanje i potpunost pokrivanja

**Lema** (standardna analiza). Neka je e: [p, q] → ℝ² dvaput derivabilna i |e″| ≤ B. Tada za svaki s ∈ [p, q] vrijedi |e(s)| ≤ max(|e(p)|, |e(q)|) + (q − p)²·B/8.

Dokaz: e = L + r, gdje je L linearna interpolacija. Norma je konveksna, pa je |L(s)| ≤ max |e| na krajevima. Ostatak r je nula na krajevima i ima r″ = e″; skalarna lema primijenjena na ⟨r, w⟩, uz w = r(s)/|r(s)|, daje |r(s)| ≤ (q − p)²·B/8.

**Smjer elipsa → P̂.** Za interval [s_u, s_v] u jednoj karti:

1. Za oba kraja uzimam proizvoljne točke q_u i q_v na **istoj** duljini P̂: q = pᵢ + μ·(pᵢ₊₁ − pᵢ), uz racionalni μ ∈ [0, 1] (provjereno točno).
2. Neka je e(s) = γ(s) − ℓ(s), gdje je ℓ linearna veza od q_u do q_v. Taj spoj leži na duljini, dakle na P̂, a e″ = γ″.
3. Iz leme slijedi dist(γ(s), P̂) ≤ |e(s)| ≤ max(|e(s_u)|, |e(s_v)|) + (s_v − s_u)²·B/8.
4. Interval je **prihvaćen** ako je točno hi(|e(s_u)|²) ≤ (tol − ostatak)² i isto za s_v, uz tol − ostatak ≥ 0.
5. Ako je izbor duljine loš, uvjet samo ne prolazi i interval se dijeli. Sigurnost dokaza ne ovisi o izboru.

**Smjer P̂ → elipsa.** Za svaku duljinu P̂, uključujući zatvarajuću, i interval [λ_u, λ_v]:

1. Biram racionalne s_u i s_v u istoj karti i točno provjerim da su unutar luka: s ≥ hi(s₀) i s ≤ lo(s₁).
2. Neka je s(λ) linearan. Tada je |x(λ) − γ(s(λ))| ≤ max(rubne vrijednosti) + (s_v − s_u)²·B/8, jer je x linearan, a d²/dλ² γ(s(λ)) = γ″·(ds/dλ)².
3. Budući da je dist(x, Ê) ≤ |x − γ(s)| za **svaki** s na luku, sigurnost ne ovisi o tome kako su s_u i s_v odabrani.

**Uloga Newtonove metode.** Newton (i odabir najbližeg parametra) samo predlaže racionalne brojeve s i μ. Svaki prijedlog prolazi točnu provjeru pripadnosti luku ili duljini. Loš prijedlog može uzrokovati samo dodatno dijeljenje ili NEDOKAZANO, nikada lažno zeleno. Višestruki najbliži parametri obrađuju se na isti način.

**Potpunost pokrivanja.** Prihvaćeni intervali moraju se dodirivati točno istim racionalnim granicama i pokrivati:

- [lo(s₀), hi(s₁)] po kartama, za smjer elipsa → P̂ (pokrivanje i nešto izvan luka samo dodaje uvjete);
- [0, 1] za svaku duljinu P̂.

Tada vrijedi sup_{y∈Ê} dist(y, P̂) ≤ tol i sup_{x∈P̂} dist(x, Ê) ≤ tol, što zajedno daje d_H ≤ tol za cijeli luk i sve duljine, ne samo za uzorkovane točke.

**Ishodi.**

- **PROŠLO:** svaki interval u oba smjera je prihvaćen i pokrivanje je potpuno.
- **NEDOKAZANO (crveno, s razlogom):** dijeljenje dublje od 60 razina, interval uži od 2⁻⁶⁰, |r| > 1 pri svođenju, dijeljenje intervalom koji sadrži 0, neuspjela provjera korijena, nejasan raspon luka ili semantička odluka unutar 10⁻⁹ od praga.

Test **ne dodaje nikakvu rezervu za zaokruživanje**, jer zaokruživanja u njemu nema.

**Neovisnost.** Test koristi drukčiju parametrizaciju (racionalnu, po s), drukčiju granicu druge derivacije (17/4·‖K‖_F) i točnu aritmetiku. Od implementacije preuzima samo spremljene vrhove P̂ i M̂, T̂ koje joj je sam predao.

#### §2(c-bis) Globalna pogreška transformacije

Ova pogreška **nije** dio bezuvjetnog jamstva i prikazuje se zasebno. Granica vrijedi uz pretpostavke:

- P1 i P3 (iz v3);
- svaka razina sastavljanja je translacija, mjerilo (sx, sy), rotacija s |kut| ≤ 720° i ponovno translacija, s položajima i baznim točkama ≤ 10⁶ mm;
- dubina d ≤ 32, a jedinice i OCS ulaze kao još dvije razine bez pogreške rotacije.

**Linearni dio.** Sastavlja se kao umnožak matrica, svaka s dva umnoška i jednim zbrojem po elementu. Standardna analiza umnoška daje, po elementima apsolutno:

|M̂ − M| ≤ γ_{3d}·|A₁|…|A_d| + Σ (pogreška rotacije razine i)·∏ ostalih |A_j|.

**Rotacija jedne razine.** Pretvorba stupnjeva u radijane (|kut| ≤ 4π) daje ≤ 2u·4π ≈ 2,8·10⁻¹⁵, a cos i sin prema P3 još ≤ 2⁻⁵⁰. Ukupno ≤ 3,7·10⁻¹⁵ po elementu.

**Rast kroz razine.** Za |R| = [[|c|, |s|], [|s|, |c|]] vrijedi ‖|R|‖₂ = |c| + |s| ≤ √2. Zato je

‖M̂ − M‖₂ / ∏ max(|sx|, |sy|) ≤ (γ_{3d} + d·3,7·10⁻¹⁵)·2^{d/2}.

| Dubina d | Relativna granica | Na koordinatama do 10⁶ mm | Translacija T̂ (analogno) |
|---|---|---|---|
| 1 | ≤ 6,1·10⁻¹⁵ | ≤ 6·10⁻⁹ mm | ≤ 3·10⁻⁹ mm |
| 3 | ≤ 3,3·10⁻¹⁴ | ≤ 3·10⁻⁸ mm | ≤ 1,5·10⁻⁸ mm |
| 32 | ≤ 7,5·10⁻⁹ (najgori slučaj) | **≤ 7,5·10⁻³ mm** | ≤ 3,8·10⁻³ mm |

Za d = 32 to je stroga, ali vrlo pesimistična gornja granica.

**Zaključak.** Za plitke blokove (d ≤ 3) granica je zanemariva. Za najveću dubinu dokaziva granica nije dovoljno mala da bi se mogla nazvati jamstvom prema idealnoj CAD geometriji. U planu je zato zapisana kao **uvjetna granica izvan jamstva teselacije**.

Ista M̂ i T̂ primjenjuju se na sve entitete istog puta umetanja, pa međusobni odnos geometrije unutar bloka čuva tu istu, zajedničku pogrešku.

#### Sažetak promjena u odnosu na v3

| Područje | Promjena |
|---|---|
| Test | Bezuvjetan, točna racionalna aritmetika; bez `Math.Sin`, `Math.Cos` i `Math.Atan2` i bez pretpostavki P1 i P3 |
| π | Iz Machinove formule, ne iz upisanih znamenaka |
| Trigonometrija | Samo u 3 ulazne točke, s dokazanim ostatkom |
| Uzorkovanje krivulje | Racionalna parametrizacija s vlastitom granicom druge derivacije |
| Pogreška transformacije | Odvojena; za d ≤ 3 dokaziva i zanemariva, za d = 32 samo pesimistična granica, izvan jamstva |
| Algoritam, ε, N, tablice | Nepromijenjeni |
| Trajanje testa | Procjena 20–40 s. Ako prijeđe 60 s, smanjujem broj slučajeva, nikad strogost pravila |

Common v6 ostaje NO-GO, a R3-D19 c i javna distribucija su na čekanju.

---

<!-- v5: doslovni tekst -->

### Common v6 — dopuna plana, verzija 5 (§4.3, §4.4, §4.5, §2(c-bis))

Kod, testovi, R0 reference i verzije nisu dirani. Algoritam, formula za N, ε i tablice nisu promijenjeni.

#### §4.3 — svođenje argumenta i kvadrant

Za točku 1 mislim da u postupku nema praznine, ali je u v4 bila loše obrazložena. Ovdje je točna tvrdnja s dokazom, a postupak sam usput pojednostavio.

**Tvrdnja.** Za svaki cijeli broj k i svaki realni x neka je r = x − kπ/2 (s točnim π). Tada vrijedi:

| k mod 4 | sin x | cos x |
|---|---|---|
| 0 | sin r | cos r |
| 1 | cos r | −sin r |
| 2 | −sin r | −cos r |
| 3 | −cos r | sin r |

**Dokaz.** Adicijski teorem daje sin(r + kπ/2) = sin r·cos(kπ/2) + cos r·sin(kπ/2), a cos(kπ/2) i sin(kπ/2) za cijeli k poprimaju točno vrijednosti iz {0, ±1}. Tablica slijedi za **svaki** cijeli k, a ne samo za „ispravan". ∎

Zato ne postoji pogrešan kvadrant koji bi trebalo isključiti. Potrebna su samo dva uvjeta, i oba se provjeravaju:

- **k je cijeli broj.** Dobiva se kao `BigInteger`, zaokruživanjem sredine intervala x/(Π/2). Sredina služi samo tome da r bude malen.
- **Interval r sadrži točnu vrijednost x − kπ/2.** Taj interval je [x − k·hi(Π)/2, x − k·lo(Π)/2] za k ≥ 0, a za k < 0 granice zamijene mjesta. Točni π leži u Π, pa točni r leži u intervalu.

**Enklozija bez monotonosti** (zamjenjuje korak 3 iz v4). Neka je ρ_m racionalna sredina intervala r, a w njegova polovična širina.

- Taylorov ostatak |R_n(ρ)| ≤ |ρ|^{2n+3}/(2n+3)! vrijedi za **svaki** realni ρ, jer su sve derivacije sinusa i kosinusa po apsolutnoj vrijednosti ≤ 1.
- sin i cos su 1-Lipschitzove funkcije, pa za svaki ρ ∈ r vrijedi |sin ρ − sin ρ_m| ≤ w.
- Enklozija je zato [S_n(ρ_m) − R̄ − w, S_n(ρ_m) + R̄ + w], i jednako za kosinus.

Uvjet |r| ≤ 1 više ne služi ispravnosti, samo malenoj vrijednosti ostatka. Ako je |r| > 2, rezultat je NEDOKAZANO, jer bi enklozija bila preširoka.

#### §4.4 — formalno pokrivanje luka

**Relativni kut.** Luk zapisujem relativno prema početku, pa početak uvijek leži točno na kutu 0:

γ(φ) = c_w + K′·w(φ), gdje je w(φ) = (cos φ, sin φ), φ ∈ [0, Φ], a K′ = M̂·R_α·diag(a, b)·R(t₀).

R(t₀) je rotacija čiji su elementi enklozije iz §4.3.

**Kraj luka bez dijeljenja s 2π.** Za kraj luka trebam samo vektor (cos Φ, sin Φ):

- **Parametarski način:** računam (cos x, sin x) za x = t₁ − t₀ točno racionalno, prema §4.3. Φ definiram kao jedinstveni kut u (0, 2π] s tim kosinusom i sinusom, što je upravo značenje „mod 2π". Za punu elipsu (prema semantičkoj odluci) Φ = 2π.
- **Polarni način:** cos Φ = u₀·u₁ i sin Φ = u₀ × u₁, iz enklozija vektora u₀ i u₁.

**Karte.** Karta j (j = 0 … 4) pokriva kutove φ = jπ/2 + 2·arctan s, za s ∈ [−σ*, σ*], uz σ* = 21/50 = 0,42. Točka je w = J^j·u(s), gdje je u(s) = ((1 − s²)/(1 + s²), 2s/(1 + s²)), a J rotacija za 90°. Kako je J⁴ = I, karta 4 opisuje iste točke kao karta 0, ali za kutove oko 2π.

**Lema K1.** Polovica širine karte je β′ = 2·arctan(0,42) > π/4.

*Dokaz:* uvjet je ekvivalentan s 0,42 > tan(π/8) = √2 − 1, odnosno 1,42² = 2,0164 > 2. To je točna racionalna nejednakost. Susjedne karte se zato preklapaju, a njih pet pokriva [−β′, 2π + β′]. ∎

**Pripadnost karti (točna racionalna provjera).** Za vektor (c, s) relativnog kuta ψ = Φ − jπ/2 vrijedi (c, s) = J^{−j}·(cos Φ, sin Φ), a J^{−j} samo zamijeni koordinate i predznake. Pri tome:

- |ψ| ≤ β′ (do višekratnika 2π) ako i samo ako je c ≥ cos β′ = (1 − 0,42²)/(1 + 0,42²) = 0,7008/1,1764, što je racionalni broj;
- tada je s_Φ^{(j)} = s/(1 + c), uz 1 + c ≥ 1,59 (provjereno u istom koraku).

**Odabir karte jΦ.**

1. Određujem skup karata j ∈ {1, 2, 3} za koje se pripadnost točno potvrdi.
2. Kartu 0 i kartu 4 razlikujem po predznaku: Φ ∈ (0, β′] znači sin Φ > 0 i karta 0; Φ ∈ [2π − β′, 2π] znači sin Φ ≤ 0 i karta 4.
3. jΦ je najmanja karta u kojoj je pripadnost potvrđena.
4. Ako enklozija sin Φ sadrži 0, a luk nije pun, raspon je blizu 0 ili 2π i rezultat je **NEDOKAZANO**.
5. NEDOKAZANO je i kad nijedna karta nije potvrđena (enklozija je preširoka).

**Komadi za smjer elipsa → P̂** (smiju malo prelaziti luk). Za j = 0 … jΦ:

- lijeva granica je 0 za j = 0, a −0,42 za j ≥ 1;
- desna granica je hi(s_Φ^{(jΦ)}) za j = jΦ;
- za j = jΦ − 1, ako je pripadnost Φ toj karti potvrđena, desna granica je hi(s_Φ^{(jΦ−1)}); inače 0,42;
- za ostale j desna granica je 0,42.

**Komadi za smjer P̂ → elipsa** (moraju biti unutar luka). Isto kao gore, ali desne granice su lo(s_Φ) umjesto hi(s_Φ), a lijeva granica je 0 za j = 0 (početak je točno na s = 0).

**Lema K2 (pokrivanje).** Komadi za smjer elipsa → P̂ pokrivaju [0, Φ], a komadi za smjer P̂ → elipsa sadržani su u [0, Φ].

*Dokaz:* uzmimo φ ∈ [0, Φ] i neka je j* = ⌊(φ + π/4)/(π/2)⌋, pa je |φ − j*π/2| ≤ π/4 < β′ (K1).

- **Ako je j* ≤ jΦ − 1:** tada je φ ≤ j*π/2 + π/4. Za j* < jΦ − 1 komad j* pokriva cijelu kartu. Za j* = jΦ − 1 komad je skraćen samo na Φ ≥ φ.
- **Ako je j* ≥ jΦ:** tada vrijedi jΦπ/2 − π/4 ≤ φ ≤ Φ ≤ jΦπ/2 + β′, pa φ leži u karti jΦ, između njezina početka i Φ.
- **φ = 0** leži u komadu 0, a **Φ = 2π** u komadu 4 (s = 0).

Za drugi smjer: komadi za j ≥ 1 počinju na kutu jπ/2 − β′ ≥ π/2 − 0,7952 > 0. Završavaju na kutu ≤ Φ jer koriste lo(s_Φ), ili jer je pripadnost Φ karti točno isključena, što zbog j < jΦ znači da je Φ iznad cijele karte. ∎

**Prijelazi između karata** nisu potrebni kao formula. Svaki komad se računa neovisno u svojoj karti, a K2 dokazuje da nema praznina. Preklapanja su dopuštena: u smjeru elipsa → P̂ samo dodaju uvjete, a u smjeru P̂ → elipsa svaka točka komada pripada luku.

#### §4.5 — leme i potpuni kriteriji prihvaćanja

**Skalarna lema S.** Neka je f ∈ C²[p, q], f(p) = f(q) = 0 i |f″| ≤ B. Tada za svaki s* ∈ [p, q] vrijedi |f(s*)| ≤ B·(s* − p)(q − s*)/2 ≤ B·(q − p)²/8.

*Dokaz:* za s* ∈ (p, q) odaberem c tako da g(s) = f(s) − c·(s − p)(s − q) zadovoljava g(s*) = 0. Tada g ima tri nultočke (p, s*, q). Po Rolleovu teoremu, primijenjenom dvaput, postoji ξ s g″(ξ) = 0, odnosno f″(ξ) = 2c. Slijedi |f(s*)| = |c|·(s* − p)(q − s*) ≤ (B/2)·(s* − p)(q − s*). ∎

**Vektorska lema V.** Neka je e: [p, q] → ℝ² iz C² i |e″| ≤ B na [p, q]. Tada za svaki s* vrijedi |e(s*)| ≤ max(|e(p)|, |e(q)|) + B·(q − p)²/8.

*Dokaz:*

1. Neka je L linearna interpolacija između e(p) i e(q), a r = e − L. Tada je r(p) = r(q) = 0 i r″ = e″.
2. L(s*) je konveksna kombinacija vektora e(p) i e(q). Norma je konveksna, pa je |L(s*)| ≤ max(|e(p)|, |e(q)|).
3. **Fiksiram s*.** Ako je r(s*) = 0, tvrdnja vrijedi. Inače neka je w = r(s*)/|r(s*)| **konstantan** vektor (izabran jednom, za taj s*). Funkcija f(s) = ⟨r(s), w⟩ je skalarna i iz C², f(p) = f(q) = 0, a |f″(s)| = |⟨r″(s), w⟩| ≤ |r″(s)| ≤ B za svaki s.
4. Lema S daje |r(s*)| = f(s*) ≤ B·(q − p)²/8.
5. To vrijedi za svaki s*, pa |e| ≤ |L| + |r| daje tvrdnju. ∎

Ovisnost vektora w o točki s* nije problem: za svaku točku dokaz se provodi posebno, a unutar njega je w konstantan.

**Granica B.** |γ″(s)| ≤ ‖K′‖·|u″(s)| ≤ hi(‖K′‖_F)·17/4 =: B̄, na cijelom komadu jer je |s| ≤ 0,42 < ½ (granica za u″ iz v4). Matrica J^j je ortogonalna, pa ne mijenja normu. Točna matrica K′ leži u intervalnoj, pa je hi Frobeniusove norme gornja granica.

**Kriterij E (smjer elipsa → P̂).** Interval [p, q] unutar komada karte j **prihvaćen je ako i samo ako** su ispunjena sva četiri uvjeta:

- **(E1)** zadani su indeks i duljine P̂ i racionalni μ_p, μ_q ∈ [0, 1], s točkama q_p = p_i + μ_p·(p_{i+1} − p_i) i q_q analogno;
- **(E2)** rem = (q − p)²·B̄/8, točno izračunat;
- **(E3)** tol − rem ≥ 0, točno;
- **(E4)** hi(|γ(p) − q_p|²) ≤ (tol − rem)² i hi(|γ(q) − q_q|²) ≤ (tol − rem)².

*Posljedica:* za e = γ − ℓ, gdje je ℓ linearna veza od q_p do q_q, vrijedi ℓ([p, q]) ⊆ duljina i ⊆ P̂ te e″ = γ″. Lema V daje dist(γ(s), P̂) ≤ |e(s)| ≤ (tol − rem) + rem = tol za svaki s ∈ [p, q].

**Kriterij P (smjer P̂ → elipsa).** Za duljinu i (uključujući zatvarajuću), x(λ) = p_i + λ·(p_{i+1} − p_i) i interval [λ_a, λ_b] ⊆ [0, 1], interval je **prihvaćen ako i samo ako**:

- **(P1)** zadani su s_a, s_b ∈ komad karte j za smjer P̂ → elipsa, provjereno točno;
- **(P2)** rem = (s_b − s_a)²·B̄/8;
- **(P3)** tol − rem ≥ 0;
- **(P4)** hi(|x(λ_a) − γ(s_a)|²) ≤ (tol − rem)², i isto za b.

*Posljedica:* neka je s(λ) afina funkcija sa s(λ_a) = s_a i s(λ_b) = s_b. Komad je interval, pa je s(λ) unutar njega, a γ(s(λ)) leži na luku (K2). Za g(λ) = x(λ) − γ(s(λ)) vrijedi g″(λ) = −γ″(s(λ))·(s_b − s_a)²/(λ_b − λ_a)². Lema V na [λ_a, λ_b] daje dodatak (λ_b − λ_a)²/8 · B̄·(s_b − s_a)²/(λ_b − λ_a)² = (s_b − s_a)²·B̄/8, upravo rem iz (P2). Zato je dist(x(λ), Ê) ≤ |g(λ)| ≤ tol. Za s_a = s_b dodatak je 0.

**Ista formula u testu.** Test koristi **točno** rem iz (E2) i (P2). Nema varijante u varijabli λ; zato se faktor (ds/dλ)² skraćuje. U certifikatoru je to jedna funkcija, a meta-test to provjerava na ručno izračunatim primjerima.

**Konačni kriterij PROŠLO.**

1. Za svaki komad, u svakoj karti, prihvaćeni intervali u smjeru elipsa → P̂ dodiruju se istim racionalnim granicama i pokrivaju cijeli komad.
2. Za svaku duljinu P̂ prihvaćeni intervali u smjeru P̂ → elipsa pokrivaju [0, 1].
3. Iz K2, E i P slijedi sup_{y∈Ê} dist(y, P̂) ≤ tol i sup_{x∈P̂} dist(x, Ê) ≤ tol, dakle d_H(P̂, Ê) ≤ tol.

Svaki drugi ishod, uključujući NEDOKAZANO iz §4.3 i §4.4, daje crveni test.

**Uloga Newtonove metode.** Newton i heuristike samo predlažu i, μ i s. Svaki prijedlog prolazi točne provjere (E1), (P1) i (E3)/(E4) ili (P3)/(P4). Loš prijedlog može samo pokvariti prihvaćanje, a tada slijedi dijeljenje intervala i na kraju NEDOKAZANO.

#### §2(c-bis) — status granice transformacije

Prihvaćam primjedbu. U v4 sam tablicu nazvao „strogom gornjom granicom", a model translacija i međurezultata nisam izveo, pa je to bila preuranjena tvrdnja.

Novi status:

- Tablica iz v4 ostaje u planu označena kao **„procjena (nedokazana)"**.
- Nije dio jamstva teselacije i nigdje se ne navodi kao certificirana.
- Strogi dokaz granice za translacijski dio može doći kao zasebna, buduća stavka, ako ti to bude potrebno. Do tada vrijedi samo jamstvo prema M̂ i T̂ (odluka O2).

#### Što se nije promijenilo

Algoritam teselacije, N, ε, rezerva, podržani raspon, tablice, verzioniranje, R0 postupak i opseg ostaju kao u v2–v4.

Common v6 ostaje NO-GO, R3-D19 c čeka, a javna distribucija je NO-GO.

---

<!-- v6: doslovni tekst -->

### Common v6 — dopuna plana, verzija 6 (§4.3, §4.4, §4.5)

Kod, testovi, R0 reference i verzije nisu dirani. Algoritam, N, ε, tablice, verzioniranje i R0 postupak su nepromijenjeni. §2(c-bis) ostaje kao „procjena (nedokazana)". Jamstvo se u dokumentaciji i u ispisu testa navodi isključivo prema izračunatoj transformaciji M̂ i T̂.

#### §4.3 — preciziranje

**Taylorovi polinomi s točnim stupnjevima** (konstante imenovane u kodu; ista funkcija računa polinom i ostatak):

- Sinus: S(ρ) = Σ_{k=0}^{25} (−1)ᵏ ρ^{2k+1}/(2k+1)!. To je 26 članova, najviši stupanj 51. Isti polinom je i Taylorov polinom stupnja 52 (član stupnja 52 je 0), pa je Lagrangeov ostatak **|R| ≤ |ρ|⁵³/53!**.
- Kosinus: C(ρ) = Σ_{k=0}^{25} (−1)ᵏ ρ^{2k}/(2k)!. To je 26 članova, najviši stupanj 50, a ujedno Taylorov polinom stupnja 51, pa je **|R| ≤ |ρ|⁵²/52!**.
- Meta-test: enklozije za n = 25 i n = 30 moraju se preklapati.

**Ulaz x je uvijek interval [x_lo, x_hi].** Točan racionalni broj je samo poseban slučaj širine 0. Na primjer, α = RotationDeg·Π/180 je interval jer Π nosi širinu.

1. k = cijeli broj (`BigInteger`) najbliži sredini od x/(Π/2). Sredina služi samo da r bude malen.
2. r = x − k·Π/2 računa se **intervalno nad cijelim x i cijelim Π**. Kako vrijedi x_točan ∈ x i π ∈ Π, točni r leži u dobivenom intervalu.
3. ρ_m je sredina, a w polovična širina **cijelog** intervala r, dakle uključuje i širinu od x.
4. Enklozija je [S(ρ_m) − R̄(ρ_m) − w, S(ρ_m) + R̄(ρ_m) + w], i analogno za cos.
   - **Opravdanje:** za svaki ρ ∈ r, pa i za točni, vrijedi |sin ρ − sin ρ_m| ≤ w (Lipschitz) i |sin ρ_m − S(ρ_m)| ≤ R̄(ρ_m).
5. Kvadrantna tablica iz v5 (vrijedi za svaki cijeli k). Ako je |r| > 2, rezultat je NEDOKAZANO, samo zbog širine enklozije.

#### §4.4 — ispravak konstante i pokrivanje

##### Ispravak

Pogreška u v5 je stvarna i ozbiljna, hvala što si je uočio. Ispravno:

cos β′ = (1 − σ*²)/(1 + σ*²) = 0,8236/1,1764 = **2059/2941** ≈ 0,700102.

Moj brojnik 0,7008 dao bi cos β′ ≈ 0,5957, dakle prepoznavao bi pripadnost karti za preširok raspon. Konstanta u kodu je točni razlomak 2059/2941. Meta-test provjerava da je 2059·11764 = 2941·8236 i da ostale granice iz nje proizlaze.

##### K1, ponovno provjerena

β′ = 2·arctan(0,42) > π/4, što je ekvivalentno s cos β′ < cos(π/4) = √2/2, odnosno (2059/2941)² < 1/2, odnosno 2·2059² < 2941².

- To je 8 478 962 < 8 649 481, točna cjelobrojna nejednakost. ∎
- Rezerva je cos(π/4) − cos β′ ≈ 0,00700. Kut najbliže karte uvijek je ≤ π/4, pa je za enklozije uže od 0,007 pripadnost toj karti uvijek odlučiva.

##### Pripadnost karti: tri ishoda

Za relativni vektor (c, s) = J^{−j}·(cos Φ, sin Φ) (enklozija točnog jediničnog vektora; točno vrijedi |ψ| ≤ β′ ⇔ c ≥ cos β′):

| Ishod | Uvjet |
|---|---|
| **UNUTRA** (dokazano) | lo(c) ≥ 2059/2941 |
| **VANI** (dokazano) | hi(c) < 2059/2941 |
| **NEODLUČIVO** | inače; nikad se ne koristi kao dokaz ni jednog ni drugog |

Karte 0 i 4 imaju isti relativni vektor („područje 0/4"). Razlikuju se samo kad je to područje UNUTRA:

- lo(sin Φ) > 0 znači kartu 0;
- hi(sin Φ) < 0 znači kartu 4;
- ako enklozija sin Φ sadrži 0 i luk nije pun, rezultat je NEDOKAZANO.

**Zašto je to pravilo ispravno samo ovdje:** UNUTRA za područje 0/4 znači c ≥ 0,7, pa je Φ blizu 0 ili 2π, nikako blizu π. Za Φ = π relativni vektor za j = 2 je (1, 0): karta 2 je UNUTRA, karta 1 ima c = 0 i VANI je, a pravilo s predznakom sinusa se ne primjenjuje. Odbacivanje iz v5 je uklonjeno.

##### Odabir karte jΦ

- Skup kandidata C čine:
  - sve karte j ∈ {1, 2, 3} koje su UNUTRA;
  - karta 0 ili karta 4 prema pravilu za područje 0/4.
- jΦ = min C.
- Ako je C prazan, ili je područje 0/4 NEODLUČIVO dok bi moglo odrediti minimum, rezultat je NEDOKAZANO.
- Puna elipsa ima jΦ = 4, sa s_Φ^{(4)} = 0 točno.

##### Kraj luka u karti jΦ

Iz UNUTRA slijedi lo(c) ≥ 0,7, pa je 1 + c ≥ 1,7 i dijeljenje je sigurno. Tada je s_Φ^{(jΦ)} = s/(1 + c), intervalno. Ako je hi(|s_Φ|) > ½, rezultat je NEDOKAZANO, jer granica B vrijedi samo za |s| ≤ ½.

##### Komadi (j = 0 … jΦ)

| Komad | Smjer elipsa → P̂ (smije biti nadskup) | Smjer P̂ → elipsa (mora biti podskup) |
|---|---|---|
| j = jΦ | [L_j, hi(s_Φ)] | [L_j, min(lo(s_Φ); 0,42)] |
| j = jΦ − 1 (ako postoji) | [L_j; 0,42], **samo ako je karta jΦ − 1 VANI**; ako je NEODLUČIVO, NEDOKAZANO | isto |
| j < jΦ − 1 | [L_j; 0,42] | isto |

Ovdje je L₀ = 0 (početak luka je točno u s = 0), a L_j = −0,42 za j ≥ 1.

Karta jΦ − 1 nikad nije UNUTRA, jer bi inače ona bila minimum skupa C. Zato su moguća samo dva ishoda: VANI ili NEODLUČIVO.

##### K2, ponovno provjerena

**Činjenica F.** Φ ∈ karta jΦ znači jΦπ/2 − β′ ≤ Φ ≤ jΦπ/2 + β′.

1. **j < jΦ − 1:** gornji kut karte j je jπ/2 + β′ ≤ (jΦ − 2)π/2 + β′. Iz F je to < jΦπ/2 − β′ ≤ Φ, jer vrijedi π − 2β′ ≈ 1,55 > 0. Cijela karta leži ispod Φ, bez dodatne provjere.
2. **j = jΦ − 1, karta VANI:** iz F je Φ > (jΦ − 1)π/2 − β′, a VANI isključuje |Φ − (jΦ − 1)π/2| ≤ β′. Dakle Φ > (jΦ − 1)π/2 + β′, pa cijela karta leži ispod Φ.
3. **Donja strana:** za j ≥ 1 donji kut je jπ/2 − β′ ≥ π/2 − 0,7953 > 0. Komad 0 počinje točno u φ = 0.
4. **Kraj u karti jΦ:** s je monoton u kutu, pa interval [L_j, lo(s_Φ)] leži na kutovima ≤ Φ, a [L_j, hi(s_Φ)] pokriva sve kutove ≤ Φ unutar te karte.
5. **Pokrivanje** (smjer elipsa → P̂): uzmimo φ ∈ [0, Φ] i najbližu kartu j* (|φ − j*π/2| ≤ π/4).
   - Ako je j* ≤ jΦ − 1, cijela karta j* je komad, prema točkama 1 i 2.
   - Ako je j* ≥ jΦ, onda je φ ≥ jΦπ/2 − π/4 > jΦπ/2 − β′ i φ ≤ Φ, pa je φ u karti jΦ, ispod Φ (točka 4).
   - Ako je jΦ = 0, onda je φ ∈ [0, Φ] ⊆ komad 0.
6. **Podskup** (smjer P̂ → elipsa) slijedi iz točaka 1–4. ∎

#### §4.5 — preciziranja kriterija E i P

**(E1′)** q_p i q_q leže **na istoj duljini** i P̂: q_p = p_i + μ_p·(p_{i+1} − p_i) i q_q = p_i + μ_q·(p_{i+1} − p_i), s istim i i racionalnim μ_p, μ_q ∈ [0, 1], provjereno točno. Samo tada linearni spoj ℓ ostaje na toj duljini, dakle na P̂.

**(E4′ i P4′) Gornja granica kvadrata udaljenosti.** Razlika se računa intervalno:

- za smjer elipsa → P̂: D = γ(p) − q_p, gdje je γ(p) = c_w + K′·J^j·u(p), sve intervalno;
- za smjer P̂ → elipsa: D = x(λ_a) − γ(s_a).

Iz toga je hi(|D|²) = hi(D_x²) + hi(D_y²), uz intervalno kvadriranje: ako interval sadrži 0, rezultat je [0, max(lo², hi²)], inače [min, max]. **Sredine se nigdje ne koriste.**

Uvjet prihvaćanja je točan: hi(|D|²) ≤ (tol − rem)², uz prethodno točno provjereno tol − rem ≥ 0.

**B̄** = hi(Σ max(|lo|, |hi|)² po elementima matrice K′)^{1/2}·17/4, s korijenom zaokruženim prema gore (provjera kvadriranjem). K′ uključuje i enkloziju R(t₀).

Common v6 ostaje NO-GO, R3-D19 c čeka, a javna distribucija je NO-GO.
