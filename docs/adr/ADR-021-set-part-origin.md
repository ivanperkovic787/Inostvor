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
