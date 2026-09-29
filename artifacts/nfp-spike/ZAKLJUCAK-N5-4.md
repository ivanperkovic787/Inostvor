# ZAKLJUČAK N5.4 — mjerni krug (izvedivost pretrage)

Sažetak tri spikea nad postojećim kodom, bez ijedne izmjene produkcijskog koda:

- `N5-4-KANDIDATI.md` — Inner Fit i kandidati za jedan par;
- `N5-4-PRETRAGA.md` — skaliranje pretrage, N postavljenih + jedan novi (**baseline**);
- `N5-4-PRETRAGA-AABB.md` — isti pokus uz gabaritni predfiltar.

Pitanje kruga nije bilo „kako izgleda N5.4", nego **„možemo li ga arhitekturno izvesti"**. Odgovor
je da, uz poznate troškove.

---

## Potvrđeno

### 1. NFP predračun je zatvoren skup

- odrediv iz **geometrija × dopuštenih orijentacija**;
- **ne ovisi o N ni o odlukama pretrage** — translacija je namjerno izvan ključa, a pretraga bira
  samo translacije;
- nakon zasićenja dohvat iz keša je praktički zanemariv.

| N | novih ključeva | dohvat |
|---|---|---|
| 1 | 2 | 1580 ms |
| 2 | 2 | 972 ms |
| 4 | 4 | 1431 ms |
| 8 | **0** | **0,35 ms** |
| 16 | **0** | **0,63 ms** |

Zasićenje na 8 je točno za pokus (4 stacionarne varijante × 2 pomične); strop punog problema je
(k·r)² = 16, kad bilo koji komad može biti novi.

Konstrukcija koja to omogućuje: NFP se kešira za kanonski položaj i translatira,
`NFP(A na p, B) = NFP(A, B) + p`. Identitet geometrije je po dijelu, ne po komadu.

### 2. Broj kandidata raste linearno s N

`po komadu`: 469 → 457 → 453,3 → 453,3 → 453,3.

Lokalni prostorni kontakt ograničava broj relevantnih NFP-ova: NFP-ovi se sijeku samo ako se
preklapaju, a komad susjeduje s ograničenim brojem drugih. Presjeci NFP × NFP u izmjerenom rasponu
**ne stvaraju kvadratni rast broja kandidata**.

### 3. AABB predfiltar uklanja kvadratni član po broju NFP parova

Pri N = 16:

| | bez filtra | s filtrom |
|---|---|---|
| obrađenih NFP parova | 496 | **73** |
| kandidat × NFP provjera | 132 258 | **8 114** |
| generiranje + validacija | 11,87 s | **1,69 s** |

**Konačni skup kandidata i broj prihvatljivih identični su baselineu** — test to tvrdi i pada ako
nisu. Filtar je nadskup: margina gabaritnog testa (1e-3 mm) je tisuću puta veća od tolerancije
dodira u `LineLineIntersection` (1e-6 mm).

Faktor ukupnog vremena po udvostručenju N s filtrom: 2,4 → 2,1 → 3,1 → **2,05**. Sukladno
linearnom na najvećem N; s pet točaka i jednim skokom na 4→8 nije dokazano linearno.

### 4. Preostali trošak je druga dimenzija problema

| | parova | generiranje | po paru |
|---|---|---|---|
| bez filtra | 496 | 8 137 ms | 16,4 ms |
| s filtrom | 73 | 1 378 ms | **18,9 ms** |

Cijena **po paru je ista** — filtar je smanjio broj parova, ne rad unutar para. Dominira
`segment × segment` provjera unutar NFP para (~222 × 222 ≈ 49 000 testova), dakle **O(v²) po
stvarno relevantnom paru** — os broja vrhova, ne broja komada.

### 5. AabbTree se NE uvodi za NFP parove

Parovi kroz gabaritni filtar rastu približno linearno, a sama gabaritna provjera svih parova je
zanemariva (496 usporedbi pri N = 16). Stablo nad NFP-ovima nema što dobiti.

Indeksiranje **bridova unutar para** je potencijalna buduća optimizacija, i obrazac za nju već
postoji u kodu (`AabbTree<T>` nad segmentima u `HoleContainmentRule` i `LeadEvaluator`). Ali
**trenutno nema izmjerenog razloga da se uvede.**

---

## Arhitekturna posljedica

```
ulaz
 │
 ├─ geometrije × rotacije
 │        ↓
 │   zatvoren NFP skup
 │        ↓
 │   predračun + keš
 │
 └─ pretraga
          ↓
     IFP + NFP kandidati
          ↓
     AABB predfiltar
          ↓
     stvarni presjeci / validacija
```

**Ne optimizira se ono što trenutno nije usko grlo.** Indeks bridova, `AabbTree`, NFP algoritam i
kandidatna logika ostaju kakvi jesu.

---

## Doseg ovih brojeva

**1,69 s pri N = 16 je mjerenje generiranja i validacije kandidata za konkretan skup
`sub_93x51` + `fi55`, rotacije `[0°, 90°]`, i konkretan raspored (mreža s korakom 150 mm) — a ne
opća tvrdnja o performansama N5.4.**

Konkretno ne pokriva:

- **LUBANJA-klasu:** trošak po paru raste s O(v²); 323 vrha daju ~104 000 testova po paru umjesto
  ~49 000;
- **gušći raspored:** stvaran nesting pakira tijesnije od mreže od 150 mm, pa kroz filtar prolazi
  više parova;
- **cijeli raspored:** postavlja se komad po komad, pa je ukupni trošak zbroj po koracima — gruba
  procjena za 16 komada ~13 s, **procjena iz tablice, ne mjerenje**;
- **NFP vrijeme:** ima izmjereno ~2× rasipanje između pokretanja (28,35 s naspram 55,7 s za istu
  konfiguraciju LUBANJE).

---

## Što slijedi

Iz „možemo li ovo arhitekturno izvesti?" u **projektiranje stvarnog search algoritma i njegovog
modela napretka i otkazivanja**. Potonji nema postojeće infrastrukture: `CancellationToken` i
`IProgress` nemaju ni jedan pogodak u `src/` (`docs/design/N5-4-INVENTAR.md` §4).
