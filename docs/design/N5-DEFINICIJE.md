# N5.1 — Definicije prije koda: transformacijski identitet, kandidati, Inner Fit, podaci

Ovo je **definicijski dokument, ne ADR i ne API**. Zaključuje semantiku koju NFP nester mora
poštovati, i namjerno ne imenuje nijedno sučelje. API se oblikuje u N5.4, kad se zna što
placement algoritam stvarno traži.

Ulazi: `ZAKLJUCAK-N4.md` (trošak i redukcija), ADR-011 (nesting model), ADR-001 (Clipper samo
u `Inostvor.Cam`).

Redoslijed koji ovo pretpostavlja: **N5.1 definicije → N5.2 UI na postojeći service/strategy put
→ N5.3 ukloniti drugi izvor placement logike → N5.4 NFP nester.**

---

## 0. Zatečeno stanje — ispravci prethodnog inventara

Dva nalaza iz prvog inventara treba suziti, jedan proširiti.

### 0.1 `NestingViewModel` nema paralelni nester (ispravak, bilo je pretjerano)

`NextFreePosition` nije algoritam slaganja nego **pomoćnik za smještaj jednog komada**: kad
korisnik doda komad na otvoreni lim, stavi ga desno od zadnjeg ili u novi red. Sve ostalo je
ručno uređivanje (rotacija, zrcaljenje, pozicija, redoslijed reza).

Posljedica za N5.2: `INestingService.Nest(project)` je **skupna** operacija koja vraća cijeli
raspored, a aktivni put je **inkrementalan i ručan**. To nisu dvije izvedbe istog, pa spajanje
nije zamjena nego uvođenje skupnog „automatski rasporedi" **uz** ručno uređivanje. Otvoreno
pitanje koje N5.2 mora riješiti: što se događa s ručnim izmjenama i zaključanim komadima kad
skupna operacija odradi.

### 0.2 Inner Fit je za pravokutni lim ispravno bbox-om (ispravak)

Tvrdio sam da `usableW/usableH` nije dovoljan za nekonveksne dijelove. **Nije točno za
pravokutni lim**: dio leži unutar osno poravnanog pravokutnika onda i samo onda ako njegov
okvir leži unutra. Nekonveksnost ne igra.

Inner Fit postaje prava geometrija tek kad lim prestane biti pravokutnik — ostatak lima
(remnant), lim s greškom ili nepravilan odrezak. Definicija ispod je zato napisana općenito, s
pravokutnikom kao današnjim posebnim slučajem, da kasniji remnant ne traži preradu.

### 0.3 Zrcaljenje je živo danas (proširenje — ozbiljnije je nego što sam rekao)

`MirrorSelectionHorizontal/Vertical` zovu `PlacementOrientation.ToggleMirror` i pišu u
`Placement.Mirror`. Dakle `MirrorMode` nije rezervirano polje za budućnost nego proizvodna
stvarnost.

`NestingGeometryKey(PartId, RotationDegrees, SpacingMm, ToleranceMm)` **ne razlikuje
zrcaljenje**. Zrcaljeni i nezrcaljeni dio dobili bi isti unos u kešu, dakle pogrešan NFP.
Danas nije bug samo zato što NFP put nije spojen.

---

## 1. Transformacijski identitet

### 1.1 Što mijenja geometriju, a što ne

| transformacija | mijenja skup točaka | smije li biti u ključu |
|---|---|---|
| rotacija | **da** | **mora** |
| zrcaljenje | **da** | **mora** |
| razmak (spacing/2 napuhivanje) | **da** | **mora** |
| tolerancije izvođenja (tessellacija, arc, redukcija) | **da** | **mora** |
| **translacija** | **ne** (samo pomiče) | **ne smije nikada** |

Translacija je upravo ono na što NFP odgovara. Da uđe u ključ, keš nikad ne bi pogodio i
cijeli predračun bi izgubio smisao.

**Pravilo:** ključ mora razlikovati svaku transformaciju koja mijenja skup točaka, i ne smije
sadržavati ništa drugo.

### 1.2 Dvije skupine u ključu

Ključ nosi dvije konceptualno različite stvari i to treba biti vidljivo:

1. **Identitet izvedenog oblika** — od kojeg dijela i kojim postupkom je obris nastao:
   `PartId` + razmak + tolerancije izvođenja (tessellacija; arc tolerancija i eventualna
   redukcija kad/ako postanu politika).
2. **Orijentacija** — rotacija i zrcaljenje.

Isti dio s istim postupkom i drugom orijentacijom je **druga geometrija**, ne varijanta iste.

### 1.3 Kanonizacija je obavezna, inače keš tiho promašuje

Tri konkretna zahtjeva, svaki s razlogom:

**(a) Rotacija se normalizira u [0°, 360°) i kvantizira na fiksnu rešetku.**
Ključ danas nosi `double`. `90.0` i `90.000000001` su različiti ključevi, a ista geometrija.
Bez kvantizacije keš promašuje bez ikakve poruke — najgori mogući način da se izgubi 28 s.

**(b) Zrcaljenje se svodi na kanonski oblik.**
`MirrorMode` ima tri vrijednosti, ali geometrijski postoje samo dvije klase: zrcaljeno i
nezrcaljeno. Vrijedi identitet **Vertical ≡ Horizontal + rotacija 180°**. Bez svođenja keš drži
dvije kopije istog oblika i predračun plaća dvaput. Kanonski oblik: zrcaljenje ∈ {None,
Horizontal}, rotacija u [0°, 360°).

> Ovo je geometrijski identitet, dakle **provjerljiv testom**, a ne konvencija. Test mora
> pokazati da kanonizirani parovi daju isti skup točaka.

**(c) Skup dopuštenih rotacija ostaje diskretan i dolazi iz profila.**
`NestingProfile.AllowedRotations` je `IReadOnlyList<int>`, default `[0, 90]`, a UI komande rade
u koracima od 90°. Slobodan kut bi značio neomeđen broj geometrija, a jedna LUBANJA-klasa
košta 28 s po paru. Slobodna rotacija u nestingu **nije podržana**, i to je odluka o trošku, ne
o geometriji.

---

## 2. Kandidatske pozicije

### 2.1 Definicija

Za pomični dio **M** (u konkretnoj orijentaciji) i skup već postavljenih **S**:

- **Zabranjeno** = unija `NFP(s, M)` za svaki `s ∈ S`.
- **Dopušteno** = `InnerFit(lim, M)` bez zabranjenog.

**Skup kandidata** = vrhovi granice `InnerFit(lim, M)` ∪ vrhovi svakog `NFP(s, M)` ∪ presjeci
granica (NFP s NFP-om, i NFP s Inner Fit granicom).

Skup je **konačan** i to je cijela poanta: nema rešetke po plohi, nema slijepe pretrage.
Obrazloženje je poznato svojstvo — optimalna pozicija po monotonom kriteriju (npr. bottom-left)
uvijek leži u vrhu ili presjeku granica, jer se pomicanjem u dopuštenom području kriterij
poboljšava do prve granice.

### 2.2 Deterministički redoslijed

Skup kandidata je determinističan samo ako je i njegov **poredak** determinističan. Zahtjevi:

- sortiranje po eksplicitnom kriteriju (za bottom-left: Y rastuće, pa X rastuće);
- **izjednačenja se razrješavaju stabilno** — po izvoru kandidata (indeks postavljenog komada,
  pa indeks vrha), nikada po redoslijedu iteracije skupa ili po adresi objekta;
- koordinate se prije usporedbe kvantiziraju na istu rešetku kao i geometrija, inače
  `0.1 + 0.2` odlučuje raspored.

### 2.3 Kriterij odabira — definiran, NE implementiran

Za V1: **bottom-left** — najmanji Y, pri izjednačenju najmanji X. Razlog nije kvaliteta nego
to što je deterministički, jeftin i objašnjiv operateru.

Kriterij je **zamjenjiv** i mora biti odvojen od generiranja kandidata. Generiranje kandidata
je geometrija; kriterij je optimizacijska odluka. Spajanje to dvoje je greška koja se kasnije
ne može razmrsiti.

Ne odlučuje se sada: minimalna visina zauzeća, minimalni otpad, minimalan put baklje.

### 2.4 Granica NFP-a je DOPUŠTENA — i tu je konkretan problem

Točka **na granici** NFP-a znači da su dva komada točno na traženom razmaku. To je dopušten
položaj, i najbolji koji postoji — cijela svrha razmaka je da se komadi smiju dotaknuti na toj
udaljenosti.

Ali `MathUtil.PointInPolygon` u vlastitoj dokumentaciji kaže:

> „Točke NA rubu su nedefinirane — pozivatelj koristi reprezentativne točke ili posebnu
> provjeru granice."

A `NfpRegion.Forbids` je izgrađen upravo na njoj. **Kandidati koje §2.1 generira su po
definiciji točke na granici** — vrhovi i presjeci granica. Dakle strategija generiranja
kandidata stavlja svaki kandidat točno tamo gdje predikat ne zna odgovoriti.

**Zahtjev:** `Forbids` se u pretrazi kandidata ne smije koristiti kakav je. Potrebna je
provjera s tolerancijom: unutar granice više od ε → zabranjeno; unutar ε od granice → dodir,
dopušteno.

To je **najvažniji nalaz ovog dokumenta** i mora biti riješen prije prvog kandidata, ne poslije.

#### Izmjereni ε (N5.1.3, `artifacts/nfp-spike/N5-EPSILON.md`)

Prvotna formulacija ovog odjeljka glasila je „ε mora biti manji od bilo koje redukcijske
tolerancije iz N4". **To je bila hipoteza i tako se nije smjela zapisati.** Zamijenjena je
mjerenjem: stvarna najmanja udaljenost dvaju sirovih obrisa na translacijama s granice NFP-a,
uspoređena sa `spacing`.

| par | min (razmak − spacing) | max | ε |
|---|---|---|---|
| sub_93x51 ÷ fi55 | −0.00905 | +0.00125 | 0.0091 |
| fi55 ÷ fi55 | −0.00589 | −0.00114 | 0.0059 |
| LUBANJA ÷ sub_93x51 | −0.00992 | +0.00073 | 0.0099 |

Zaključano:

- **izmjereno: ≈ 0.01 mm**, sustavno negativno — granica NFP-a leži nešto UNUTAR pravog
  razmaka, što je tetiva-unutar-luka iz §1.1, dakle predvidiva pristranost, ne šum;
- **odabrano za današnji geometrijski lanac: ε = 0.02 mm** (dvostruko od izmjerenog maksimuma);
- **ε je politika aktualnog lanca, nije univerzalna geometrijska konstanta.** Vrijedi za
  tessellaciju 0.05, zadanu Clipperovu arc toleranciju i bez DP-a;
- **promijeni li se redukcijska politika, pokus se ponavlja.** Ovaj odjeljak zaključava
  postupak, ne broj.

Dodatno izmjereno, i korisnije nego sam ε: **pomak u prostoru translacije odgovara 1:1 promjeni
razmaka** (pomak 0.001 → 1.0 mm smanjio je razmak za 0.9986 mm). Predikat se zato smije izraziti
izravno u milimetrima razmaka — veličini koju operater razumije — umjesto u apstraktnoj
toleranciji.

**Otvoreno opažanje, bez izmišljenog uzroka:** kod `sub ÷ fi55` tri brida od 222 ne reagiraju
monotono ni na jedan pomak, ista tri u oba smjera. Ne utječe na ε. Uzrok nije utvrđen i ovdje se
ne pogađa.

---

## 3. Inner Fit

### 3.1 Definicija

`InnerFit(lim, M)` = skup translacija dijela **M** pri kojima M u cijelosti leži unutar
**korisnog područja** lima.

Formalno erozija: `InnerFit = Korisno ⊖ M`.

### 3.2 Margina od ruba je geometrija, ne skalar na kraju

**Korisno područje** je geometrija lima umanjena za `MarginFromEdge` sa svake strane —
eksplicitan poligon, a ne broj koji se doda pri postavljanju.

Danas je margina skalar koji `ShelfNestingStrategy` primjenjuje kao `stock.Width - 2*margin` i
zatim `margin + cursorX`. Radi, ali margina tada nije dio geometrije nego korekcija na dva
mjesta. Za NFP put korisno područje ulazi u erozija-izračun kao poligon, pa margina mora biti
već u njemu.

`MarginFromEdge` je **po strani** (potvrđeno: množi se s 2 za ukupnu širinu), i ostaje odvojena
od `SpacingBetweenParts`, koji je **ukupan** razmak između dva komada (pa je napuhivanje
obrisa pola razmaka — zaključano u N1).

### 3.3 Današnja specijalizacija: pravokutnik

Za pravokutno korisno područje i osno poravnan okvir dijela, erozija je **pravokutnik**:
dopuštene translacije čine područje dimenzija `(korisnaŠirina − širinaOkvira) ×
(korisnaVisina − visinaOkvira)`. Egzaktno, bez Clippera.

Definicija ostaje napisana kao erozija da bi remnant lim i lim s greškom kasnije bili promjena
ulaza, a ne promjena algoritma.

### 3.4 Gdje živi

Erozija nepravokutnog područja traži Minkowski aparat, dakle Clipper, dakle **`Inostvor.Cam`**
(ADR-001). Jezgra poznaje samo rezultat kao geometriju. Pravokutni slučaj je aritmetika i
smije biti gdje god, ali se izvodi kroz isti ugovor da pozivatelj ne razlikuje slučajeve.

---

## 4. Podaci koje placement algoritam treba (semantika, bez API-ja)

### 4.1 Po dijelu

- stabilan identitet (`Part.Id`, ADR-006) i količina;
- za **svaku dopuštenu orijentaciju**: izvedeni nesting obris, njegov ključ (§1) i okvir.

Orijentacija nije parametar koji algoritam primjenjuje na jedan obris — svaka orijentacija je
vlastita, unaprijed izvedena geometrija. To slijedi iz §1.1 i iz cijene iz N4.

### 4.2 Po limu

- korisno područje kao geometrija (§3.2), ne dimenzije + margina;
- identitet zalihe (`SheetStock.Id`) i koliko je limova dostupno.

### 4.3 Zaključani komadi

`NestingInput.LockedPlacements` postoji i danas se ignorira. U NFP pretrazi zaključan komad je
**nepomična geometrija kao svaka druga** — dakle dodatni parovi u kešu, ne poseban slučaj u
algoritmu. To je pojednostavljenje, ne dodatni rad.

### 4.4 Od NFP dobavljača

Za **uređen par** orijentiranih geometrija: područje zabranjenih translacija. Uređen jer par
nije simetričan (izmjereno u N4).

### 4.5 Zatvoren skup parova — i zato predračun ima smisla

**Skup parova koji će pretraga trebati je poznat prije nego pretraga počne**: svi uređeni
parovi (dio × orijentacija), plus parovi sa zaključanim komadima. To je čista funkcija ulaza,
**neovisna o napretku pretrage**.

To je ono što opravdava predračun s napretkom i otkazivanjem iz N4.f: nije procjena nego
izbrojiv skup. Uz `k` oblika i `r` orijentacija to je `(k·r)²` uređenih parova — i to je
brojka koju korisnik smije vidjeti prije nego predračun počne, jer pri 28 s po paru
LUBANJA-klase razlika između 4 i 144 para nije tehnički detalj.

### 4.6 Izlaz

`Placement` po ADR-011: dio, lim, translacija, orijentacija (rotacija + zrcaljenje), okvir,
status. Algoritam ga proizvodi; **predračun ga ne dira** (N4.f).

---

## 5. Što ovaj dokument NE odlučuje

- Javni API — svjesno, do N5.4.
- Vrijednosti redukcijskih koraka iz N4 i žive li u `NestingGeometryOptions`.
- Sudbinu `ShelfNestingStrategy`: ostaje registrirana kakva je dok se ne dokaže da je treba
  mijenjati. Problem je aktivni inkrementalni put, ne ona.
- Ponašanje skupne operacije naspram ručnih izmjena (N5.2).
- Nepravokutne limove (remnant) — definicije ih ne priječe, ali ih ne uvode.

## 6. Provjere — sve tri izvršene

Redoslijed je bio mirror → rotacija → ε, namjerno: prve dvije su dokazi s jednoznačnim ishodom,
treća je mjerenje s odlukom.

### 6.1 Kanonizacija zrcaljenja — DOKAZANO

`NestingTransformIdentityTests`. Identitet `(Vertical, θ+180°) ≡ (Horizontal, θ)` vrijedi
**egzaktno na razini matrica**: redoslijed u `PlacementTransform` je mirror → rotacija, pa je
`R(θ+180)·M_V = R(θ)·R(180)·M_V = R(θ)·M_H`, jer `(−I)·M_V` na `(x,y)` daje `(−x, y)`, a to JE
`M_H`.

Provjereno nad `sub_93x51` i `LUBANJA` pri kutovima 0, 90, 37, 123.456 i 270, usporedbom
**skupa točaka** (ne ključa), prag 1e-9. Uz čuvar koji tvrdi da zrcaljenje te obrise stvarno
mijenja — inače bi dokaz nad simetričnim oblikom bio prazan.

Kanonski oblik: zrcaljenje ∈ {None, Horizontal}, rotacija u [0°, 360°).

### 6.2 Kvantizacija rotacije — DOKAZANO, uz razliku koju nismo očekivali

`NestingRotationIdentityTests`. Za **cijele** kutove aritmetika je egzaktna (cijeli brojevi su u
`double` točni), pa put 0 → 90 → 180 → 270 → 360 kroz `PlacementOrientation.Rotate` vraća
**bitwise** isti kut — iz sva četiri početna kuta, u oba smjera, i za najkraći put
naprijed-nazad. Kvantizacija tu nije potrebna.

Za **necijeli** kut svako međuzbrajanje zaokružuje i puni krug ne mora vratiti bitwise istu
vrijednost. Geometrijski nebitno, ali ključ je usporedba vrijednosti. Zato:
**rešetka 1e-6 stupnja** — na dijelu od 1 m odgovara pomaku od ~17 nm, dakle red veličine ispod
svake geometrijske tolerancije u projektu, pa ne može sakriti stvarnu razliku oblika.

Usput provjereno i nešto što nitko nije tvrdio: kompenzacija središta gabarita
(`KeepingCenter`) je **povratna** — geometrija se nakon punog kruga vraća na isto mjesto unutar
1e-9 mm, pa se četiri pomaka ne akumuliraju.

### 6.3 ε — IZMJEREN

Vidi §2.4. Izmjereno ≈ 0.01 mm, odabrano 0.02 mm za današnji lanac, uz obavezu ponavljanja
pokusa pri promjeni redukcijske politike.
