# ADR-028 — Prostorni indeks za postavljanje leada (LeadEvaluator hotspot)

**Status:** PRIHVAĆENO (odluka vlasnika, 2026-08-09)
**Datum:** 2026-08-09

**Sažetak:** Reprocess složenog crteža (`grunf_hajduk_800x1000`, 164 konture u rezu) trajao je ~37 s
na svaku promjenu konture. Mjerenjem po fazi lociran je **jedini** hotspot: `LeadPlacer.Place` →
`LeadEvaluator` (35 s). Uveden je `AabbTree` pred-filter nad segmentima offset-prstena, izgrađen
**jednom po konturi**. Rezultat: `leadPlace` **35 000 ms → ~1 500 ms (~23×)**, ukupni reprocess
**~37 s → ~3,1 s**, uz **parity-dokazano identičan** rez (accept/reason/score/clearance bit-identično).

## Kontekst

`LeadEvaluator` po kandidatu leada radi tri geometrijska upita nad SVIM točkama offset-prstena
konture: `CrossesAnyRing`, `DistanceToRings`, `EvenOddInside` (PNPOLY). Po konturi se ispita ~110
kandidata (≈13 poza × ~4 duljine × 2 smjera), svaki × ~34 uzorka × P točaka prstena × 3 prolaza →
**O(kandidati × uzorci × točke_prstena)**. Na gusto teseliranim prstenovima (amblem/tekst, tisuće
točaka) to eksplodira. Nije O(N²) po broju kontura — svaka je kontura lokalno skupa.

Dijagnostika (mjereno, ne pretpostavljeno):
`resolve` 0,15 s · `pipeline` 1,2 s · `generate` 34–35 s (od toga `offset` 0,2 s, **`leadPlace` 35 s**,
`arcFit` 0,04 s, `cutOrder` 0,003 s) · `reviewer` 0,13 s · `lead` 0,002 s · report/canvas zanemarivi.

## Odluka

Isti obrazac koji je već riješio `HoleContainmentRule` (ADR-018 / segment-grid): **prostorni indeks
umjesto promjene algoritamske semantike.** Uvedena je apstrakcija `IRingGeometry` s tri primitive;
`LeadEvaluator` radi kroz nju. Indeks služi **isključivo kao pred-filter** — vraća NADSKUP relevantnih
segmenata, a onda se pokreće **ista aritmetika** kao u brute-force verziji.

- `BruteRingGeometry` — egzaktan izvorni kod; **referentna** implementacija i fallback.
- `IndexedRingGeometry` — `AabbTree` nad svim bridovima svih prstenova; **gradi se JEDNOM po konturi**
  u `LeadPlacer.Place`, dijele ga svi kandidati (lead-in i lead-out).

Zašto je rezultat bit-identičan (a ne aproksimacija):
- **Crosses:** bridovi čiji AABB ne siječe bbox segmenta leada NE MOGU se propisno presjeći → upit po
  bbox-u leada vraća točno nadskup mogućih sjecišta; ista `SegmentsProperlyIntersect` aritmetika.
- **Distance:** šireća kvadratna kutija (pola-stranica = radius) dok `best ≤ radius`; svaki brid izvan
  kutije udaljen je > radius, pa je pronađeni minimum pravi globalni minimum (isti `DistanceToSegment`).
- **EvenOddInside (PNPOLY):** brid doprinosi toggle-u SAMO ako straddle-a `y=p.Y` i siječe desno od
  `p.X`; upit `[p.X, maxX] × [p.Y, p.Y]` vraća točno nadskup takvih, a nevraćeni bridovi ionako ne
  mijenjaju paritet. Ista PNPOLY aritmetika (`a = ring[i]`, `b = ring[i-1]`) → bit-identično.

### Arhitektonske ograde (zaključati u kodu — zahtjev vlasnika)

1. **Parity test prvo.** Brute je referenca; indexed mora dati identičan `accepted/reason/score/
   clearance`. Pokriveno: kvadrat (cjelobrojni vrhovi → zrake kroz vrhove), gusta kružnica (240 tč.),
   konkavna zvijezda, višeprstena kontura + end-to-end `Evaluate`. (`LeadRingGeometryParityTests`.)
2. **Indeks jednom po konturi**, ne po kandidatu.
3. **Ne mijenjati CAM pravila:** tolerancije, broj/redoslijed kandidata, scoring — netaknuti. Mijenja
   se ISKLJUČIVO način pronalaženja geometrijskih kandidata.
4. **`EvenOddInside` posebno oprezno:** ekvivalencija (uklj. zraku kroz vrh / kolinearno s bridom)
   dokazana parity testom, nije pretpostavljena.
5. **Fallback za sigurnost:** u degeneriranim/nepredviđenim slučajevima `IndexedRingGeometry` delegira
   na brute — NIKAD ne proglašava lead prihvatljivim na temelju praznog indeksa.

## Rezultat (izmjereno, grunf 164 konture)

| Faza | Prije | Poslije |
|---|---|---|
| `LeadPlacer.Place` | 35 000 ms | ~1 500 ms (**~23×**) |
| `generate` ukupno | ~35 s | ~2,0 s |
| Ukupni reprocess | ~37 s | ~3,1 s |
| Rez (putanja) | — | **parity-dokazano identičan** |

Sva tri završna gatea zelena (Cam / Core testovi + App build). Privremeni benchmark logovi
(`[gen]`/`[proc]`/`[reprocess]`) uklonjeni nakon potvrde.

## Posljedice

- Nema promjene javnog API-ja; `IRingGeometry`, `BruteRingGeometry`, `IndexedRingGeometry`,
  `RingGeometryMath` su `internal` (Inostvor.Cam.Leads).
- **Ne optimiziramo ~3,1 s dalje samo radi brojke** — druga je kategorija od 37 s. Novi hotspot, ako
  se pojavi u stvarnom radu, ponovno se MJERI pa cilja.
- Obrazac potvrđen kao standard za Inostvor: mjeri → nađi stvarni hotspot → zamijeni algoritam →
  parity test → benchmark → makni dijagnostiku.
