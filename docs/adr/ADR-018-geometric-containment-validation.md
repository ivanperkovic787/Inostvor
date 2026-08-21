# ADR-018 — Geometrijska validacija sadržanosti (rupa unutar vanjske konture)

**Status:** PRIJEDLOG (čeka potvrdu vlasnika prije implementacije)
**Kontekst:** Parametarski oblici (ADR-017) imaju per-shape `Validate(ShapeParameterSet)` koji provjerava
odnose parametara (npr. odmak rupe ≥ polumjer). Taj pristup je KRHAK: lako se propusti slučaj — npr.
pločica s R20 zaobljenim kutom i rupom na odmaku 10: rupa upada u odrezani kut, a formula za ravni rub
to ne vidi. Vlasnik s pravom traži da „jedan parametar ne ugrozi cijeli oblik" **sustavno**, ne
gomilanjem formula po obliku.

## Odluka

Uvesti **geometrijski backstop**: validacijsko pravilo koje radi na GENERIRANOJ geometriji (konturama),
ne na parametrima — pa vrijedi za SVE oblike (uključujući buduće) i za DXF, dokazivo, bez ijedne
per-shape formule.

Novo pravilo (isti kontrakt `IValidationRule` kao postojeća OpenContour / SelfIntersection /
DuplicateGeometry / ZeroLengthSegment pravila — otvoren skup, ADR-002/M3):

**`HoleContainmentRule`** — svaka `Hole` kontura mora biti U CIJELOSTI unutar svoje `Outer` konture i
NE smije sjeći njezinu granicu. Ako rupa siječe ili izlazi izvan vanjske konture → nalaz.

Per-shape `Validate` OSTAJE kao brzi pre-check (trenutačna povratna informacija u Properties tijekom
tipkanja), ali geometrijsko pravilo je POUZDANA MREŽA: hvata sve što per-shape formula propusti,
automatski za svaki novi oblik.

## 1. Algoritam (deterministički, tolerancija iz `Kernel.Tolerance`)

Konture se već tessellaraju u poligone (lukovi → točke; postoji tessellacija u Geometry/Rendering).
Za svaki par (Outer O, Hole H) gdje H je klasificiran kao rupa unutar O:

1. **AABB pre-filter:** ako se okviri ne preklapaju → preskoči (ne bi trebalo za rupu, ali jeftino).
2. **Presjek granica:** ako ijedan segment H siječe ijedan segment O → rupa prelazi rub → **nalaz**.
3. **Sadržanost:** ako nema presjeka, provjeri je li reprezentativna točka H (npr. prvi vrh) UNUTAR O
   (point-in-polygon, even-odd). Ako je izvan → rupa je cijela izvan materijala → **nalaz**.

Korak 2 hvata slučaj „rupa viri kroz rub" (uklj. zaobljeni kut); korak 3 hvata „rupa potpuno izvan".

## 2. Severity

- **Rupa SIJEČE vanjsku granicu** (topologija slomljena — rupa se spaja s vanjskim prostorom):
  `Error` (blokira G-kod; rez je besmislen).
- Opcijski budući nijansu „rupa preblizu rubu bez sjecišta" (rizik mosta) → `Warning`. NIJE u ovom ADR-u.

## 3. Odnos prema per-shape `Validate` (ADR-017)

| | per-shape `Validate` | `HoleContainmentRule` (ovaj ADR) |
|---|---|---|
| radi na | parametrima (prije generiranja) | generiranoj geometriji |
| brzina | trenutačno (tipkanje) | po reobradi (jeftino, AABB) |
| pokrivenost | ono što autor oblika predvidi | SVE, dokazivo, i DXF |
| uloga | brzi UX pre-check | pouzdana mreža / izvor istine |

Per-shape formule se NE gomilaju za nove slučajeve — geometrija sama kaže je li rupa izašla. Postojeće
per-shape provjere ostaju (brz UX), ali nisu više jedina obrana.

## 4. Utjecaj

- **Geometry modul:** novo `HoleContainmentRule : IValidationRule` + tessellacijski/point-in-polygon
  helperi (reuse postojećih); registracija u `AddInostvorGeometry`. Bez promjene javne površine
  (pravila su interna, teku kroz postojeći `ValidationReport`).
- Prikaz automatski: nalaz ide u `PartResult.Validation` → Validation kartica + scena markeri (kao i
  ostala pravila).
- Bez diranja ADR-017 oblika (mogu zadržati svoje brze `Validate`, ili ih s vremenom stanjiti).

## 5. Faze

1. **B1:** `HoleContainmentRule` (presjek granica + sadržanost) + testovi (uklj. slučaj pločice s
   zaobljenim kutom sa zaslona; krug-u-krugu ispravan; rupa-preko-ruba nalaz).
2. **(kasnije)** opće `ContourOverlapRule` (dvije vanjske konture koje se sijeku / preklapaju rupe) —
   zaseban inkrement kad zatreba (nesting/compound dijelovi).

## 6. Napomena o redoslijedu

Ovaj ADR je nezavisan od ADR-017 faza; može se raditi paralelno ili nakon vizualnog kataloga (Faza B
ADR-017). Preporuka: napraviti B1 uskoro jer izravno rješava sinoćnji problem (rupa preko kuta) za sve
buduće oblike odjednom.
