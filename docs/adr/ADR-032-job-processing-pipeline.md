# ADR-032 — Job Processing Pipeline (Single Part kao prvi konkretni slučaj)

**Status:** PRIHVAĆENO (ACCEPTED) — Product ADR; slijedi iz PRODUCT WORKFLOW v1.0 + ADR-031. Implementacija tek nakon ovoga, redoslijedom iz §9.
**Datum:** 2026-08-09
**Kontekst:** ADR-031 definira ŠTO je tehnologija. Ovaj ADR definira CIJELI proizvodni tok — od pozicije u
poslu do G-koda — i cementira **Single Part** kao prvi stvarno upotrebljiv put „DXF → G-code u 2-3 klika".
**Načelo:** ne gradimo nesting; gradimo **pipeline**, a Single Part je njegov najjednostavniji slučaj. Nesting
je kasnije samo **drugi način da nastane Layout** — nikad preduvjet za rezanje jednog komada.

---

## 1. Jedinstveni pipeline + Layout apstrakcija

```
PART → GEOMETRY → TECHNOLOGY (snapshot) → LAYOUT → TOOLPATH(s) → SHEET PROGRAM → REPORT/PREVIEW → G-CODE
```

**Layout je jedina razlika između Single Part i Nesting:**

| | Single Part (SADA) | Nesting (KASNIJE) |
|---|---|---|
| parts | 1 | N |
| sheets | 1 | M |
| placements | 1 (u ishodištu/rotaciji) | N |
| toolpaths | 1 | N |

Single Part = degenerirani Layout `{1 part, 1 sheet, 1 placement}`. **Isti pipeline, isti gate-ovi, isti
dirty-lanac.** Nesting kasnije samo zamijeni „proizvođača Layouta" — ostatak toka je nepromijenjen.

Posljedica (zaključati): **Single Part NIJE „nesting s jednim komadom".** To je prvoklasni tok koji radi
potpuno sam za sebe; nesting je opcija, ne ceremonija.

**Zaoštrena formulacija (odluka):** *pipeline NE smije ovisiti o tome je li nastao Single Part ili Nesting.*
Layout se stvara kroz tvornicu:
```
SinglePartLayoutFactory   (1 sheet · 1 placement · 1 part)     ← sada
NestingLayoutFactory      (N sheets · N placements · M parts)  ← kasnije
```
Ostatak Inostvora (Toolpath, Sheet Program, Report, G-code) **ne zna** kako je Layout nastao. Time nesting
kasnije NE razvaljuje postojeći Single Part pipeline.

---

## 2. Single Part tok (korak po korak)

Ulaz: postojeći **Part** iz JOB-a (geometrija + materijal + debljina + stroj + količina).

1. **Geometrija** — import → čišćenje (ADR-030) → validacija. **Gate G1:** nema neriješenih Error-a
   (otvorena vanjska kontura, samopresjek) → inače nema putanje. Warnings dozvoljeni.
2. **Klasifikacija** — dio mora imati (Materijal, Debljina, Stroj). **Gate G3.** Bez toga nema profil-lookupa.
3. **Lim (NIJE obavezan za Single Part — odluka A).** Tri stanja:
   - **A) Ima SheetStock** → koristi stvarni lim, provjeri da dio stane (G4), prikaži dim + položaj.
   - **B) Nema SheetStock, samo želim G-code** → Inostvor napravi **virtualni radni okvir** = BBox + sigurnosna
     margina; G4 trivijalno prolazi. *Virtualni okvir NIJE „lažni lim" — ne sprema se kao SheetStock.*
   - **C) Eksplicitno odabran stvarni lim** → stvarna provjera uklapanja.

   SheetStock je **obavezan za Nesting**, ali **nije za Single Part** (u duhu killer-feature toka).
4. **Orijentacija/nul-točka (odluka B).** MVP: ručna rotacija 0/90/180/270° (slobodni kut kasnije) + ručna
   nul-točka/položaj. UI: rotacija je praktički jedan klik `↶ 90° · ↷ 90°`, i odmah se osvježe bbox, nul-točka,
   preview i provjera stane-li-na-lim. **Automatska rotacija pripada budućem Nesting modulu.**
5. **Tehnologija** — profil-lookup (ADR-031) po (stroj, materijal, debljina) → **[Primijeni]** → snapshot na Part.
   **Gate G2:** bez snapshota nema G-koda. („Nema profila" → ADR-031 §11, ne izmišlja se.)
6. **Toolpath** — postojeći generator: kerf offset · lead-in/out · pierce · redoslijed · rapids · overcut. **Gate G6:**
   samopresjek u rezu → auto-izostavljena kontura + nalaz.
7. **Pauze** — `PausePolicy` (ADR-027), opcionalno.
8. **Preview + Report** — vizualni pregled + Manufacturing Report (pierces, duljina reza, procij. vrijeme).
9. **G-code** — postprocesor + pauze → datoteka. **Gate G5:** ništa hard-stale u lancu. Auto-naziv (§6).

Koraci 3-4 imaju pametne defaulte (predloži lim, nul-točka u kut/centar, rotacija 0°) da tok ostane 2-3 klika.

---

## 3. Dirty-state za Single Part

Lanac: `GEOMETRY → LAYOUT/PLACEMENT → TOOLPATH → G-CODE`.

**Placement invariant (odluka D):** svaka promjena koja mijenja **transformaciju dijela u radnom koordinatnom
sustavu** (rotacija, nul-točka, položaj na limu) **prlja Toolpath i G-code** — jer mijenja izlazne koordinate.
Promjena **samo dimenzije referentnog lima** NE prlja ih, ako placement ostaje isti (samo G4 re-provjera + prikaz).

| Promijenjeno | Toolpath | G-code | Napomena |
|---|---|---|---|
| geometrija (DXF / exclusion) | ⚠ | ⚠ | tehnologija ostaje ✓ |
| rotacija dijela | ⚠ | ⚠ | placement invariant |
| nul-točka | ⚠ | ⚠ | placement invariant |
| položaj dijela na limu | ⚠ | ⚠ | placement invariant |
| tehnologija (novi snapshot / re-Apply) | ⚠ | ⚠ | |
| **samo dimenzija lima** (placement isti) | ✓ ostaje | ✓ ostaje | samo G4 re-provjera + prikaz |
| promjena margine | ovisno o placementu | ovisno | ako pomakne placement → ⚠ |
| samo naziv G-koda | ✓ | — | ne prlja ništa |

**Invarijanta (PRODUCT WORKFLOW §7):** nizvodni artefakt se NE koristi kao aktualan ako mu je uzvodni ⚠.
HARD dirty **blokira izvoz G-koda** (G5). Biblioteka ima noviju verziju profila → SOFT „ⓘ" (ne blokira, ne auto).
Badge: **✓ Aktualno / ⚠ Potrebno ponovno izračunavanje.**

---

## 4. Hard-gate (Single Part podskup) + „Ready for G-code"

| Gate | Uvjet |
|---|---|
| G1 čista geometrija | nema neriješenih Error-a (ili su svjesno isključeni iz reza) |
| G2 tehnologija | Part ima `TechnologySettings` snapshot |
| G3 klasifikacija | Part ima Materijal + Debljina + Stroj |
| G4 stane na lim | bbox + margine ≤ odabrani lim |
| G5 svježina | toolpath aktualan prema trenutnoj geometriji/tehnologiji |
| G6 rezni integritet | samopresjeci u rezu auto-izostavljeni **i EKSPLICITNO navedeni** (odluka E); ako dio ostane bez ijednog valjanog reza → nije spremno |

**Auto-excluded geometrija NIJE tiha (odluka E).** Svako automatsko izostavljanje konture (npr. samopresjek)
mora biti vidljivo u reportu/statusu i ulazi u „Ready for G-code" odluku:
```
⚠ 2 konture nisu uključene u rez — razlog: samopresjek   [ Prikaži ]
```
Ako zbog toga nema valjanog reza → **🔴 Nije spremno za G-code.** Nikad ne skrivamo da je dio konture izbačen.

**`Ready for G-code` je EKSPLICITNO agregirano stanje (odluka C):** svih šest gate-ova drži **I** svi nizvodni
artefakti su aktualni. Export je moguć **isključivo** u tom stanju. Nije samo preimenovanje „Spremno za rez" —
ima jasnu semantiku (i ponovno se koristi u nestingu). UI:
```
🟢 SPREMNO ZA G-CODE

—— ili ——

🔴 Nije spremno
   Geometrija    ✓
   Tehnologija   ✓
   Putanja       ⚠ potrebno ponovno izračunati
```
Korisnik NE mora sam zaključivati iz deset badge-ova može li pritisnuti Export.

---

## 5. UX — 2-3 klika (složenost pod haubom)

Korisnik NE prati mentalno faze (geometrija→tehnologija→…); to je interni dependency graph. Za jedan komad:

```
1. Odaberi poziciju
        ↓
2.  ✓ Geometrija OK
    ✓ S235JR · 2 mm · Parkside
    ✓ Profil pronađen — „Čelik 2 mm — standard" ✓ Tested
    ✓ Lim 1000 × 2000
        [ PRIMIJENI PROFIL ]
        ↓
3.      [ KREIRAJ PUTANJU ]
        ↓
4.  Preview + report:
    ✓ Putanja OK · 1 komad · 14 pierceova · 1:42 min · lim 1000×2000
        [ G-CODE ]
```

Dakle **2-3 glavna klika**. „Hauba" ([Uredi] tehnologije, ručni lim/rotacija) postoji, ali NIJE osnovni tok.

---

## 6. G-code naming

Auto-prijedlog, editabilan: **`JOB-POZICIJA-TEHNOLOGIJA-DATUM`** (npr. `Ograda2026-P01-Celik2mm-20260809.nc`).
Naziv NE mijenja dirty (autoritet naziva = operater; sadržaj = izvedeno).

---

## 7. Što se događa na promjenu (proizvodna sigurnost)

- promijeniš geometriju → toolpath i G-code postaju ⚠; tehnologija ostaje ✓ (ne biraš je ponovno)
- re-Apply profila → toolpath i G-code ⚠
- pokušaj izvoza G-koda dok je nešto ⚠ → **blokirano** (G5), uz jasno „ponovno izračunaj"
- biblioteka dobila noviju verziju profila → diskretni „ⓘ novija verzija", posao ostaje na svom snapshotu

**Invarijanta (ponoviti iz ADR-031):** G-code NIKAD ne nastaje iz živog profila.
```
TechnologyProfile ──Apply/Copy──▶ TechnologySettings (snapshot) ──▶ Toolpath ──▶ G-code
```
Nikad `TechnologyProfile → G-code`. Ovo je jedna od najvažnijih zaštita protiv „zašto mi se jučer generirani
posao danas drugačije reže?".

---

## 8. Mapiranje na postojeći kod (kad dođe implementacija — NE sada)

**Imamo:** PartProcessor (geometrija→toolpath, kerf/lead/cut-order), JobProcessor, Post + PausePolicy,
Manufacturing Report, fingerprint-cache (ADR-014), SheetStock model.
**Novo (ADR-032):** eksplicitna Single-Part orkestracija (stanje toka), odabir/predlaganje lima za jedan komad,
G4 fit-gate, **dirty-state badge lanac** (fingerprint po fazi), `Ready for G-code` stanje, G-code naming,
kompaktni 2-3-klik UI. Layout apstrakcija (single = 1/1/1) kao seam za budući nesting.

---

## 9. Redoslijed implementacije (nakon prihvaćanja ADR-032)

1. **Implementacija ADR-031** (Profile Library) — uz obavezni **„copy-semantics" test** (v1 Apply → Part v1;
   biblioteka→v2; Part i toolpath ostaju v1; eksplicitni Apply v2 → Part v2 + toolpath dirty). Granica: **ne
   dirati `TechnologySettings`**; profil sadrži samo parametre koje naš postojeći toolpath stvarno treba (bez
   „Lantek monstera").
2. **Single Part MVP** (ADR-032 tok) + **end-to-end test DXF → G-code**, ne samo pojedinačne klase.
3. Tek kad Single Part radi od početka do kraja → **Nesting MVP** (drugi proizvođač Layouta).
4. Kasnije: automatsko slaganje · ručni pomak · više limova · micro-jointi · common-line · remnant DXF ·
   heat management · optimizacija.

---

## 10. Zaključane odluke (ACCEPTED)

- **A — SheetStock nije obavezan za Single Part.** Ako nije zadan → virtualni radni okvir = BBox + sigurnosna
  margina (NIJE lažni lim, ne sprema se kao SheetStock). Stvarni SheetStock obavezan za Nesting.
- **B — Rotacija:** MVP ručna 0/90/180/270° + ručni položaj/nul-točka, jedan klik `↶90 · ↷90` uz trenutni
  refresh (bbox, nul-točka, preview, fit). Automatska rotacija = budući Nesting.
- **C — „Ready for G-code"** je eksplicitno agregirano stanje; Export samo kad svi hard-gate-ovi drže I svi
  nizvodni artefakti aktualni.
- **D — Placement invariant:** promjena transformacije dijela (rotacija/nul-točka/položaj) prlja Toolpath+G-code;
  promjena samo dimenzije referentnog lima ne prlja ih ako placement ostaje isti.
- **E — Auto-excluded geometrija nikad tiha:** svako izostavljanje vidljivo u reportu/statusu i ulazi u
  „Ready for G-code" odluku.
- **F — Poznato MVP ograničenje: toolpath se NE persistira u `.ino`.** Nakon `Save → Open` Part zadržava
  geometriju, klasifikaciju (Machine/Material/Thickness) i `TechnologySettings` snapshot (ADR-033), ali NE i
  izračunati toolpath. Ready se zato nakon učitavanja vraća u „Potrebno ponovno izračunati" — što je **tehnički
  konzistentno** s odlukom C: Ready znači da su nizvodni artefakti aktualni, a nakon učitavanja ih trenutno
  nemamo. Svjesno se **NE** radi auto-generiranje putanje pri otvaranju (pokrenulo bi 30–40 s računanja bez
  korisničke odluke — protivno ADR-016 „putanja na zahtjev"). Konačno rješenje (persistencija toolpatha +
  fingerprint validacija svježine) pripada **ADR-035 (Single Part Workspace + persistent toolpath)**.

Redoslijed od sada: §9 — **prvo ADR-031 kod + copy-semantics test** (bez diranja `TechnologySettings`/toolpatha/
workflowa izvan ADR-a), pa **Single Part MVP + end-to-end DXF→G-code test**, pa tek onda **Nesting MVP**.
