# ADR-037 — Part module navigation (context-menu router)

**Status:** PRIHVAĆENO (ACCEPTED) — navigacijski model za ulaz u module nad Partom. Povlači raniji prijedlog „gumb u Single Part panelu" (ADR-035 Inc 2 entry). Prvi konzument je Single Part (ADR-035 Inc 2); budući CAD i Nesting reuse. Implementacija test-first, redoslijedom iz §3.
**Datum:** 2026-08-18
**Kontekst:** Job Workspace je polazna točka rada s Partom. Umjesto skrivene funkcije „Properties → Single Part → [Otvori Workspace]", uvodi se jedan jasan koncept: **desni klik na Part → izbor ŠTO raditi s njim**. To dugoročno izgleda prirodnije i odmah postavlja arhitekturu za buduće module.
**Načelo:** akcije se dijele po tome rade li nad **Selection** (više Partova) ili nad **Active/Current** (jedan Part). ADR-036 je već formalizirao `SelectedItems`=Selection, `Current`=Active.

---

## 1. Odluke

### O1 — Context menu nad Partom
Desni klik na Part → izbornik:
```
Part
 └── desni klik
       ├── Uredi        → CAD modul        (budući)
       ├── Single Part  → Single Part modul (ADR-035 Inc 2)
       └── Nesting      → Nesting modul     (budući)
```

### O2 — Right-click UVIJEK postavlja Current, NIKAD ne mijenja SelectedItems
Desni klik na Part **učini ga Active/Current PRIJE otvaranja menija — BEZ OBZIRA je li već u Selectionu — ali NIKAD sam po sebi ne mijenja `SelectedItems`.** Zaključano da implementacija kasnije ne napravi implicitno `Selection = {kliknuti}`.

Klik na člana Selection:
```
Selection: ☑ A  ☑ B(← desni klik)  ☑ C  →  Current = B; Selection ostaje {A,B,C}
```
Klik na Part IZVAN Selection:
```
Prije:  Selection = {A,B}, Current = A
Desni klik na C  →  Poslije: Selection = {A,B}, Current = C
```
**`Selection = {A,B}` uz `Current = C` je POTPUNO VALJANO stanje** — Properties i dalje uređuje A+B (batch), dok Single Part/CAD rade na C. To je namjerna razlika između „što sam označio" (Selection) i „na čemu trenutno radim" (Current).

### O3 — Semantika modula (nad čim rade)
| Akcija | Radi nad |
|---|---|
| Properties | **Selection** (batch; ADR-036) |
| Validation | Selection / Job |
| **Uredi (CAD)** | **Active/Current** (jedan Part) — budući modul |
| **Single Part** | **Active/Current** (jedan Part) — ADR-035 Inc 2 |
| **Nesting** | Selection / Job (više Partova) — budući modul |
| G-code | aktualni proizvodni rezultat |

### O4 — Nesting NIJE „Single Part za više Partova"
Potpuno drugačiji radni kontekst: više Partova + placementi + zajednički lim + optimizacija rasporeda. Single Part = jedan Part / jedan placement / jedna putanja; CAD = uređivanje geometrije jednog Parta.

**Prikaz stavki dok moduli ne postoje:** `Uredi… (uskoro)` i `Nesting… (uskoro)` prikazuju se **disabled** — korisnik vidi buduću arhitekturu, ali ne može ući u nepostojeći modul. Single Part je jedina AKTIVNA stavka.

### O5 — Svi moduli dijele isti osnovni Part model
```
Part
 ├── Properties     (Selection)
 ├── CAD Editor     (Active)   [budući]
 ├── Single Part    (Active)   [ADR-035 Inc 2]
 └── Nesting        (Selection)[budući]
```

### O6 — Povučeno
Raniji prijedlog „gumb u Single Part panelu za ulaz u Workspace" (ADR-035 Inc 2 entry, opcije 1a/2a/3a oko ulaza) — zamijenjen ovim context-menu ruterom. (Layout Single Part Workspacea — isti canvas vs zaseban View — ostaje otvoreno pitanje ADR-035 Inc 2, neovisno o ulazu.)

---

## 2. Granice (što ADR-037 NE radi)

Ne projektira CAD editor ni Nesting Workspace — samo **navigacijski ruter + semantiku ulaza**. Ne mijenja ADR-036 Selection/Active model (koristi ga). Single Part modul sam (canvas/layout) ostaje ADR-035 Inc 2.

---

## 3. Skica inkremenata (test-first; tek nakon ACCEPTED)

1. **Context-menu infra + „right-click sets Current, ne poništava Selection"** (VM logika testabilna: desni klik na Part → `Current`=taj Part, `SelectedItems` nepromijenjeni). Stavke: Single Part (aktivna), Uredi/Nesting (disabled/placeholder dok moduli ne postoje).
2. **Single Part stavka → ulazi u ADR-035 Inc 2 mode** nad `Current`.
3. (Kasnije) Uredi → CAD; Nesting → Nesting Workspace.

---

## 4. Odnos prema ADR-035 / ADR-036

- ADR-036 daje Selection/Active temelj (context menu ga koristi: right-click → Current).
- ADR-035 Inc 2 (Single Part Workspace) je prvi modul u koji ovaj ruter vodi; ulazi nad `Current`.
- Properties/Validation ostaju Job-razina nad Selection — neovisni o ruteru.

---

## 5. Inkrement: Single Part mode entry (mini-plan; tek nakon GO)

**Kontekst/problem:** Nakon uvoza DXF-a nije otkrivljivo što s pozicijom — Single Part se pojavljuje SAMO kroz desni klik. Korisnik mora unaprijed znati za desni klik. Treba **eksplicitan, glavni ulaz**, uz zadržan desni klik kao brzi shortcut. Ovo je ulazna arhitektura i za budući Nesting mode, pa se pravilo postavlja sada (ne krpa kasnije).

### 5.1 Pravilo ulaza — glavna stavka „Single Part mode"
Glavni izbornik dobiva stavku **`Single Part mode`**. Na klik, ovisno o broju označenih pozicija (mjeri se `SelectedItems`/`Current`, ADR-036 — izvor selekcije NIJE bitan):

| Označeno | Ponašanje |
|---|---|
| **točno 1** | odmah otvori Single Part s tom pozicijom (bez pickera) |
| **0** | otvori **picker** trenutno otvorenih pozicija |
| **> 1** | otvori **picker**, uz jasnu poruku „odaberi jednu poziciju" |

Selekcija iz **stabla** i iz **trake** računa se **potpuno jednako** — bitan je Selection/Active-part mehanizam (ADR-036), ne odakle je selekcija došla.

### 5.2 Picker — bira između OTVORENIH pozicija (ne traži DXF/datoteku)
Picker prikazuje već otvorene pozicije u projektu; ne otvara file-dialog niti uvozi novu geometriju.
```
┌─────────────────────────────────────┐
│           Odaberi poziciju          │
│                                     │
│   ○ Pozicija 1   nosač_A.dxf        │
│   ● Pozicija 2   ploča_B.dxf        │
│   ○ Pozicija 3   lim_C.dxf          │
│                                     │
│               [ Otvori ] [ Odustani ]│
└─────────────────────────────────────┘
```
Pri „> 1 označeno" picker može pred-označiti prvu iz Selectiona, ali traži potvrdu jedne (Otvori je omogućen tek kad je izabrana točno jedna).

### 5.3 Desni klik ostaje — kao brzi shortcut, ne jedini put
`desni klik na poziciju → Single Part` = odmah ta pozicija (postojeći ADR-037 O1/O2). Dakle dva prirodna puta:
- **glavni:** `Single Part mode` → auto (1 selekcija) / picker (0 ili >1)
- **brzi:** desni klik na poziciju → odmah ta pozicija

### 5.4 Bez trajnog „Single Part" gumba na svakoj poziciji
Da UI ostane čist, NE stavljati veliki trajni gumb po poziciji. Dopušten je **suptilan hint** (npr. u praznom/selektiranom stanju: „Desni klik za opcije" ili „Single Part mode u glavnom izborniku"). Točan tekst/mjesto hinta odlučuje se TEK nakon što glavni ulaz proradi.

### 5.5 Koraci (test-first) — IMPLEMENTIRANO
1. ~~Ukloniti stari Job „Single Part" tab~~ — **GOTOVO** (2·C-3b3 nastavak; jedna ulazna točka).
2. ~~Glavni ulaz `Single Part mode`~~ — **GOTOVO**: `MainViewModel.EnterSinglePartModeCommand` + toolbar gumb „Single Part mode".
3. ~~**1 selekcija → direktan ulaz**~~ — **GOTOVO**: `SelectedItems.OfType<Part>().Count == 1` → `SetActive` + mode, bez pickera (test `TocnoJednaOznacena_OdmahOtvara_BezPickera`).
4. ~~**0 ili >1 → picker**~~ — **GOTOVO**: `ISinglePartPicker.PickAsync(open, prompt)`; kod >1 prompt „…odaberi jednu", bez auto-prve (testovi `NistaOznaceno_*`, `ViseOznaceno_*_BezAutoPrve`, `PickerOdustao_OstajeUJobu`, `NemaPozicija_*`).
5. ~~Desni klik ostaje shortcut~~ — **nepromijenjen** (`PartModuleContextMenu` → `EnterSinglePartCommand` nad Current).
6. ~~Stablo i traka isti mehanizam~~ — komanda čita `ISelectionService` (ADR-036); izvor selekcije nebitan.
7. ~~Bez nove logike pozicija~~ — picker prima `_job.Parts` (postojeće otvorene), ne stvara/uvozi.

**Seam:** `ISinglePartPicker` (Core.Abstractions) — WinUI `SinglePartPicker` (App/Services, ContentDialog); „Otvori" onemogućen do eksplicitnog izbora. VM ulazna logika testirana bez UI-ja (`MainViewModelTests`).

### 5.6 Granice inkrementa
Ne mijenja Single Part modul sam (canvas/panel — ADR-035 Inc 2). Ne dira uvoz/klasifikaciju (ADR-033). Ne uvodi Nesting; samo postavlja ulazni obrazac koji će Nesting kasnije reuseati. Odluka o tekstu/mjestu hinta (5.4) odgođena do nakon glavnog ulaza.
