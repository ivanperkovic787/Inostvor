# ADR-021 — Set Part Origin (pomicanje nul-točke dijela / re-zero)

**Status:** PRIHVAĆENO (odluka vlasnika projekta, 2026-08-01)
**Kontekst:** DXF se često nacrta daleko od (0,0); ADR-020 to sada i upozori (`PART_OFFSET_FROM_ORIGIN`).
Korisnik želi moći POMAKNUTI nul-točku (ili geometriju) tako da (0,0) padne na zgodno mjesto za početak
rezanja (kut, centar, odabrana točka). To je geometrijski/referentni zahvat, ne nesting.

## Odluka

`Part` dobiva **`OriginOffset`** (`Point2`, default (0,0)) — točku u IZVORNOJ geometriji koja se
mapira na (0,0). Geometrija se pri obradi POMAKNE za −`OriginOffset` (translacija), pa nul-točka padne
gdje korisnik želi. Izvor (DXF/oblik) ostaje NETAKNUT — samo referentna translacija koja putuje s
projektom.

- **Primjena:** `PartProcessor` (ima `Part`) nakon razrješavanja geometrije translatira entitete za
  −`OriginOffset`, PRIJE geometrijskog cjevovoda. Nizvodno (kerf, leadovi, G-kod, nesting) sve je već u
  novom koordinatnom sustavu.
- **Fingerprint (ADR-014):** `OriginOffset` ulazi u otisak → promjena ishodišta reprocesira dio.
- **Persistencija:** `OriginOffset` (Point2) serijalizira se s `Part`-om (kao i `Placement.Position`) —
  bez migracije.

## 1. Semantika (idempotentno, kompozabilno)

`finalGeometry = raw − OriginOffset`. Postavljanje ishodišta na referencu R (u TRENUTNIM koordinatama):
`OriginOffset_new = OriginOffset_current + R_current`, gdje je `R_current` referentna točka trenutnog
(prikazanog) gabarita:

- **Donji-lijevi kut:** `R_current = (bbox.MinX, bbox.MinY)`
- **Centar:** `R_current = bbox.Center`
- **Reset:** `OriginOffset = (0,0)` (vrati na izvorni koordinatni sustav DXF-a)

Time je „postavi na kut" idempotentno (nakon toga je min = 0, ponovna primjena ne mijenja ništa).

## 2. Slojevi

- **Core:** `Part.OriginOffset`; `PartProcessor` translacija; `PartFingerprintService` uključuje offset;
  persistencija automatska. PublicAPI.
- **ViewModels:** `PartItemViewModel` komande „Ishodište → Kut / Centar / Reset" (računaju `R_current` iz
  trenutnog `PreviewScene.Bounds` + tekući offset), pišu `Part.OriginOffset` → reobrada.
- **App:** male akcije u Properties panelu; footprint + origin križ (ADR-020) odmah pokažu rezultat.

Kad dođe nesting (ADR-011), `OriginOffset` je prirodni „part origin" za placement — ista referenca.

## 3. Redoslijed

1. **Core:** `OriginOffset` + translacija u `PartProcessor` + fingerprint + persistencija round-trip + testovi. ✅
2. **VM+UI:** komande „Kut/Centar/Reset" + Properties akcije + test. ✅

## 4. Stanje

- **Increment 1 (Core):** gotovo — `OriginOffset` pomiče geometriju, ulazi u otisak i .ino round-trip.
- **Increment 2 (VM+UI):** gotovo — `PartItemViewModel` komande `SetOriginToCorner/Center/ResetOrigin`
  (`HasGeometry` gejt, aditivna semantika `offset_new = offset_cur + R`), Properties sekcija „Nul-točka"
  s gumbima Kut/Centar/Reset + prikaz `OriginLabel`. Test: `PartOriginCommandsTests`.

## Dopuna (2026-09-06, nalaz 7.4) — nula je referenca koordinatnog sustava izlaza, ne samo marker

Ručni prolaz je pokazao da nul-točka **nije ulazila u G-kod**. Tri izvoza istog dijela, mijenjana samo nula:

```
nul-točka        X raspon              Y raspon            prvi probod
izvorna       3.415 .. 66.17      25.377 .. 66.209      X32.827 Y30.087
centar        3.413 .. 66.17      25.378 .. 66.209      X32.828 Y30.087
gornji desni  3.414 .. 66.169     25.376 .. 66.209      X49.488 Y33.243
```

Koordinatni okvir identičan, a mjesto proboda se mijenja. Uzrok je bio u `SinglePartLayoutFactory`:

```csharp
var position = new Point2(marginMm - rotatedBounds.MinX, marginMm - rotatedBounds.MinY);
```

Placement je dio „normalizirao" po njegovom bounding boxu i time **poništio** ono što je
`PartProcessor.TranslateToOrigin` napravio s nulom. Nula je stoga utjecala samo na udaljenosti — dakle na
redoslijed rezanja i izbor mjesta proboda — a zatim bi je placement izbrisao. Bila je skriveni ulaz u
heuristiku, a ne referenca.

**Odluka vlasnika projekta (A):** *„nula je zakon; 0,0 mora uvijek biti referenca za sve; promjenom nul-točke
hoću novi izračun putanje."*

- U Single Partu **bez stvarnog lima** nula DIJELA je nula PROGRAMA; placement je ne pomiče.
- Rotacija se time vrti **oko nule**, što je i bila dokumentirana namjera (`OriginAnchorService`:
  „Nul-točka je pivot rotacije").
- **Negativne koordinate su legitimne** — nula u sredini dijela ih nužno proizvodi.
- Bounding box i dalje određuje SAMO dimenzije virtualnog okvira i G4, nikad položaj nule.
- Uz **stvarni `SheetStock`** ponašanje je namjerno nepromijenjeno: pozicija je odluka smještaja (kut lima).
  Gdje je nula kad na limu ima više dijelova je zasebno pitanje nesting domene.

Mijenja izlaz → `CacheKey.PipelineVersion` 9 → **10**.
