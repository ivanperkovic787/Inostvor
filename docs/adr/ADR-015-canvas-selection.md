# ADR-015 — Canvas prikazuje odabrani dio (selekcija → scena)

**Status:** PRIHVAĆENO (odluka vlasnika projekta, 2026-07-30)
**Kontekst:** Nakon ADR-013 (Explorer/SelectionService) i ADR-014 (fingerprint cache). Canvas
danas puni samo stari jedno-crtežni tok; pri otvaranju projekta svi DXF-ovi se crtaju redom
(„fly-by"), a klik na dio ne mijenja prikaz.

## Odluka

Canvas vodi **selekcija**. `MainViewModel` (vlasnik `ViewportViewModel` + `LastToolpath`) pretplaćuje
se na `ISelectionService.Changed`; kad je `Current` = `Part`, gradi `RenderScene` iz njegova
(cacheiranog) `PartResult` i prikazuje ga. Reuse dokazanog `SceneRenderer`/`RenderScene` — bez
novog Skia koda.

Odbačeno (uz obrazloženje): `ICanvasRenderer`-za-Part sada — `Render` se zove po frameu pa bi tražio
scene-cache; za JEDAN odabrani dio „selekcija → RenderScene" je prirodno i koristi postojeći
paint-path. `ICanvasRenderer` seam ostaje za **heterogeni canvas budućnosti** (nesting: placementi
+ obris lima, crtanje po tipu payloada).

## 1. Selekcija → scena

Na `ISelectionService.Changed`:
- `Current is Part part` → `result = IPartProcessor.Process(part, session.Document.DxfSources)`
  (cache pogodak, ADR-014) → `Viewport.SetScene(new RenderScene(result.Contours,
  result.Validation.Issues))` + `LastToolpath = result.Toolpaths` prvi `Program` (overlay +
  simulacija) → redraw.
- inače (sekcija/tehnologija/lim ili prazno) → canvas se NE dira (čuva zadnji prikaz, npr. legacy
  „Otvori DXF" crtež — da ne nestane klikom po stablu). Samo odabir DIJELA mijenja canvas.

## 2. Uklanjanje fly-by

`OpenProjectAsync` više ne postavlja scenu iz DXF izvora u petlji. Legacy izračun (Issues/LastToolpath
jedno-crtežnog toka) i dalje se odvija po potrebi, ali NE vodi canvas. Canvas je prazan do prvog
klika na dio; opcijski se po učitavanju odabere prvi dio (canvas ga prikaže) — bez „prolijetanja".

## 3. Koordinate i koegzistencija

Konture/toolpath dijela su u LOKALNOM prostoru (pred-nesting) — točno za prikaz jednog dijela.
Stari „Otvori DXF" tok i dalje smije postaviti scenu; Viewport ima jednog vlasnika scene, zadnji
piše. Simulacija tog dijela radi jer `LastToolpath` postaje toolpath odabranog dijela.

## 4. Utjecaj

`MainViewModel` + `ISelectionService` (`IPartProcessor`/`ProjectSession` već ima ili se dodaju);
pretplata + metoda „scena iz odabranog dijela"; izmjena `OpenProjectAsync` (bez fly-by petlje).
Bez diranja `ICanvasRenderer`/Explorer/Properties/ProjectSession domene; bez novog Skia koda.

## 5. Redoslijed

1. `MainViewModel`: pretplata na selekciju → scena+toolpath+redraw + prazna selekcija → Empty.
2. `OpenProjectAsync`: makni fly-by (scena vođena selekcijom).
3. Test (VM): odabir dijela kroz `ISelectionService` → `Viewport.Scene.Contours` = konture tog dijela.
4. Build-gate + ručni retest (klik dijela → canvas taj dio; nema fly-by).
