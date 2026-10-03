# A — Konzervativno pojednostavljenje nesting obrisa (mini-plan)

Status: **A semantika zaključana za mjerenje V3; proizvodna odluka OTVORENA (čeka V3).** Datum: 2026-10-03.
Podloga: `artifacts/nfp-spike/V1-VELIKI-LIM.md` (zastoj = NFP grunfa, 22 778 vrhova obrisa),
`artifacts/nfp-spike/V2-SLOZENOST-OBRISA.md` (t = 0,1: par > 100× brži, nadskup potvrđen).
Produkcijski kod se u ovom koraku NE mijenja.

## 1. A semantika (zaključano za V3)

```
NestingGeometry = Normalize( Inflate( DP( Tessellate( Orient(Outer) ), t ), S/2 + t ) )
```

| stavka | odluka |
|---|---|
| mjesto | `NestingGeometryService.Build`, između `Tessellate` i `Inflate` |
| što se pojednostavljuje | tesselirana VANJSKA kontura (nesting obris) — ne CAD geometrija, ne putanja, ne kolizija (H3) |
| postupak | Douglas–Peucker uz t (svaka točka tesseliranog obrisa unutar t od pojednostavljenog) |
| napuhavanje | jedno, za S/2 + t; spoj Round kao danas (postojeći `InflateClosed`) |
| kada | za V3: UVIJEK (svaki obris) |
| t | za V3: 0,1 mm |
| okvirna varijanta (više tijela) | nepromijenjena (`BoundingFrame`) |
| ključ keša | mora uključiti t (inače keš miješa geometrije) |
| `EnsureCompatible` | mora provjeravati t |
| ne dira se | CAD, putanja, H3 kolizija, S1 razmak, IFP (sirovi okvir), Row, prekid, Server GC |

**Dokaz nadskupa:** svaka točka tesseliranog obrisa O je unutar t od DP(O) ⇒ O ⊆ DP(O) ⊕ t ⇒
O ⊕ S/2 ⊆ DP(O) ⊕ (S/2 + t). Napuhani A-obris sadrži današnji napuhani obris (do arc tolerancije Round spoja, kao i
danas). Posljedica: stvarni razmak između komada je ≥ S; nikad manji — cijena je samo materijal.

## 2. Proizvodna odluka

**Stanje nakon V3 (odluka korisnika):** t = 0,1 mm — **GO** kao proizvodna vrijednost; „uvijek" — **NO-GO**, ide se na
prag; broj praga OTVOREN do razdiobe vrhova (V4). Napomena: V3 je pokazao smjer pogreške (samo prema van) i praktičan
učinak, ali NE maksimalni stvarni dodatni razmak za svaki slučaj — „0,1–0,2 mm" nije proizvodna specifikacija.

Izvorna pitanja (prije V3):

- Je li t = 0,1 mm prihvatljiv dodatni razmak (izmjereno V2: grunf +0,13 mm vanjski pomak, +0,15 % površine)?
- Uvijek ili samo iznad praga vrhova (prag bi se birao iz izmjerene razdiobe, ne proizvoljno)?
- Rezervna mjerna točka: t = 0,5, samo ako V3 pokaže da 0,1 nije dovoljan.

## 3. V3 — mjerilo prije implementacije (samo test)

A-obrisi se grade u testu (ista funkcija lanca kao produkcija + DP), NFP ide kroz produkcijski kolizijski servis i
produkcijski `NfpSheetArrangeStrategy`; izvor je testni (lijen, paralelan, kao produkcijski).

| skup | baseline | A |
|---|---|---|
| 59 dijelova / 3 zaključana / 8000 × 4000 (V1) | ne završava (V1: zastoj na grunfu) | mjeri se, limit 10 min / 4 GB |
| 52 DXF (referentni) | produkcijski put, raspored se čuva | mjeri se i uspoređuje |

Mjeri: vrijeme, vrh memorije, broj NFP parova, ishod, MaxY, gabarit, promijenjene položaje i kutove, dijelove koji
više ne stanu, vrhove obrisa prije/poslije A za složene dijelove; neovisna provjera A rasporeda stvarnom geometrijom
(H3 kolizija, S1 razmak). Promjena rasporeda nije sama po sebi ni regresija ni poboljšanje — samo se mjeri.

## 4. V3 rezultat (2026-10-03, `artifacts/nfp-spike/V3-POJEDNOSTAVLJENI-OBRIS.md`)

Protokol: kompaktni GC prije svakog rasporeda, izvor/rezultat samo unutar mjerenja, limit 10 min ili porast radne
memorije 4 GiB, test host bez Server GC-a. (Prvi pokušaj V3 bio je nevaljan — apsolutni limit memorije procesa.)

| skup | varijanta | vrijeme | porast memorije / vrh GC heapa | najskuplji poziv izvora | ishod | MaxY | kolizija / razmak |
|---|---|---|---|---|---|---|---|
| 59 / 3 zaključana | produkcija | — | — | — | V1: zastoj na grunfu | — | — |
| 59 / 3 zaključana | A | 387 s | +4,14 GB / 4,11 GB | 25,1 s | **Success 56 / 56** | 1644,4 | 0 / 0 |
| 52 DXF | produkcija | 234 s | +3,72 GB / 3,84 GB | 16,6 s | Success 52 / 52 | 2167 | 0 / 0 |
| 52 DXF | A | 220 s | +1,81 GB / 2,26 GB | 13,8 s | Success 52 / 52 | 2167 | 0 / 0 |

- A uklanja zastoj: veliki lim završava, raspored valjan po stvarnoj geometriji.
- 52 DXF: isti kutovi (0 / 52), isti MaxY i gabarit; 51 / 52 komada pomaknuto (očekivano: obris +0,1 po strani).
  Veličina pomaka nije izmjerena.
- Vrhovi: A značajno smanjuje samo predetaljne obrise (grunf 11,6 %, LUBANJA 39,6 %); normalni dijelovi ~95–100 %
  (Round napuhavanje vraća lukove).
- Vremena i memorija bez Server GC-a; razlika baseline / A na 52 DXF nije interpretirana (redoslijed, GC).

## 5. Zaključane odluke za implementaciju (nakon V4, `artifacts/nfp-spike/V4-RAZDIOBA-VRHOVA.md`)

| odluka | vrijednost |
|---|---|
| t | 0,1 mm |
| prag | > 2000 tesseliranih vrhova (V4: normalni ≤ 352, LUBANJA 720, grunf 16 638–16 641; ništa između 720 i 16 638) |
| LUBANJA | NE dobiva A |
| grunf | DA |
| odluka režima | jednom po dijelu: na tesselaciji NEROTIRANE vanjske konture, prije `Orient`; obje orijentacije u istom režimu |
| DP / Inflate / spoj | DP prije Inflate; Inflate S/2 + t; Round |
| ispod praga | točno postojeći put (bitno ista geometrija) |
| ne dira se | CAD, putanja, H3 kolizija, S1, IFP, Row, prekid (C), Server GC |

## 6. Mini-plan implementacije (čeka GO)

**Core (javni ugovor, PublicAPI):**
1. `NestingGeometryOptions`: `DefaultSimplificationToleranceMm = 0.1`, `DefaultSimplificationThresholdVertices = 2000`;
   init svojstva `SimplificationToleranceMm` i `SimplificationThresholdVertices` sa zadanim vrijednostima (produkcijski
   put ih dobiva bez izmjene pozivatelja; testovi mogu spustiti prag).
2. `NestingGeometryKey`: init svojstvo `SimplificationToleranceMm` (zadano 0 = postojeći režim) — isti obrazac kao
   `Mirror`. Postojeći ključevi ostaju bitno isti; A ključ se razlikuje od ne-A ključa iste konture, pa ih keš nikad
   ne miješa.
3. `LazyNfpProvider.EnsureCompatible` / `PreparedNfpSet.EnsureCompatible`: uz razmak i toleranciju provjeravaju i
   `SimplificationToleranceMm` i `SimplificationThresholdVertices` (razrješenje ih pamti kao i razmak/toleranciju).

**Cam (`NestingGeometryService.Build`):**
4. Nakon odabira jedne `Outer`: `Tessellate(outer.Polyline)` NEROTIRANE konture → broj vrhova > prag ⇒ A režim.
   Odluka ovisi samo o konturi i opcijama — ista za 0° i 90°.
5. A režim: `Orient → Tessellate → DP(t) → Inflate(S/2 + t) → Normalize → Polygon` (ključ s t). Ne-A: postojeći kod,
   nepromijenjen redoslijed i argumenti.
6. DP: novi `internal static` u `Inostvor.Cam.Nesting` (zatvoreni prsten, iterativno, kao sonda V2/V3); okvirna
   varijanta (više tijela) nepromijenjena.

**Testovi (novi):**
- ispod praga: za LUBANJA, DXFPAR0101, katalog — obris JEDNAK prijepisu starog lanca (Tessellate → Inflate(S/2) →
  Normalize), točka po točka; ključ bez simplifikacije;
- iznad praga (grunf): A režim pod 0° i 90°, ključ nosi t, broj vrhova ≪ produkcijskog, **nadskup** starog obrisa
  (površina izvan ≤ 0,05 mm²);
- režim ne ovisi o kutu: sniženi prag (npr. 100) na dijelu s lukovima — isti režim pod 0° i 90°;
- ključ: isti dio, A i ne-A (prag sniženjem) → različiti ključevi; `EnsureCompatible` baca na različite opcije
  simplifikacije;
- grunf × DXFPART5 jedan NFP par kroz produkcijski put završava (V2: ~3 s; granica u testu velikodušna).

**Postojeći testovi:** očekivano svi C (nijedan gate test ne nosi obris > 2000 vrhova kroz nesting). Mjerne sonde
V1–V4 koriste produkcijski `FromContours` kao „produkciju" — nakon izmjene njihov stupac „produkcija" za grunf
znači A; artefakti se ne regeneriraju (zapis stanja prije).

**Smoke:** `stvarno_veliki_file.ino` → Presloži lim (NFP) završava; vrijeme; bez kolizija i amber oznaka; mali
projekt (npr. 52 DXF ili K) daje isti raspored kao prije.

## 7. Implementacija i zatvaranje (2026-10-03) — **A ZATVOREN**

- **Kod:** `NestingGeometryOptions` (t = 0,1, prag 2000), `NestingGeometryKey.SimplificationToleranceMm` (EFEKTIVNI t:
  0 za postojeći režim i okvir, t za A), razrješenje i oba izvora pamte t i prag, `EnsureCompatible` baca na nesklad;
  `NestingGeometryService.Build` — odluka na tesselaciji NEROTIRANE vanjske konture, ispod praga postojeći kod
  nepromijenjen, iznad `Simplified` (DP → Inflate(S/2 + t)); `NestingOutlineSimplifier` (internal DP).
- **Testovi:** `NestingSimplificationATests` (14) — ispod praga točka po točka jednako starom lancu (LUBANJA,
  DXFPAR0101, prsten; 0° / 90°), grunf A + nadskup, režim na granici praga isti za oba kuta, ključ A ≠ ne-A,
  `EnsureCompatible` (oba izvora), par grunf × DXFPART5 završava. Postojeći testovi nepromijenjeni (C).
  Gate **2441 / 0 / 0**.
- **V4 nakon izmjene:** produkcijski obris grunfa = A obris sonde (2 652 / 2 656 / 2 499 vrhova); LUBANJA 886
  nepromijenjena.
- **Smoke (aplikacija, Server GC):** `stvarno_veliki_file.ino` (56 + 3 zaključana, 8000 × 4000) — Presloži lim (NFP)
  **završava za 3 min 47 s** (prije: zastoj > 30 min, 7,5 GB), bez crvenih / amber oznaka. 52 DXF — 50 s, 52 komada,
  bez oznaka; svi dijelovi ispod praga (put dokazano isti testovima ekvivalencije).
- **Otvoreno izvan A:** C (prekid unutar izračuna para — inventar gotov, najskuplji poziv u V3 ~25 s); B se ne
  otvara; CAD pojednostavljenje kontura — parkirana ideja (izvedeni izvor, ADR-039, `ArcFitter`).
