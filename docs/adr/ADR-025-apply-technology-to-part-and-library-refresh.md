# ADR-025 — Apply Technology to Part + Library refresh (zatvaranje CAM toka)

**Status:** PRIHVAĆENO (odluka vlasnika projekta, 2026-08-01)
**Kontekst:** Otkrivena rupa u workflowu: nema načina da se dijelu iz UI-a **dodijeli tehnologija**.
Backend to zna (`JobViewModel.ApplyTechnology(part, entry)` → dio dobije `Technology` → reobrada →
putanja → faza „Spremno za rez" ◉ + preview markeri, ADR-023), ali akcija nije izložena — u Properties
je „Tehnologija" samo read-only. Uz to, stablo („Tehnologije"/„Profili strojeva") gradi se JEDNOM pri
startu, pa se izmjene iz Biblioteke tehnologija ne vide dok se aplikacija ne restarta.

Ovo je srž CAM toka: **odaberi dio → dodijeli tehnologiju → dobiješ putanju i markere.**

## Odluka

Zatvaramo tok kroz dvije dorade, bez nove domene (samo VM/UI wiring + „library changed" signal):

### Increment 1 — Dodijeli tehnologiju dijelu

- **VM:** `PartItemViewModel` izlaže `AvailableTechnologies` (živi popis iz biblioteke) i
  `SelectedTechnology` (get = trenutna po `TechnologyId`; set = primijeni). Postavljanje zove postojeći
  `JobViewModel.ApplyTechnology(this, entry)` → reobrada → faza/badge/HUD/markeri se osvježe.
- **App (Properties):** read-only „Tehnologija" postaje **birač** (ComboBox popisa tehnologija). Da se
  izbjegne WinUI x:Bind zamka (null-upis pri swapu), koristi se siguran obrazac (OneWay + `SelectionChanged`
  ili nullable-safe binding; `TechnologyEntry` je referentni tip, ali čuvamo se null-primjene).
- **Invarijanta:** dodjela tehnologije NE mijenja geometriju ni nul-točku — samo dodaje putanju
  (CurrentPartContext, ADR-024). Bez tehnologije = „Bez tehnologije" (ispravno stanje).

### Increment 2 — Osvježavanje biblioteke u stablu

- **Kontrakt:** `ITechnologyRepository`/`IMachineProfileRepository` javljaju `event EventHandler? Changed`
  (okida se na Save/Delete). Bez polling-a, bez ručnog refresha.
- **Explorer:** `LibraryExplorerProvider` drži reference na svoje sekcijske čvorove i na `Changed`
  rebuilda njihovu djecu (`ObservableCollection` → stablo se auto-osvježi; `ProjectExplorerViewModel`
  već prati promjene djece). Isto za „Profili strojeva".
- **Part dropdown:** `AvailableTechnologies` čita repo uživo, pa se i birač u Properties osvježi.

## Slojevi

- **Core:** dodati `Changed` event na `ITechnologyRepository`/`IMachineProfileRepository` (+ implementacije
  ga okidaju u Save/Delete). PublicAPI.
- **ViewModels:** `PartItemViewModel.AvailableTechnologies`/`SelectedTechnology`; `JobViewModel` prosljeđuje
  živi popis + apply-callback pri stvaranju dijela; `LibraryExplorerProvider` sluša `Changed`. Testovi.
- **App (thin XAML):** Properties birač tehnologije (siguran ComboBox obrazac).

## Redoslijed (build-gate po inkrementu)

1. **Increment 1:** VM (`AvailableTechnologies`/`SelectedTechnology`) + Properties birač + test
   (odabir tehnologije → `ApplyTechnology` pozvan, faza → ToolpathReady).
2. **Increment 2:** `Changed` event na repozitorijima + `LibraryExplorerProvider` refresh + test
   (dodavanje/brisanje tehnologije → sekcija stabla se ažurira).

## Ne-ciljevi

- Bez promjene domene tehnologije/putanje (samo dodjela postojećeg `TechnologyEntry`).
- Bez per-konturne tehnologije (kasnije; sad je tehnologija na razini dijela).
- Bez renderer izmjena (markeri već rade, ADR-023).
