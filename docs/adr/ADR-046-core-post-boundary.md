# ADR-046 — Granica jezgra ↔ postprocesor (izvedena iz mjerenja)

**Status:** ACCEPTED 2026-09-26. Ugovor izveden iz inventara stvarnih postprocesora, ne iz dizajnerske
hipoteze. Nadopunjuje ADR-042 (arhitektura postprocesora), ADR-040/045 (path rules), ADR-027 (operaterska
pauza), ADR-012 (operacije na limu). Ne mijenja nijednu njihovu zaključanu odluku.
**Datum:** 2026-09-26
**Kontekst:** ADR-042 je postavio `PostSequence` kao četvrti pojam i u lancu 042-1a…1f ga doveo u
produkciju, ali granica „što odlučuje jezgra, a što postprocesor" dotad je bila izvedena iz razmatranja, a
ne iz podataka. Nabavljen je korpus od **428 SheetCAM postprocesora** (`.scpost`, Lua), od čega **228 za
plazmu**, pa je granica ispitana mjerenjem.

---

## 1. Metoda i njezine granice

Postupak je bio dvostupanjski i to je bitno za težinu zaključaka:

1. **Strojna klasifikacija** svih 428 postova po trinaest osi (`inventar_postprocesora.csv`,
   `inventar_plazma.csv`). Rezultat je inventar za određivanje opsega — **ne normativna činjenica**.
2. **Ručno čitanje Lua koda** reprezentativnih postova po svakoj semantičkoj grani. Tek to je dokaz.

Drugi korak je bio nužan: heuristika je **dvaput pogriješila**, i obje su greške ispravljene tek čitanjem
koda (§5.1). Nijedna tvrdnja u ovom ADR-u ne počiva isključivo na brojanju pojavnica.

---

## 2. ODLUKA

> **Kad je odluka određena semantikom procesa ili toolpatha, jezgra je vlasnik te odluke; postprocesor je
> vlasnik njezine konkretne G-code reprezentacije.**

Formulacija je namjerno uska. NE tvrdi se da „sve procesne odluke pripadaju jezgri" — tvrdi se samo ono
što je izmjereno na šest ispitanih značajki. Značajka koja nije ispitana nije ovime riješena (§6).

Praktično:

```
Geometrija → Toolpath → (odluka jezgre) → semantički korak → Post → G-kod
                                                              └─ bira kodiranje
```

---

## 3. Mjerni nalazi po granama

### 3.1 Dwell (pauza)

Zatečeni model `G04 P{sekunde}` sadržavao je **tri nezavisne pretpostavke** i nijedna nije univerzalna:

| post | zapis | što ruši |
|---|---|---|
| Flashcut | `G04 X{t}` | riječ nije `P` |
| Adtech HC6500 | `G04 L{t}` | riječ nije `P` |
| Esab vision | `G04 F{t × 10}` | jedinica je **desetinka** |
| Saf Plasmatome | `G4 F{t × 1000}` | milisekunde; uz to `G4` umjesto `G04` |
| Zinser | `G04 {t}S` | oznaka dolazi **iza** broja |
| Quickstep | `G04 sec={t}` | oznaka je **tekst**, ne slovo |
| EaziCNC | `G04 S{t}`, modalno | `G04` je modalan |

Raspodjela (228 plazma postova): `G04 P` 132, `G04 F` 14, `G4 P` 14, `G04 X` 9, `G04 L` 2, ostalo
nejasno; sekunde 166, milisekunde 13.

**Jezgra:** koliko pauza traje (fizičko vrijeme).
**Post:** kod, oznaka, položaj oznake, faktor skale, modalnost.

Napomena koja nije razriješena: `Saf Plasmatome` koristi `F` za predgrijavanje i probod, ali `P` za
završnu pauzu. Bez priručnika za taj kontroler ne može se reći je li to njegova osobitost ili greška u
postu, pa se ne pretpostavlja da je „jedan dwell po dijalektu" nužno dovoljan.

### 3.2 Touch-off i njegova kadenca

Sedam različitih izvedbi iste fizičke radnje — ponovnog postavljanja Z nule:

```
G31 → G92                 (A Eagle, PremierPlasma, Wright)
G38.2 → G38.4 → G92 …     (FireControl: dvostruko sondiranje + kompenzacija zračnosti, šest redaka)
G28.1 → G92 → G0 → G92    (MP1000-THC, Dyna6KTHC, Sentrol2, ez-scribe5)
G79 → G92                 (Beamicon)
G29 → G92                 (EaziCNC, kao string u konfiguraciji)
M31                       (UCCNC — makro, sve ostalo u kontroleru)
M3000 → Z{switchoffset}   (TeknoThc)
```

Iz toga slijedi da touch-off **nije naredba nego podsekvenca**; `MachineProfile.ProbeMacro` može opisati
samo jedan od sedam slučajeva. `G92` je jedini zajednički element, ali u različitim kontekstima i s
različitim brojem uzastopnih nuliranja, pa se ne apstrahira.

**Kadenca.** Od **62** posta koji akumuliraju prijeđenu duljinu, **svi** je koriste isključivo za
re-referenciranje Z — nijedan ni za što drugo. Akumulacija ide po svakom potezu, uključujući lukove:

```lua
dist = dist + radius * math.abs(arcAngle)   -- UCCNC, MASSO, EaziCNC
```

To je `r × |Δφ|`, veličina koju **`CutMove.Length` već nosi prije emisije**. Dakle kadenca je u jezgri
izračunljiva bez da post ikad vidi gibanje.

Vlasništvo se pritom **ne izvodi iz SheetCAM-a** (ondje je sve u postu) nego iz **vlastitog presedana**:
ADR-027 je periodičnu operatersku pauzu postavio kao odluku jezgre (`PausePlanner`), a post emitira samo
blok na zadanim indeksima. Touch-off kadenca je isti oblik s drugim okidačem (duljina umjesto vremena).
Držati je u postu značilo bi da dvije radnje iste prirode imaju dva vlasnika.

**Semantički korak nije puki „sondiraj".** `Mach4 Swiftcut` pokazuje da grana „prag nije dosegnut" nije
prazna:

```lua
if(dist >= refDistance) then DoReference(true)
else  post.Text(" G00") … post.Text(" Z#100")   -- obnovi spremljenu Z
end
```

Post mora moći emitirati nešto i kad referenciranja nema. Korak se zato ne imenuje prije nego mu se
definira semantika.

**Referenciranje troši vrijeme.** `TeknoThc`: `delay = delay + refdelay`. SheetCAM to broji; naš
`ToolpathStatistics.TotalTimeSeconds` ne. Zabilježeno kao posljedica (§5.3), ne kao dio ove odluke.

### 3.3 Lukovi

| vlasnik | što |
|---|---|
| **jezgra** | je li potez luk; početak, kraj, centar, smjer; duljina `r × \|Δφ\|` |
| **CAM** | `minArcSize` — prag ispod kojeg luk postaje pravac (geometrijska tolerancija) |
| **post** | `G02`/`G03`; I/J relativno ili apsolutno; formatiranje; modalna riječ ako je treba |

`UCCNC` i `GRBL` računaju I/J identično — `(arcCentreX - currentX)`, inkrementalno. `Esab vision` piše
apsolutne centre (inkrementalna varijanta stoji zakomentirana u izvoru). **Naša dva načina
(`ArcCenterMode`) pokrivaju sve viđeno; treći ne postoji.**

### 3.4 THC

**Odluka je geometrijska i već postoji u našoj jezgri.** `MASSO Plasma (with THC)`:

```lua
if (radius < slowRadius) and (math.abs(arcAngle) > 0.5) then
   feed = (radius / slowRadius) * feedRate   -- ograničeno na slowPercent
   ThcOff()
else
   feed = feedRate
   ThcOn()
end
```

**Isti uvjet upravlja i posmakom i THC-om.** Odluku „mali radijus → uspori" jezgra već donosi kroz
`PathRuleProcessor` (ADR-040/045).

Od 93 posta koji spominju THC, samo **19** ga doista odlučuje iz geometrije; preostalih 74 ga spominju u
opisu jer ga **vodi kontroler sam**. Mehanizmi emisije su međusobno nespojivi: `M666`/`M667`, `M1100`,
`#130=0` (makro varijabla), `M205`/`M206`, `H0`/`H1` (FireControl — nije M-kod), `M7`/`M9`.

### 3.5 Marker

**Svih 90** postova koji ga spominju granaju po `toolClass`:

```
MarkerTool 224 · FlameTool 68 · PlasmaTool 50 · DrillTool 23 · MillTool 4 · ScriberTool 2
```

SheetCAM **isporučuje vrstu alata postu**; post ne odlučuje hoće li se markirati, nego kojim kodom. Vrsta
alata je dakle uzvodna semantika operacije.

---

## 4. Dva nalaza koja se izričito zaključavaju

**4.1 THC ne dobiva vlastiti sustav odlučivanja.** `ThcOff`/`ThcOn` nije nova samostalna geometrijska
odluka. U ispitanim postovima izvedena je iz **istog** uvjeta koji već upravlja usporavanjem, pa se u
našoj arhitekturi veže uz **postojeći rule engine** kao dodatni učinak pravila. Uvođenje zasebnog THC
decision enginea bilo bi udvajanje odluke koja već postoji.

Treće stanje — „kontroler vodi THC sam" — ima isti oblik kao `TouchOffMode.None`: odluka postoji i glasi
*ne radi ništa*.

**4.2 Marker nije sposobnost dijalekta.** `toolClass` je semantika operacije odlučena uzvodno; post je
prevodi u konkretne kodove. Marker zato **ne pripada `GCodeDialect`** nego bliže produžnoj točki
`ISheetOperation` (ADR-012) i pojmu vrste alata.

---

## 5. Posljedice za postojeći kod

### 5.1 Ispravci tvrdnji nastalih tijekom istraživanja

Obje su nastale iz heuristike i obje su opovrgnute čitanjem koda. Zapisane su jer je način na koji su
nastale poučniji od samog ishoda.

**`ARC_SEGMENTS` ne znači segmentiranje lukova.** Svih 24 posta koji tu zastavicu imaju **ipak emitiraju
prave lukove** kroz `OnArc` s `G02`/`G03` i I/J. Raniji zaključak da „22 posta pretvaraju lukove u
segmente" bio je izveden iz naziva zastavice. **Apstrakcija `ArcOutput = NativeArc | Segmented` nema
uporišta u materijalu i ne uvodi se.** Stvarne poluge su `minArcSize` (222 posta) i `bigArcs` (162), i
obje su geometrijske, ne dijalektne.

**`ArcCenterMode.Absolute` ne implicira postojanje modalne naredbe.** `Esab vision` piše apsolutne centre
i **nigdje ne emitira `G90.1`** — taj ih kontroler očekuje nativno. Upozorenje uvedeno u 042-1b
(`Absolute` + prazan `ArcCenterModeCode`) vrijedi za Mach3/UCCNC obitelj, ali **nije opće pravilo** i za
ESAB-ov oblik profila planulo bi lažno. Nije opasno (upozorenje, ne greška, G-kod izlazi), ali je šum na
krivom mjestu. `ArcCenterModeCode` je **jedan mogući postupak** postizanja željene interpretacije centra,
a ne definicija samog načina — validacija se zato ne smije izvoditi iz `Absolute ⇒ mora postojati kod`.

### 5.2 Potvrđeno kao ispravno

- `ArcCenterMode` s dvije vrijednosti pokriva sve viđeno (042-1b).
- `PostSequence` kao opis **jedne operacije**, uz gibanje u `EmitMove` (ADR-042 §14.1) — kadenca je
  izračunljiva u jezgri, pa post ne mora postati interpreter putanje.
- `MachineProfile.TouchOff` kao mali sigurnosni model **stanja stroja** (E1b-2), odvojen od izvedbe.
  `Macro` je pritom najrjeđi oblik u korpusu (3 od 61), što potvrđuje da model izvedbe pripada postu.
- Postprocesor = upravljački program, `MachineProfile` = fizički stroj (ADR-042 §16.1c). Korpus miješa
  softver (Mach3, UCCNC, LinuxCNC, GRBL, MASSO) s imenima strojeva i kontrolera (Burny, ESAB, Hypertherm,
  Starfire) — 95 od 228 postova nije bilo moguće pouzdano svrstati. **Naše pravilo je čišće od izvornog
  materijala**, pa preslikavanje SheetCAM postova na `PostProcessorId` neće biti 1:1.

### 5.3 Otvoreno (ne rješava se ovim ADR-om)

> **Dopuna 2026-09-27.** Dvije stavke iz ove tablice su u međuvremenu riješene i precrtane su; obrazloženja
> su u §5.4 (kadenca) odnosno u `UccncPostPlugin` (identitet posta). Ostale su i dalje otvorene.

| stavka | nalaz |
|---|---|
| `dwell` model | `G04 P{s}` ne pokriva ~40 od 228 postova; treba kod + oznaka + položaj + faktor |
| ~~kadenca sondiranja~~ | **RIJEŠENO — vidi §5.4.** Ovdje je stajalo „mi sondiramo prije svakog proboda; 54 posta koriste prag u mm". Broj 54 nastao je iz šireg kriterija; preciznim čitanjem (prisutnost `refDistance` varijable) izmjereno je **43**. |
| vrijeme sondiranja | ne ulazi u `TotalTimeSeconds`; na limu s 288 proboda to je red veličine 50 min |
| `ThcEnabled`, `MachineCapability.Thc` | deklarirani, nigdje se ne čitaju (ADR-042 §16.3) — sada je poznato što bi čitanje značilo |
| ~~`inostvor.post.uccnc`~~ | **RIJEŠENO (2026-09-27).** Post postoji kao zaseban IDENTITET uz dijeljeni emitter: identitet označava ciljnu upravljačku platformu, ne G-code jezik. Mjerenje koje je do toga dovelo je u `artifacts/sheetcam-repro/ANALIZA-A-E.md`. |

---

## 5.4 Kadenca re-referenciranja visine — ODLUČENO

Zamjenjuje stavku „kadenca sondiranja" iz §5.3. Odluka je donesena nakon mjerenja korpusa i kontroliranog
eksperimenta s pet postova; implementirana je kao `ReferencePlanner` (R-1), bez ijedne promjene G-koda.

### 5.4.1 Mjerenje

43 posta nose prag u milimetrima. Od njih:

| što | koliko |
|---|---|
| akumulira u brzom hodu (`OnRapid`) | 43 / 43 |
| akumulira u reznom potezu (`OnMove`) | 43 / 43 |
| akumulira duljinu luka (`OnArc`) | 40 / 43 |
| resetira brojač u trenutku emisije reference (`OnPenDown`) | 40 / 43 |
| izlaže prag korisniku (`post.DefineVariable`) | 37 / 43 |

Pragovi: 75 mm (15 postova), 250 (10), **0** (6), 25 (2), 200 (2), te 300/500/100/50/20/1 po jedan.
Svi inicijaliziraju brojač na vrijednost koja prag odmah prekoračuje, čime prvi probod uvijek referencira.

### 5.4.2 Odluka

Kadenca je **procesna odluka jezgre**, u skladu s temeljnom tvrdnjom ovog ADR-a (§2): određena je
semantikom toolpatha — koliko je baklja prešla — pa je jezgra njezin vlasnik. Post ostaje vlasnik
zapisa (`M31`, inline `G31`/`G92`/`G28.1`, ili nešto treće).

**Zaključano:**

1. Kadenca se mjeri u **milimetrima prijeđenog puta**, ne u vremenu i ne u broju proboda.
2. Brojač je **kontinuiran kroz cijeli `SheetProgram`**, uključujući brze prijelaze između komada. Nema
   resetiranja na dio, operaciju ni konturu.
3. **Prag je svojstvo stroja** (`MachineProfile.ReferenceDistanceMm`), ne tehnologije ni posta. Koliko se
   lim izvitoperi i koliko glava odluta ovisi o stolu i plutajućoj glavi. U SheetCAM postovima je prag
   varijabla posta samo zato što ondje pojam profila stroja ne postoji.
4. U akumulator ulaze **brzi hod i rezni potezi**. Hod se računa iz lanca sekvenci
   (prethodni `EndPoint` → sljedeći `PiercePoint`), jer je to ono što emitter doista emitira —
   `ToolpathProgram.Rapids` se u emisiji ne čita.
5. **Duljina luka se računa.** Ovo je **naša semantička odluka, ne korpusni nalaz**: 3 od 43 posta luk ne
   broje, a `CutMove.Length` nam ga daje. Izostaviti ga značilo bi preslikati tuđe ograničenje.
6. Z se ne broji.
7. Odluka se donosi **prije proboda**; nakon emitirane reference brojač ide na 0.
8. **Prvi probod uvijek referencira**, neovisno o pragu.
9. **`ReferenceDistanceMm = 0` je zatečeno ponašanje** — referenca prije svakog proboda, točno ono što
   `PostStepKind.Probe` danas radi bezuvjetno. Zato je to i default, i zato uvođenje modela ne mijenja
   nijedan postojeći program.
10. Planer **ne mijenja `ToolpathProgram`**. Plan je popis indeksa izvan programa — kao kod
    `PausePlanner` (ADR-027) i iz istog razloga: putanja se kešira i fingerprintira (ADR-014/035), pa bi
    upisivanje strojne politike u nju značilo da isti dio na dva stroja daje dva različita keširana
    toolpatha.

### 5.4.3 Granica

Planer odlučuje **kada**, post odlučuje **kako**. Ovaj odjeljak ne propisuje nijednu G-code riječ i ne
pretpostavlja da je referenca jedan redak. Kako se zapisuje — makroom ili inline slijedom — riješeno je
u §5.5.

---

## 5.5 Višeredni `Probe` — ODLUČENO I IMPLEMENTIRANO

Do sada je `PostStepKind.Probe` imao ugovor „jedan parametar → jedan redak", pa se sondiranje moglo
izraziti samo kao makro (`M31`). Kontroleri koji touch-off pišu inline (`G31` → `G92` → `G28.1`) u taj
ugovor nisu stali.

### 5.5.1 Ugovor

1. `Probe` prima **1..N tekstualnih parametara**. Jedini je korak s promjenjivim brojem; svi ostali i
   dalje traže točan broj, i to je namjerna iznimka, ne opuštanje modela.
2. Svaki parametar se emitira kao **zaseban redak**, redoslijedom deklaracije.
3. Sve je to **jedna semantička operacija**. `PostStepEffects` ostaju na razini koraka i primjenjuju se
   **jednom**, nakon uspješne emisije.
4. **Per-command efekti nisu potrebni** i namjerno ih nema. Naš emitter drži modalnim samo posmak i
   motion kod, a koordinate uvijek ispisuje eksplicitno — pa `G92` nema što pokvariti. Jedino `G31` dira
   modalno stanje, a koja je od naredbi to uzrokovala, emitteru je svejedno jer se efekti primjenjuju
   tek na kraju koraka.
5. Prazan tekst i dalje znači „stroj nema sondu": korak se ne izvodi i **ne nosi svoje nuspojave**
   (pravilo „korak koji se nije dogodio nema posljedica", 042-1f). Kod više parametara prazni se
   preskaču, a korak se smatra izvedenim ako je izašao **bar jedan** redak — inače bi jedan prazan
   literal tiho ukinuo reset posmaka nakon stvarnog sondiranja.
6. `Probe` **bez ijednog** parametra je neispravna sekvenca, ne prazna sonda.
7. Motor ne parsira, ne formatira i ne prepoznaje te retke. `G31` mu je jednako nepoznat kao `M31` ili
   `M03` — to su vrijednosti, ne logika. Zaključano testom koji kroz isti korak emitira izmišljene
   naredbe.
8. **Brojke su dio reprezentacije posta.** Dubina i posmak sondiranja te hod sklopke ulaze kao dio
   literala (`"G31 Z-50 F1000"`). Stroj kojemu trebaju druge vrijednosti zasad dobiva **drugu sekvencu**.

### 5.5.2 Što se NIJE promijenilo

`PostStepKind`, `PostStepEffects`, `PostParameter` i `MachineProfile` ostali su netaknuti. Jedan parametar
je poseban slučaj raspona 1..N, pa je izlaz svih postojećih postova **bajt-identičan** — što čuva šest
golden datoteka.

**`MachineProfile` se NIJE proširio** poljima tipa `ProbeDepthMm` / `ProbeFeedRate` / `SwitchOffsetMm`.
To bi iz jednog konkretnog problema otvorilo nov model konfiguracije stroja bez dokaza da je potreban.
ADR-042 §13.2 bilježi da hod sklopke nema mjesto u profilu; ta odluka ostaje na snazi.

### 5.5.3 Status uporabe

Mehanizam je **generički i trenutno neiskorišten**: nijedan proizvodni post ne deklarira višeredni
`Probe`. Referentni stroj (UC300ETH / UCCNC) koristi `M31` i to je izmjereno ispravno — iz postojanja
ovog mehanizma **ne slijedi** da UCCNC treba inline touch-off. Mehanizam čeka kontroler koji makro
nema, ako takav uđe u Inostvor.

---

## 6. Opseg

Ispitano i ovime riješeno: **dwell, touch-off, kadenca touch-offa, lukovi, THC, marker.**

Sve ostalo što se pojavljuje u korpusu — bušenje, višeprolazni router, kompenzacija zračnosti, pre-pierce,
kerf na strani kontrolera, ESSI, rotacijske osi — **nije ispitano i nije riješeno**. Pravilo iz §2 za njih
je hipoteza dok se ne izmjeri, jednako kao što je za ovih šest bila prije mjerenja.

---

## Prilog: podloga

- `C:\Dev\sheetcam_postprocesori\` — 428 `.scpost`, od toga 228 u `Plazma/`
- `inventar_postprocesora.csv`, `inventar_plazma.csv` — strojna klasifikacija po 13 osi
- `sheetcam_postprocesori_plazma.csv` — ranija klasifikacija s izvornim `OnAbout` opisima
- `inostvor-postprocesori/` — `CAROBNJAK.md` i devet ugrađenih JSON profila (prijedlog s 25.9.)
