# ZAKLJUČAK N4 — trošak NFP-a i redukcija nesting geometrije

Sažetak pet mjerenja: `N4-BENCHMARK.md`, `N4-TOLERANCIJA.md`, `N4-INFLATE.md`,
`N4-REDUKCIJA.md` i N2/N3 spikeova koji su im prethodili.

Ovdje se **ne donosi produkcijska politika**. Zaključuju se tri odvojene stvari: što
geometrijska redukcija jest, koliki je trošak NFP-a, i koliko se izmjerenim brojevima
smije vjerovati.

---

## 1. Geometrijska redukcija — tri koraka, tri različite semantike

Broj točaka nesting obrisa dolazi iz tri neovisna izvora. Svaki ima vlastitu ručicu i
vlastito geometrijsko značenje. **Nisu zamjenjivi i ne preklapaju se.**

### 1.1 Tessellation tolerance — aproksimacija lukova

Sagitta: najveće odstupanje tetive od luka. Po konstrukciji **≤ tolerancija**, i uvijek
prema **unutra** (tetiva leži unutar konveksnog luka).

Djeluje isključivo na `ArcSeg`. Svaki drugi segment doprinosi točno jednu točku, pa za
obris bez lukova tolerancija ne znači ništa.

| dio | lukova / ostalih u vanjskoj konturi | 0.05 → 1.00 mm |
|---|---|---|
| LUBANJA | 2 / 704 | 720 → 708 (**1.0×**) |
| sub_93x51 | 4 / 4 | 28 → 12 (2.3×) |
| fi55 | 1 / 0 | 53 → 12 (**4.4×**) |
| 1.dxf | 0 / 4 | 4 → 4 |

### 1.2 Douglas-Peucker — uklanjanje CAD redundancije

Odstupanje **≤ ε**, ali **obostrano** — za razliku od sagitte, koja griješi samo prema
unutra. Odstupanje prema van troši razmak između komada, pa ε ulazi u proračun razmaka
dvaput (jednom po komadu u paru).

Dva izmjerena pravila:

- **Odstupanje prema van doseže ε.** Pri razmaku 5 mm: ε=0.5 pojede 20 % razmaka,
  ε=1.0 pojede 40 %.
- **Utor se zatvara kad ε dosegne polovicu njegove širine.** Utor od 2 mm preživi
  ε=1.0, nestaje pri ε=2.0.

Korisnost ovisi isključivo o tome je li CAD obris eksplodiran u dužine:

| dio | sirovi | nakon DP(0.05) | Δ |
|---|---|---|---|
| LUBANJA | 720 | **274** (−62 %) | 0.0496 mm |
| sub_93x51 | 28 | 28 (−0 %) | 0 |

LUBANJA je organski obris eksportiran kao 1655 `LINE` entiteta; 62 % točaka je
gotovo kolinearan višak. `sub_93x51` nema redundancije — svih 28 točaka dolazi iz
tessellacije osam segmenata.

**Pri ε = 0.05 DP ne mijenja oblik nego uklanja višak**, uz odstupanje reda veličine
same tessellation tolerancije.

### 1.3 Arc tolerance zaobljenog spoja — točke koje stvara napuhivanje

`spacing/2` offset ide kroz `JoinType.Round`. Clipperova **zadana** arc tolerancija
(nikad je nismo postavljali) generira velik broj točaka na spojevima.

Ključni mehanizam: **round join dodaje točke po kutu skretanja, ne po vrhu.**

| dio | sirovi | napuhan (default) | napuhan (arc 0.10) |
|---|---|---|---|
| 1.dxf | 4 | **56** | **16** |
| sub_93x51 | 28 | 100 | 56 |
| fi55 | 53 | 106 | **106** |
| LUBANJA | 720 | 886 | 843 |

Pravokutnik ima 4 vrha po 90° i zaobljenje se na njima raspline u desetke točaka.
Krug tesseliran na 53 vrha skreće 6.8° po vrhu, pa join troši točno jednu točku po
vrhu i tolerancija nema ispod čega ići. Odatle **donja granica: 2 × broj ulaznih
vrhova**, vidljiva kod fi55 (53→106) i sub-a (28→56).

Poluga je zato najjača ondje gdje dio ionako nije bio skup.

### 1.4 Zajedno — pogreške se NE zbrajaju

| LUBANJA | točaka | Δ vs baseline | površina |
|---|---|---|---|
| baseline (danas) | 886 | — | 28169.22 |
| samo arc 0.10 | 843 | 0.0989 | 28168.86 |
| samo DP 0.05 | 414 | 0.0496 | 28163.26 |
| **DP + arc** | **323** | **0.0998** | 28162.53 |

Konzervativna gornja ograda bila je 0.05 + 0.10 = **0.15 mm**. Izmjereno: **0.0998 mm**
— praktički jednako odstupanju same arc tolerancije.

DP-ova pogreška se **utopila** umjesto da se pribrojila, jer dvije aproksimacije griješe
na različitim mjestima i u različitim smjerovima; maksimum određuje veći član. To je
izmjereno Hausdorffom konačnog izlaza prema baselineu, **ne izvedeno iz tolerancija**.

Bounds nepromijenjen do treće decimale. Površina pala 6.7 mm² od 28 169 = **0.024 %**.

> **Zaključak 1.** Nesting geometrija smije imati zasebne, mjerljive redukcijske korake
> prije NFP-a. Svaki ima omeđeno geometrijsko značenje, a u ovom lancu se ne akumuliraju.
> Koji od njih postaje produkcijska politika i s kojim vrijednostima — nije ovdje odlučeno.

---

## 2. Trošak NFP-a

### 2.1 On-demand ne dolazi u obzir

| par | točaka | vrijeme |
|---|---|---|
| LUBANJA ÷ LUBANJA (baseline) | 886 + 886 | **nije završio ni nakon 122 s** |
| LUBANJA ÷ LUBANJA (DP + arc) | 323 + 323 | **28.35 s** |
| LUBANJA ÷ sub_93x51 | 886 + 100 | 2.7 s |
| sub ÷ sub (arc 0.10) | 56 + 56 | 34 ms |
| 1.dxf ÷ 1.dxf (arc 0.25) | 12 + 12 | 1.3 ms |

Redukcija od 2.7× u broju točaka donijela je red veličine u vremenu — ali odredište je
i dalje **28 sekundi po jednom paru**. Nijedna razina redukcije koja čuva upotrebljivu
geometriju ne dovodi ovu klasu dijela u interaktivni razred.

Trošak nije ravnomjerno raspoređen: lim od jednostavnih dijelova predračuna se ispod
sekunde, a jedan dio LUBANJA-klase ga sam preokrene. **Problem nije „nesting je spor"
nego „jedna klasa geometrije je nesrazmjerno skupa".**

### 2.2 Trošak nose jedinstveni parovi, ne broj komada

| dijelova na limu | različitih oblika | izračuna bez keša | s kešem | vrijeme |
|---|---|---|---|---|
| 10 | 3 | 45 | 9 | 1036 ms |
| 50 | 3 | 1225 | 9 | 1048 ms |
| 100 | 3 | 4950 | 9 | 1172 ms |

100 komada košta isto kao 10. Keširano po paru ključeva, trošak je **po jedinstvenom
uređenom paru transformiranih geometrija**, a fizičkih komada može biti koliko god.

Upit nad već izračunatim područjem (`NfpRegion.Forbids`): **0.7–2.3 µs**. Točka
preokreta naspram izravne provjere presjeka je reda milijun upita po paru — pretraga
položaja ih radi daleko više, pa se predračun isplati uvjerljivo.

Zid nije broj komada nego **oblici × rotacije**: svaki kut je vlastita geometrija i
vlastiti par. Za k oblika i r kutova to je (k·r)² uređenih parova.

> **Zaključak 2.** NFP nije primjeren on-demand pretraživanju. Predračun i keš su jedini
> izmjereno upotrebljiv obrazac. Redukcija geometrije smanjuje **trošak predračuna**, a
> ne pretvara NFP u operaciju koja se smije računati tijekom pretrage.

---

## 3. Koliko ovim brojevima vjerovati

### 3.1 Deterministično

Broj točaka, bounds, površina i Hausdorff odstupanje. Isti ulaz daje isti izlaz; ti
stupci nose zaključke iz odjeljka 1.

### 3.2 Samo red veličine

Sva vremena. Jitter je izmjeren, nije pretpostavljen:

- `N4-INFLATE`, `fi55`: četiri reda s **identičnom geometrijom** (106 točaka, Δ=0, ista
  površina) dala su 7.6 / 14.1 / 27.8 / 122.6 ms — **16× raspon na istom ulazu**. To
  mjerenje nije imalo zagrijavanje; nalaz je moj propust, ne svojstvo koda.
- `N4-REDUKCIJA`, uz zagrijavanje i medijan od tri: `sub` i dalje daje 3.48 i 5.24 ms za
  identičnu geometriju. Dakle **~2×** i nakon popravka.
- Teški par (28.35 s) je **jedno mjerenje bez ponavljanja**, namjerno — traži se red
  veličine, nije statistički benchmark.

Sve su brojke iz Debug builda.

### 3.3 Formalna složenost se iz ovoga NE izvodi

Dvije su tvrdnje ovim mjerenjima **oborene**, obje moje:

1. **„`MinkowskiDiff` je O(n·m)."** Krivulja nad krugovima: udvostručenje broja točaka
   poskupljuje izračun ~8×, ne ~4×. Empirijski bliže (n·m)^1.5. Ali ni to nije tvrdnja o
   složenosti — samo opis izmjerenog raspona.
2. **„Budžet je ≤64 točke."** Izveden iz krivulje nad **krugovima** i ne vrijedi za
   stvarne obrise: pri usporedivom broju točaka LUBANJA je 20–40× skuplja od kruga.
   Broj točaka nije pokretač troška; složenost oblika jest.

Zato se iz ovih tablica ne smije izvoditi model troška za oblike koji nisu mjereni.

---

## 4. N4.f — zaključana semantika (bez API-ja)

NFP je **deterministički, nepromjenjivi artefakt za konkretan uređeni par transformiranih
nesting geometrija**. Računa se unaprijed, kešira i višekratno koristi tijekom traženja
položaja.

Predračun mora podržavati:

- **napredak** — jedan par LUBANJA-klase traje 28 s, pa tiho čekanje nije opcija;
- **otkazivanje** — korisnik mora moći odustati usred predračuna;
- **deterministički redoslijed** — isti ulaz, isti redoslijed, isti rezultat;
- **ponovnu uporabu / keš** — ključ nosi sve o čemu rezultat ovisi, pa zastarjeti ne može;
- **bez stvaranja `Placement` objekata i bez UI ovisnosti.**

**Javni API se namjerno ne zaključava.** Oblikuje se tek kad N5 definira što točno traži
od NFP-a — prije svega kako tretira rotacije — da se sučelje ne mijenja dva koraka kasnije.

---

## 5. Što ostaje otvoreno za N5

- Strategija za skupu klasu geometrije. Redukcija je ne rješava; 28 s po paru stoji.
- Rotacije: (k·r)² parova je stvarni zid, a ne broj komada.
- Kandidatske pozicije uz rubove i obrise umjesto slijepe pretrage plohe.
- Vrijednosti redukcijskih koraka i mjesto gdje žive (`NestingGeometryOptions` ili
  interna optimizacija) — odluka odgođena dok N5 ne pokaže što mu treba.
