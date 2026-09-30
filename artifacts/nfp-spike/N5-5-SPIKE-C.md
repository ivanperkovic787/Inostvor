# N5.5 — SPIKE C: unija po blokovima (samo spike, nije kandidat za produkciju)

Generirano: 2026-09-30 20:35 — `NfpUnionBlocksSpikeTests` (trait `Mjerenje`).

Produkcijski obrisi (`FromContours`, razmak 5 mm, pod 0°). **ref** = `ClipperAdapter.MinkowskiDiff` (produkcija); **C0** = vlastiti četverokuti + jedna unija (kontrola, samo ako ref < 5 s); **C1** = unija po retku nepomičnog + stablo parnih unija. Validnost: mreža 41×41 translacija preko okvira ref NFP-a, istina = površina presjeka > 1e-6 mm²; neslaganje unutar 0.01 mm od ref ruba = rubni slučaj. Jedno pokretanje.

## prsten100 × prsten100 (katalog, self)

Vrhova: nepomični 142, pomični 142 → 20164 četverokuta.

| varijanta | vrijeme [ms] | prstenova (vanjskih / rupa) | vrhova ukupno | vrhova vanjskog | okvir vanjskog [mm] | površina vanjskog [mm²] | Hausdorff prema ref [mm] | XOR površina prema ref [mm²] |
|---|---|---|---|---|---|---|---|---|
| ref (produkcija) | 2921.8 | 1 (1 / 0) | 316 | 316 | 209.898 × 209.948 | 34607.664 | — | — |
| C0 (kontrola: jedna unija) | 2179.8 | 1 (1 / 0) | 316 | 316 | 209.898 × 209.948 | 34607.664 | 0 | 0 |
| C1 (retci + stablo) | 106.9 | 1 (1 / 0) | 322 | 322 | 209.898 × 209.948 | 34607.649 | 0.001025 | 0.010162 |

C1 po fazama: četverokuti 4 ms, unije redaka 64 ms, stablo 39 ms. Omjer ref / C1: **27.3×**.

Validnost na mreži translacija (istina = presjek postavljenih obrisa):

| | točaka | slaže se s istinom | neslaganja (od toga rubnih) |
|---|---|---|---|
| ref | 1681 | 1681 | 0 (0) |
| C1 | 1681 | 1681 | 0 (0) |
| C1 prema ref | 1681 | 1681 | 0 |

## DXFPAR0101 × DXFPAR0102 (križni)

Vrhova: nepomični 628, pomični 558 → 350424 četverokuta.

| varijanta | vrijeme [ms] | prstenova (vanjskih / rupa) | vrhova ukupno | vrhova vanjskog | okvir vanjskog [mm] | površina vanjskog [mm²] | Hausdorff prema ref [mm] | XOR površina prema ref [mm²] |
|---|---|---|---|---|---|---|---|---|
| ref (produkcija) | 52209.1 | 1 (1 / 0) | 1148 | 1148 | 650.671 × 663.183 | 283216.823 | — | — |
| C0 (kontrola: jedna unija) | — preskočeno (ref preskup) | | | | | | | |
| C1 (retci + stablo) | 799.3 | 18 (1 / 17) | 1219 | 1152 | 650.671 × 663.183 | 283216.772 | 0.00107 | 0.074086 |

C1 po fazama: četverokuti 102 ms, unije redaka 421 ms, stablo 275 ms. Omjer ref / C1: **65.3×**.

Validnost na mreži translacija (istina = presjek postavljenih obrisa):

| | točaka | slaže se s istinom | neslaganja (od toga rubnih) |
|---|---|---|---|
| ref | 1681 | 1681 | 0 (0) |
| C1 | 1681 | 1681 | 0 (0) |
| C1 prema ref | 1681 | 1681 | 0 |

## DXFPAR0103 × DXFPAR0103 (self, patološki)

Vrhova: nepomični 622, pomični 622 → 386884 četverokuta.

| varijanta | vrijeme [ms] | prstenova (vanjskih / rupa) | vrhova ukupno | vrhova vanjskog | okvir vanjskog [mm] | površina vanjskog [mm²] | Hausdorff prema ref [mm] | XOR površina prema ref [mm²] |
|---|---|---|---|---|---|---|---|---|
| ref (produkcija) | 1228256.5 | 1 (1 / 0) | 1145 | 1145 | 374.9 × 446 | 120240.4 | — | — |
| C0 (kontrola: jedna unija) | — preskočeno (ref preskup) | | | | | | | |
| C1 (retci + stablo) | 1857.7 | 7 (1 / 6) | 1174 | 1150 | 374.9 × 446 | 120240.402 | 0.001174 | 0.000848 |

C1 po fazama: četverokuti 219 ms, unije redaka 1034 ms, stablo 604 ms. Omjer ref / C1: **661.2×**.

Validnost na mreži translacija (istina = presjek postavljenih obrisa):

| | točaka | slaže se s istinom | neslaganja (od toga rubnih) |
|---|---|---|---|
| ref | 1681 | 1681 | 0 (0) |
| C1 | 1681 | 1681 | 0 (0) |
| C1 prema ref | 1681 | 1681 | 0 |

## Gate kontrole C0

**PROŠLO** — vlastiti četverokuti + jedna unija reproduciraju produkcijski rezultat na parovima gdje je izmjereno. C1 se smije interpretirati kao isti izračun s drugim redoslijedom unije.

> Spike. Iz ovoga se ne izvodi produkcijska odluka.
