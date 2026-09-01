# ADR-042 — Postprocessor Architecture (deklarativni + korisnički postprocesori)

**Status:** PROPOSED (budući) — zaključava ARHITEKTONSKU GRANICU sada, da se CAM kasnije ne prepravlja. NE implementira se dok Single Part / tekući posao ne završe. Nadograđuje ADR-004 (postprocesori kao plugini), ADR-009 (cut-chart ≠ stroj), ADR-034 (stroj ≠ tehnologija). Prije implementacije: zaseban akceptirajući pregled + inkrementalni plan.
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
