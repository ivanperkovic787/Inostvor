# N5.7 — ZAKLJUČAK INVENTARA: pretraga NFP raspoređivača

Status: **inventar zatvoren**. Datum: 2026-09-30. **Samo čitanje i mjerenje — nema produkcijske promjene.**
Artefakti: `artifacts/nfp-spike/N5-7-PRETRAGA-INVENTAR.md`, `N5-7-PRETRAGA-PO-KOMADU.csv`
(`NfpSearchProbeTests`, trait `Mjerenje`, jedno pokretanje, NFP parovi C1).

---

## 1. Metoda

- **M1 — sonda**: 1:1 testni prijepis `NfpSheetArrangeStrategy.Arrange` s brojačima i štopericom po fazi.
  **Gate PROŠAO**: identičan raspored kao produkcija (kut i položaj na rešetki 1e-4 za svaki `Placement.Id`, isti
  ishod) u svim skupovima (sub + fi55, K = katalog 10 × 4, D = DXFPAR) i oba načina predfiltra.
- **M2 — mjere** po fazi i po komadu; **M3 — predfiltar ON/OFF** samo u sondi.
- **Profiler** (`dotnet-trace`, uzorkovanje niti) nad PRODUKCIJSKIM `Arrange` (K + sub + fi55, po 3×) — neovisna
  kontrola vremena.

Faze po komadu i kutu: **1** NFP-ovi · **2a** vrhovi NFP-ova · **2b** NFP × rub IFP-a · **2c** NFP × NFP presjeci ·
**3** dedup + sort · **4** valjanost (redom do prvog valjanog kandidata).

## 2. Nalazi (izmjereno)

| skup | 2c | 4 | ostalo |
|---|---|---|---|
| sub + fi55 | 94 % (2,1 s) | 1 % | 5 % |
| K | 64 % (13,3 s) | 35 % (7,3 s) | 1 % |
| D | 99 % (4,1 s) | < 1 % | < 1 % |

- **2c na K**: 19 760 parova → 4 737 kroz AABB → **182 M testova presjeka bridova → 9 402 točke** (jedna točka na
  ~19 400 testova). Od provjerenih kandidata samo 2,8 % dolazi iz 2c.
- **Faza 4 na K**: provjerava se **83 %** kandidata prije prvog valjanog (lim se puni odozdo, najniži kandidati su
  zauzeti).
- **Rast (K)**: vrijeme po komadu 0,28 s (k = 10) → 1,28 s (k = 38); parovi ~k², kroz AABB ~20 %.
- **M3**: predfiltar ON/OFF daje **identičan raspored** — samo siguran performance filter, ne dio semantike.
  Na K odbacuje 76 % parova, testove bridova smanjuje 4× (726 M → 182 M), 2c 53,4 s → 13,3 s.
- **Profiler** (preračunato na nit koja izvodi `Arrange`): 2c ~74 %, faza 4 ~25 % (M2 za isti skup K + sub + fi55:
  68 : 32) — neovisna potvrda. Unutar 2c 95 % je `LineLineIntersection.TryIntersect` (čista aritmetika po testu);
  unutar faze 4 ~89 % je `UdaljenostDoPrstena`, a `PointInPolygon` samo ~0,14 % ukupno.

## 3. Tumačenje

- **2c je glavna kandidatkinja — HIPOTEZA, još nije dokazana**: velika većina testova presjeka ne daje ništa, pa bi
  manje testova (isti skup kandidata) trebalo smanjiti vrijeme. Dokaz je P1 u sondi.
- **Faza 4 je druga kandidatkinja** (samo na K bitna): skup je izračun udaljenosti do prstena, ne `PointInPolygon`.
  Čeka rezultat P1 (P2 se ne radi zajedno s P1).
- **Nema produkcijske promjene.** Svaka buduća optimizacija se prvo dokazuje na sondi (isti gate), a produkcija se
  mijenja tek nakon zasebnog mini-GO-a s regresijskim testom.

## 4. Anomalije (zabilježene, ne tumače se)

- Produkcijski `Arrange` na K 28,2 s prema sondi 20,8 s: produkcija se izvodila prva (JIT, hladna predmemorija);
  usporedba vremena između njih ne vrijedi. Profiler to ne pogađa.
- `dotnet-trace`: zadani profil uzorkuje sve niti (~12 niti × 8,33 %), pa su postoci preračunati na radnu nit; jedno
  snimanje je odrezano jer je `testhost` izašao prije zapisa traga (`Read past end of stream`). `.nettrace` se ne
  commita.

## 5. Nastavak nakon inventara (dodano; §1–§4 nepromijenjeni)

### 5.1 P1 — hipoteza o 2c potvrđena na razini BROJA TESTOVA

`NfpSearchProbeTests.P1_Faza2c`, `artifacts/nfp-spike/N5-7-P1-FAZA-2C.md`. Algoritam nepromijenjen, samo brojanje;
gate identičan.

| skup | testova danas | (a) samo bridovi u preklapanju okvira para | (b) okviri bridova se sijeku (donja granica) | točaka 2c |
|---|---|---|---|---|
| sub + fi55 | 13,2 M | 2,6 M (19,8 %) | 1 632 (0,01 %) | 678 |
| K | 182 M | 16,9 M (9,3 %) | 21 652 (0,01 %) | 9 402 |
| D | 55,9 M | 9,4 M (16,8 %) | 790 (0,00 %) | 156 |

Tumačenje: 2c testira ~10 000× više parova bridova nego što ikad može dati presjek. Vrijeme nije mjereno u P1.

Uz to je razriješena anomalija iz §4 („produkcija 28,2 s prema sondi 20,8 s"): nakon zagrijavanja produkcija i sonda
traju jednako (K: 20,4 s prema 20,3 s) — bio je hladan JIT.

### 5.2 P1b — IZMJERENA vremenska korist filtra (a), samo u sondi

`NfpSearchProbeTests.P1b_Filtar2cVrijeme`, `artifacts/nfp-spike/N5-7-P1B-FILTAR-2C.md`. Produkcija nije mijenjana.
**Gate 1** (identičan raspored prema produkciji) i **gate 2** (identičan skup kandidata nakon dedupa po (komad, kut),
točka po točka, istim redom) **PROŠLI** u sva tri skupa — filtar (a) ne mijenja semantiku.

| skup | sonda bez → s filtrom | 2c bez → s filtrom (+ filtar) | ubrzanje 2c | ubrzanje `Arrange` (sonda) | faza 4 (kontrola) |
|---|---|---|---|---|---|
| sub + fi55 | 1034 → 264 ms | 973 → 198 (+5) ms | 4,8× | **3,9×** | 17 / 17 ms |
| K | 21 015 → 8 790 ms | 13 543 → 1 269 (+75) ms | 10,1× | **2,4×** | 7 218 / 7 211 ms |
| D | 4 277 → 763 ms | 4 219 → 700 (+5) ms | 6,0× | **5,6×** | 15 / 15 ms |

Zagrijana produkcija (kontrola fer usporedbe): 1118 / 22 115 / 4649 ms — u razini sonde bez filtra. Jedno pokretanje.

### 5.3 P2 — odluka nakon P1b (nije donesena)

Izmjereno stanje sonde s filtrom (a):

- **K**: faza 4 je sada **~82 %** vremena (7,2 s od 8,8 s) — izmjereno, više nije procjena;
- **sub + fi55 i D**: 2c ostaje najveći dio (75 % i 92 %), ali apsolutno malo (0,2 s i 0,7 s).

P2 (faza 4) je time izmjereni sljedeći hotspot **samo za K-tip posla**. Odluka o P2 i o produkcijskoj promjeni filtra (a)
su zasebni koraci, svaki s vlastitim mini-GO-om i regresijskim testom.

### 5.4 Filtar bridova (a) u produkciji — zatvoreno

GO korisnika nakon P1b. Izmjena: samo postojeća petlja NFP × NFP u `NfpSheetArrangeStrategy.Kandidati` dobiva filtar
iz sonde 1:1 (bridovi čiji okvir siječe preklapanje okvira para); bez nove strukture, bez promjene API-ja
(`internal` testni prekidač `(prefilter, edgeFilter)`).

| provjera | rezultat |
|---|---|
| gate | **2289 / 0 / 0** (Core.Tests 597 → 599: `FiltarBridova_NeMijenjaRezultat` × predfiltar ON/OFF) |
| sonda protiv NOVE produkcije (P1b ponovljen) | gate 1 i gate 2 ✓ u 3/3 skupa; stari algoritam (sonda bez filtra) daje isti raspored kao nova produkcija |
| zagrijana produkcija prije → poslije | sub + fi55 1118 → **253 ms**; K 22 115 → **8 806 ms**; D 4 649 → **770 ms** (u razini sonde s filtrom) |
| smoke 800 × 800 (katalog, „Po obrisu (NFP)") | ~20 s → **~14 s**, okvir **785 × 412 mm — isti** |

Smoke dobiva manje (~1,4×) od `Arrange` (~2,5×) jer uključuje i pripremu NFP skupa i UI. Redni brojevi rezanja na
slici smokea razlikuju se od ranije slike: za iste dijelove poredak ovisi o `Placement.Id` (FFD izjednačenje), a
raspored okvira je isti — to je opažanje, ne regresija (identitet po `Placement.Id` dokazuje gate na testnim skupovima).

### 5.5 P2 i P2b — faza 4 (valjanost kandidata)

**P2 — samo brojanje** (`NfpSearchProbeTests.P2_Faza4Brojanje`, `artifacts/nfp-spike/N5-7-P2-FAZA-4.md`; sonda =
produkcija nakon filtra bridova, gate ✓ u 3/3). Faza 4 je bitna samo na K (9,5 s, 79 %); na sub + fi55 i D 23 / 20 ms.

| K | vrijednost |
|---|---|
| kandidata u fazi 4 / redni broj pobjednika (prosjek po komadu) | 258 619 / 3 115 |
| odbačeno IFP / NFP | 76 696 / 181 843 |
| izračuni udaljenosti: odbacili / kontakt | 181 843 / 20 502 |
| bridova obiđenih u udaljenostima → od toga mogu biti ≤ ε | 40,7 M → **41 743 (0,1 %)** |
| redni NFP koji odbacuje / PIP po odbačenom | 1,4 / 1,4 |

Tumačenje: redoslijed provjera nije problem (odbacuje već ~1,4. NFP); problem je točan minimum udaljenosti preko svih
bridova kad odluka traži samo „postoji li brid unutar ε". Obilazak kandidata (posljedica kriterija (Y, X)) se ne dira.

**P2b — predikat „postoji brid unutar ε", samo u sondi** (`NfpSearchProbeTests.P2b_PredikatEpsilonVrijeme`,
`artifacts/nfp-spike/N5-7-P2B-PREDIKAT-EPSILON.md`). Brid čiji okvir proširen za ε ne sadrži točku preskače se bez
`DistanceTo`; prvi brid unutar ε završava provjeru. **Gate 1** (identičan raspored prema produkciji) i **gate 2** (za svaki
(komad, kut) isti pobjednik i isti redni broj pobjednika) **PROŠLI** u 3/3 skupa.

| skup | faza 4 prije → poslije | `DistanceTo` prije → poslije | bridova preskočeno samo okvirom | `Arrange` (sonda) prije → poslije |
|---|---|---|---|---|
| sub + fi55 | 25 → 7 ms (3,4×) | 85 562 → 15 | 83 042 | 447 → 503 ms (šum) |
| K | 9 941 → **1 799 ms (5,5×)** | 40 733 862 → **21 920** | 39 086 538 | 12 512 → **4 210 ms (3,0×)** |
| D | 20 → 6 ms (3,5×) | 74 069 → 8 | 72 669 | 1 168 → 1 195 ms (šum) |

- Korist je stvarna samo na K-tipu posla; na sub + fi55 i D faza 4 je zanemariva, pa se `Arrange` ne mijenja.
- Preostalih ~1,8 s faze 4 na K — bez prostornog indeksa. **Ispravak (P3, §5.7):** ovdje je ranije pisalo da je to
  „obilazak ~39 M okvira bridova"; to nije bilo izmjereno. Izmjerena podjela (P3, median): `PointInPolygon` ~816 ms
  (51,7 M obiđenih vrhova) i predikat ε ~900 ms (39,1 M obiđenih bridova) — zajedno ~95 % faze 4; ostalo ~98 ms.
- Rasipanje između pokretanja: zagrijana produkcija u ovom pokretanju 346 / 11 868 / 1 510 ms prema 253 / 8 806 / 770 ms
  u §5.4 (isti kod) — ~1,3–2×, kao u N4. Usporedbe prije → poslije su unutar istog pokretanja.

Produkcijski korak (predikat u `NfpSheetArrangeStrategy.Valjan`) — zaseban mini-GO s regresijskim testom, analogno §5.4.

### 5.6 Predikat „brid unutar ε" (P2b) u produkciji — zatvoreno

GO korisnika nakon P2b. Izmjena: u `NfpSheetArrangeStrategy.Valjan` uvjet `UdaljenostDoPrstena > ε` zamijenjen je s
`!BlizuRuba`; `BlizuRuba` = `BridUnutarEpsilon` 1:1 iz sonde (ON, zadano) ili postojeći `UdaljenostDoPrstena ≤ ε`
(OFF, regresijski put). Bez nove strukture, bez promjene API-ja (`internal` prekidač
`(prefilter, edgeFilter, epsilonPredicate)`). Preostalih ~1,8 s faze 4 na K (obilazak okvira bridova; prostorni indeks)
namjerno se ne dira.

| provjera | rezultat |
|---|---|
| gate | **2291 / 0 / 0** (Core.Tests 599 → 601: `PredikatEpsilon_NeMijenjaRezultat` × predfiltar ON/OFF, uz tvrdnju da raspored sadrži kontakt na točno zadanom razmaku) |
| sonda protiv NOVE produkcije (P2b ponovljen) | gate 1 i gate 2 ✓ u 3/3 skupa; stari algoritam (sonda „prije") daje isti raspored kao nova produkcija |
| zagrijana produkcija §5.5 → sada | sub + fi55 346 → 385 ms (šum); **K 11 868 → 5 082 ms**; D 1 510 → 1 426 ms (šum) — K u razini sonde s predikatom |
| smoke 800 × 800 (katalog, „Po obrisu (NFP)") | ~14 s → **~7,3 s**, okvir **785 × 412 mm — isti** |

Ukupno za N5.7 na smokeu 800 × 800: **~20 s → ~7,3 s** (filtar bridova + predikat), okvir rasporeda nepromijenjen.
Redni brojevi rezanja na slici ponovno se razlikuju od ranijih slika — isto opažanje kao u §5.4 (poredak istih dijelova
ovisi o `Placement.Id`), ne regresija.

### 5.7 P3 — indeks bridova po Y u fazi 4 — zatvoreno

**Inventar i proba** (`NfpSearchProbeTests.P3_ProstorniIndeks`, `artifacts/nfp-spike/N5-7-P3-PROSTORNI-INDEKS.md`, samo
sonda). Faza 4 na K po kandidatu: test okvira NFP-a → `PointInPolygon` (svi vrhovi) → ako je unutra, predikat ε.

| K, jedan prolaz | vrijednost |
|---|---|
| kandidata / testova okvira NFP-a / PIP / predikata | 258 619 / 1 794 162 / 254 698 / 202 345 |
| vrhova obiđenih u PIP / bridova obiđenih u predikatu | **51,7 M / 39,1 M** |
| PIP: rubova po upitu prije → idealno / stablo / trake (median, Σ) | 206 (51,7 M) → 1 (0,35 M) / 1 (0,35 M) / 6 (2,4 M) |
| predikat: rubova po upitu prije → idealno / stablo / trake (median, Σ) | 200 (39,1 M) → 0 (0,04 M) / 0 (0,04 M) / 4 (1,5 M) |
| podjela faze 4 (prvo pokretanje, median) | PIP ~816 ms + predikat ~900 ms = **~95 %**; ostalo ~98 ms |

- **Što indeksirati**: bridove svakog NFP-a (na njima rade i PIP i predikat). Indeks NFP-ova nema smisla (~5 %).
- **Postojeća infrastruktura** (Kernel `AabbTree`) daje gotovo idealan upit, ali gradnja 1 406 stabala (~200–411 ms) i
  alokacija stoga po upitu je čine sporijom od jednostavnih traka po Y (faza 4: stablo 457–969 ms, trake 238–269 ms).
- Gradnja indeksa mjerena je unutar PIP štoperice, pa je „ostalo" za indeksirane postave negativno — ispravljeno ručno
  u izvještaju korisniku; ne mijenja zaključak.

**Produkcija.** GO korisnika. Privatni `Nfp` u `NfpSheetArrangeStrategy` lijeno (prvi PIP) gradi ⌊n/4⌋ (najmanje 1)
traka po Y nad svojim bridovima; PIP čita traku točke (isti izraz križanja i orijentacija ruba kao
`MathUtil.PointInPolygon`), predikat ε trake u ±ε (rezerva 1e-6; isti `LineSeg`, zajednički `BridBlizu`). Indeks samo
sužava skup bridova. `internal` prekidač `(prefilter, edgeFilter, epsilonPredicate, edgeIndex)`; s isključenim
predikatom ostaje stari put točne udaljenosti. Bez `AabbTree`, bez podešavanja ⌊n/4⌋, bez promjene API-ja i bez
predmemorije među komadima.

| provjera | rezultat |
|---|---|
| gate | **2328 / 0 / 0** (Core.Tests 628 → 632: `IndeksBridova_NeMijenjaRezultat` × predfiltar ON/OFF × predikat ON/OFF, identičan položaj i kut svakog komada, uz kontakt na točno zadanom razmaku) |
| sonda protiv NOVE produkcije (P3 ponovljen) | gate 1 i gate 2 ✓ na 3/3 skupa u svim krugovima; 0 neslaganja po upitu |
| prije → poslije, isto pokretanje (`P3b_ProdukcijaPrijePoslije`, 9 krugova, median / p95) | sub + fi55 247 / 251 → 252 / 258 ms (šum); **K 2 789 / 2 833 → 1 718 / 1 739 ms (1,6×)**; D 752 / 762 → 741 / 753 ms (šum) |
| faza 4 na K, isto pokretanje | 1 242 → **238 ms** (~5,2×); ušteda `Arrange` (~1,07 s) ≈ ušteda faze 4 (~1,0 s) |
| smoke 800 × 800 (katalog, „Po obrisu (NFP)") | ~7,3 s → **~3 s**, okvir **785 × 412 mm — isti** |

- Na D i sub + fi55 indeks nema negativnog učinka (PIP-ova je malo: 144 i 628), pa nema odluke o isključivanju.
- Smoke se ubrzao više nego što objašnjava faza 4 (~1 s). Ostatak se pripisuje stanju stroja: ovo pokretanje je i
  u mjerenjima znatno mirnije i brže od ranijih (npr. faza 4 *danas* 1,25 s prema 1,8–2,2 s). Indeksu se pripisuje
  samo ono izmjereno u istom pokretanju.
- Preostali `Arrange` na K (~1,7 s) je izvan faze 4 (faze 1–3). Ne optimizira se bez novog mjerenja i GO-a.
