# ADR-036 — Selection model + Properties-over-selection (batch edit)

**Status:** PRIHVAĆENO (ACCEPTED) — arhitektura zaključana co-designom (A/B/C + transakcijski batch D + precizacije). Prethodi ADR-035 Inc 2 (Single Part Workspace), koji se oslanja na ovdje formaliziran Active/Selection model. Implementacija test-first, redoslijedom iz §6.
**Datum:** 2026-08-18
**Kontekst:** Job Workspace treba raditi kao AutoCAD: operater označi više Pozicija (Partova) i u Properties panelu svima odjednom mijenja svojstvo (Material, Thickness, Machine, Quantity). Trenutno Properties gleda samo primarni odabrani dio. Istraživanje (Step 0) pokazalo je da domenski temelj VEĆ postoji — treba ga formalizirati i proširiti, ne izmišljati.
**Načelo:** Properties nije „svojstva jednog Parta" nego **svojstva SELEKCIJE**. Klasifikacija Parta ostaje autoritet (ADR-034): batch mijenja klasifikaciju, ali NIKAD ne dira tehnologiju automatski.

---

## 1. Nalaz (Step 0 — što već postoji)

- **Multi-selection postoji:** `ISelectionService.SelectedItems` (lista) + `SetSelection(...)`; `Current` = primarni (prvi). Stablo već radi višestruki odabir (checkbox → `SetSelection`); brisanje radi nad više (task #57).
- **Podjela Selection/Active već postoji:** `SelectedItems` = **Selection**, `Current` = **Active Part**.
- **Properties je danas single-part:** veže na `_explorer.SelectedProperties` = `SelectedNode.Properties` = `PartItemViewModel` primarnog čvora.
- **Edit jednog Parta:** `PartItemViewModel` setteri (`Material`/`ThicknessMm`/`Machine`/`Quantity`) → `Edit(part with {…})` → reprocess + osvježenje ponude tehnologije. Dirty-chain (ADR-034) po dijelu radi.
- **Batch-reprocess seam postoji:** `JobViewModel._suspendReprocess` (ADR-033 `ClassifyImportedParts`) — N izmjena, JEDAN reprocess na kraju.

Zaključak: ADR-036 **formalizira i proširuje** postojeći Selection model, ne uvodi novi.

---

## 2. Zaključane odluke

### A — Batch Properties (koja polja, Mixed)
Batchabilna polja (kad je odabrano > 1 Part): **Material, Thickness, Machine, Quantity**. Prikaz vrijednosti:
```
sve isto     → stvarna vrijednost
različito     → „— različito —"  (Mixed sentinel)
```
Set polja → primijeni na SVE odabrane. **NE batchamo:** nul-točku, rotaciju, geometrijske/CAM per-Part odluke.

**ADR-034 netaknut:** batch Material/Thickness **nikad** ne mijenja Technology automatski; sustav samo po dijelu označi tehnologiju nekompatibilnom (G2) gdje klasifikacija više ne odgovara. Nema krišom odabrane nove tehnologije.

### B — Active Part
```
Selection.SelectedItems  → više Partova (Selection)
Selection.Current        → Active Part
```
Za MVP: **Active Part = `Selection.Current`** (primarni). Ne uvodi se zaseban „last clicked" koncept sada. **Single Part Workspace uvijek se otvara nad `Current`**, NIKAD nad cijelom selekcijom.

### C — Zaseban ADR, prije Inc 2
ADR-036 se implementira PRIJE ADR-035 Inc 2. Redoslijed:
```
ADR-035 Inc 1 ✓ → ADR-036 (Selection + Properties-over-selection) → ADR-035 Inc 2 (Single Part Workspace)
```

### D — Batch je JEDNA transakcijska Job operacija (ne petlja po N settera)
`SelectionPropertiesViewModel` NE smije petljati po pojedinačnim `PartItemViewModel` setterima (N × side-effect). Batch mora biti jedna operacija na `JobViewModel`:
```
Selection → Batch Edit → promijeni N Partova → JEDAN reprocess → JEDAN refresh → JEDAN dirty-update
```
Bitno za: performanse, konzistentnost tehnologije/G2, i buduću undo/redo transakciju (jedna promjena = jedan undo korak).

**Precizacija (bez dvosmislenosti):** batch operacija postavlja zadanu vrijednost SVIM targetima BEZ OBZIRA na njihovu prethodnu vrijednost (uklj. slučaj kad neki već imaju tu vrijednost, i kad je početno stanje Mixed); nakon operacije SVI targeti imaju novu vrijednost.

**Quantity:** batchabilan je, ali po ADR-034 NIJE dio Technology lookup ključa (ključ = Material + Thickness). Batch `Quantity` NE smije pokrenuti nikakvu klasifikacijsku/tehnološku logiku (ni reprocess-radi-tehnologije, ni preračun kompatibilnosti) — mijenja samo količinu.

---

## 3. Model

```
Job Workspace
├── Selection
│    ├── Part A
│    ├── Part B
│    └── Part D
├── Active Part = Selection.Current   (= B)
│
├── Properties  → radi nad Selection   (Mixed kad se razlikuju)
├── Validation  → radi nad Selection / Job stanju
└── Open Single Part → radi nad Active Part (Current)
```

**`SelectedProperties` razrješenje:**
```
0 odabrano → null
1 odabrano → PartItemViewModel      (kao danas)
> 1        → SelectionPropertiesViewModel  (agregat + Mixed + batch)
```

**`SelectionPropertiesViewModel` (nova komponenta):**
- Po polju (Material/Thickness/Machine/Quantity): getter = zajednička vrijednost ILI Mixed; setter = **poziv jedne batch operacije Joba** nad svim odabranim Partovima.
- NE drži vlastito domensko stanje; čita iz odabranih Partova, piše kroz Job batch.

**`JobViewModel` batch operacija (nova):**
- npr. `BatchEdit(IReadOnlyList<PartItemViewModel> targets, Func<Part,Part> mutation)` ILI polje-specifične metode (`BatchSetMaterial`, …).
- Interno: `_suspendReprocess` = true → primijeni mutaciju na N Partova → `_suspendReprocess` = false → **jedan** `Reprocess()` → jedan `Reprocessed` event → jedan dirty-update.
- Klasifikacijska mutacija (Material/Thickness/Machine) NE dira Technology snapshot; kompatibilnost se preračuna po dijelu (ADR-034).

---

## 4. Invarijante

- **I1 — Properties = Selection, ne jedan Part.** > 1 odabrano → agregat s Mixed.
- **I2 — Mixed je stvarno stanje selekcije**, ne prazna vrijednost: „sve isto" → vrijednost; „različito" → „— različito —".
- **I3 — Batch = jedna transakcija** (jedan reprocess/refresh/dirty; undo-friendly).
- **I4 — ADR-034 netaknut:** batch klasifikacija nikad ne mijenja tehnologiju; G2 (ne)kompatibilnost se preračuna po dijelu.
- **I5 — Active = Current;** Single Part Workspace ide nad Active, ne nad selekcijom.
- **I6 — Ne batchamo geometrijske/CAM per-Part odluke** (nul-točka, rotacija, exclusions).

---

## 5. Granice (što ADR-036 NE radi)

Ne uvodi: novi Selection servis (postoji) · „last clicked" Active · batch nul-točke/rotacije/exclusiona · undo/redo (samo priprema teren transakcijom) · Single Part Workspace (to je ADR-035 Inc 2) · promjenu ADR-034 dirty-chaina.

---

## 6. Skica inkremenata (test-first; tek nakon ACCEPTED)

1. **Domena/VM batch seam:** `JobViewModel` batch operacija (suspend → N mutacija → 1 reprocess). **8 obaveznih testova:**
   1. N odabranih Partova dobije novu vrijednost.
   2. Neodabrani Partovi ostaju netaknuti.
   3. Dogodi se TOČNO JEDAN `Reprocessed`.
   4. Jedan završni refresh/dirty-update, ne N.
   5. Technology snapshot svakog Parta ostaje nepromijenjen.
   6. Nakon Material/Thickness batcha, kompatibilnost se PO DIJELU ponovno procijeni (ADR-034).
   7. Batch radi i kad je početno stanje Mixed (svi dobiju novu vrijednost).
   8. Batch `Quantity` NE dira Technology (ni snapshot ni kompatibilnost).
2. **`SelectionPropertiesViewModel`:** agregat + Mixed getteri; set → Job batch. Testovi: sve isto → vrijednost; različito → Mixed; set primjenjuje na sve; Machine/Material/Thickness/Quantity.
3. **`SelectedProperties` razrješenje** (0/1/>1) + WorkspacePanel wiring.
4. **XAML:** Properties template za selekciju (broj odabranih + Mixed placeholder), build-gate + ručni smoke (označi više → promijeni Thickness → svi dobiju; Mixed prikaz).

Svaki inkrement build-gate na Windowsu (Claude ne gradi WinUI u sandboxu).

---

## 7. Odnos prema ADR-035 Inc 2

ADR-036 daje čist Active/Selection temelj. Nakon njega Single Part Workspace (ADR-035 Inc 2) ulazi nad **Active (`Current`)**; Properties/Validation ostaju Job-razina nad Selection. Isti model kasnije prirodno nosi i **Nesting Workspace** (višestruka selekcija je tamo normalna).
