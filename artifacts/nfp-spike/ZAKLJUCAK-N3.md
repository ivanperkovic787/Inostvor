# N3 — zaključak

Ručna analiza nad `N3-IZVJESTAJ.md`, koji generira `NfpClarificationTests`.

## Metodološki ispravak prema N2

Poredak je **unaprijed zaključan** na `MinkowskiDiff(B, A)` — uzorak je dio koji se pomiče, staza je dio
koji stoji. N2 ga je birao isprobavanjem, pa izbor i provjera nisu bili neovisni. Ovdje je poredak ulazna
pretpostavka, a kolizija se računa odvojeno (booleov presjek stvarnih poligona). **0 neslaganja.**

---

## N3.1 — Što je drugi prsten: **rupa, i to točno „B stane unutar A"**

Isti obrazac u sva četiri para: **2 prstena, vanjski CCW, unutarnji CW.** CW znači rupu, ne zasebnu
komponentu.

Površina rupe se poklapa s analitičkom vrijednošću skupa translacija u kojima je B **u cijelosti unutar**
A:

| par | rupa [mm²] | analitički očekivano |
|---|---|---|
| pravokutnik 100×60 ÷ 40×30 | 1800 | (100−40) × (60−30) = **1800** |
| krug r40 ÷ r15 | 1959.6 | π × 25² = **1963.5** (razlika je tesselacija) |
| L ÷ pravokutnik | 725 | — |
| L ÷ L | 100 | — |

**Zašto tu rupu smijemo — i moramo — ignorirati.** Translacija u kojoj B leži cijeli unutar A **jest**
kolizija za nesting: dva komada ne smiju dijeliti prostor. Ako bi se prstenovi čitali kao poligon s rupom
(pravilno popunjavanje), to bi područje ispalo *izvan* NFP-a i takve bi se translacije proglasile
slobodnima — komadi bi se preklapali.

Zato `PointInPolygon` **nad samim vanjskim prstenom** daje ispravan odgovor: rupa se time popunjava.
To više nije proizvoljni `TakeLargest()` nego **izrečena odluka: NFP se čita kao popunjeni vanjski obris.**

**Uvjet pod kojim ta odluka vrijedi.** Ispravna je jer su naši A i B jednostruko povezani — N1 vraća
**samo vanjski obris**, bez rupa. Da A ima stvarnu unutarnju šupljinu dovoljno veliku za B (prsten, okvir),
smještaj B u tu šupljinu ne bi bio kolizija, a popunjavanje bi ga lažno prijavilo. **Ako se ikad uvede
slaganje komada u rupe drugih komada, ova odluka pada i mora se preispitati.**

---

## N3.2 — Stvarna geometrija: prolazi

| par | A točaka | B točaka | NFP točaka | NFP okvir | neslaganja |
|---|---|---|---|---|---|
| `1.dxf` ÷ `1.dxf` | 4 | 4 | 8 | 100 × 40 | 0 |
| `100x100_20xHF.dxf` ÷ isti | 4 | 4 | 8 | 200 × 200 | 0 |
| `sub_93x51.dxf` ÷ `fi55.dxf` | 28 | 53 | 81 | 147.8 × 105.9 | 0 |
| `LUBANJA_VW_200x190.dxf` ÷ `sub_93x51.dxf` | **720** | 28 | **336** | 292.9 × 239.3 | 0 |

Svi su prošli kroz **isti N1 put** koji koristi proizvodnja.

Dva zapažanja:

- **NFP može imati MANJE točaka od ulaza.** Lubanja ima 720 točaka obrisa, a NFP 336 — Clipper usput
  pojednostavljuje. Dobro za trošak N4, ali znači i da NFP nije puka konvolucija vrhova.
- **`1.dxf` i `100x100_20xHF.dxf` imaju vanjski obris od samo 4 točke.** Njihova je složenost u rupama, a
  rupe u nesting obris ne ulaze. Za slaganje su to pravokutnici — što je ispravno, ali znači da ta dva
  para **ne ispituju konkavnost**; nju pokrivaju `sub_93x51 ÷ fi55` i par s lubanjom.

---

## N3.3 / N3.4 — Zaključana semantika

```
t unutar NFP-a   → A i B se preklapaju
t na granici     → dodiruju se; NIJE preklapanje
t izvan NFP-a    → ne preklapaju se
```

Dodir je izmjeren egzaktno na pravokutnicima: pri translaciji (100, 0) presjek je 0, a Clipper vraća
`IsOn`. Odluka „dodir nije kolizija" je ispravna jer razmak već nosi `SpacingBetweenParts` (N1): obrisi su
napuhani za `S/2`, pa dodir napuhanih obrisa znači **pun razmak `S` između stvarnih kontura**. Da se dodir
tretira kao kolizija, taj razmak ne bi bio dostižan.

---

## Tvrdnja koju N3 ostavlja za N4

> `MinkowskiDiff(B, A)` nad našim determinističkim nesting poligonima daje geometriju u koordinatnom
> sustavu translacije dijela B. Njezin **vanjski prsten, čitan kao popunjen**, deterministički određuje
> koliziju A/B: unutra = preklapanje, na granici = dodir (nije preklapanje), izvan = slobodno.

Provjereno na 4 sintetska i 4 stvarna para, s neovisnom provjerom kolizije, uz unaprijed fiksiran poredak.

---

## Što N3 i dalje NE dokazuje

- **Trošak nije mjeren.** Lubanja ÷ sub daje NFP od 336 točaka u jednom pozivu; koliko to košta pri
  stotinama dijelova i desecima kandidat-pozicija, ne znamo.
- **Rotacije nisu ni dotaknute.** Svaki kut traži vlastiti NFP.
- **Inner Fit (granica lima) nije ispitan** — to je druga vrsta upita i dolazi u N4.
- **Degenerirani ulazi** (dio s samododirom, obris nakon offseta koji se raspadne) nisu ispitani.
- Popunjavanje rupe vrijedi samo dok A nema stvarnu šupljinu za slaganje — vidi N3.1.

## Stanje koda

Spike i dalje ne dira `NestingService`, `ShelfNestingStrategy`, `Placement`, UI ni cache. Tri metode u
`ClipperAdapter` nose oznaku **N2 SPIKE**; uz ovaj ishod `MinkowskiDiff` prelazi u temelj N4, pa tu oznaku
tada treba zamijeniti stvarnim ugovorom.
