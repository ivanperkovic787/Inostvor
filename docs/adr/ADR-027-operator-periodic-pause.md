# ADR-027 — Periodična pauza operatera (air / consumable pauza na sigurnoj točki)

**Status:** PRIHVAĆENO (odluka vlasnika, 2026-08-08)
**Datum:** 2026-08-08

**Zaključene odluke:** `PausePolicy` na **Job/Project** razini (ne per-part, ne na stroju); pauza =
**`M0`** (Operator pause, nastavak Cycle Start; `M1` optional stop je kasnija opcija); interval broji
**UKUPNO VRIJEME RADA stroja = rapid + pierce + cut** (zrak se troši non-stop — kompresor/hlađenje/
pilot — i tijekom rapida, pa se rapid UKLJUČUJE; ispravak prve verzije koja je brojala samo rezanje);
pauza **samo na granici sekvenci**; **sekvenca dulja od intervala se NIKAD ne prekida** — pauza ide na
PRVU sigurnu točku NAKON prekoračenja intervala (pravilo 5 niže).
**Kontekst (stvarni):** Ivan reže Parkside touch-HF plazmom + ProAir XS 3/100 kompresorom (100 l).
Na 4 bara / 2 mm limu zrak se brzo troši. Treba mogućnost da G-kod nakon npr. 5 min **rezanja**
napravi kontroliranu pauzu (provjera zraka / potrošnog dijela), dok operater ne pritisne Cycle
Start za nastavak. Validirano na stvarnom stroju — nije teorijska funkcija.

## Odluka

Operater u postavkama uključi „Automatska pauza svakih X min rezanja". Inostvor pri generiranju
G-koda ubaci pauzu **isključivo na SIGURNOJ TOČKI** (granica između reznih sekvenci — baklja
ugašena, glava na sigurnoj visini), NIKAD usred konture.

### Ključna pravila (zaključati u kodu)

1. **Sigurna točka = granica sekvenci.** `ToolpathProgram` je niz `CutSequence` (svaka = jedan
   pierce/kontura); između `Sequences[i]` i sljedećeg pierca baklja je ugašena → to je jedino
   dopušteno mjesto pauze. Nikad unutar `CutMove` niza jedne sekvence.
2. **Broji se UKUPNO VRIJEME RADA stroja (rapid + pierce + cut).** Akumulira se trajanje brzog hoda
   (`RapidMove.Length / RapidRate`) + pierce dwell + `CutMove.Duration`. Zrak se troši non-stop
   (kompresor, hlađenje, pilot), a baklja/potrošni dio se termalno cikliraju i tijekom rapida — zato
   se rapid UKLJUČUJE. Pauza NE računa vrijeme same pauze (M0; nepoznato, operater-kontrolirano). UI:
   „automatska pauza svakih X min **rada**".
3. **Kad akumulirano vrijeme ≥ interval → pauza NAKON tekuće sekvence**, pa se akumulator resetira.
4. **Geometrija, toolpath IR i nesting se NE mijenjaju.** Pauza je svojstvo proizvodnog PROGRAMA,
   ne geometrije.
5. **Sekvenca dulja od intervala se NIKAD ne prekida.** Ako jedna sekvenca sama traje dulje od
   intervala (npr. interval 5 min, sekvenca #17 = 6 min 40 s), pauza se NE ubacuje usred nje —
   emitira se na PRVOJ sigurnoj točki NAKON što je interval prekoračen (tj. nakon završetka te
   sekvence). Sigurnosna invarijanta: nikad `M0` s upaljenom bakljom / usred reza. Prirodno slijedi
   iz pravila 1 i 3 (akumulator se provjerava tek NAKON završene sekvence), ali je zapisano namjerno.

### Arhitektura

```
Part → Technology → Toolpath (neutralni IR)
                        │
                        ▼
                PausePlanner (machine-agnostic)
                  PausePolicy + per-sequence CUT vrijeme
                        │  → indeksi sekvenci NAKON kojih slijedi pauza
                        ▼
                PostProcessor (machine-specific)
                  emitira pauzu na tim sigurnim točkama (Mach3/EC300: M0 + komentar)
                        │
                        ▼
                     G-code
```

- **`PausePlanner`** (dijeljeno, deterministički): iz `ToolpathProgram` + `PausePolicy` vrati skup
  indeksa sekvenci nakon kojih ide pauza. Svaki postprocesor koristi ISTI plan → dosljedno.
- **Postprocesor** odlučuje KOJI G-kod je pauza (dijalekt-specifično). Za Ivanov UC300ETH/UCCNC +
  Mach3: `M0` (program stop; nastavak = Cycle Start) + komentar „PAUSE — AIR / CONSUMABLE CHECK".
- Toolpath IR (`ToolpathProgram`) ostaje čist — pauza se NE upisuje u njega.

### Model

```
PausePolicy (value object)
  ├── Enabled : bool           (default false)
  ├── IntervalMinutes : double (npr. 5.0)
  └── PauseAtSafePoint : bool  (v1: uvijek true — jedina sigurna opcija)
```

Za početak SAMO ta tri polja. Kasnije (izvan ovog ADR-a): pauza samo između dijelova, nakon svakog
lima, nakon N pierceova, ručna pauza.

## Odluke za vlasnika (prije koda)

**A. Gdje živi `PausePolicy`?** Prijedlog: **Job/Project razina** (odnosi se na cijelu proizvodnu
sesiju / cijeli program, a zrak/potrošni dio su fizička sesija — ne per-part). Alternativa: na
`MachineProfile` (svojstvo stroja). NE bih na per-part Technology.

**B. G-kod pauze za tvoj kontroler.** Prijedlog: **`M0`** (bezuvjetni program stop; nastavak Cycle
Start) u Mach3/UCCNC dijalektu. Alternativa `M1` (optional stop — okida se samo ako je optional-stop
sklopka uključena). Za obveznu provjeru zraka `M0` je sigurniji. Potvrdi za EC300/UCCNC.

**C. Što ulazi u interval? — ISPRAVLJENO (odluka vlasnika).** **Ukupno vrijeme rada: rapid + pierce +
cut.** Prva verzija je brojala samo rezanje; vlasnik je ispravio: zrak se troši non-stop (i tijekom
rapida), a potrošni dio se hladi tijekom rapida — pa se broji CIJELO vrijeme rada stroja.

## Test-first (prije implementacije)

1. `Pauza_SamoNaGraniciSekvenci_NikadUsredKonture` — pauza se ubacuje isključivo između sekvenci.
2. `Pauza_RapidUlaziUInterval` — jedinice s velikim rapidom: rapid POMIČE akumulator (ukupno vrijeme
   rada), pa pauza dolazi ranije nego da se broji samo rezanje.
3. `Pauza_PragPredjen_PauzaNakonTeSekvence_AkumulatorReset` — niz sekvenci; pauza točno nakon one
   koja prijeđe interval, pa se brojanje kreće ispočetka.
4. `Pauza_Iskljucena_NemaPauze` — `Enabled=false` → program bez ijedne pauze (identičan kao prije).
5. `Post_EmitiraPauzuNaPlaniranimTockama` — post ubaci `M0` + komentar točno na indeksima iz
   `PausePlanner`, i nigdje drugdje; determinističan izlaz.
6. `Pauza_KracaOdIntervala_NemaPauze` — cijeli program kraći od intervala → bez pauze.
7. `Pauza_SekvencaDuljaOdIntervala_NePrekidaSe_PauzaNakonNje` — jedna sekvenca (npr. 6 min 40 s) uz
   interval 5 min: pauza NIJE usred sekvence; emitira se tek NA GRANICI nakon te sekvence.

## Opseg (nakon odobrenja)

- `PausePolicy` value object + persistencija (Job/Project) — PublicAPI.
- `PausePlanner` (machine-agnostic planer sigurnih točaka) + testovi.
- Postprocesor: emisija pauze (Mach3/EC300 dijalekt) na planiranim točkama.
- UI: checkbox „Automatska pauza" + interval (min) u Job/Project postavkama.
- NE dirati geometriju, toolpath generator ni nesting.
