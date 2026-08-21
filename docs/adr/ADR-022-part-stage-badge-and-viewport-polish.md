# ADR-022 — Badge faze u stablu + poliranje viewporta (CAM prikaz)

**Status:** PRIJEDLOG (čeka odobrenje vlasnika projekta)
**Kontekst:** Backend je zreo; sljedeći dobici dolaze kroz PRIKAZ, ne arhitekturu. Kad projekt naraste
na 30–100 dijelova, operater u sekundi mora vidjeti stanje svakog dijela (geometrija / toolpath / spremno
/ upozorenje / greška) i osjetiti mjerilo (footprint, ishodište, zoom). Sve navedeno IZVODI se iz već
postojećeg backend stanja (`PartStage`/`PartStatus` iz ADR-016, `PreviewScene.Bounds` iz ADR-019/020) —
nema nove domenske logike, samo projekcija u UI.

## Odluka

Uvodimo **jedan izvedeni „badge"** dijela (glif + boja + tooltip) kao JEDINI izvor istine za vizualni
status, koji koriste i stablo i galerija (bez dupliciranja pravila). Uz to, skup sitnih, nisko-rizičnih
poliranja viewporta i Propertiesa. Sve je thin-XAML nad izvedenim VM svojstvima; **nema promjene domene
ni backenda** (osim par izvedenih read-only VM properties uz PublicAPI).

Nema promjene renderer-arhitekture (layeri dolaze tek s preview-markerima, ADR-023) — footprint/origin
su već u `SceneRenderer.DrawReference` (ADR-020).

## 1. Badge (Faza A) — VRLO BITNO

Izvedeni **`PartBadge` value object** (jedan izvor za stablo i galeriju). `Kind` je PRIMARNI identitet;
`Glyph`/`Color` su trenutačna vizualizacija (kasnije se može prijeći na vlastito crtanje bez diranja VM-a):

```
readonly record struct PartBadge(BadgeKind Kind, string Glyph, string ColorHex, string Tooltip);
enum BadgeKind { Geometry, AwaitingToolpath, Ready, Warning, Error }
```

Mapiranje po prioritetu (iz postojećih `Status`/`Stage`, ADR-016):

| Uvjet | Kind | Glif | Boja (dodatna info) | Tooltip |
|---|---|---|---|---|
| `Status == Error` | Error | ✖ | crvena | „Greška — rez blokiran" |
| `Status == Warning` | Warning | ⚠ | goldenrod | „Upozorenje" |
| `Stage == ToolpathReady` | Ready | ◉ | zelena | „Spremno za rez" |
| `Stage == AwaitingToolpath` | AwaitingToolpath | ◎ | plava | „Čeka putanju" |
| inače (`GeometryReady`/Pending) | Geometry | ○ | siva | „Geometrija" |

**Glif uvijek nosi informaciju** (distinktni oblici ○ ◎ ◉ ⚠ ✖); boja je DODATNA, ne jedini nositelj —
ostaje čitljivo neovisno o temi/daltonizmu.

- **VM:** `PartItemViewModel.Badge` (`PartBadge`) izvodi se iz `Stage`/`Status`; osvježava u `SetResult`.
  `ColorHex` (string) drži VM WinUI-neovisnim; App mapira hex→Brush.
- **Stablo:** `IExplorerNode` dobiva opcionalni badge (null za sekcije/limove); `PartNode` ga izvodi iz
  svog `PartItemViewModel` i javlja promjenu (INotifyPropertyChanged). XAML prikazuje obojeni glif uz naziv.
- **Galerija:** postojeća badge-točkica poravnava se na isti `BadgeKind` → boja (tree i gallery identični).
- **Test:** VM test mapiranja (Error > Warning > Stage prioritet) — deterministički, bez XAML-a.

## 2. Poliranje viewporta/Propertiesa (Faza B) — kozmetika + status

1. **`0,0` label uz origin** — `SceneRenderer.DrawReference` crta mali tekst „0,0" pokraj križa (postojeći
   `_dimFont`/`_dimTextPaint`). Bez novog stanja.
2. **Footprint u Properties** — `PartItemViewModel.FootprintLabel` („Š × V mm" iz `PreviewScene.Bounds`);
   red „Footprint" ispod „Nul-točka". Isti broj koji nesting kasnije koristi.
3. **Dimenzija na pločici galerije** — `PartGalleryTile` dobiva `Dimensions` red (mali, ispod naziva).
4. **Status-HUD (donji-lijevi kut canvasa)** — overlay traka: `naziv · Š × V mm · faza · Scale 1:N`.
   NIJE Properties; čita iz `SelectionService.Current` + `Camera2D.Scale`. Zaseban lagani element u
   `MainWindow` (ili tanki overlay iznad `SkiaCanvas`), thin-XAML vezan na VM.

Footprint ostaje **bounding box DIJELA** (isprekidani/tanki okvir), NE lim. Pravi *sheet outline* dolazi
kao zaseban sloj s nestingom (ADR-011) kad je odabran `SheetStock` — da se ne zavarava mjerilo.

## 3. Slojevi

- **ViewModels:** izvedena badge/footprint svojstva na `PartItemViewModel`; `PartGalleryTile.Dimensions`;
  eventualni `ViewportStatusViewModel` (ili polja na postojećem) za HUD. PublicAPI + testovi.
- **App (thin XAML):** badge glif u `ProjectExplorerView` template; Properties red; tile red; HUD overlay;
  `0,0` label u `SceneRenderer`.
- **Bez izmjena:** Core/Geometry/Cam/Post — badge i footprint su čiste projekcije backend stanja.

## 4. Redoslijed (build-gate po inkrementu)

1. **Faza A — Badge:** VM `PartBadge` + test → stablo glif → galerija poravnanje. (#45)
2. **Faza B — Polish:** (a) `0,0` label, (b) Footprint u Properties, (c) dimenzija na pločici, (d) status-HUD.

Svaki inkrement: backend/VM-first, test gdje ima logike, pa thin XAML, pa build-gate na Windowsu.

## 5. Ne-ciljevi

- Nema layer-refaktora renderera (ADR-023, uz preview-markere).
- Nema sheet-preview/nesting vizuala (ADR-011).
- Nema promjene domene, persistencije ni fingerprinta.
