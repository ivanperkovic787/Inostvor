# A–E klasifikacija razlika — pet SheetCAM postova, isti ulaz

Ručna analiza nad **stvarno generiranim** `.tap` datotekama iz `SheetCamReproTests`.
Ulaz: 2 sekvence (linijska kontura + polukrug), rez 141,4 mm, SafeZ 10, PierceHeight 3,8,
CutHeight 1,5, PierceTime 0,6 s, Feed 3000.

Oznake: **A** dijalekt · **B** post-sekvenca · **C** proces/toolpath · **D** machine capability ·
**E** SheetCAM kompenzacija za nešto što INOSTVOR nema.

---

## Glavni nalaz

**Nijedna razlika nije razlika u jeziku kontrolera.**

Svih pet emitira isti skup naredbi za isti posao: `G21 G90`, `G00`, `G01`, `G02/G03` s
inkrementalnim `I/J`, `G04 P`, `M03`, `M05`, `M30`. Ista značenja, isti formati brojeva
(`0.0000` koordinate, `0.###` dwell, `0.0###` posmak), ista modalna logika.

Jedina stavka koja se uopće može nazvati dijalektnom je **izostanak `G91.1`** u scriber postu —
a to je izostavljena *deklaracija*, ne drugačije ponašanje: taj post i dalje računa `I/J`
inkrementalno. U INOSTVOR-u je to već izraženo kao podatak (`GCodeDialect.ArcCenterModeCode`).

---

## Razlike, redom

| # | razlika | gdje | klasa | obrazloženje |
|---|---|---|---|---|
| 1 | `G91.1` i `S500` izostaju; `F1` prije `G53 G90 G40` | samo scriber | **A** | jedina dijalektna stavka, i to samo deklaracija. Već izrazivo kao `ArcCenterModeCode`. |
| 2 | `M06 T1 F3000 (Plasma)` | ima: Mach3, UCCNC, THC · nema: no-Z, scriber | **D** | postojanje izmjene alata je svojstvo stroja. no-Z ima prazan `OnToolChange`, scriber ga zamjenjuje prebacivanjem osi. |
| 3 | nijedna `Z` riječ u cijelom programu | samo no-Z | **D** | stroj nema Z os. U SheetCAM-u za to postoji zaseban post; u INOSTVOR-u bi to bilo svojstvo profila. |
| 4 | blokiran rapid na visinu proboda | UCCNC vs Mach3 | **B** | **nula razlika u naredbama** — mijenja se samo jedan prazan redak po sekvenci. Guard postoji da se izbjegne prazan `G00` nakon modalnog potiskivanja. |
| 5 | `G31 Z-50 F1000` → `G92 Z3` → `G28.1 Z0` umjesto `M31` | samo THC | **B + E** | **B** jer je ista procesna odluka („referenciraj prije proboda") u drugoj reprezentaciji. **E** jer je naš `PostStepKind.Probe` jedan redak iz jednog niza i ovo ne može izraziti. |
| 6 | nakon `G92` gubi se modalno stanje → prvi rezni redak ponovno nosi `X` i `F` | samo THC | **B** | posljedica #5. Post mora znati da `G92` poništava modalnost — ponašanje, ne jezik. |
| 7 | `G02 Y20.0000 …` bez `X` | samo scriber | **B** | scriber emitira `X/Y` na luku **modalno** (ostali `NonModal`), pa se nepromijenjeni `X` izostavlja. Legalno, ali oslonjeno na modalno stanje — ista naredba, drugi zapis. |
| 8 | `Z3.8000` dvaput uzastopno | samo scriber | **B** | ne blokira rapid (kao UCCNC) **i** piše `Z` nemodalno u `OnPenDown`. |
| 9 | `G00 Z10.0000` prije `M05 M30` | samo scriber | **B** | odmicanje na sigurnu visinu na kraju programa. |
| 10 | `M31` svakih 250 mm | UCCNC, scriber | **C + E** | **C** jer je odluka određena prijeđenim putem toolpatha — isti oblik kao `PausePlanner` (ADR-027). **E** jer `PostSequenceStep` nema ni uvjet ni akumulator. U ovoj reprodukciji nije emitirano; mjereno je da bi se pojavilo. |
| 11 | `toolClass`, offseti alata, prebacivanje osi `Z→A`, `M08/M09` | samo scriber | **E** | u INOSTVOR toolpathu ne postoji pojam drugog alata. Marker grana nije reproducirana. |
| 12 | `firstPierceTime` (dodatna odgoda prvog proboda) | ima Mach3, nema UCCNC | **D** | svojstvo stroja/tehnologije. Na ovom ulazu je 0, pa se u izlazu ne vidi. |

**Zbroj:** A = 1 (i to samo deklaracija) · B = 6 · C = 1 · D = 3 · E = 3.

---

## Što to znači za `PostProcessorId`

Pretpostavka „jedan post = jedan G-code dijalekt" **nema uporišta u ovom uzorku**. Pet postova s pet
imena dijeli jedan jezik. Ono što ih razlikuje je:

- **oprema stroja** (Z os, izmjena alata, drugi aktuator) → pripada `MachineProfile`;
- **procesna odluka** (referenciraj svakih 250 mm) → pripada jezgri;
- **reprezentacija te odluke** (`M31` naspram `G31/G92/G28.1`) → pripada postu;
- **modalne sitnice** (blokiraj prazan rapid, emitiraj `X` na luku ili ne) → pripadaju postu.

SheetCAM ih sve gura u post jer nema pojam profila stroja. INOSTVOR taj pojam **ima**, pa nema
istu potrebu za mnoštvom postova.

---

## Dvije rupe u našem modelu, izmjerene a ne pretpostavljene

1. **Inline touch-off nije izraziv.** `PostStepKind.Probe` emitira jedan redak iz
   `MachineProfile.ProbeMacro`. Tri retka s vlastitim brojčanim parametrima (dubina i posmak
   sondiranja, hod sklopke) mogu se samo prokrijumčariti kao niz s `\n` — čime G-kod struktura
   završava u tekstualnom polju profila, numeriranje redaka pukne, a parametri nemaju gdje živjeti
   kao brojevi.
2. **Kadenca po prijeđenom putu nije izraziva.** `PostSequenceStep` ima `Kind`, `Parameters` i
   `Effects` — nema uvjet ni akumulator. Odluka pripada jezgri (ADR-046 §5.3 ostaje otvoren).

---

## Granice ovog eksperimenta

- **SheetCAM-ov redoslijed poziva je pretpostavljen**, ne pročitan. Izlazi su usporedivi
  međusobno; sa stvarnim SheetCAM izlazom **nisu**.
- Reprodukcije su moje čitanje Lue. Nisu ovjerene ni SheetCAM-om ni stvarnim kontrolerom.
- Ulaz je jedan mali program s jednim lukom; `G03`, višestruki alati, veliki putevi i preheat nisu
  pobuđeni.
- Uspoređeno je pet od 428 postova.
- Naš proizvodni `Mach3PostPlugin` **nije** u ovoj usporedbi; on ima vlastito zaglavlje i vlastitu
  sekvencu i mjerio bi naše odluke, ne SheetCAM-ove.
