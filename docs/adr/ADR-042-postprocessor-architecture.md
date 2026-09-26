# ADR-042 — Postprocessor Architecture (deklarativni + korisnički postprocesori)

**Status:** PROPOSED (budući) za §1–§11; **inkrement 042-1 ZATVOREN 2026-09-23** — lanac 1a–1f izveden,
zlatni test §14.3 ispunjen (vidi §12, §14.3a). Sljedeći je 042-2. — zaključava ARHITEKTONSKU GRANICU sada, da se CAM kasnije ne prepravlja. NE implementira se dok Single Part / tekući posao ne završe. Nadograđuje ADR-004 (postprocesori kao plugini), ADR-009 (cut-chart ≠ stroj), ADR-034 (stroj ≠ tehnologija). Prije implementacije: zaseban akceptirajući pregled + inkrementalni plan.
**Datum:** 2026-08-24
**Kontekst:** Operater bira STROJ, a Inostvor mora sam znati koji postprocesor i parametri daju G-kod prilagođen tom kontroleru. Već imamo plugin model (`IPostProcessorPlugin`), dijalekt (`GCodeDialect`), dijeljenu bazu (`GCodePostBase`) i EC300 kao „Mach3 dijalekt + specifična pierce sekvenca". Ovaj ADR proširuje to na: (a) jasnu dvorazinsku podjelu kontroler/stroj, (b) KORISNIČKI definirane postprocesore bez diranja izvornog koda, (c) SheetCam kao REFERENCU ponašanja (ne runtime). Rasprava vođena izvan koda (vlasnik projekta); ovdje se fiksira odluka.

---

## 1. Zaključana invarijanta (najvažnije)

**`ToolpathProgram` je 100% neovisan o stroju i kontroleru.** CAM proizvodi univerzalni program (redoslijed rezanja, kerf, lead-in/out, arcovi, pierce točke). **Postprocesor je ZASEBAN sloj koji taj program SAMO serijalizira u G-kod** prema pravilima kontrolera — nikad ne mijenja geometriju, leadove, kerf ni redoslijed. To je već kodirano u ugovoru `IPostProcessor` (stroga granica odgovornosti) i ostaje nepovrediva granica.

```
DXF → Geometry → Kerf → Lead-in/out → CAM → ToolpathProgram → [POSTPROCESSOR] → G-kod
                                                                     ↑ samo ovdje se zna za stroj/kontroler
```

Posljedica: isti CAM rezultat izvozi se za N kontrolera bez ponovnog računanja putanje.

---

## 2. Dvije razine: Controller ≠ Machine

Kontroler i stroj NISU ista stvar (proširuje ADR-034):

- **Controller / Postprocessor** — dijalekt G-koda i ponašanje kontrolera (Mach3, UCCNC, LinuxCNC, GRBL, EdingCNC, EC300, PlanetCNC…). Danas: `IPostProcessorPlugin` + `GCodeDialect`.
- **Machine Profile** — konkretan stroj: koji controller/postprocessor koristi + fizičke sposobnosti i parametri (units, gabariti X/Y/Z, floating head, Torch ON/OFF, Probe/G31, pierce/cut height, pierce delay, THC, kerf…). Danas: `MachineProfile` (npr. `ProbeMacro`).

Dva stroja mogu oba koristiti Mach3, a fizički se ponašati potpuno različito → **Machine Capabilities** žive na profilu stroja, ne na dijalektu. Operater bira „Moja plazma", Inostvor izvede postprocesor + parametre.

```
Machine Profile „CNC Plasma 1500"
   Controller/Postprocessor: EC300 Plasma
   Units mm · X/Y 1500×3000 · floating head
   Torch M3/M5 · Probe G31 · Pierce delay … · THC …
```

---

## 3. Tri vrste postprocesora

1. **Built-in** (kod, plugini) — Mach3 kao baseline; EC300/UCCNC/LinuxCNC… kao plugini (ADR-004). Nasljeđivanje kroz `GCodePostBase` (EC300 = Mach3 dijalekt + override pierce). Zadržava se.
2. **Inherited / copied** — „Kopiraj postojeći → moja varijanta", promijeni samo razlike (Torch/Probe/pierce…). Isto načelo kao `Ec300Post : GCodePostBase`, ali dostupno KORISNIKU bez kompilacije.
3. **User-defined declarative** — korisnik napravi postprocesor za praktički bilo koji kontroler kroz DEKLARATIVNI format, bez diranja koda.

---

## 4. Deklarativni format + SIGURNOST (bez izvršavanja koda)

Korisnički postprocesor je DEKLARATIVNA definicija (npr. `MyMachine.post.json`), ne skripta:

```
{ controller, units, header, footer, rapid, linear, arc, torch,
  pierce, probe, pause, thc, program_end }   // stvarni format definirati precizno kasnije
```

**Ključna sigurnosna odluka:** ako korisnik može dodavati postprocesore, Inostvor NE SMIJE izvršavati proizvoljni C#/Lua iz korisničke datoteke. Motor čita definiciju i emitira G-kod:

```
ToolpathProgram → Postprocessor Definition (data) → G-kod     ✅
ToolpathProgram → izvrši nepoznatu skriptu → G-kod            ❌
```

Deklarativno = predvidljivo, testabilno, prenosivo, sigurno.

---

## 5. Postprocessor Definition Wizard (upitnik, bez programiranja)

Postavke → Strojevi i postprocesori → Novi postprocesor. Inostvor vodi korisnika, i NE pita ono što može zaključiti iz odabranog kontrolera (Mach3 → ne 30 pitanja o osnovnom G-kodu). Redoslijed pitanja:

1. **Kontroler** — Mach3 / UCCNC / LinuxCNC / GRBL / EdingCNC / Drugi. Poznati kontroler puni većinu dijalekta.
2. **Osnovni G-kod** — units (G21), apsolutno (G90), modalno poništavanje… (skriveno ako je kontroler poznat).
3. **Torch** — ON (M3), OFF (M5), čekanje nakon paljenja (dwell G4 P…).
4. **Piercing** — sekvenca (move→height→ON→delay→cut height / M3+G4+G1 / custom) + parametri (pierce height, cut height, pierce delay).
5. **Touch-off / probing** — ima li automatsko mjerenje visine; G-kod probe (G31), signal kontakta, povratak Z, G92, dwell, offset switcha (isto kao EC300 iskustvo).
6. **THC** — ima li; ON/OFF ili M-kodovi / drugi mehanizam.
7. **Pauza** — kako se zapisuje (M0/M1/M00/M01/custom) — spaja se s „Automatska pauza (M0)" iz Single Part panela.
8. **Arcovi** — kružna interpolacija (G2/G3), definicija luka (I/J relativni/apsolutni ili R), puni krug.
9. **Lead-in / lead-out** — SAMO se zapisuju; postprocesor ih NE izmišlja (računa ih CAM — §1/§7).
10. **Header / Footer** — template (G21/G90/G17/G40… / M5/G0/M30), moguć tekstualni template.

Wizard nudi i „Kopiraj postojeći" (nasljeđivanje) kao najbrži put.

---

## 6. SheetCam kompatibilnost — referenca, NE runtime

SheetCam postprocesori su Lua skripte nad njihovim API-jem; Inostvor nema taj runtime i NE smije o njemu ovisiti. Zato:

- **NE** kopirati `.scpost` 1:1 niti izvršavati Lua.
- **DA** koristiti SheetCam postprocesor kao SPECIFIKACIJU PONAŠANJA: koji header, kako M3/M5, pierce, pauza, Z, G31, lead-in/out, arcovi, završetak — i to implementirati kroz Inostvor Postprocessor API.
- **Import** = `.scpost → Analyzer → prepoznate karakteristike → Inostvor Postprocessor Definition → korisnik potvrdi/ispravi (⚠ neprepoznato ručno) → spremi`. Import ≠ izvršavanje.

Vrijednost: relativno lako dobiti Mach3 Plasma (+THC), UCCNC, EC300, LinuxCNC… uz **golden G-kod usporedbu** (isti ToolpathProgram → SheetCam `expected.gcode` vs Inostvor `actual.gcode`).

---

## 7. Granice postprocesora (što NE smije)

Ne računa geometriju, ne mijenja kerf/redoslijed/leadove, ne izmišlja lead-in/out. Prima gotov `ToolpathProgram`/`SheetProgram` i emitira. Ovo je već zapisano u `IPostProcessor` (vlasnikov zahtjev) i ostaje.

---

## 8. Kvaliteta i stabilnost

- **Golden G-kod testovi** — fiksni ToolpathProgram → očekivani G-kod po kontroleru (regresija emisije).
- **Verzioniranje postprocesora** — promjena definicije je svjesna; stari projekti moraju znati kojom verzijom su generirani.
- **Migracija/stabilnost** — reproducibilnost starih G-kod outputa (ne mijenjati tiho izlaz postojećih strojeva).

---

## 9. Što ADR mora definirati PRI IMPLEMENTACIJI (10 točaka)

1. `IPostProcessor` (postoji — potvrditi granicu). 2. `MachineProfile` (postoji — proširiti capabilities). 3. `ControllerProfile` (formalizirati kao zaseban pojam iznad dijalekta). 4. Postprocessor registry/discovery (built-in + user-defined). 5. Mach3 baseline. 6. EC300 prvi specifični (postoji). 7. Korisnički/third-party postprocesori (deklarativni). 8. Golden G-kod testovi. 9. Verzioniranje postprocesora. 10. Migracija/stabilnost starih outputa.

---

## 10. Granice ovog ADR-a

Zaključava granicu i pojmove; NE implementira motor, format ni wizard. Ne dira CAM ni `ToolpathProgram`. Konkretan deklarativni shema (`.post.json`), SheetCam analyzer i wizard idu u zasebne inkremente s vlastitim test-first planom i odobrenjem. Cilj sada: da kasnija implementacija ne zahtijeva izmjenu CAM-a.

---

## 11. Mapa na postojeći kod

| Pojam ADR-042 | Danas u kodu |
|---|---|
| Postprocessor plugin | `Inostvor.Sdk.Post.IPostProcessorPlugin` (Id, DisplayName, DefaultDialect, Create) |
| Emisija / granica | `IPostProcessor` (Generate program/sheet/+PausePolicy; stroga granica) |
| Dijalekt | `GCodeDialect` (Name, FileExtension, Decimals, Header/Footer, Rapid/TorchOn/TorchOff…) |
| Dijeljena baza + nasljeđivanje | `GCodePostBase`; `Ec300Post : GCodePostBase` (override `EmitPierceSequence`) |
| Machine profile / capabilities | `Inostvor.Core.Model.Machines.MachineProfile` (`ProbeMacro`…), `BuiltInMachineProfiles` |
| Registry | `IPostProcessorCatalog` (Plugins, Find) |

Prednost nad SheetCamom: korisnik sam radi postprocesor za bilo koji kontroler bez diranja izvornog koda.


---

# Dopuna 2026-09-22 — inventar emisije i odluka za inkrement 042-1

Sve ispod nastalo je iz **inventara postojećeg koda**, ne iz dizajna na papiru. Povod: G-kod za plazmu s
plutajućom glavom izlazio je bez `M31` touch-offa (vidi §16.3). Traženje uzroka otvorilo je emisijski sloj i
pokazalo da §3 ovog ADR-a počiva na mehanizmu koji je **dokazano nepotpun**.

## 12. Nalaz: sekvenca je ČETVRTI pojam, a nedostaje

ADR danas poznaje tri pojma: **Controller/Dialect**, **Machine Profile**, **Technology**. Inventar je pokazao
da postoji i četvrti, koji nigdje nije modeliran — **redoslijed operacija stroja**.

Stvarna kostur-sekvenca u `GCodePostBase`:

```
EmitProgramStart      HeaderLines (dijalekt) -> G21/G20 G90
po sekvenci:
  EmitRapidToPierce   G00 Z{SafeZ}                   <- profil
                      G00 X.. Y..                     <- putanja
  EmitPierceSequence  [ProbeMacro]                    <- profil, ako nije prazan
                      G00 Z{PierceHeight}             <- tehnologija
                      TorchOnCode                     <- dijalekt
                      G04 P{PierceTime}               <- tehnologija
                      G00 Z{CutHeight}                <- tehnologija
  EmitMove x n        G01/G02/G03                     <- putanja
  EmitCutEnd          TorchOffCode                    <- dijalekt
  [EmitOperatorPause] G00 Z{SafeZ} + komentar + M0    <- ADR-027
EmitProgramEnd        G00 Z{SafeZ} + FooterLines
```

**Razlika između svih postojećih postprocesora je točno jedna linija:** EC300 ubacuje `G04 P0.3` nakon
paljenja luka. Dva plugina, jedna razlika.

## 13. ISPRAVAK §3 — nasljeđivanje ne može održati stanje emittera

§3 propisuje nasljeđivanje (`Ec300Post : GCodePostBase`, override `EmitPierceSequence`) i kaže da se
„zadržava". Inventar je pokazao da taj mehanizam **ne može biti ispravan**, neovisno o disciplini programera.

Baza nakon probe makroa radi i nešto što se **ne vidi u izlazu**:

```csharp
if (Profile.ProbeMacro.Length > 0)
{
    b.Line(Profile.ProbeMacro);
    _lastFeed = null;   // UCCNC nakon G31 zadrzi probni feed -> F se MORA ponovno emitirati
}
```

`Ec300Post` je sekvencu prepisao i taj redak **izgubio**. I nije ga mogao zadržati: `_lastFeed` i
`_lastMotionCode` su **`private`** u bazi. Produžna točka dopušta zamjenu sekvence, ali ne i održavanje
stanja koje ta sekvenca mora održavati.

Posljedica (latentna, EC300 je povučen): prvi rezni potez nakon sondiranja izašao bi **bez `F`**, dakle
probnim posmakom. Tiho, bez greške.

**Zaključak:** korak nije samo redak teksta — **korak ima nuspojavu na stanje emittera**. Nasljeđivanje to ne
modelira, deklarativni model mora.

**13.2 POTVRDA nuspojave (2026-09-23) — iz stvarnog makroa, ne iz dokumentacije.**
Tvrdnja „sondiranje ostavlja probni posmak" dosad je bila izvedena iz opisa UCCNC-a. Operaterov vlastiti
`M31` makro za UC300ETH sadrži:

```
exec.Code("G31 Z-30 F200");   // probe
exec.Code("G92 Z-6.1");       // offset plutajuće glave → radna nula
exec.Code("G00 Z0");          // površina lima
```

`G31 … F200` je običan potez s posmakom, pa modalni `F` nakon makroa doista iznosi 200 mm/min. Prvi rezni
potez zato MORA ponovno emitirati `F`. Bazna sekvenca to deklarira (`ResetsModalFeed`), a `mach3_probe.tap`
mjeri — dakle za UC300ETH je ispravno od 042-1f nadalje.

Makro usput objašnjava i **zašto post emitira `M31`, a ne `G31`**: sam `G31` samo stane na okidanju senzora
i ne dira radnu nulu. Touch-off nastaje tek iz `G92` s hodom sklopke (6.1 mm) i spuštanja na površinu. Taj
je offset **svojstvo glave**, a `MachineProfile` ga nema — pa je makro jedino mjesto gdje stroj već zna
svoju vrijednost. Emitiranje `G31` izravno tražilo bi novo polje profila i pretpostavku o semantici
kontrolera; makro je ispravniji granični rez.

**13.3 EC300 ZAMRZNUT, referentni kontroler je UC300ETH (2026-09-23).**
EC300 hardver je povučen iz pogona. Kvar opisan u §13 pogađao je ISKLJUČIVO njega — UC300ETH ide kroz
`inostvor.post.mach3`, čija bazna sekvenca nuspojavu deklarira. Popravak EC300-a zato NIJE izveden: bez
hardvera nijedna tvrdnja o tom kontroleru nije provjerljiva, a nagađanje je upravo ono što ovaj ADR
zabranjuje. Plugin ostaje nepromijenjen i i dalje služi kao drugi kontroler u zlatnoj mreži (§12).
Sve nove odluke referiraju UC300ETH.

### 13.1 Kako se §3 tretira (odluka Ivana)

Izvorni tekst §3 se **NE briše i ne prepravlja**. Odluka ima povijest i mora se vidjeti što je u svoje
vrijeme bilo prihvaćeno — tiho mijenjanje stare odluke skriva zašto je promijenjena.

Zapisuje se ovako:

1. **§3 je bila tadašnja arhitektonska odluka** i bila je razumna s obzirom na ono što se tada znalo.
2. **Inventar u sklopu 042-1 naknadno je pokazao konkretan tehnički nedostatak**, mjeren u kodu, a ne
   izveden iz preferencije.
3. **Nasljeđivanje kroz `GCodePostBase` može overrideati sekvencu, ali izvedeni post ne može korektno
   održavati privatno stanje emittera** (`_lastFeed`, `_lastMotionCode`). To nije pitanje discipline
   programera nego dosega jezika: polja su `private` i izvedeni razred im ne može pristupiti.
4. **EC300 je konkretan dokaz** — override je sekvencu prepisao i reset modalnog posmaka nestao je tiho.
5. **Od inkrementa 042-2 nadalje ta se odluka smatra ZAMIJENJENOM** deklarativnim modelom iz §14.
   Built-in plugini ostaju kao registracija, id i zadani dijalekt; nestaje samo nasljeđivanje SEKVENCE.

## 14. Odluka 042-1 (ACCEPTED) — `PostSequence` model, bez promjene izlaza

**Uvodi se:**

- `PostSequence` — uređen popis koraka.
- **Tip koraka** — zatvoren, poznat skup. Iz inventara nužni: `RapidToSafeZ`, `RapidXY`, `Probe`,
  `MoveToPierceHeight`, `TorchOn`, `Dwell`, `MoveToCutHeight`, **`CutMotion`**, `TorchOff`,
  **`OperatorPause`**, `ProgramEnd`.
- **Vezivanje parametra** — svaki parametar ima izvor, jer ih ima četiri:

  | izvor | primjeri |
  |---|---|
  | `MachineProfile` | `SafeZ`, `ProbeMacro` |
  | `TechnologySettings` | `PierceHeight`, `CutHeight`, `PierceTime` |
  | `GCodeDialect` | `TorchOnCode`, `RapidCode`, `PauseCode` |
  | literal u sekvenci | EC300-ovih `0.3` |

  Bez literala EC300 nije izraziv — a on je jedini stvarni primjer razlike koji imamo.

- **Nuspojave kao deklaracija** — `ResetsModalFeed`, `ResetsModalMotion`. Vidi §13; bez toga model
  reproducira upravo onaj kvar zbog kojeg nastaje.

**`CutMotion` i `OperatorPause` moraju biti EKSPLICITNI koraci.** `CutMotion` je danas implicitan (uvijek
nakon proboda); bez njega se ne može izraziti `ThcOn` prije reza i `ThcOff` poslije, što je cijela svrha
budućeg THC-a. `OperatorPause` (ADR-027) je vlastita podsekvenca i mora ostati izraziva.

### 14.1 Granica koja sprječava mini-jezik

**`EmitMove` OSTAJE motor kretanja i NIJE korak.** Lukovi (I/J), modalni kodovi i feed-on-change ostaju kod.
`CutMotion` je korak koji kaže *kada* se reže, a ne *kako* se emitira potez.

Isto vrijedi za petlje: **višeprolazno rezanje (router) pripada putanji, ne sekvenci** (zaključano,
odluka Ivana). Razlog nije samo router — time se dobiva čista podjela slojeva:

```
Geometry
   |
Technology
   |
Toolpath
   +-- prolaz 1 @ Z...
   +-- prolaz 2 @ Z...
   +-- prolaz N @ Z...
        |
PostSequence
        |
G-kod
```

**Postprocesor ne odlučuje koliko se puta nešto reže.** Dobiva konkretan `CutMotion` koji treba emitirati.
Time `PostSequence` ostaje **sekvenca jedne operacije**, a ne **interpreter CAM strategije** — bez petlji,
bez grananja po prolazima, bez mini-jezika.

Te dvije granice — `EmitMove` kao motor kretanja i prolazi u putanji — zajedno drže `PostSequence` na razini
podatka.

### 14.2 Zaključan opseg 042-1

Radi se: model, motor, prijevod postojeće bazne sekvence u deklarativni oblik, zlatni testovi. Postojeći
proceduralni emitter ostaje kao referentna implementacija tijekom migracije.

**NE radi se:** wizard, editor, EC300 kao podatak, THC, `WaitArcOk`, Masso, ESSI, kerf u kontroleru.
Oni služe kao **testovi granica arhitekture**, ne kao opseg.

### 14.3 Zlatni test

Za isti `MachineProfile` + `TechnologySettings` + `GCodeDialect` + `ToolpathProgram`:

```
stara proceduralna sekvenca == nova deklarativna sekvenca     BAJT-ZA-BAJT
```

Ne „isti G-kod po smislu" nego doslovno isti izlaz. Presedan: ADR-045 A-8.2a (engine switch preko
`PathRuleConverter`, bajt-identičan G-kod) — isti potez, isti razlog, dokazano izvediv u ovom repou.

### 14.3a ISPUNJENO — lanac 042-1 zatvoren (2026-09-23)

`GCodePostBase` od 042-1f izvodi sekvencu probijanja kroz `PostSequenceEngine`. Zahtjev iz §14.3 je
ispunjen: svih šest zlatnih datoteka ostalo je bajt-identično, uz 2004 zelena testa.

| inkrement | sadržaj |
|---|---|
| **042-1a** | zlatna mreža proširena na `ProbeMacro`, nul-točku lima i operatersku pauzu — mjerilo PRIJE promjene |
| **042-1b** | `ArcCenterMode` + `ArcCenterModeCode` u dijalekt (vidi §16.1a) |
| **042-1c** | `EmitterState` izvučen iz privatnih polja — stanje koje nasljednik može održavati |
| **042-1d** | `PostSequence` / `PostSequenceStep` / `PostParameter` kao čisti podatak u `Inostvor.Sdk.Post` |
| **042-1e** | `PostSequenceEngine` — razrješavanje bez rezervnih vrijednosti, stanje samo po deklaraciji |
| **042-1f** | produkcijski post prelazi na motor; EC300 razlika postaje podatak; `PostResult.Errors` |

Dvije odluke koje su nastale tijekom izvedbe, a nisu bile u §14:

- **Korak koji se nije dogodio nema posljedica.** `Probe` s praznim `ProbeMacro` ne emitira ništa i zato
  ne primjenjuje ni svoj `ResetsModalFeed`. Bez toga bi stroj bez sonde dobio suvišan `F` i
  `mach3_basic.tap` bi se pomaknuo. Nije zaključivanje o značenju koraka — motor i dalje ne zna zašto
  korak postoji, samo primjenjuje deklaraciju onoga što se stvarno izvelo.
- **Knjiženje nije zaključivanje.** Kad motor ispiše redak s motion kodom, zapamti TAJ kod. Deklaracije
  u `PostStepEffects` rezervirane su za posljedice koje se u tekstu NE VIDE, poput reseta posmaka.

**Mjera postignutog:** uklone li se zaglavlje i EC300-ov dodatni `G04 P0.3`, između programa dvaju
kontrolera ostaje TOČNO JEDNA razlika u cijelom izlazu — i ta jedna je kvar iz §13. Popravak bi bio
dodavanje JEDNE deklaracije u podatak, bez ijednog retka logike; da je ostvariv u jednom potezu, to je i
dokaz da model nosi ono što treba. Ne izvodi se jer je EC300 zamrznut (§13.3) i tvrdnja nije provjerljiva.

## 15. Pravilo: nema sekvence, nema G-koda

> **Stroj bez definirane i testirane sekvence ne smije generirati G-kod.** Popunjen dijalekt nije dovoljan.

Provedba ide kroz postojeći `SheetGCodeReadinessEvaluator`, koji već gejta izvoz po stroju. To je jača
zaštita od provjere „postoji li dijalekt", i izravno sprječava obrazac iz §16.

## 16. Nalazi inventara koji traže zasebne popravke

**16.1 — I/J konvencija nedostaje u `GCodeDialect` (rupa SADA).**
`EmitMove` emitira `I`/`J` **uvijek inkrementalno** (`arc.Center - arc.StartPoint`), a `G90.1`/`G91.1` se ne
emitira nigdje. Mach3 ima tu postavku i može biti podešen na **apsolutne** I/J — tada Inostvorovi lukovi
izlaze tiho krivi. §5.8 to spominje kao pitanje čarobnjaka, ali polje u dijalektu **ne postoji**.
Ulazi u dijalekt zajedno s 042-1.

**16.1a — RAZRJEŠENJE nalaza 16.1 (042-1b, ACCEPTED 2026-09-23).**
Nalaz iznad ostaje zapisan kao stanje zatečeno pri inventaru; ovime je zatvoren.

- `ArcCenterMode { Incremental, Absolute }` postoji u `GCodeDialect`.
- `Incremental` je **default** i doslovno je dosadašnje ponašanje — I/J su vektor `centar − početak`.
- `Absolute` emitira **koordinate središta**, koje su položaj kao X/Y, pa kroz njih ide i `WorkOrigin`
  lima. To je jedina semantička razlika i ujedno ono što testovi mjere:
  `Inkrementalni_IJ_NeOvisiONulTocki` naspram `Apsolutni_IJ_PratiNulTocku`.
- `ArcCenterModeCode` (npr. `G90.1`) emitira se **jednom**, odmah iza jedinica i načina pozicioniranja.
  Prazno znači „ne emitiraj ništa" i ispravno je za `Incremental`, jer je to i default kontrolera.
- `Absolute` s **praznim** `ArcCenterModeCode` je proturječje: kontroler ostaje u inkrementalnom režimu i
  čita apsolutne koordinate kao pomake. Post u tom slučaju vraća **upozorenje** u `PostResult.Warnings`,
  **ne iznimku**, i G-kod svejedno nastaje.
- Razlog za upozorenje umjesto iznimke: `GCodeDialect` ostaje **čisti podatak bez validacijskog ponašanja**
  (preduvjet budućeg editora iz §4), `PostResult.Warnings` je za to već postojeći kanal, a budući
  wizard/editor smije istu situaciju prikazati kao tvrdu konfiguracijsku grešku bez promjene modela.
- Tvrdi blok **nije** uveden; odluka o njemu ostaje otvorena za readiness/gate (§15), ako se pokaže da
  editor uopće može proizvesti takvu konfiguraciju.
- Nijedan ugrađeni dijalekt ne koristi `Absolute`, pa je **postojeći izlaz nepromijenjen** — svih pet
  zlatnih datoteka iz 042-1a ostalo je bajt-identično, a apsolutni režim ima svoju (`mach3_abs_arc.tap`).

**16.1b — OTVORENA STAVKA 042-W1: `PostResult.Warnings` nema dovršen put do korisnika.**
Do 042-1b taj je popis uvijek bio prazan, pa nikad nije provjereno prikazuje li ga sučelje. Lanac je:

```
post → upozorenje nastane → PostResult.Warnings → ??? → korisnik
```

Ako zadnja karika nije spojena, upozorenje tehnički postoji, a korisnik ga ne vidi — što je isti obrazac
„polje bez učinka" iz 16.3, samo na razini rezultata umjesto postavke. Danas nije aktivno jer nijedan
ugrađeni dijalekt ne može proizvesti upozorenje, ali **mora biti zatvoreno prije nego wizard/editor
(042-4) počne proizvoditi konfiguracije koje ga aktiviraju.** Vodi se kao zasebna stavka 042-W1, izvan
lanca 1a–1f.

**16.1c — PRAVILO IMENOVANJA: upravljački program ≠ stroj (2026-09-26).**
Pregled deset SheetCAM postova (`.scpost`) pokazao je da se postprocesori imenuju po **upravljačkom
programu** — UCCNC, Mach3, Mach4, MASSO, EaziCNC — a ne po kontroleru. Isti UC300ETH radi pod UCCNC-om,
isti Mach3 pogoni razne kontrolere. Kod nas je `PostProcessorId` već imenovan po softveru
(`inostvor.post.mach3`), ali su profili strojeva imenovani po hardveru (`UC300ETH Plasma`), a
`inostvor.post.ec300` miješa oboje.

Pravilo od sada: **postprocesor = upravljački program; `MachineProfile` = fizički stroj.**
`inostvor.post.ec300` je naslijeđena iznimka i zamrznut je (§13.3).

Posljedica koju treba zatvoriti: **`inostvor.post.uccnc` ne postoji**, pa se UCCNC danas reže kroz Mach3
dijalekt. Radi, jer UCCNC prihvaća taj podskup, ali ime laže i `G91.1` nikad ne izlazi — iako ga UCCNC,
Mach3 i Mach4 SheetCAM postovi **izričito emitiraju**. To je ujedno vanjska potvrda odluke iz §16.1a.

**16.1d — TOUCH-OFF: stroj kaže DA LI, postprocesor kaže KAKO (2026-09-26, E1b-2).**
Isti postovi pokazuju četiri različite izvedbe iste stvari:

| izvedba | gdje |
|---|---|
| `G31 Z-100 F500` + `G92 Z{switchoffset}` | Mach3 flame with THC |
| `G38.2 Z-60 F{refFeed}` + `G92 Z0.0` | MASSO Plasma (with THC) |
| `G29 Z0` + `G92 Z0` (`refCode`) | EaziCNC plasma with THC |
| makro (`M31`) | UC300ETH / UCCNC |
| ničega | UCCNC/Mach3/Mach4 plasma, MASSO bez THC-a, EaziCNC bez THC-a |

Zato `MachineProfile.TouchOff` (`NotSet`/`None`/`Macro`) opisuje **je li odluka donesena**, a ne način
zapisa. Enum se NIKAD ne smije proširiti članovima tipa `UCCNC_M31` — to bi hardver ponovno vezalo uz
upravljački program, upravo ono što §16.1c zabranjuje. Inline izvedbe (`G31`, `G38.2`, `G29`) dolaze kao
koraci `PostSequence`, u postprocesoru.

Dvije činjenice koje iz toga slijede, obje suprotne ranijim pretpostavkama:

- **`switchoffset` je parametar POSTA, ne stroja.** Mach3 flame post ga drži kao vlastitu varijablu — to
  je onih 6.1 mm iz operaterova `M31` makroa. Ranija tvrdnja da „offset pripada makrou jer ga
  `MachineProfile` nema" opisivala je naše stanje, ne pravilo struke. Post-specifični parametri ne smiju
  se gurati u `MachineProfile`.
- **THC i touch-off nisu ista stvar.** EaziCNC post ima i `ThcOn`/`ThcOff` i zaseban `refCode`. Zato
  `MachineCapability.FloatingHead` ni THC nisu kriterij za nalaz o touch-offu.

**16.1e — OTVORENO: sondiranje po prijeđenoj udaljenosti (`refDistance`).**
UCCNC i EaziCNC postovi ne referenciraju prije svakog proboda nego tek kad se baklja od zadnjeg
referenciranja pomakne ≥ 250 mm (`refDistance`). Inostvor sondira **svaki put**. Pri ~11 s po sondiranju
(spust sa `SafeZ` 30 uz 6.1 mm hoda sklopke pri F200) to je na limu s 288 proboda preko 50 minuta, od čega
je najveći dio nepotreban. Uz to, to vrijeme ne ulazi u `ToolpathStatistics.TotalTimeSeconds`, pa je i
procjena trajanja podcijenjena. Zasebna stavka — strategija sondiranja, ne E1b.

**16.1f — OTVORENO: sekcija „Upozorenja" ne prikazuje sva upozorenja.**
Gradi je `JobWarningsContributor` iz `jp.Result.Review`, dakle isključivo iz nalaza PO POZICIJI. Nalazi
drugih doprinositelja (touch-off, i prije njega plutajuća glava) ulaze u `ReportContribution.Warnings` i
utječu na ukupan status, ali u tu listu ne dolaze — vide se samo kroz vlastitu sekciju. Ponašanje je
zatečeno, nije regresija, ali naslov obmanjuje: popis izgleda potpun, a nije.

**16.2 — Puni krug u jednom bloku.** `ArcFitter.TryFitFullCircle` ih svjesno stvara i nitko ih ne dijeli.
UCCNC i Mach3 to prihvaćaju; dio kontrolera traži dva polukruga. Svojstvo dijalekta, zaseban inkrement.

**16.3 — Obrazac „polje bez učinka".** Isti kvar pronađen tri puta:

| polje | stanje |
|---|---|
| `MachineProfile.ProbeMacro` | postoji, emitira se — ali sučelje nema polje za unos; popravljeno migracijom + nalazom `FLOATING_HEAD_NO_PROBE` |
| `TechnologySettings.ThcEnabled` | postoji, ima prekidač u sučelju, **nigdje se ne čita**; komentar uz njega tvrdi suprotno |
| `MachineCapability.Thc` | postoji, **nigdje se ne čita** |

Pravilo iz §15 postoji upravo zato da ovaj obrazac prestane.

**16.4 — IZVAN OPSEGA 042: spremljena putanja naspram preračunate.**
Zapaženo pri stvarnom smoke testu 042-1f i ovdje zabilježeno samo zato da se ne izgubi; **istražuje se
kroz ADR-006/014/035, ne kroz 042.**

Isti projekt kroz build `3d99e62` i kroz HEAD dao je tri koordinate koje se razlikuju za 0.001 mm.
Utvrđeno mjerenjem:

- Projekt (`cache/toolpath.json`) sadrži točku `{ x: 90.747, y: 9.9525 }`. Kao `double` je
  `9.95250000000000057`, dakle IZNAD sredine, pa `Math.Round(…, 3)` daje **9.953** — izlaz starog builda.
- `cache/base-toolpaths.json` za isti oblik nosi `9.9524248154139`, što daje **9.952** — izlaz HEAD-a.
- Dakle HEAD u ovom slučaju **ne emitira spremljenu vrijednost**, nego vrijednost iz preračuna.

Što je time ISKLJUČENO kao uzrok: emisija (blok proboda je bajt-identičan u svim mjerenjima, a razlike
su isključivo u reznim potezima), korak C (`WorkOrigin` je u projektu točno `{0,0}`, pa je `U(v − 0)`
egzaktno), path rules (nijedan commit u prozoru ne dira `Inostvor.Cam`, a podaci su bili isti), te ključ
cachea i `PipelineVersion` (nedirnuti). Izlaz je pritom determinističan — tri uzastopna generiranja dala
su isti bajt.

Što NIJE utvrđeno i ne smije se zapisati kao činjenica: **zašto** do preračuna dolazi. Dokazano je samo
da spremljena vrijednost nije upotrijebljena; je li cache odbijen, nevažeći, zaobiđen ili se putanja
namjerno obnavlja — otvoreno je pitanje.

Posljedica koja stavku čini vrijednom pažnje neovisno o iznosu: isti projekt može dati dva različita
programa ovisno o tome je li putanja pročitana ili preračunata. Danas je razlika jedan korak zapisa
(0.001 mm, oko 1/1500 širine reza) i fizički bezopasna; mehanizam nije.

## 17. Zabilježene arhitektonske osi IZVAN opsega

Burny (industrijski kontroler za rezanje oblika) pokazao je dvije granice koje čarobnjak ne može prijeći:

**17.1 — ESSI nije G-kod.** Burny uz EIA-274 podržava i ESSI, stari numerički format bez G/M riječi i bez
X/Y adresa kakve `GCodeDialect` pretpostavlja. ESSI se **ne može** izraziti kao dijalekt, koliko god polja
dodali — traži zaseban emitter paralelan `GCodePostBase`-u. Svjesno odgođeno.

**17.2 — Kerf u kontroleru je CAM odluka, ne postprocesorska.** Burny radi vlastitu kerf kompenzaciju i
očekuje NOMINALNU konturu uz `G41`/`G42`. Inostvor danas kerf primjenjuje u CAM-u
(`ToolpathGenerator.cs:183`) i `G41`/`G42` ne emitira nigdje. Na takvom kontroleru program bi bio
kompenziran DVAPUT — komad promašen za puni kerf, bez ijedne poruke.

To **ne proturječi §1** (post ne dira geometriju), nego pokazuje da uz §1 postoji os koju §1 ne pokriva:

```
KerfCompensation:   CAM (danas, jedino)   |   Controller (G41/G42 + D)
```

Ta os seže u putanju, prikaz kerfa, `KerfTopologyReviewer` i leadove. **Zaseban ADR**, ne dio 042.

## 18. Redoslijed inkremenata

| inkrement | sadržaj | status |
|---|---|---|
| **042-1** | `PostSequence` model + motor + migracija bazne sekvence + zlatni testovi + I/J u dijalekt | **ZATVOREN 2026-09-23** (1a–1f, §14.3a) |
| ~~042-2~~ | ~~EC300 kao PODATAK; vraća izgubljeni `_lastFeed`~~ | **OTKAZAN** — EC300 zamrznut (§13.3); model je dokazan u 042-1f, a popravak nije provjerljiv bez hardvera |
| 042-3 | Gate iz §15 — nema sekvence, nema G-koda | planirano |
| 042-4 | Čarobnjak i editor sekvence (§5) | planirano |
| 042-5 | `WaitArcOk`, `ThcOn`, `ThcOff` — kad dođe hardver | čeka hardver |

Redoslijed je bitan: 042-1 ne mijenja izlaz i zato je siguran temelj; 042-2 je prvi koji ga stvarno
provjerava; sve ostalo stoji na njima.
