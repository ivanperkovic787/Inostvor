# ADR-034 — Razdvajanje stroja (kontroler) i tehnologije (plazma-izvor)

**Status:** PRIHVAĆENO (ACCEPTED) — domenska korekcija; revidira odnos Machine↔Technology iz ADR-031 i ADR-033 (§7 + lookup ključ). Implementacija tek nakon potvrde, redoslijedom iz §9.
**Datum:** 2026-08-11
**Kontekst:** U stvarnom korištenju pokazalo se da je pretpostavka „tehnologija je vezana uz stroj" (ADR-031 `DefaultMachineProfileId`, ADR-033 lookup `Machine + Material + Thickness`) POGREŠNA. Stroj i tehnologija su dvije NEOVISNE osi.
**Načelo:** stroj određuje KAKO se izlaz pretvara u G-kod (kontroler/postprocesor); tehnologija određuje KAKO se reže (plazma-izvor + parametri za materijal/debljinu). Jedno ne uvjetuje drugo.

---

## 1. Otkrivena domenska činjenica

**Stroj = kontroler / G-code okruženje.** Npr. Mach3, UC300ETH… Iz stroja slijedi:
```
Machine → PostProcessor → oblik G-koda
```
Stroj je potreban pri **izvozu**, ali NE određuje koji se plazma-rezač koristi.

**Tehnologija = konkretni plazma-izvor + recept rezanja.** Npr. PARKSIDE HF, Hypertherm 45XP, Everlast 52i, Everlast 85 Jumbo. Za svaki izvor baza ima recepte po (materijal, debljina):
```
PARKSIDE HF · Čelik 2 mm → brzina, kerf, pierce, pierce height, cut height…
PARKSIDE HF · Čelik 3 mm → drugi parametri
Hypertherm 45XP · Čelik 2 mm → drugi parametri
Everlast 52i · Aluminij 2 mm → …
```
Isti plazma-izvor može visjeti na različitim kontrolerima; isti kontroler može imati različite izvore. **Osi su neovisne.**

---

## 2. Odluka

1. **Tehnološki lookup je `Material + Thickness`** — stroj IZLAZI iz ključa kompatibilnosti tehnologije.
2. Za dani (materijal, debljina) aplikacija nudi **sve raspoložive recepte** (plazma-izvore); operater bira svoj.
3. **Stroj ostaje na Partu** i potreban je za izvoz (postprocesor) + G3, ali **ne filtrira tehnologije**.
4. `TechnologyEntry.DefaultMachineProfileId` postaje **nekorišten za lookup** (eventualno kasnije „preporučeni izvor", nikad ključ).

---

## 3. Zaključane invarijante (ACCEPTED)

1. **Machine = kontroler / postprocesor.**
2. **Technology = plazma-izvor + recept rezanja.**
3. **Technology lookup = Material + Thickness.**
4. **Machine NIJE kriterij kompatibilnosti tehnologije.**
5. **Technology NIKAD ne mijenja `Material`/`Thickness`/`Machine` Parta** (klasifikacija je autoritet Parta — ADR-033).
6. **Promjena Machine NE invalidira Technology.**
7. **Promjena Machine invalidira G-kod/izvoz** (mijenja se PostProcessor).
8. **Toolpath je machine-agnostic** (kerf/lead/redoslijed iz tehnologije, ne iz kontrolera).
9. **Više strojeva u jednom JOB-u ostaje potpuno podržano** (ADR-033).

---

## 4. Revidirani dirty-chain (ispravlja ADR-033 §7)

Prethodna formulacija ADR-033 §7 („promjena Machine invalidira tehnologiju") je POGREŠNA. Ispravno:

| Promjena | Technology | Toolpath | G-code / Export |
|---|---|---|---|
| **Material** | ⚠ može postati nekompatibilna (ne odgovara receptu) | ⚠ | ⚠ |
| **Thickness** | ⚠ može postati nekompatibilna | ⚠ | ⚠ |
| **Machine** | ✓ ostaje važeća | ✓ ostaje važeći | ⚠ novi PostProcessor |
| **Quantity** | ✓ | ✓ | ✓ (nije MG ključ) |

Dakle:
```
Machine promjena
  → Technology ostaje važeća
  → Toolpath ostaje važeći
  → prethodni G-code više nije važeći → Export mora koristiti novi PostProcessor
```

**Kompatibilnost tehnologije (G2) provjerava se po `Material + Thickness`, NE po stroju.** (Ispravlja ranije uvedenu provjeru koja je uključivala `MachineIdAtApply`.)

---

## 5. Ključna invarijanta — „5 mm bug"

**Tehnologija nikad ne određuje klasifikaciju Parta; tehnologija mora odgovarati klasifikaciji Parta.**

Ako je Part `Čelik / 5 mm`, a baza ima samo `PARKSIDE HF · Čelik 2 mm` i `Everlast 52i · Aluminij 2 mm` → **nijedan profil se ne nudi**. Zabranjeno:
```
5 mm → odaberi PARKSIDE 2 mm → Part postane 2 mm   ❌
```
Umjesto toga (dok nemamo „Dodaj tehnologiju" UX):
```
Čelik · 5 mm
TEHNOLOGIJA: Nema dostupnog profila za Čelik / 5 mm
```
I Part **ostaje 5 mm**.

---

## 6. Proizvodni tok Single Part (redoslijed)

1. **Stroj** — „na kojem stroju režem?" → definira G-kod/postprocesor.
2. **Materijal + debljina** — „što režem?" (klasifikacija Parta).
3. **Tehnologija** — „za ovaj materijal/debljinu imam ove recepte" → operater bira plazma-izvor.
4. **Toolpath** — „Kreiraj putanju".
5. **Ready** — kad svi gate-ovi drže → 🟢 Spremno za G-kod.
6. **Export** — Machine (postprocesor) pretvara gotov rezultat u G-kod.

---

## 7. Uloga `Part.Machine` (ostaje, mijenja se odnos)

`Part.Machine` (ADR-033) ostaje potpuno ispravan — mijenja mu se samo odnos prema tehnologiji:
```
PART
├── Machine → PostProcessor → G-code        (izvoz)
├── Material ─┐
├── Thickness ┴─► TechnologyLookup → dostupni recepti (plazma-izvori)
├── Quantity
└── TechnologySnapshot → cutting params (kerf, speed, pierce, height…)
```
Lookup: `Material + Thickness`. Ne: `Machine + Material + Thickness`.

---

## 8. Granice — što se NE mijenja

- `Part.Machine` kao autoritet stroja (ADR-033) — ostaje; Single Part čita iz Parta (korak 5).
- Postprocesor, PausePolicy, generator putanje, `TechnologySettings` model — netaknuti.
- Copy-semantics primjene (ADR-031): Apply kopira samo parametre + provenance, ne klasifikaciju.
- Migracija/round-trip Part.Machine (ADR-033 §9/§14).

---

## 9. Implementacijske posljedice (nakon potvrde — NE sada)

1. `TechnologyProfileLookup.Find` i `PartItemViewModel.AvailableTechnologies` + Single Part prijedlog → filtrirati **samo po (Material, Thickness)**; ukloniti `machineId` iz kriterija.
2. `TechnologyCompatibility.IsCompatible` → usporediti **Material + Thickness** (ukloniti `MachineIdAtApply` iz provjere); provenance smije zadržati polje, ali se ne koristi za kompatibilnost.
3. Dirty/G2: promjena stroja **ne** obara G2/toolpath; obara samo G-code/izvoz. (Sheet-program/G-code fingerprint već uključuje machine — to ostaje.)
4. Ažurirati testove (A/B/C/D + evaluator + lookup) da odražavaju „bez stroja u ključu".
5. Ažurirati tekst ADR-033 §7/G2 referencom na ovaj ADR (ADR-034 nadjačava tu formulaciju).

---

## 10. Forward (zaseban budući ADR — NE ovdje)

Trenutni Single Part panel ostaje **funkcionalni MVP**; ne dotjerivati ga u „finalni proizvod". Nakon dovršetka ADR-033 slijedi zaseban **ADR-035 — „Single Part Workspace + persistent toolpath"**: odabirom Single Parta operater ulazi u vlastiti **Layout/Canvas kontekst** (canvas prikazuje stvarnu transformaciju dijela i stvarni toolpath kad postoji) — pravi 2–3 klik proizvodni ekran, a ne Properties-panel s nekoliko akcija. Tamo se zaključava i **persistencija toolpatha** (moves/pierces/leadovi/ordering + fingerprint) te ponašanje nakon `Save/Load` (vidi ADR-032 §10-F i ADR-035 Proposed).
