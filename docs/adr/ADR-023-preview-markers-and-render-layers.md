# ADR-023 — Preview markeri + render slojevi (viewport layers) + Display Options

**Status:** PRIHVAĆENO (odluka vlasnika projekta, 2026-08-01)
**Kontekst:** Nakon ADR-022 (badge/HUD/footprint) prirodni sljedeći korak je DOVRŠITI iskustvo rada s
jednim dijelom kroz prikaz putanje: gdje počinje rez, u kojem smjeru, gdje su leadovi i pierce. Sve to
je čista projekcija POSTOJEĆEG `ToolpathProgram`-a — **bez ikakve promjene backenda**.

Istovremeno renderer raste (fill, geometrija, putanja, referenca, markeri…), pa je sada — i tek sada —
opravdano uvesti **slojeve** koji se mogu uključiti/isključiti (Display Options).

## Odluka

Čista granica: **DOMENA (`PartResult`) → PROJEKCIJA (`SceneRenderer`) → PRIKAZ (`ViewportLayers`)**.

1. **`ViewportLayers` je VIDLJIVOST, ne redoslijed.** `[Flags]` enum nosi SAMO koje slojeve crtati;
   redoslijed crtanja je FIKSAN i živi u rendereru.
2. **Preview markeri** kao novi sloj, IZVEDEN isključivo iz `ToolpathProgram` — nikad iz G-koda.
3. **Display Options** = UI toggles vezani na `ViewportLayers`; arhitektonski predviđeni sada (uklj.
   Presets i „temporary reveal"), puni UI panel dolazi kao lagana Faza C.

### Invarijante

> Markeri i putanja su ISKLJUČIVO projekcija `PartResult.Toolpaths` odabranog dijela (ADR-024,
> CurrentPartContext). Nema markera bez tehnologije/putanje — to je ispravno stanje, ne greška.

> **Selection sloj je UI-owned** — NIJE izveden iz `PartResult` (interaction overlay, stanje UI-a).
> Svi ostali slojevi su projekcija domene; Selection je iznimka i to je namjerna granica.

> **Markeri se izvode iz `ToolpathProgram → ToolpathSequence → MoveKind`, NIKAD iz postprocesiranog
> G-koda.** (Eksplicitno, da za godinu dana nitko ne crta markere iz G-koda.)

## 1. Slojevi (Faza A) — bez vizualne promjene

Vidljivost (enum, BEZ semantike redoslijeda):

```
[Flags] enum ViewportLayers
{
    None = 0,
    Fill        = 1 << 0,   // ispuna zatvorenih kontura (ADR-016)
    Geometry    = 1 << 1,   // obrisi kontura (Outer/Hole/Open)
    Toolpath    = 1 << 2,   // rez + rapids
    Leads       = 1 << 3,   // lead-in/out (zasebno od Toolpath — namjerno)
    Markers     = 1 << 4,   // pierce/start/smjer (Faza B)
    Reference   = 1 << 5,   // footprint + origin + dimenzije (ADR-020/022)
    Selection   = 1 << 6,   // istaknuta kontura (UI-owned overlay)
    // REZERVIRANO (ne implementira se sada):
    Diagnostics = 1 << 7,   // otvorene konture, self-intersection, hole containment, warning highlight
                            // (iz Validation/Review sustava) — budući sloj
    All = Fill | Geometry | Toolpath | Leads | Markers | Reference | Selection,
}
```

Redoslijed crtanja je FIKSAN u rendereru (ne u enumu):

```
DrawFill(); DrawGeometry(); DrawToolpath(); DrawLeads(); DrawMarkers(); DrawReference(); DrawSelection();
```

- `SceneRenderer.Draw(..., ViewportLayers enabled = ViewportLayers.All)` — svaki blok gejtan
  `if (enabled.HasFlag(...))`. Default = `All` → **Faza A ne mijenja izgled** (samo uvodi seam).
- `DrawReference` (ADR-020/022) postaje `Reference` sloj (gejta se istom zastavicom).

## 2. Preview markeri (Faza B) — projekcija putanje

Novi `Markers` sloj crta iz `ToolpathProgram` odabranog dijela (iz `MoveKind`, ne iz G-koda):

- **Pierce / start reza:** početna točka prvog reznog/lead moda svake sekvence — mali krug (pierce) +
  točka starta. Operater odmah vidi GDJE plamen probija.
- **Strelice smjera reza:** strelica periodički duž Cut/Overcut segmenata — tangenta daje smjer. Rijetko
  uzorkovano (čitljivo pri gustoj sceni).
- **Lead-in / lead-out naglasak:** već postoje kao `MoveKind.LeadIn/LeadOut` (zeleni Leads sloj); marker
  dodatno naglašava ulaz (mala strelica na početku lead-ina).
- **Kerf strana:** IZVAN Faze B (start/pierce/smjer daju ~95% vrijednosti; kerf-marker često zatrpa
  ekran). Razmotriti kasnije.

Sve su nove SKPaint/SKPath rutine; podaci dolaze gotovi iz IR-a. Bez CAM logike u UI-u.

## 3. Display Options (Faza C) — gotovo besplatno

- VM drži `ViewportLayers Enabled` (default `All`); toggle mijenja zastavicu → redraw.
- XAML panel s kvačicama (Fill / Geometry / Toolpath / Leads / Markers / Origin / Bounding box / Dimensions).
- **Predvidjeti u API-ju (ne implementirati sada):**
  - **Presets:** `Geometry` / `Production` / `Debug` (nitko ne želi svaki put klikati 8 kvačica).
  - **Temporary reveal:** drži tipku (npr. Alt) → privremeno uključi sloj → otpusti → vrati prethodno
    stanje. API `Enabled` NE smije biti dizajniran tako da to onemogući (npr. zaseban „prethodno stanje").
- Persistencija postavki — opcionalno kasnije; nije u opsegu.

## Slojevi (kod)

- **Rendering:** `ViewportLayers` enum; `SceneRenderer.Draw` gejtanje (fiksan redoslijed); nove
  marker-rutine (Faza B). Testovi renderera: isključen sloj → ništa se ne crta; marker na pierce točki.
- **ViewModels:** `MainViewModel`/`ViewportViewModel` drži `Enabled` + toggle komande. PublicAPI.
- **App (thin XAML):** Display Options panel (kvačice) — Faza C.
- **Bez izmjena:** Core/Geometry/Cam/Post — markeri su projekcija `ToolpathProgram`.

## Redoslijed (build-gate po fazi)

1. **Faza A:** `ViewportLayers` + gejtanje u `Draw` (default `All` → nula vizualne promjene) + test da
   isključen sloj ne crta.
2. **Faza B:** Markers sloj (pierce/start, smjer, lead naglasak; kerf IZVAN) + testovi (marker na točki).
3. **Faza C:** Display Options panel (toggles ↔ zastavica; Presets/temporary-reveal predviđeni u API-ju).

## Ne-ciljevi

- Bez ILayer plugin sustava (uvodi se tek kad treći modul treba vlastiti sloj).
- Bez Geometry Editora (Trim/Join/Offset/Fillet) — zaseban podsustav, kasnije.
- Bez promjene domene/putanje — markeri su čista projekcija.
- `Diagnostics` sloj i kerf-marker su REZERVIRANI, ne implementiraju se u ovom ADR-u.
