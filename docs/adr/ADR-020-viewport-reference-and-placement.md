# ADR-020 — Viewport Reference & Placement Visualization (footprint / bounding box)

**Status:** PRIJEDLOG (čeka potvrdu vlasnika prije implementacije)
**Kontekst:** Kad se dio otvori, korisnik ne vidi koliko prostora zauzima ni gdje je nul-točka (X0,Y0).
Profesionalni CAM-ovi (SigmaNEST, Lantek, ProNest, Hypertherm) prikazuju **footprint / bounding box**
oko dijela s referencom origina JOŠ PRIJE nestinga. Ovo je RENDERING/VIEWPORT koncept, ne nesting model.

## Odluka

Uvesti **vizualnu referencu dijela u viewportu** (Part Footprint), kao SLOJ renderera — ne dira domenu.
Renderer dobiva **slojevite modove**, aditivno (ništa se kasnije ne prepravlja ni baca):

1. **Geometry mode** — konture + ispunjena geometrija (ADR-016) + **AABB (footprint)** + **origin (0,0) križ** + **dimenzije bbox-a** + lagano zasjenjenje.
2. **Toolpath mode** — sve gore + kerf/putanja + lead-in/out + pierce (kad dio ima tehnologiju).
3. **Nesting mode** (ADR-011 kasnije) — sve gore + lim + placement + ostali dijelovi.

Ključno: footprint iz Geometry moda i Placement Rectangle iz Nesting moda su **ISTA grafika** — kad
stigne nesting, samo se `BoundingBox → Placement Rectangle → Nested Sheet` nadograđuje bez novog
renderera.

## 1. Što se crta (Geometry mode)

- **AABB** oko dijela: tanka siva linija oko `RenderScene.Bounds` (već postoji).
- **Origin križ** u svjetskoj (0,0): kratke osi X+ (desno) i Y+ (gore), diskretno.
- **Dimenzije footprint-a**: „Š × V mm" (iz `Bounds.Width`/`Bounds.Height`), uz brid ili u kutu.
- **Lagano zasjenjenje / sheet preview**: vrlo suptilna ispuna okvira (naznaka „koliko lima treba").

Dorada (moja): footprint je **toggle sloj** (View: „Prikaži okvir dijela"), ali **default UKLJUČEN**.
Origin je SVJETSKI (0,0) — jer nesting kreće odatle; bbox dijela ne mora dodirivati origin (npr. uvezeni
DXF s pomakom), pa se jasno vidi odnos dijela i nul-točke.

## 2. Gdje živi (arhitektura)

- **`SceneRenderer`** (Rendering/Skia) dobiva crtanje footprint sloja: `Bounds` → pravokutnik + origin
  križ + dimenzijski tekst. Bez CAM logike, bez domenskih tipova — čisti prikaz (kao i ostali slojevi).
- Opcija „mode/slojevi" prosljeđuje se u `SceneRenderer.Draw` (npr. `SceneLayers` flags: Footprint,
  Origin, Dimensions, Toolpath…) — Geometry mode pali Footprint+Origin+Dimensions.
- `RenderScene.Bounds` je jedini potreban ulaz (već ga imamo); nema promjene domene ni ViewModela.
- **NE dira ADR-011** (nesting model). Kad nesting stigne, Placement/Sheet se crtaju istim slojevitim
  putem (dodatni layer flags), footprint postaje placement na limu.

## 3. Utjecaj

- **Rendering:** novi footprint/origin/dimensions crtanje u `SceneRenderer` + `SceneLayers` opcija.
- **App:** (opcijski) View toggle „Prikaži okvir dijela"; default uključeno.
- Bez promjene Core/ViewModels/persistencije; reuse `RenderScene.Bounds`.

## 4. Faze

1. **Footprint + origin + dimenzije** u `SceneRenderer` (Geometry mode), default on + rendering test
   (pixel/geometrijski: okvir na Bounds, origin križ u 0,0).
2. (opcijski) View toggle sloja.
3. Toolpath mode je već tu (ADR-016); Nesting mode dolazi s ADR-011 — isti slojeviti put.

## 5. Napomena

Radi se ODMAH (ne čeka nesting) jer je mali posao (rendering sloj), a golem vizualni napredak; i
postavlja slojeviti renderer koji ADR-011 samo nadograđuje — nula bačenog koda.
