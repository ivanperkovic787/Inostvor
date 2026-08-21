# Arhitektonski prijedlog — Job lifecycle (Job → Part → Manufacturing Group → Technology Profile → Nesting → Toolpath → G-code)

**Status:** PRIJEDLOG (za raspravu — NIJE zaključana odluka; iz njega slijede ADR-031 Profile Library i ADR-032 Job workflow)
**Datum:** 2026-08-09
**Kontekst:** Postojeći Inostvor model (Job/Part, PartProcessor + fingerprint-cache ADR-014, TechnologySettings, nesting domenski model ADR-011/022, Post + PausePolicy) + preslikani tokovi iz Lantek Expert Cut (hijerarhija materijal/debljina, expert-system baza) i SheetCAM (plosnati „tool" = profil, job report).

Cilj: **od geometrije do G-koda u 2-3 klika** za jedan komad; a za pravi posao „malo slaganja" (nesting), uz istu jednu datoteku (JOB). Sve brzo, jasno, ponovljivo, i **nikad ne izrezati nešto što ne odgovara trenutnom stanju posla**.

---

## 1. Načela

1. **Jedna datoteka po poslu.** Cijeli JOB (pozicije, grupe, limovi, layouti, snapshotovi tehnologije, reference na G-kod) živi u jednom `.ino` projektu. Ništa raštrkano po direktorijima.
2. **Biblioteka predlaže, operater potvrđuje.** Technology Profile Library je izvor prijedloga; primjenom se radi SNAPSHOT — kasnije uređivanje biblioteke NE mijenja postojeći posao (ponovljivost).
3. **Determinizam i fingerprint svega.** Svaka faza pamti fingerprint svojih ulaza; „stale" = ulazi se promijenili nakon što je artefakt nastao. (Nadogradnja ADR-014.)
4. **Nizvodno troši snapshot, ne živu biblioteku.** Toolpath i G-kod nikad ne čitaju živu biblioteku — samo snapshot na poslu.
5. **Hard-gate na sigurnim/kvalitetnim točkama.** Tok odbija napredovati dok preduvjet nije ispunjen (npr. nečista geometrija ne ide u nesting).
6. **Jedan pipeline za oba toka (a/b).** „Pojedinačno" je degenerirani nesting (jedan komad na lim), ne zaseban kod.

---

## 2. Entiteti i hijerarhija

```
Job (.ino / ProjectDocument)
 ├─ Part[]           (pozicija: geometrija + qty + material + debljina + stroj + snapshot tehnologije + exclusions + nul-točka)
 ├─ SheetStock[]     (raspoloživi limovi: materijal, debljina, dim, količina)
 ├─ (izvedeno) Manufacturing Group[]   ← projekcija Part-ova po ključu (Stroj, Materijal, Debljina)
 │    ├─ TechnologySnapshot            (razriješen profil primijenjen na grupu; proveniencija)
 │    ├─ NestingLayout                 (raspored placements na lim(ovima) grupe)
 │    └─ SheetProgram[]                (rez-program po limu: složene putanje + redoslijed)
 └─ GeneratedOutput[]                  (reference na G-kod datoteke + proveniencija + fingerprint)
```

**Job** = cjelina narudžbe; jedina perzistentna cjelina (`ProjectDocument`, već imamo).

**Part (pozicija)** = geometrija (DXF ili parametarski) + `Quantity`, `Material`, `ThicknessMm`, `MachineId`, `TechnologySnapshot?`, `ExcludedContourIds`, `OriginOffset`. Izvor istine za materijal/debljinu/stroj i za snapshot. (Većina već postoji; novo: `MachineId` na dijelu + snapshot proveniencija.)

**Manufacturing Group** = **izvedena** grupacija Part-ova po ključu **(MachineId, Material, ThicknessMm)**. NIJE vlasnik dijelova — računa se na zahtjev. Ali NOSI perzistentne artefakte grupe: `TechnologySnapshot` (primijenjen na sve članove), `NestingLayout`, `SheetProgram[]`. Razlog: svi dijelovi iste (stroj+materijal+debljina) dijele isti profil i istu podlogu za nesting → grupa je prirodna jedinica primjene tehnologije i slaganja. (Lantek radi isto: posao s miješanim materijalima/debljinama se dijeli po ključu.)

**Technology Profile** (biblioteka, ADR-031) = parametri za (stroj, materijal, debljina): feed, kerf (po debljini), THC visine + referentni napon, pierce time/delay, lead-in/out (duljina+kut, lučni), pravila redoslijeda probijanja, + `Status` (testirano/preporučeno/eksperimentalno) + `Source` (proizvođač/napomena) + `Version`. **Živ, uređiv.**

**TechnologySnapshot** = kopija parametara profila u trenutku primjene + proveniencija `{ SourceProfileId, SourceProfileVersion, StatusAtApply, AppliedAtUtc }`. **Nepromjenjiv unutar posla dok se ponovno ne primijeni.** (Naš postojeći `Part.Technology` je već snapshot — ovo je formalizacija + proveniencija.)

**SheetStock / NestingLayout / SheetProgram** = već imamo domenski model (ADR-011/022); ovdje ih vežemo u tok po grupi.

---

## 3. Lifecycle (faze + fingerprint)

Svaka faza troši prethodnu i pamti fingerprint ulaza (za stale-detekciju, §5).

| # | Faza | Ulaz (fingerprint) | Izlaz | Postoji? |
|---|------|--------------------|-------|----------|
| 1 | **Geometrija** | source bytes + build settings + exclusions + nul-točka | očišćene konture + validacija | ✓ (PartProcessor/pipeline) |
| 2 | **Tehnologija** | (biblioteka →) TechnologySnapshot na dijelu/grupi | cut-spec dijela | ✓ dijelom (ADR-025) |
| 3 | **Toolpath (part)** | geometrija-fp + snapshot-fp | `PartToolpath` (kerf offset, lead, overcut) | ✓ (ToolpathGenerator, fingerprint-cache) |
| 4 | **Grupiranje** | (stroj, materijal, debljina) + članovi + qty + part-toolpath-fp | Manufacturing Group | novo (izvedeno) |
| 5 | **Nesting** | grupa-fp + SheetStock + nesting settings (margine, rotacija) | `NestingLayout` (placements) | model ✓, tok novo |
| 6 | **Sheet program** | layout-fp + redoslijed/zajednički rez settings | `SheetProgram` (rez-program lima) | model ✓ (SheetProgramComposer) |
| 7 | **G-code** | sheet-program-fp + stroj/postprocesor + PausePolicy | G-kod datoteka + proveniencija header | ✓ (Post + PausePolicy) |

**a/b tok = ista tablica.** „Pojedinačno" (a) = grupa s jednim dijelom, degenerirani nesting (jedan placement na lim ≥ bbox+margine, opc. rotacija). „Nesting" (b) = više placements po limu. Faze 5-7 identične.

---

## 4. Gdje se radi SNAPSHOT tehnologije

**Snapshot se radi na JEDNOM mjestu: pri PRIMJENI profila na Manufacturing Group** (operaterov „potvrdi"). Tada:
- parametri profila se **kopiraju** u `TechnologySnapshot`,
- snapshot se upiše **svim dijelovima grupe** (dio je izvor istine radi ponovljivosti i per-part override-a),
- zabilježi se proveniencija `{ SourceProfileId, SourceProfileVersion, StatusAtApply, AppliedAtUtc }`.

Pravila:
- **Auto-prijedlog ≠ snapshot.** Kad operater otvori grupu, biblioteka po (stroj, materijal, debljina) *predloži* profil, ali dok ne potvrdi, ništa nije snapshotano. (predlaže-ne-pregazi)
- **Toolpath/G-kod čitaju snapshot, nikad biblioteku.** Uređivanje biblioteke nakon primjene NE mijenja posao.
- **Per-part override** je dozvoljen (napredno): dio može imati snapshot različit od grupe (npr. sporiji feed za osjetljiv detalj). Tada je taj dio „odvojen od grupnog profila" (vidljivo).
- **G-kod header** nosi provenienciju (profil, verzija, status) radi sljedivosti — koji su parametri stvarno korišteni.
- **Test Cut → profil.** Kalibracijski uzorak (V2 Test Cut) je alat za „naučiti bazu": izrežeš, zabilježiš dobre vrijednosti, spremiš kao profil sa statusom.

---

## 5. Stale / outdated — definicija i propagacija

**Definicija:** artefakt je **stale** kad je fingerprint njegovih ULAZA danas različit od onoga zabilježenog pri njegovom nastanku. Staleness se **propagira NIZVODNO** lancem faza (§3): promjena uzvodno → sve nizvodno je stale dok se ne pregenerira.

**Primjeri okidača (uzvodno → što postaje stale):**
- uređena geometrija / promijenjen exclusion / nul-točka → toolpath → nesting → sheet program → G-kod
- ponovno primijenjen profil (novi snapshot) → toolpath → … → G-kod
- promijenjena količina/materijal/debljina dijela → **promjena članstva u grupi** → nesting → … → G-kod
- promijenjen SheetStock → nesting → … → G-kod
- promijenjen stroj/postprocesor → G-kod (i re-prijedlog profila, jer je profil keyan po stroju)

**Dvije vrste staleness-a:**
- **HARD stale (blokira):** nizvodni artefakt ne odgovara trenutnom stanju posla. Ne smije se koristiti (pogotovo G-kod). Rješenje: pregeneriraj. → veže se na hard-gate G5.
- **SOFT stale (informira, ne blokira):** biblioteka ima **noviju verziju** profila od snapshotane. Posao zadržava svoj snapshot (ponovljivost); UI samo pokaže „dostupna novija verzija profila — po želji primijeni". Nikad automatski.

**UI signal:** badge „Ažuriranje potrebno" na dijelu/grupi/poslu (točno onaj podsjetnik iz workflowa: promjenom geometrije aplikacija podsjeća da treba ažurirati proces). Soft-stale je diskretniji „ⓘ novija verzija profila".

**Implementacija (koncept):** svaki artefakt sprema `InputFingerprint`. Reprocess uspoređuje. Ovo je prirodna nadogradnja postojećeg ADR-014 fingerprint-cachea — isti mehanizam, proširen s faze „part" na faze „grupa/nesting/sheet/G-kod".

---

## 6. Hard-gate točke

Gate = mjesto gdje tok ODBIJA napredovati dok preduvjet ne stoji. (Warnings ne blokiraju; **Error-severity i sigurnosni uvjeti blokiraju.**)

| Gate | Gdje | Uvjet za prolaz | Zašto |
|------|------|-----------------|-------|
| **G1 — Čista geometrija** | Part → (Nesting/Toolpath) | Nema NEriješenih Error-nalaza (otvorena vanjska kontura, samopresjek). Warnings dozvoljeni. | „Bez savršene geometrije nema nestinga." Operater popravi (CAD/gap-report) ILI eksplicitno isključi problematične konture iz reza (greška → svjesna odluka). |
| **G2 — Dodijeljena tehnologija** | Grupa → G-kod | Svaki rezni dio grupe ima TechnologySnapshot. | ADR-016: bez tehnologije nema putanje. |
| **G3 — Klasifikacija dijela** | Part → Grupa | Dio ima (Materijal, Debljina, Stroj). | Bez toga dio ne pripada nijednoj grupi ni limu; „neraspoređen". |
| **G4 — Nesting stane na lim** | Nesting → G-kod | Svi placements unutar lima, bez preklapanja, uz margine/razmak; dostupna količina limova ≥ potrebna. (Za a: lim ≥ bbox+margine.) | Ne generiraj program koji fizički ne stane. |
| **G5 — Svježina (freshness)** | bilo koji → G-kod | Nema HARD-stale artefakta u lancu (toolpath/nesting/sheet svježi prema trenutnoj geometriji/tehnologiji). | Nikad ne izvezi G-kod koji ne odgovara trenutnom poslu. |
| **G6 — Rezni integritet** | Toolpath | Kontura sa samopresjekom u rezu se AUTO izostavlja + nalaz; ako dio ostane bez ijednog valjanog reza → upozorenje. | Ne generiraj neizvediv/besmislen rez. (Već imamo po-konturi gate.) |

Gate-ovi su **kumulativni prema G-kodu**: G-kod prolazi tek kad G1–G6 svi drže. To je „srce" sigurnosti toka.

---

## 7. Mapiranje na postojeći Inostvor (have / new)

**Već imamo (ne pišemo iznova):**
- Job/Part model, galerija piktograma, `.ino` perzistencija (jedna datoteka).
- Geometrijski pipeline + validacija + normalizacija (ADR-030) + gap-report (ADR-029).
- `TechnologySettings` (kerf/feed/THC visine/pierce/lead) — sadržaj profila ≈ SheetCAM Tool.
- ToolpathGenerator (kerf offset, lead ADR-028, cut-order), Post + PausePolicy (ADR-027), Manufacturing Report.
- Fingerprint-cache (ADR-014) — temelj za stale-detekciju.
- Nesting domenski model (ADR-011/022), Test Cut generator (V2).

**Novo (i u koji ADR ide):**
- **Manufacturing Group** kao izvedena grupacija + nositelj snapshot/layout/sheet-program → *ADR-032 (workflow)*.
- **Technology Profile Library** (biblioteka keyed po stroj+materijal+debljina, status, izvor, auto-prijedlog, snapshot proveniencija) → *ADR-031*.
- **Staleness/freshness lanac** (fingerprint po fazi + „Ažuriranje potrebno" badge + hard/soft) → *ADR-032*.
- **Hard-gate G1/G3/G4/G5** kao eksplicitne kapije toka → *ADR-032*.
- **G-code auto-naming** (`JOB-POZICIJA-TEHNOLOGIJA-DATUM` za a; `JOB-GRUPA-DATUM`/`JOB-SHEET-n-DATUM` za b) → *ADR-032*.
- Parkirano (kasniji inkrementi): detekcija premalih rupa za plazmu, toplinsko batchanje probijanja, micro-jointi, zajednički rez, DXF ostatka lima.

---

## 8. Otvorena pitanja (za tebe, prije ADR-031/032)

1. **Snapshot razina:** slažeš li se da snapshot živi PER-PART (radi ponovljivosti/override-a), a primjenjuje se PER-GROUP? Ili želiš snapshot samo na grupi (jednostavnije, ali gubi per-part override)?
2. **G1 strogост:** blokira li nečista geometrija SAMO nesting (b), ili i pojedinačni toolpath (a)? (Prijedlog: auto-izostavi greške iz reza + dozvoli a; tvrdo blokiraj tek na G-kod ako ostane neriješeni Error koji nije svjesno isključen.)
3. **Grupa kao izvedena vs perzistentna:** grupu računamo iz Part-ova (predlažem izvedeno), a samo njezine artefakte (layout/sheet-program/snapshot) perzistiramo. Slažeš?
4. **Stroj po dijelu vs po poslu:** dodajemo `MachineId` na Part (radionica ima 1-2 stroja, ali ključ grupe ga treba). OK?
5. **Soft-stale ponašanje:** je li dovoljan diskretni „ⓘ novija verzija profila" (bez ikakve auto-akcije)?

Kad presudiš ovih 5, iz ovog prijedloga izlaze **ADR-031 (Profile Library)** i **ADR-032 (Job workflow + staleness + gate-ovi)** — pa tek onda kod.
