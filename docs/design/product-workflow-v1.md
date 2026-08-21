# INOSTVOR — PRODUCT WORKFLOW v1.0

**Status:** PRIHVAĆENO — ZAMRZNUTO (krovna proizvodna odluka; iz nje se izvode ADR-031 i ADR-032)
**Datum:** 2026-08-09
**Svrha:** Definirati kako Inostvor **razmišlja o poslu** (ne samo „što dodati"): tok, autoritet za svaki
podatak, i granica između proizvodne logike i tehničkih klasa.

---

## 0. Proizvodna teza i preokvir

> **CAM za čovjeka koji zna rezati plazmom, ali ne želi svaki put biti CAM inženjer.**

Ne još jedan SheetCAM. Lantek = referenca *što* treba (expert-system baza, proizvodni nalog), SheetCAM =
referenca *jednostavnosti*. Inostvor je treća stvar.

**Preokvir (ključno):** Inostvor NIJE „DXF → CAM → G-code". Inostvor je:

```
JOB → odluka što se proizvodi → proizvodna grupa → tehnologija → raspored → putanja → G-code
```

DXF je samo **jedan** izvor geometrije. Parametarski oblik ide **istim tokom** (Template → PART → isti
workflow), bez posebnog CAM puta. Time geometrija ima jedinstven put bez obzira na izvor.

---

## 1. JOB je proizvodni nalog (temeljna arhitektonska odluka)

Jedna narudžba = jedan `.ino`. Unutar posla može biti 1 ili 50 pozicija, miješani materijali/debljine/strojevi/
količine — sve ostaje u jednom poslu.

**JOB:** naziv/broj, datum, (opc.) kupac; lista **Part**; **dostupni limovi (SheetStock)**; stroj(evi);
**status procesa** (izveden); reference na generirane G-kodove (+ proveniencija).

**PART (pozicija):** geometrija (DXF/parametarski) + status geometrije; naziv; **količina**; **materijal**,
**debljina**, **stroj/postprocesor**; bbox, nul-točka, isključene konture; **TechnologySettings (snapshot)** +
proveniencija; status putanje.

---

## 2. Manufacturing Group (izvedena radna grupa) — eksplicitno

**`ManufacturingGroup` = izvedena radna projekcija Part-ova s istim `(Machine, Material, Thickness)`.**
NIJE trajni entitet s vlastitim autoritetom nad dijelovima — računa se iz Part-ova. Ali JEST radna jedinica
za **profile lookup** i **nesting** (nesting radi nad GRUPOM, nikad nad cijelim JOB-om).

```
JOB 2026-0815
├─ PART 01 Poklopac  S235JR 2 mm ×10
├─ PART 02 Nosač     S235JR 2 mm ×4
├─ PART 03 Poklopac  S235JR 3 mm ×6
└─ PART 04 Konzola   INOX   2 mm ×8
        │  (Inostvor sam izvede)
        ▼
GROUP A  S235JR / 2 mm / Parkside → Part01×10, Part02×4   (14 kom)
GROUP B  S235JR / 3 mm / Parkside → Part03×6              (6 kom)
GROUP C  INOX   / 2 mm / Parkside → Part04×8              (8 kom)
```

Razlog: ne želiš da nesting pokušava složiti `S235JR 2mm + INOX 2mm + S235JR 3mm` na isti lim. Granica je čista:

```
JOB → PART[] → derived MANUFACTURING GROUPS → PROFILE LOOKUP → NESTING → TOOLPATH → G-CODE
```

---

## 3. Proizvodne faze (tok koji operater vidi)

```
1. POZICIJE     DXF / parametarski → import → čišćenje → validacija → SPREMNO
       ↓
2. PRIPREMA     ┌─ TEHNOLOGIJA (profil → Primijeni → snapshot)
                └─ NESTING     (A: jedan komad  |  B: slaganje na lim)
       ↓
3. PUTANJA      auto: offset · lead-in/out · pierce · redoslijed · rapids · (pauze)
       ↓
4. KONTROLA     preview + report + upozorenja
       ↓
5. G-CODE       gotov (auto-naziv, editabilan)
```

TEHNOLOGIJA i NESTING su u istoj fazi (PRIPREMA) jer **nisu tvrda ovisnost**; kod Single Part nesting
praktički ne postoji, pa operater NE prolazi kroz „Nesting → imam samo jedan komad → dalje".

---

## 4. A / B tok

**A — BRZO REZANJE (killer feature, cilj 2-3 klika):**
```
DXF/Template → Validacija → Profil (auto-prijedlog) → jedan komad → rotacija/pozicija na limu
           → Toolpath → Preview → G-code
```

**B — PROIZVODNI JOB:**
```
JOB → više PART-ova → grupiranje → odabir grupe → lim → nesting → toolpath → kontrola → G-code
```

Napredno (parkirano, tek u B, kasniji inkrementi): micro-jointi · common-line · heat management · remnant DXF
· optimizacija nestinga · detekcija premalih rupa · toplinsko batchanje probijanja.

---

## 5. Autoritet za svaki podatak (izvor istine)

**Pravilo:** za svaki podatak točno jedan autoritet; sve ostalo izvedeno.

| Podatak | Autoritet | Izvedeno / snapshot |
|---|---|---|
| Ulazna geometrija (DXF/parametri) | **Ulaz** (nepromjenjiv) | očišćene konture |
| Status geometrije | **Validacijski pipeline** | badge |
| Količina, materijal, debljina, stroj, naziv, nul-točka, isključenja | **Part** | — |
| Članstvo u Manufacturing Group | **izvedeno** iz Part | projekcija, bez vlastitog autoriteta |
| **TechnologyProfile** (recept) | **Biblioteka** (živa) | prijedlog za grupu |
| **TechnologySettings** (primijenjeno) | **Part snapshot** (kopija pri Apply) | nikad živa referenca |
| Dostupni limovi | **Job** | — |
| NestingLayout | **Nesting rezultat** (izvedeno) | ručni pomak → autoritet za taj placement |
| Toolpath / Sheet program / G-code (sadržaj) | **izvedeno** | — |
| G-code (naziv datoteke) | **operater** | ne mijenja dirty |
| Status procesa (JOB) | **izvedeno** iz svježine + gate-ova | — |

---

## 6. Profile ≠ Settings (najvažnija odluka dokumenta)

```
TechnologyProfile (recept u biblioteci)  ──Apply/Copy──▶  TechnologySettings (snapshot na Partu)  ──▶  Toolpath
```

- **NIKAD** `Part → live reference → Profile`. Part nosi KOPIJU + provenienciju `{ProfileId, Version, Status, AppliedAt}`.
- Promijeniš li sutra profil (Parkside/S235JR/2mm: feed 1800→1700), **stari JOB ostaje točno kakav je bio.**
  To je proizvodna sigurnost / ponovljivost.
- Usklađeno s kodom: `TechnologySettings` (primijenjeno) OSTAJE netaknut; `TechnologyEntry` (ravna biblioteka)
  evoluira u `TechnologyProfile`. Ne stvaramo novi „settings kaos".

---

## 7. Dirty state (svježina)

**Invarijanta (zaoštreno):** *nijedan nizvodni artefakt ne smije se koristiti kao aktualan ako mu je UZVODNI
artefakt dirty.* Lanac:

```
GEOMETRY → NESTING → TECHNOLOGY → TOOLPATH → G-CODE
```

Propagacija po okidaču (bitna nijansa — tehnologija se NE mora ponovno birati samo zbog promjene geometrije):

| Promijenjeno | GEOMETRY | NESTING | TECHNOLOGY | TOOLPATH | G-CODE |
|---|---|---|---|---|---|
| geometrija (DXF/exclusion/nul-točka) | dirty | dirty | **aktualna** | dirty | dirty |
| nesting (layout/lim) | — | dirty | — | dirty | dirty |
| tehnologija (novi snapshot) | — | — | dirty→nova | dirty | dirty |
| samo naziv G-koda | — | — | — | — | — |

Status po artefaktu (i agregirano na JOB): **✓ Aktualno** / **⚠ Potrebno ponovno izračunavanje.**
HARD dirty **blokira izvoz G-koda** (G5); SOFT (biblioteka ima noviju verziju profila od snapshota) samo
informira „ⓘ novija verzija", nikad auto-mijenja. Mehanizam = fingerprint po fazi (nadogradnja ADR-014).

Hard-gate točke (detaljno u `job-lifecycle-architecture.md`): **G1** čista geometrija → nema nestinga bez nje;
**G2** dodijeljena tehnologija; **G3** klasifikacija (materijal+debljina+stroj); **G4** nesting stane na lim;
**G5** svježina; **G6** rezni integritet. Kumulativni prema G-kodu.

---

## 8. Taksonomija ADR-a

- **Technical ADR** — kako nešto radi iznutra (026 healing, 028 LeadEvaluator index, 029 gap-report, 030 normalizacija).
- **Product ADR** — što Inostvor JEST (JOB model, Single Part vs Nesting, Technology Profile, dirty states, naming).

**ADR-031 i ADR-032 su Product ADR-i.**

---

## 9. Roadmap

1. ADR-030 Normalizacija ulaza — *gotovo*.
2. **PRODUCT WORKFLOW v1.0 — *ovaj dokument, zamrznut*.**
3. ADR-031 Technology Profile Library (recept vs snapshot; key; status; lookup; „nema profila").
4. ADR-032 Job Processing: Single Part vs Nesting; dirty-state lanac; hard-gate; G-code naming.
5. Nesting MVP (UX + single-part + jednostavan raspored).
6. Napredno: micro-jointi · common cut · remnant · heat management · auto-optimizacija.
