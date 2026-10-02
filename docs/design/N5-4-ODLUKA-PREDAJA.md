# N5.4 — ODLUKA: eksplicitna predaja NFP-ova pretrazi

**Status:** zaključano (arhitekturna odluka N5.4). **REVIDIRANO u N5.10** — vidi bilješku ispod.

> **N5.10 revizija (2026-10-02):** potpuna eager priprema svih v² parova zamijenjena je predajom IZVORA NFP-ova
> (`INfpProvider`) koji parove računa na zahtjev pretrage. Razlog: P4b je na stvarnom poslu (52 DXF-a) pokazao da
> pretraga koristi samo 24,5 % pripremljenih parova, uz bit-identične obrise i identičan raspored (P4d na četiri
> skupa). Granica iz ove odluke ostaje: pretraga ne vidi Clipper, keš ni `INestingCollisionService`; token je sada i u
> pretrazi (prekid je stvaran). `PreparedNfpSet` ostaje kao eager izvor istog ugovora. Detalji:
> `N5-10-DIZAJN-LIJENI-NFP.md`.
**Podloga:** `N5-4-INVENTAR-NFP.md` §4, `ZAKLJUCAK-N5-4.md`, zatvoren N5.4 lifecycle.

---

## Odluka

Predračun proizvodi **nepromjenjiv, potpun skup NFP-ova** za konkretan poziv raspoređivača. Pretraga
čita **isključivo taj skup**. Promašaj je **greška ugovora**, nikad izračun.

```
PLACEMENTI + GEOMETRIJE + ROTACIJE
              │
              ▼
       NFP PREDRAČUN
       token + napredak
              │
              ▼
      nepromjenjiv NFP skup
              │
              ▼
          PRETRAGA
     samo čita NFP-ove
     sinkrono · deterministički
              │
              ▼
        Placement[]
```

## Zašto

**1. Nema skrivenog CPU rada.** Implicitna predaja kroz keš singletona znači da pretraga na promašaju
tiho pokrene `MinkowskiDiff` — 28–56 s za LUBANJA-klasu, bez napretka i bez prekida. Tada
„predračun" nije predračun. Kod eksplicitne predaje:

```
Get(ključ)  →  postoji: vrati
            →  ne postoji: greška ugovora
```

Nepokriven par se vidi odmah, kao iznimka, a ne kao tajanstveno sporo pokretanje.

**2. Token ostaje na pravom mjestu.** Token i napredak pripadaju „izračunaj ovaj poznati skup
NFP-ova", ne „traži najbolji raspored". Petlja predračuna treba samo sučelje
`INestingCollisionService` iz Core, pa **ni `Inostvor.Cam` ni Clipper ne vide token**.

**3. Pretraga postaje jednostavnija.** Ne zna za Clipper, keš, `MinkowskiDiff`, otkazivanje, napredak
ni trajanje NFP-a. Dobiva gotove, nepromjenjive geometrijske činjenice.

## Imenovanje

Objekt se **ne zove „cache"** — keš je implementacijski detalj predračuna. Radni naziv:
**`PreparedNfpSet`**. Predstavlja *potpun skup NFP-ova potreban za konkretan poziv raspoređivača*.

Postojeći singleton keš u `NestingCollisionService` ostaje **samo mehanizam predračuna**, ne dio
ugovora prema pretrazi.

## Definicija skupa — što je „potpun"

### Uloge nisu u ulazu

U mjerenju (`N5-4-PRETRAGA.md`) novi komad je bio fiksiran na `sub`, pa je trebalo 2 × 4 = 8 parova.
U operaciji **PRESLOŽI** nema fiksnog novog komada: svaki komad na limu je u nekom trenutku pomičan,
a svaki već postavljen nepomičan. Uloge **određuje poredak pretrage**, a rotaciju nepomičnog komada
**odlučuje pretraga** kad ga postavi. Nijedno od toga nije poznato predračunu.

### Dvije moguće definicije

| | skup | izvodi se iz | invariant |
|---|---|---|---|
| **(a)** | svi uređeni parovi nad varijantama `(dio, rotacija)` na limu — `(k·r)²`, uključujući dio sam sa sobom | **samo ulaza** | „zatraženo ⊆ skup" **strogo**; „izračunato ⊆ zatraženo" **ne vrijedi** — višak se mjeri kao omjer |
| **(b)** | samo parovi sukladni poretku konkretne strategije | ulaza **i unutarnjeg poretka strategije** | oba smjera strogo |

**(a) je ugovor.** Vrijedi za bilo koju strategiju pretrage i ne veže predračun za njezin unutarnji
poredak. **(b) je optimizacija** koju bi mogla ponuditi konkretna strategija, uz svjesno prihvaćeno
vezanje.

**Cijena (a), izgovorena:** višak parova. Za lim s LUBANJA-klasom svaki par u kojem ona sudjeluje
košta desetke sekundi, pa višak nije zanemariv. Mjeri se, ne pretpostavlja.

### Varijante

Predračun iz ulaza izvodi jedinstvene `(dio, rotacija)` varijante. Identitet je **po dijelu**
(`PartId`), ne po komadu — inače 50 kopija istog dijela ne bi dijelilo izračun (izmjereno:
zasićenje ovisi upravo o tome). Preslikavanje placement → dio je dio predračuna.

Primjer `sub` + `fi55`, rotacije `[0°, 90°]`: `sub0`, `sub90`, `fi55·0`, `fi55·90` → **4 × 4 = 16**
uređenih parova.

## Testabilni invarijanti

1. Svaki NFP koji pretraga zatraži **∈** `PreparedNfpSet` — strogo, promašaj je iznimka.
2. Skup je izveden **samo iz ulaza** — isti ulaz daje isti skup, bitovno isti ključevi.
3. Predračun ne proizvodi `Placement` i ne dira UI.
4. Pretraga ne poziva `INestingCollisionService` — provjerljivo zamjenom servisa koji baca.

## Posljedice za redoslijed rada

```
A. NFP priprema                         B. Pretraga
   • varijante (dio, rotacija)             • dobiva PreparedNfpSet
   • zatvoren skup parova (a)              • nema promašaja
   • sekvencijalni izračun                 • nema Clippera
   • token između parova                   • nema tokena
   • napredak x / ukupno                   • nema skrivenog izračuna
   • nepromjenjiv PreparedNfpSet
```

Tek nakon toga **rotirani obris i izvor geometrije** (`N5-4-INVENTAR-NFP.md` §1) — sada je jasno da
pripadaju pripremi, ne pretrazi.

## Izričito izvan ove odluke

- **paralelni predračun** — zasebna optimizacija, ne dio ugovora; utrka u keširanju ostaje poznata
  granica (`N5-4-INVENTAR-NFP.md` §3);
- **trajni keš** — odgođen u `ZAKLJUCAK-N4.md`;
- **definicija (b)** — dopuštena kao optimizacija konkretne strategije, ne kao ugovor.
