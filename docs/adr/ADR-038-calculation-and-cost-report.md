# ADR-038 — Calculation & Cost Report

**Status:** PRIJEDLOG (PROPOSED — BUDUĆI) — samo arhitektonska evidencija da sadašnje odluke (ADR-035/036/037) ne zatvore vrata ovoj funkciji. NE implementira se sada; ostajemo na ADR-035 Inc 2.
**Datum:** 2026-08-18
**Kontekst:** Operater treba „Kalkulaciju" — izvještaj nalik print-previewu za izrađeni Part (kasnije Nesting, eventualno cijeli Job): crtež + osnovni podaci + proizvodni podaci (vrijeme rezanja, broj probijanja…) + troškovni obračun + ukupna cijena. Rezultat je pregledan, ispisiv i kasnije izvoziv u PDF.
**Načelo:** Kalkulacija je **potrošač izvedenog rezultata, ne proizvođač** — NIKAD ne računa CAM putanju.

---

## 1. Ključne odluke (za zaključati kad ADR postane aktivan)

### O1 — Kalkulacija NIKAD ne računa CAM putanju
Konzumira već postojeći proizvodni rezultat: **`SheetProgram` / `SheetStatistics`** (vrijeme rezanja/brzog hoda, broj probijanja, duljine) + podaci o Partu/Nestingu (materijal, debljina, footprint, količina). Ako putanja ne postoji/nije aktualna → Kalkulacija je nedostupna (kao G-code) — ne pokreće grunf.

### O2 — Globalne Calculation Settings (operater definira jednom)
Npr.: cijena probijanja €/kom · rad operatera €/h · koeficijent rada/pripreme · amortizacija (CNC stol + plazma izvor + kompresor) €/min rezanja · el. energija €/kWh · komprimirani zrak · potrošni materijal. Perzistira se na aplikacijskoj razini (kao biblioteke/postavke, ne u projektu — ili oboje: globalni default + per-project override; odlučiti pri aktivaciji).

### O3 — NIJE stalni Job tab
Job Workspace ostaje čist: **Properties | Validation**. Kalkulacija je **zaseban Report/Output modul**, ne stalni panel.

### O4 — Ulaz kroz ADR-037 ruter
Context menu nad Partom (ADR-037) dobiva 4. stavku:
```
Right-click na Part → Uredi · Single Part · Nesting · Kalkulacija
```
Opseg Kalkulacije: **jedan Part** (nad `Current`) · **Nesting** · kasnije cijeli **Job**.

### O5 — Rezultat = Calculation Report
Pregledan (print-preview), ispisiv, kasnije **PDF export** (pdf skill/knjižnica). Sadržaj: crtež Parta/Nestinga + osnovni podaci + proizvodni podaci + troškovni obračun + ukupna cijena.

---

## 2. Zašto vrata OSTAJU otvorena (provjera sadašnje arhitekture)

- **`SheetProgram` + `SheetStatistics` već postoje i perzistiraju** (ADR-035 Layer 2) → Kalkulacija ih čita bez ponovnog računanja. ✓
- **ADR-037 ruter** je otvoren skup modula → dodavanje „Kalkulacija" ne mijenja navigacijski model. ✓
- **Selection/Active (ADR-036)** → Kalkulacija nad `Current` (jedan Part) ili nad Nestingom (više). ✓
- Nijedna sadašnja odluka ne pretpostavlja da je proizvodni rezultat efemeran ili nedostupan izvan Single Parta.

---

## 3. Granice (što ADR-038 NE radi sada)

Ništa se ne implementira. Ne dizajnira se Report layout, Calculation Settings UI, ni PDF pipeline. Samo se bilježi koncept + O1 invarijanta (nikad ne računa CAM) da buduće odluke i ovaj dokument budu usklađeni. Aktivira se nakon Single Part / Nesting temelja.
