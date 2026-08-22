# Canvas Seam Inventory — ADR-035 Inc 2·B (READ-ONLY mapa, bez izmjena koda)

Cilj: prije ekstrakcije reusable canvasa točno znati što današnji Job canvas veže, tko što
posjeduje, koji su ulazi/izlazi i gdje su (skrivene) ovisnosti. Ništa se NE mijenja — ovo je karta.

Datum: 2026-08-21 · Status: INVENTAR (gate prije ekstrakcije)

---

## 1. Gdje seam živi danas

- **`MainWindow.xaml`** (Grid, `Grid.Column=2`): `controls:SkiaCanvas x:Name="Canvas"` + tri overlay-a
  (Extents/Selected gumbi, Status-HUD, Transport traka) kao siblings u istom Gridu.
- **`MainWindow.xaml.cs`**: `SceneRenderer _renderer`, pointer/wheel handleri, `OnPaintSurface`,
  simulacijski ticker, redraw pretplate, `_dpiScale`.
- **`ViewportViewModel`** (Inostvor.ViewModels): kamera + scena + isticanje + redraw event.
- **`SimulationViewModel`**: stanje reprodukcije.
- **`SceneRenderer` / `Camera2D` / `RenderScene`** (Inostvor.Rendering): crtanje i transformi.

## 2. State — tko ga posjeduje i tko stvara/uništava

| State | Vlasnik | Stvaranje | Uništenje |
|---|---|---|---|
| `SceneRenderer _renderer` | MainWindow (code-behind) | `new` u polju | `Closed` → `_renderer.Dispose()` |
| Skia bitmap/surface | `SkiaCanvas` | `Invalidate()` (lazy, na resize) | `SkiaCanvas.Dispose()` |
| `Camera2D` (zoom/pan/scale) | `ViewportViewModel.Camera` | `new` u VM | živi s VM-om |
| `RenderScene Scene` | `ViewportViewModel.Scene` | `Viewport.SetScene(...)` iz MainViewModel | zamjena scenom/Empty |
| `SimulationState` | `SimulationViewModel` | `Simulation.SetProgram(LastToolpath)` | SetProgram(null) |
| sim-ticker (33 ms) | MainWindow | ctor `DispatcherTimer` | `Closed` / na `IsPlaying=false` |
| `_dpiScale`, `_isPanning` | MainWindow | pointer/paint | — |

**Ključno:** *stanje* (kamera, scena, simulacija) je u **VM-u**; *mehanika crtanja i unosa* je u
**code-behindu**. Canvas ne drži vlastiti dupli state — sve čita iz Viewporta/Simulacije.

## 3. Rendering (izlaz)

`OnPaintSurface` →
```
viewport.Camera.SetViewportSize(w, h)
_renderer.Draw(canvas, Camera, Scene, HighlightedContourId, IssueMarker, LastToolpath, Simulation.CurrentState)
_renderer.DrawReference(canvas, Camera, Scene)   // ADR-020 footprint/origin/dim — „samo na glavnom canvasu"
```
Recrtavanje je **change-driven**: `Viewport.RedrawRequested` i `Simulation.RedrawRequested` → `Canvas.Invalidate()`.

## 4. Coordinate transforms

- Sve u **`Camera2D`** (world↔screen, `Scale`, `PanScreen`, `ZoomAt`, `CenterOn`, `ZoomExtents`,
  `SetViewportSize`, `ViewportWidth`).
- **DIP↔fizički piksel** pretvorba je canvas-specific: `_dpiScale = Canvas.DpiScale`, `ToPixels(dip)`.
  Pointer eventi su u DIP-ovima, Skia crta u pikselima; handleri množe s `_dpiScale`.

## 5. Zoom / Pan (ulaz)

- Wheel → `Viewport.ZoomAt(ToPixels(pos), 1.2 | 1/1.2)`.
- Srednji/desni-drag → `Viewport.Pan(dx·dpi, dy·dpi)` + `Canvas.CapturePointer` / release.
- Extents/Selected gumbi → `Viewport.ZoomExtentsCommand` / `ZoomSelectedCommand`.
- **Left-click NE radi ništa** (canvas danas NIJE izvor selekcije).

## 6. Selection eventi

- Canvas **ne** emitira selekciju i **ne** sluša je izravno.
- Tok je jednosmjeran u canvas: `ISelectionService.Changed` → `MainViewModel.ShowSelectedPart()` →
  `Viewport.SetScene(...)` + `LastToolpath` → (canvas se samo recrta preko RedrawRequested).
- Isticanje konture (`HighlightedContourId`) / `IssueMarker` postavlja **Validation** tok
  (`Viewport.ZoomToIssue`), ne canvas.

## 7. Čitanje Part/geometry

- Canvas **ne** čita `Part` ni CAM. Čita samo izvedeni `RenderScene` (+ `LastToolpath`, `SimulationState`).
- `Part → RenderScene` sklapa `MainViewModel.ShowSelectedPart` (reobrada odabranog dijela) — to
  ostaje u domenskom/VM sloju, NIJE canvas.

## 8. Scale bar / HUD

- Overlay je u canvas Gridu, ali **vrijednosti dolaze iz host VM-a**:
  `HudName/HudFootprint/HudStage` (iz `ShowSelectedPart`), `HasHud`,
  te scale-bar `HudScale` + `HudScaleBarPixels` iz **`MainViewModel.UpdateHudScale()`**
  (računa se iz `Viewport.Camera.Scale`, okida na `Viewport.RedrawRequested`).
- **Suptilna ovisnost:** izračun scale-bara sjedi u MainViewModel, a prikazuje se u canvasu →
  reusable canvas mora dobiti te vrijednosti kroz svoj `Context`, ILI izračun scale-bara treba
  preseliti u canvas (odluka za ekstrakciju; default: proslijediti kroz Context, bez pomicanja logike).

## 9. Callbackovi prema Properties/Exploreru

- **Nema ih iz canvasa.** Canvas ne zove Explorer ni Properties. Jedini „izlaz" canvasa je pisanje
  kamere (`Viewport.ZoomAt/Pan`) — što je i dalje samo Viewport state, ne UI callback.

## 10. Transport / simulacija

- Play/Stop → `Simulation.TogglePlayCommand` / `StopCommand`; Slider ↔ `CurrentTime`/`TotalDuration`;
  SpeedBox → `OnSpeedChanged` → `Simulation.SpeedMultiplier`; `StatusText`; vidljivost `Simulation.HasProgram`.
- Ticker u MainWindow prati `Simulation.IsPlaying` (start/stop) i zove `Simulation.Advance(0.033)`.

## 11. Što NIJE canvas (ostaje u host/VM sloju)

Auto-save timer, recovery dijalog, Output konzola (F2), `ShowSelectedPart`/reobrada, `UpdateHudScale`
izračun (osim ako se svjesno preseli), `ZoomToIssue` (Validation), selekcija/Job/tehnologija/nalazi.

## 12. Skrivene ovisnosti / na što paziti pri ekstrakciji

1. **`_dpiScale`** dijele `OnPaintSurface` (piše) i pointer handleri (čitaju) — mora ostati zajedno u kontroli.
2. **Scale-bar izračun** je u VM-u (§8) — proslijediti kroz Context, ne stvarati paralelni.
3. **`DrawReference` (ADR-020)** je „samo glavni canvas" — reusable kontrola treba zastavicu
   `ShowReference` (Job=true; Single Part kasnije po želji), da se ponašanje očuva.
4. **Ticker** (DispatcherTimer) je UI-thread resurs — mora se start/stop-ati po `IsPlaying` i
   ugasiti na unload/close (inače curi).
5. **Jedan izvor istine:** Viewport i Simulation su **dijeljeno stanje** — Validation i canvas oba
   ga koriste. Reusable canvas ne smije klonirati state; mora dobiti isti Viewport/Simulation instancu.

---

## 13. Predložena MINIMALNA granica reusable komponente

**`CanvasView` (UserControl)** — posjeduje isključivo canvas-mehaniku:
`SkiaCanvas` + `SceneRenderer` + pointer/wheel/`OnPaintSurface` + ticker + `_dpiScale` + overlay XAML
(Extents/Selected, HUD, Transport).

**Konzumira kroz jedan `Context` (npr. `ICanvasHost`):**
- `ViewportViewModel Viewport` (Camera, Scene, Highlight, IssueMarker, RedrawRequested, Zoom* komande)
- `SimulationViewModel Simulation`
- `ToolpathProgram? LastToolpath`
- HUD: `bool HasHud`, `string HudName/HudFootprint/HudStage/HudScale`, `double HudScaleBarPixels`
- (opcionalno) `bool ShowReference`

`MainViewModel` već izlaže sve navedeno → postaje `ICanvasHost` bez promjene ponašanja; budući
Single Part host implementira isti ugovor. Job Workspace hosta `<CanvasView Context=…/>`; rendering
put i ulazi ostaju identični (behavior-preserving).

**Izvan granice (ostaje u host VM-u):** selekcija, Part→Scene reobrada, ZoomToIssue, izračun HUD
vrijednosti, auto-save/recovery/konzola.

## 14. Gate (prije ekstrakcije)

Ivan pregleda ovu kartu i potvrdi granicu iz §13. Tek onda 2·B ekstrakcija → build → test →
ručni vizualni gate (isti Part, zoom, pan, HUD, konture, toolpath, pierce/lead, simulacija, selekcija — identično).
