# ADR-041 — Display Units (mm ⇄ inch toggle)

**Status:** PRIJEDLOG (PROPOSED — BUDUĆI) — evidencija; NE implementira se sada.
**Datum:** 2026-08-20
**Kontekst:** SheetCAM dijalozi su u inčima; Ivan pita može li se cijeli Inostvor prebaciti na inče. Danas je Inostvor mm-only u prikazu/unosu; inč postoji SAMO na emisiji G-koda (`GCodeDialect.UnitsMode` → G20/G21, `U(mm)=mm/25.4`) i na importu (DXF inč × 25.4 → mm).
**Načelo (INVARIJANTA):** **mm je jedini izvor istine.** Jedinica je stvar PRIKAZA/EMISIJE na rubu sustava, nikad domene. Nijedna geometrija/tehnologija/nesting se NE konvertira.

---

## 1. Ključna odluka

Globalni **display-unit** (mm | inch) kao aplikacijska postavka. Utječe SAMO na:
- **formatiranje** vrijednosti u UI (footprint, debljina, duljine leadova, kerf, koordinate…),
- **parsiranje** korisničkog unosa (inč → mm na ulazu u polje),
- oznake jedinica („mm"/„in") i eventualno broj decimala.

Domena, persistencija (`.ino`), fingerprinti, CAM i geometrija ostaju **isključivo u mm**. Round-trip je identičan bez obzira na display-unit (nema gubitka na pretvorbi jer se model ne dira).

## 2. Zašto vrata OSTAJU otvorena (provjera arhitekture)

- G-code već ima jedinični rub (`UnitsMode`, G20/G21) → strojni izlaz u inčima je već moguć, neovisno o displayu. ✓
- Import već normalizira u mm → ulaz je jedinično-agnostičan. ✓
- Sav ostatak je mm → dodavanje display-formatera je čisti UI sloj, nula rizika za CAM. ✓

## 3. Skica (za kasnije)

```
model (mm)  ──format(unit)──▶  UI tekst ("8.27 in" / "210 mm")
UI unos  ──parse(unit)──▶  model (mm)
```

- `IUnitFormatter` / value-converter na rubu bindinga; jedna postavka `DisplayUnit`.
- Bez „inč modela" — zabranjeno spremati inče u domenu ili `.ino`.
- Eventualno per-polje decimalna preciznost (mm 2 dec, inch 3–4 dec).

## 4. Granice (što ADR-041 NE radi sada)

Ništa se ne implementira. Bilježe se invarijanta (mm = truth) i opseg (samo prikaz/unos/oznake). Aktivira se kad bude potrebno; tada test-first (round-trip mm nepromijenjen pri promjeni display-unita) + build-gate.
