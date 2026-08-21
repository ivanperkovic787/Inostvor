# ADR-026 — Auto-zatvaranje skoro-zatvorene konture (gap healing / stitching)

**Status:** PRIHVAĆENO (odluka vlasnika, 2026-08-08)
**Datum:** 2026-08-08
**Redoslijed (vlasnik):** healing → benchmark validationa → ADR-027 (periodična pauza).

**Zaključene vrijednosti:** `CloseGapTolerance = 1.0 mm` (postavka, ne globalni `JoinTolerance`);
`JoinTolerance = 0.05 mm` netaknut; sliver zaštita UKLJUČENA: `bboxDiagonal ≥ 3 × gap`; healing samo na
krajeve ISTOG lanca; `OpenContourRule` bez izmjene (hint za sitne gapove postaje praktički mrtav jer
ih healing rješava prije pravila); postojeći test s 0.5 mm se ažurira (0.5 mm više NIJE `OPEN_CONTOUR`
nego `AUTO_JOINED_GAP`/Info) — namjerna promjena ponašanja.

## Kontekst

Stvarni DXF `grunf_hajduk_800x1000.dxf` (2101 entiteta, tesselirani splineovi):

```
[classify] closed=154 open=11
[classify] OPEN #0 segs=16690 bbox=(2.9,2.7)..(803.4,974.7) w=800.6 h=972
           start=(607.1,2.7) end=(606.4,2.7) gap=0.6472
```

Kontura **#0 je vanjski obris cijele figure**, ali je klasificirana kao **Open** jer su joj dva
kraja udaljena **0.647 mm** — iznad tolerancije spajanja (`JoinTolerance = 0.05 mm`). Posljedice:

1. **Kriva struktura dijela.** Bez zatvorene vanjske konture klasifikator daje 154 top-level
   `Outer` i **0 rupa** — svi unutarnji detalji postaju „otoci" umjesto rupa.
2. **Netočan CAM.** Struktura Outer/Hole je temelj kerf-offseta i redoslijeda reza.
3. Lantek isti DXF otvori bez greške jer premošćuje takve sitne rupice (gap healing).

Ovo je geometrijski problem ispravnosti, neovisan od performansi validationa.

## Zašto trenutni tok ne zatvara #0

`ContourBuilder` (pohlepno lančanje) izgradi lanac od 16690 segmenata, ali ga ne zatvori:

```
tolerance   = max(JoinTolerance, Geometric) = 0.05 mm
closingGap  = start.DistanceTo(end) = 0.647 mm
canClose    = closingGap <= tolerance → FALSE   (0.647 > 0.05)
→ Kind = Open
```

Čak i da `canClose` bude true, `Polyline2` se gradi s `joinTolerance = 0.05`, pa je
`IsClosed = (endpoints unutar 0.05) = FALSE`. Klasifikator gejta na `Kind==Open || !IsClosed`,
pa bi ga i dalje tretirao kao Open. **Zaključak: nije dovoljno samo dignuti prag — geometrija mora
STVARNO biti zatvorena.**

## Odluka

Uvodimo **auto-zatvaranje premošćivanjem (bridging)**: kad lanac NIJE zatvoriv po `JoinTolerance`,
ali su mu **vlastita dva kraja** unutar zasebne, veće tolerancije `CloseGapTolerance`, dodaje se
**sintetički zatvarajući segment** `LineSeg(chainEnd → chainStart)`. Time `Polyline2` postaje
stvarno zatvoren (gap = 0), klasifikator vidi ispravan `Outer`, a most od 0.647 mm je realan
(zanemariv) rez koji zatvara siluetu.

```
lanac (open)                      lanac (healed)
 start ● … 16690 seg … ● end       start ●═══… 16690 seg …═══● end
        gap 0.647 mm                     └──── most 0.647 ────┘  (sintetički LineSeg)
```

### Ključno: ovo NE povećava globalnu toleranciju

- **Lančanje (`TryFindNearest`) ostaje na `JoinTolerance = 0.05 mm` — NEPROMIJENJENO.**
- `CloseGapTolerance` se koristi **isključivo** za odluku o zatvaranju **vlastitih krajeva jednog
  lanca**. Ta operacija fizički **ne može spojiti dvije odvojene konture** (spajaju se samo start↔end
  ISTOG lanca; svi segmenti unutar `JoinTolerance` su već potrošeni pri lančanju).
- Svako premoštenje se bilježi kao `ContourJoin(IsClosingJoin: true, Gap)` → vidljivo/logirano,
  operater zna da je rupica premoštena.

### Uvjeti zatvaranja (precizno)

Zatvori premošćivanjem AKO I SAMO AKO:

1. lanac nije već zatvoren po `JoinTolerance` (inače normalno zatvaranje, bez mosta), I
2. `JoinTolerance < closingGap ≤ CloseGapTolerance`, I
3. `chain.Count > 1` (jedan segment se ne zatvara na sebe; puni/skoro-puni luk je već pokriven), I
4. *(OPCIJSKI, odluka B niže)* zaštita od „slivera": dijagonala gabarita lanca ≥ `K × closingGap`
   — da se sitni zalutali fragment ne pretvori u degeneriranu majušnu petlju.

Za grunf: `#0` (gap 0.647, bbox 800×972) se zatvara; sljedeći otvoreni fragmenti (#142–#164,
gapovi 5.7–30 mm) ostaju otvoreni jer su iznad `CloseGapTolerance` — dakle slova/detalji ostaju
zasebni potezi, točno kako treba.

## Odluke za vlasnika (u ADR-u, prije koda)

**A. Default `CloseGapTolerance`.** Prijedlog **1.0 mm**. Obrazloženje: grunf gap = 0.647 mm, a
prvi „pravi" otvoreni fragment je 5.7 mm — 1.0 mm ih čisto razdvaja. Fizički: red veličine kerfa
(rupica ≤ kerf ionako nestane u rezu). Alternativa: vezati uz kerf/tehnologiju (kasnije).

**B. Zaštita od slivera (uvjet 4).** Uključiti odmah (npr. `K = 3`, dijagonala ≥ 3× gap) ili
izostaviti u v1 i dodati ako se pokaže potrebnim? Prijedlog: **uključiti**, jeftino i sigurno.

**C. Je li `CloseGapTolerance` postavka (`ContourBuildSettings`) ili fiksna konstanta?** Prijedlog:
**postavka** s defaultom, da kasnije može doći iz tehnologije/UI-a bez promjene potpisa.

## Iskrena napomena o performansama validationa

Zatvaranjem #0 on **postaje zatvorena kontura od 16690 segmenata** koja SADA sudjeluje u
`HoleContainmentRule` (koji trenutno gleda samo `IsClosed && Kind!=Open`, pa je #0 dosad bio
isključen). Njegov gabarit pokriva cijelu ploču → preklapa se sa svima → AABB predfiltar ga NE
odbacuje. Zato **validate može i porasti, ne pasti** — suprotno prvoj intuiciji.

To je namjerno **odvojeno**: healing rješava ISPRAVNOST. `HoleContainmentRule` NE diramo u ovom
koraku. Nakon healinga radimo **benchmark validationa po pravilu** i tek tada, s podacima,
odlučujemo treba li velikoj vanjskoj konturi bolji prostorni pristup (odgođeni segment-grid).

## Test-first (prije implementacije)

1. `Healing_ZatvaraObrisSMalimGapom` — lanac s krajevima 0.647 mm → `Kind==Outer`, `IsClosed==true`,
   zabilježen `ContourJoin(IsClosingJoin, ~0.647)`.
2. `Healing_NeZatvaraVelikiGap` — krajevi 5.7 mm (> CloseGapTolerance) → ostaje `Open`.
3. `Healing_NeSpajaDvijeOdvojeneKonture` — dvije zasebne otvorene krivulje, krajevi blizu ali
   pripadaju RAZLIČITIM lancima → ostaju dvije konture, bez mosta među njima.
4. `Healing_ZatvorenObris_UnutarnjiDetaljiPostajuRupe` — nakon zatvaranja vanjske, unutarnja
   zatvorena kontura klasificira se kao `Hole` (ne `Outer`/otok).
5. `Chaining_OstajeNaJoinTolerance` — segment na 0.3 mm (> JoinTolerance, < CloseGapTolerance) se NE
   lanča u sredini konture (samo završno zatvaranje koristi veću toleranciju).
6. `Healing_NeMijenjaGeometrijuOsimDodanogSegmenta` — healed kontura ima TOČNO (open + 1) segment;
   svih N izvornih segmenata je identično (isti start/end), a dodani je LineSeg(kraj→početak) duljine
   = gap. Healing NIJE skriveni geometrijski editor: ne pomiče, ne pegla, ne preuređuje.
7. `Healing_SliverZastita_MaliLanacOstajeOtvoren` — lanac s `bboxDiagonal < 3 × gap` (gap < 1 mm)
   ostaje `Open` unatoč malom gapu.

## Povezana ideja (zaseban alat, POSLIJE healinga)

Export „gap-report" DXF-a: kružići (markeri) na lokacijama preostalih otvorenih kontura / premoštenih
gapova, kao overlay za AutoCAD dok Geometry Editor ne postoji. Lokacije već imamo (`ContourJoin`,
krajevi open kontura). Neovisno o pipelineu; vodi se kao zasebna stavka (npr. ADR-028).

## Opseg

- `ContourBuildSettings`: `+ CloseGapTolerance` (postavka, default 1.0 mm) — PublicAPI Unshipped.
- `ContourBuilder.BuildLayer`: dodati healing-close granu (sintetički `LineSeg`, `ContourJoin`).
- Testovi (gore) u `Inostvor.Geometry.Tests`.
- **NE dirati** `HoleContainmentRule` ni klasifikator (osim što prirodno dobiju zatvorenu #0).
