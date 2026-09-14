# INOSTVOR — smjer razvoja

**Zadnja izmjena:** 2026-09-14 (odluka: Ivan)

Ovaj dokument je **redoslijed rada**, ne popis nalaza. Nalazi žive u `docs/sessions/`, arhitektonske odluke u
`docs/adr/`. Ovdje stoji samo čime se bavimo i kojim redom.

---

## Načelo koje je nastalo iz iskustva

**Prije planiranja bilo kojeg starog nalaza — provjeri je li još živ.**

Nalazi 7.1 i 7.2 iz ručnog prolaza bili su u bilježnici označeni kao otvoreni, a inventar je pokazao da su
**već riješeni** (M1/M2/M4 i 6.1), što je runtime potvrdio. Nalaz 6.3 zatvoren je istog dana jer se **nije
reproducirao**. Evidencija zna zaostati za kodom, a ponekad i za razgovorom.

Iz toga slijedi: **ne čisti sitne stare nalaze samo zato što postoje u bilježnici.** Zatvara se ono što se
stvarno pojavi ili što čeka konkretno mjerenje.

---

## 1. Čeka pojavu ili mjerenje — ne planira se rad

| Nalaz | Što čeka |
|---|---|
| **10.9** | Stroj se dijelu ne može ukloniti, pa je gate za `Machine == null` nedostupan iz UI-a. Obrana u dubini; ne uvodimo „Bez stroja" opciju samo da bismo ga testirali. |
| **10.10** | Job i Single Part daju ±0.001 mm razlike kad transformacija postavljanja nije identiteta. Izmjereno, bez praktičnih posljedica (kerf 1.5 mm). Uzrok (dva različita niza transformacija) **nije provjeren u kodu**. |
| **11.1** | Promjena debljine na složenom dijelu dugo traje. **Nemjereno** — nema ni brojke koliko. |

## 2. Toolbar kao cjelina — na kraju

**10.4** (mjesto gumba za G-kod) i **10.7** (raspored trake) rješavaju se **zajedno i tek nakon nestinga**,
jer će nesting donijeti vlastite komande. Prije toga bi se traka slagala dvaput.

Jezik i ikona gumba su riješeni (10.1 + 10.4, 2026-09-13); ostalo je samo **mjesto**.

## 3. 9.1 — stil kuta: prvo proizvodna odluka, pa kod

Putanja na oštrom vanjskom kutu zaobljava, a to **nikad nije bilo odlučeno** — utječe na rez kao neodlučeni
default. Prije implementacije treba odgovoriti:

- što „vanjski kut" znači kao proizvodni koncept
- koje stilove nudimo
- što svaki stil znači za stvarni toolpath
- gdje postavka živi: **stroj** (dinamika, ubrzanje) ili tehnologija — korisnikova pretpostavka je stroj
- vrijedi li podjela unutarnje/vanjsko ili se veže na postojeći `ContourKind`

Mijenja G-kod → traži ADR i **bump `PipelineVersion`**. Trošak čekanja: što kasnije, to više spremljenih
projekata pri otvaranju traži ponovni izračun putanje.

## 4. Nesting — sljedeći pravi razvojni blok

**Arhitektonska granica (zaključana):**

> Nesting proizvodi **raspored i normalizirane operacije**. Postojeći CAM i postprocesorski lanac ostaju
> **autoritet za putanju i G-kod**. Ne gradi se drugi, paralelni CAM.

`SheetProgram` i `ISheetProgramComposer` (ADR-012) već su u pogonu u Single Partu nad jednim dijelom —
nesting ih hrani s više njih.

Iz ADR-011 je već odlučeno: `NestingLayout` je **persistiran, ne cache**; `Placement` je zaseban objekt s
`LockedByUser` (što operater fiksira, algoritam ne smije pomaknuti); **Nesting Profile** kao treća biblioteka
uz Technology i Machine; motor je **zamjenjiv**.

Ovdje ulazi i **jednostrojnost** kao invarijanta, a ne kao zaseban zadatak: *„Ne smiju se miješati na
nestingu partovi sa različitih strojeva. Lim ima jedan stroj."* (Ivan, uz zatvaranje 10.8.)

Predloženi inkrementi: lim kao stvarni objekt → **ručno** postavljanje prije automatskog → redoslijed reza na
razini lima → G-kod za lim → tek onda automatsko slaganje.

---

## Poslije nestinga

- **Izvori geometrije** (ADR-039): CAD · TEXT · TEMPLATE. Vidi §3.1 tog ADR-a za pravilo healinga.
- **ADR-046** — Technology resolution + Quality (Draft/Standard/Fine), snapshot ostaje svetinja.
- **ADR-038** — kalkulacija i trošak; smislena tek kad postoji iskoristivost lima.
- **ADR-042** — deklarativni i korisnički postprocesori (novi stroj datotekom, ne kodom).
- **ADR-041** — prikaz u mm/inčima.
- Parkirano: mikro-jointi, zajednički rez, ostatak lima, `ContourShape` za otvorene putanje.

## Higijena koja ne pripada nijednom bloku

- **RELEASE provjera globalnog safety-neta (3.2)** — izmjereno je samo u DEBUG; RELEASE grana je i dalje
  hipoteza. Treba biti činjenica prije nego aplikacija ode uz stroj.
- **Faza 3 (performanse)** — od početka „nakon stvarnog korištenja". Korištenje je stiglo i dalo 11.1.
- **Drugi ručni prolaz nakon nestinga** — prvi je dao 25+ nalaza i bio najkorisniji pojedinačni postupak u
  ovom razdoblju. Ponoviti nad nestingom, s ovom bilježnicom arhiviranom i novom otvorenom.
