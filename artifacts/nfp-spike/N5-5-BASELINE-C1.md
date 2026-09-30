# N5.5 — C1 BASELINE NFP raspoređivača

> **C1 baseline** — NFP parovi se računaju blok-unijom (`ClipperAdapter.MinkowskiDiffBlocks`,
> `docs/design/N5-5-ODLUKA-C1.md`). Povijesni baseline prije C1 (jedna Clipperova unija) ostaje
> nepromijenjen u `N5-4-BASELINE.md` i NIJE dobiven C1-om.

Generirano: 2026-09-30 21:45 — `NfpArrangeBaselineTests` (trait `Mjerenje`).

## Slučaj: `sub_93x51` × 8 + `fi55` × 8

Lim 2000 × 1000 mm, margina 10 mm, razmak 5 mm, `AllowedRotations = [0, 90]`, tolerancija tessellacije 0.05 mm. Produkcijski lanac, **bez redukcije obrisa**.

| faza | vrijednost |
|---|---|
| varijante (`ResolveVariants`) | 4 varijanti, **25 ms** |
| parovi (`PreparePairs`) | 16 NFP-ova, **738 ms** (46.1 ms/par) |
| pretraga (`Arrange`) | 16 komada, **2047 ms** |
| **ukupno** | **2810 ms** |

Provjera rezultata (stvarni, nenapuhani obrisi — neovisno o pretrazi):

- ishod `Success`, postavljeno 16 / 16;
- najveća površina preklapanja: 0 mm²;
- najmanji razmak među komadima: 4.996 mm (zadano 5);
- okvir rasporeda: 1257.5 × 55 mm.

## Doseg

- Jedno pokretanje; N4 je izmjerio ~2× rasipanje vremena NFP-a između pokretanja.
- LUBANJA-klasa **namjerno nije** u ovom baselineu (odluka 4.4e): par LUBANJA × LUBANJA bez redukcije
  nije završio ni nakon 122 s u N4, pa bi rezultat mjerio trošak Clippera/predračuna, a ne pretragu.
  Redukcija obrisa i LUBANJA su zasebna sljedeća tema.
- Nijedna optimizacija nije uvedena prije ovog broja.
