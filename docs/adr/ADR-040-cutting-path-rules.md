# ADR-040 — Cutting / Path Rules (feed-rate modifiers po geometriji)

**Status:** PRIJEDLOG (PROPOSED — BUDUĆI) — samo evidencija da nam sadašnji model ostavi vrata otvorena. NE implementira se sada.
**Datum:** 2026-08-20
**Kontekst:** Po uzoru na SheetCAM „Path rules" — skup pravila koja lokalno modificiraju rez (najčešće feed rate) ovisno o geometriji, radi bolje kvalitete reza. Ivan: „OVO ZAPAMTI, morat ćemo dodati i ove funkcionalnosti."
**Načelo:** Pravila su **modifikatori izvedenog toolpatha, deklarativni i imenovani skupovi (rulesets)**; ne mijenjaju geometriju konture, samo parametre gibanja (feed, možda snaga/visina kasnije) na dijelovima putanje.

---

## 1. Što SheetCAM radi (referenca)

Ruleset = imenovani skup pravila, bira se u operaciji pod „Path rules". Primjeri pravila:

- **On small circles** — kad se reže krug manji od praga (npr. Ø < 30 mm) → feed na npr. 80%.
- **Near sharp corners** — X mm prije i poslije kuta oštrijeg od praga (npr. < 90°) → feed na npr. 80% (u previewu se taj dio putanje boji drugom bojom).

Pravila se lančaju (više njih u rulesetu), primjenjuju redom, i vizualno se označe na cut-path previewu.

## 2. Srodne funkcije iz istog SheetCAM „Jet cutting" dijaloga (inventar za paritet)

Zabilježeno da se ne izgubi (odvojene odluke pri aktivaciji):

- **Contour method:** Inside/Outside Offset (kod nas kerf strana; već imamo kerf-offset). 
- **Lead in / Lead out** kao NEZAVISNI: None/Arc/**Tangent**/Perpendicular + Length (mi trenutno imamo Arc/Line/None — dodati Tangent i Perpendicular).
- **Loop sharp corners:** None/Triangle/**Arc**, Loop size + Angle threshold — petlja na oštrom kutu da se izbjegne zaobljenje/potkop.
- **Overcut internal corners:** Angle threshold + Overcut scale (%) — produženje reza u unutarnjem kutu (imamo `OvercutService`/`OvercutLength` — ovo je uvjetna, per-corner varijanta).
- **Reverse cut direction** — ručni obrat smjera reza konture.
- **Max chain length**, **Start at centre of circles smaller than**, **Use code snippet** (per-operacija ubacivanje G-koda).

## 3. Skica arhitekture (za kasnije)

```
Toolpath (segmenti reza po konturi)
        ↓
IPathRule[]  (ruleset, deklarativan, imenovan)
   · SmallCircleRule(diameterThreshold, feedFactor)
   · SharpCornerRule(angleThreshold, distanceBefore/After, feedFactor)
   · …proširivo (plugin, kao ostali provideri)
        ↓
per-segment feed override (+ metapodatak za bojanje u previewu)
        ↓
Postprocesor emitira lokalni feed (F...) na tim segmentima
```

- Rulesets su **biblioteka/postavka** (kao Technology/Machine profili) — imenovani, ponovno iskoristivi, odabir po operaciji/tehnologiji.
- Pravilo NE dira konturu ni kerf — samo anotira segmente (`FeedFactor`, kasnije eventualno visina/snaga).
- Preview: obojani segmenti (naslanja se na postojeće ViewportLayers/preview markere, ADR-023).
- Determinizam: isti ulaz + isti ruleset → isti izlaz (bez skrivenog stanja).

## 4. Zašto vrata OSTAJU otvorena (provjera sadašnje arhitekture)

- Toolpath je već segmentiran (`CutMove`/sekvence) → per-segment feed override je dohvatljiv bez rezanja geometrije. ✓
- Postprocesor već emitira feed po potezu → lokalni F na dijelu putanje je proširenje, ne rekonstrukcija. ✓
- Biblioteke profila (ADR-031) → ruleset kao još jedna imenovana biblioteka po istom uzorku. ✓
- Preview slojevi (ADR-023) → bojanje zahvaćenih segmenata. ✓

## 5. Granice (što ADR-040 NE radi sada)

Ništa se ne implementira. Ne dizajnira se ruleset UI, editor pravila, ni emisija lokalnog feeda. Bilježe se koncept, načelo (modifikator izvedenog toolpatha, ne geometrije) i inventar srodnih SheetCAM funkcija (§2) za budući paritet. Pri aktivaciji se cijepa u vlastite inkremente (npr. prvo `IPathRule` + SmallCircle/SharpCorner motor test-first, pa UI/biblioteka, pa preview bojanje), uz zaseban build-gate.
