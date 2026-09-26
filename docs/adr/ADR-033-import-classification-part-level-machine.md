# ADR-033 — Import klasifikacija + Part-level stroj

**Status:** PRIHVAĆENO (ACCEPTED) — Product ADR; slijedi iz ADR-031 + ADR-032. Prihvaćeno uz korekciju §7/G2 (promjena stroja invalidira tehnologiju). Implementacija redoslijedom iz §13.
**Datum:** 2026-08-10
**Kontekst:** ADR-031 definira ŠTO je tehnologija (recept vs snapshot). ADR-032 definira proizvodni pipeline (Single Part → Ready → G-code). Ovaj ADR rješava **ulazni jaz** koji se pokazao u stvarnom korištenju: DXF stiže **neklasificiran** (bez materijala, debljine, stroja), pa je korisnik prisiljen u Properties, a dodjela tehnologije ondje već izgradi putanju — i Single Part koraci djeluju suvišno. To je suprotno glavnoj tezi **DXF → 2–3 klika → G-code**. Usput otključavamo i legitiman slučaj **više strojeva u jednom JOB-u**.
**Načelo:** klasifikacija (**Machine + Material + Thickness**) pripada **UVOZU**, a ne Properties panelu. **Part je autoritet** za stroj. Properties je korektivni editor, ne obavezna stanica. Single Part nikad ne čita `Document.Machine`.

---

## 1. Što je odluka / problem

**Problem.** Uvezeni DXF nema jedinice proizvodne klasifikacije (materijal, debljina, stroj). Trenutno:

```
odaberi DXF → idi u Properties → popuni materijal/debljinu → dodijeli tehnologiju
            → putanja se automatski napravi → tek onda Single Part pokazuje Ready
```

Posljedica: Single Part nije samodostatan, a dupliraju se koraci (tehnologija/putanja i u Properties i u Single Partu).

**Odluka.**
1. Klasifikacija se rješava **pri uvozu** (import dijalog), kao **batch default** za sve DXF-ove tog uvoza.
2. **Stroj postaje svojstvo Parta** (Part-level), a ne globalni autoritet JOB-a.
3. **Manufacturing Group** se izvodi iz `(Machine + Material + Thickness)`; jedan JOB smije imati više grupa (više strojeva/materijala/debljina).
4. Nakon toga Single Part je **samodostatan**: odabir → predloženi profil → Primijeni → putanja → Ready → Export, bez obavezne stanice u Properties.

---

## 2. Part-level Machine

`Part` dobiva **Machine** kao **jedini proizvodni autoritet stroja na razini dijela**.

**Reprezentacija (preporuka — ODLUKA ZA POTVRDU).** `Part.Machine : MachineProfile` (vrijednosni snapshot odabran pri klasifikaciji), analogno današnjem `ProjectDocument.Machine`. Razlozi:
- **Round-trip trivijalan** — svaki Part serijalizira svoj `MachineProfile` kao i ostala polja; nema resolver-seama.
- **Poklapa se s postojećim modelom** — `Document.Machine` je već puni `MachineProfile`; migracija je čista kopija vrijednosti.
- **Više strojeva po JOB-u „samo radi"** — svaki Part nosi svoj profil, bez normalizacije.

*Razmotrena alternativa:* `Part.MachineProfileId` (Guid) + rezolucija iz biblioteke strojeva pri uporabi. Odbačena za MVP jer uvodi resolver-seam i rizik od siročadi (obrisan profil), a dobitak (žива veza s bibliotekom strojeva) nije potreban u ovom opsegu.

**Zaključano:** `Part.Machine` je jedini autoritet. `ProjectDocument.Machine` nakon migracije **nije** proizvodni autoritet (vidi §9).

---

## 3. Manufacturing Group derivacija

Manufacturing Group je **izvedena**, ne zaseban spremljeni entitet:

```
Manufacturing Group  =  (Machine, Material, Thickness)
```

- **`Quantity` NIJE dio MG ključa** — to je proizvodni podatak Parta, ne klasifikacija.
- Grupe se računaju iz Partova posla (za budući Nesting po grupi); ovdje se NE gradi nesting.

Primjer:

```
JOB 2026-015
  P01  Everlast / S235JR / 2 mm ─┐
  P02  Everlast / S235JR / 2 mm ─┴─ GROUP 1
  P03  Parkside / S235JR / 2 mm ─── GROUP 2
  P04  Parkside / INOX   / 3 mm ─── GROUP 3
```

Više strojeva u jednom JOB-u je **potpuno legitimno** i zaključana proizvodna odluka.

---

## 4. Import dijalog i batch default

Pri „Dodaj DXF" (jedan ili više fajlova) otvara se dijalog:

```
DODAJ DXF
  Stroj:      [ Everlast ▼ ]
  Materijal:  [ S235JR   ▼ ]
  Debljina:   [ 2.0 mm   ▼ ]
  Količina:   [ 1        ]
                         [ UVEZI ]
```

- Vrijednosti su **BATCH DEFAULT** za sve DXF-ove tog uvoza — **ne zaključane**.
- Svaki uvezeni Part stiže **klasificiran** tim vrijednostima.
- Uvoz 5 komada istog materijala/debljine → svi klasificirani odjednom; iznimke se koriguju kasnije u Properties.

Dijalog je **jedna dodatna interakcija po batchu**, ne po dijelu.

---

## 5. Kako se određuju početne vrijednosti (defaulti)

Predložene vrijednosti u dijalogu, po prioritetu:

1. **Zadnje korištene** import vrijednosti u ovom poslu/sesiji.
2. **Strojevi već prisutni na Partovima** posla (za izbor stroja) + biblioteka strojeva.
3. **Default iz biblioteke** (materijal/debljina iz poznatih; stroj — prvi/označeni).
4. Za potpuno nov, prazan posao: legacy `Document.Machine` smije poslužiti samo kao **seed** početnog prijedloga (nikad kao autoritet).

Cilj: u tipičnom poslu (isti lim) korisnik samo potvrdi ponuđeno i klikne UVEZI.

---

## 6. Per-part override u Properties

Properties izlaže **Machine · Material · Thickness · Quantity** kao urediva polja (Machine je novo na toj razini — dosad je bio Document-level).

**Semantika promjene (prema gate-ovima, NE doslovno „auto-regeneracija"):**
- **Machine** promijenjen → postojeća tehnologija nekompatibilna → **G2 ⚠**, Toolpath/G-code ⚠, Ready ❌.
- **Material** promijenjen → profil može postati nekompatibilan → **G2 ⚠** ako više ne odgovara.
- **Thickness** promijenjen → isto (G2 ⚠ ako više ne odgovara).
- **Quantity** → NIJE dio Manufacturing Group ključa; **ne mijenja** tehnologiju ni toolpath pojedinačnog komada (relevantno za kasnije grupiranje/proizvodnu obradu).

**Nijedna klasifikacijska promjena NE smije tiho „popraviti" tehnologiju automatskom izmjenom snapshota** (copy-semantics ostaje). Properties je **korektivni / napredni editor**, ne obavezna stanica u sretnom toku.

### 6.1 Materijal se bira iz POZNATOG skupa (ne slobodan unos)

Da se izbjegne pogrešno pogađanje točnog naziva materijala (uzrok „prazne liste tehnologija"), `Material` NIJE slobodan tekst nego **padajući izbornik distinktnih materijala prisutnih u biblioteci tehnologija** (`ITechnologyRepository` → distinct `Material`). Primjer liste: „čelik", „Čelik", „Alu", „aluminij", „inox", „316L". 

- Ako željeni materijal **nije na listi**, prvo se mora **napraviti tehnologija baš za taj materijal** (u biblioteci) da se pojavi. 
- Time svaka klasifikacija materijala **odgovara barem jednom profilu** — nema siročadi ni krivog upisa, i lookup uvijek može naći kandidata (uz podudarnu debljinu + stroj).
- Vrijedi i za **Properties editor** i za **import dijalog** (isti izvor materijala).
- **Analogno** kasnije za debljinu (skup debljina iz biblioteke); stroj je već iz biblioteke strojeva (§6/korak 6).

---

## 7. Single Part — autoritet čitanja

- `SinglePartViewModel` čita stroj **isključivo iz `Part.Machine`** — **nikad `Document.Machine`**.
- **G3** (materijal + debljina + stroj) i **TechnologyProfileLookup** koriste `Part.Machine.Id`.
- Postprocesor pri izvozu koristi `Part.Machine.PostProcessorId`.

> ⚠ **REVIDIRANO ADR-034:** donji odlomak („promjena stroja invalidira tehnologiju") je POGREŠAN. Stroj (kontroler) je neovisan o tehnologiji (plazma-izvor). Ispravno: promjena `Part.Machine` **NE** invalidira tehnologiju ni toolpath — invalidira samo **G-kod/izvoz** (novi postprocesor). Kompatibilnost/G2 se provjerava po **Material + Thickness** (bez stroja). Vidi ADR-034.

**Dirty — promjena stroja INVALIDIRA tehnologiju (odluka, ADR-031 §2).** Profil može sadržavati machine/postprocessor-ovisne parametre, pa nakon promjene `Part.Machine` postojeći `TechnologySettings` snapshot **više nije kompatibilna tehnologija** za novu klasifikaciju. Zabranjeno je stanje:

```
Part.Machine = Parkside  +  TechnologySettings iz Everlasta  +  Toolpath iz Everlasta  +  Ready ✓
```

Zato promjena `Part.Machine`:
- čini postojeći `TechnologySettings` snapshot **nekompatibilnim** dok se tehnologija **eksplicitno ponovno ne primijeni**;
- **ne mijenja automatski** snapshot (copy-semantics ostaje — živa biblioteka ≠ promjena posla);
- prlja **Toolpath** i **G-code**; **Ready for G-code pada** dok se ne primijeni odgovarajući profil i ponovno izračuna putanja;
- nudi novi profil za novi stroj, ali čeka svjesni `Apply`.

Tok: `Machine promjena → tehnologija nekompatibilna (⚠) → Apply novog profila → nova TechnologySettings → Toolpath ⚠ → Kreiraj putanju → G-code ⚠→✓`. Nikad automatski `Machine → stara tehnologija → G-code`.

**Precizacija G2 (ADR-032 §4 — bez novog gatea).** G2 se ne mijenja u pipeline, samo se semantika izoštrava: **G2 = postoji AKTUALAN/KOMPATIBILAN `TechnologySettings` snapshot za trenutni `(Machine, Material, Thickness)`** — ne samo „snapshot postoji". Time promjena stroja obara G2 dok se ne primijeni odgovarajući profil.

---

## 8. Persistencija

- `Part.Machine` se serijalizira u `ProjectDocument` (System.Text.Json), kao ostala Part polja.
- `Document.Machine` **ostaje u modelu samo kao legacy**, s TOČNO dvije dopuštene uloge i strogo zabranjenima:

```
Document.Machine
  ├── migration source  (§9)
  └── import default/seed  (§5)

  NIKAD: lookup · G-code · toolpath · Ready gate · Single Part proizvodna logika
```

Nema dva autoriteta. Potpuno uklanjanje `Document.Machine` odgađa se za zaseban migration/cleanup ADR (bez razloga dirati kompatibilnost sada).

---

## 9. Migracija postojećih projekata

Pri otvaranju starog projekta:

```
stari JOB:  Document.Machine = Everlast
      ↓ migracija (za svaki Part bez Machine)
      Part.Machine = Everlast   (kopija vrijednosti)
```

- Migracija je **idempotentna**: ponovni Open ne dira već migrirane Partove.
- Nakon migracije **ne smije** postojati stanje u kojem jedan servis čita `Part.Machine`, a drugi `Document.Machine` — **svi proizvodni servisi čitaju `Part.Machine`**.
- Zabranjena je **implicitna normalizacija** na jedan stroj: JOB koji nakon migracije/uređivanja ima više strojeva mora ostati takav.

---

## 10. Što ako stroj nije zadan

- Part bez stroja (prazna biblioteka pri uvozu, ili obrisan izvor): `Part.Machine = null`.
- **G3 pada** → Single Part **nije spremno**, jasno prikazuje „Nedostaje stroj".
- **Nema tihe pretpostavke** stroja i **nema fallbacka** na `Document.Machine` u proizvodnji.

**Odluka (obaveznost stroja pri uvozu):** ako biblioteka strojeva ima **bar jedan** profil → **stroj je obavezan** za `UVEZI`; bez odabranog stroja dijalog blokira uvoz uz „⚠ Odaberi stroj prije uvoza". Razlog: ADR-033 postoji da Single Part više NE zahtijeva Properties; dopuštanje uvoza bez stroja vratilo bi stražnja vrata prema starom toku (uvezi → idi u Properties). **Iznimka:** ako je biblioteka strojeva **potpuno prazna** → dopušta se uvoz bez stroja (`Part.Machine = null`) — to je legitimno stanje konfiguracije, ne preskakanje klasifikacije; korisnik stroj postavi kad ga kreira.

### 10.1 NALAZ (E1b-3, 2026-09-26) — učitavanje projekta ipak materijalizira default stroj

Gornja tvrdnja „nema tihe pretpostavke stroja i nema fallbacka na `Document.Machine`" **ne vrijedi na putu učitavanja projekta.** Utvrđeno čitanjem koda, povodom pada testa `DioBezStroja_NemaStanja`:

- `JobViewModel.LoadDocument` bezuvjetno pokreće `PartMachineMigration.Apply`.
- Ta migracija svakom dijelu kojemu je `Machine is null` upisuje `part with { Machine = document.Machine }`.
- `ProjectDocument.Machine` **nije nullable** — ima default `new MachineProfile { Name = "Nepoznat stroj", … }`.

Dakle dio učitan kroz `LoadDocument` **nikada** nema `Machine == null`; dobije snimak „Nepoznat stroj". Iznimka iz §191 (prazna biblioteka → `Part.Machine = null`) preživi uvoz, ali **ne preživi prvo spremanje i otvaranje projekta**.

**Posljedica na E1b-3 (prikaz stanja snimka):** taj snimak nije ni u jednoj biblioteci, pa `MachineApplication.Resolve` vraća `Unknown`. Time dva semantički različita slučaja završavaju u istom stanju i dobivaju istu poruku sučelja:

| stvarni slučaj | stanje | poruka koju korisnik vidi |
|---|---|---|
| nikad klasificiran | `Unknown` | „Stroj iz projekta više ne postoji u biblioteci." |
| klasificiran, profil poslije obrisan | `Unknown` | ista |

Za prvi slučaj poruka **laže o uzroku** — stroj nikad nije ni bio odabran, nije nestao.

**Odluka: zasad se NE popravlja.** `MachineApplication.Resolve` je ispravan (`MachineApplicationTests.BezStroja_NemaStanja` je zelen za `Machine == null`); netočna je bila pretpostavka da se do tog stanja dolazi ovim putem. Model stanja (`Current`/`Stale`/`Unknown`) iz E1b-1 ostaje nepromijenjen — četvrto stanje (`Unclassified`) nije uvedeno jer bi proširilo E1b-3 i otvorilo zaključanu odluku.

**Uvjet za svakoga tko ovo bude dirao:** identitet default profila „Nepoznat stroj" **NIJE utvrđen**. Ne pretpostavljati da mu je `Id` stabilan između instanci ili round-tripa. Prvi korak svakog popravka je utvrditi taj identitet i popisati sva mjesta koja se na njega oslanjaju — tek onda mijenjati ponašanje.

Ugovor kakav danas jest zaključan je testom `MachineStateDisplayTests.DioBezStroja_MigracijaMuDaSnimak_PaJeUnknown`.

---

## 11. UX i 2–3 klika

Ciljani sretni tok:

```
Dodaj DXF (klasificiraj batch)  →  odaberi poziciju  →  profil predložen
   →  Primijeni  →  Kreiraj putanju  →  🟢 Ready  →  Izvezi G-code
```

Bez ijednog odlaska u Properties u tipičnom slučaju. Properties služi samo za iznimke/korekcije.

---

## 12. Granice ADR-a / što se NE dira

**NE mijenja se:**
- ADR-031 lookup — i dalje `(machine, material, thickness)`.
- ADR-032 pipeline — Layout / hard-gate / Ready / dirty / placement invariant.
- Generator putanje, postprocesor, PausePolicy, TechnologySettings, ADR-031 copy-semantics.
- Fingerprint semantika (osim što `Part.Machine` ulazi u ključ ondje gdje već ulaze materijal/debljina/stroj za klasifikaciju).

**NE uvodi se:** nesting, automatska rotacija, slobodni kut, nove tehnologije/parametri.

---

## 13. Redoslijed implementacije (nakon prihvaćanja)

1. **Domena:** `Part.Machine` + persistencija (round-trip) + migracija (`Document.Machine` → `Part.Machine`) + testovi (uklj. obaveznu invarijantu iz §14).
2. **Import UX:** dijalog (VM + XAML) s batch defaultom i predloženim vrijednostima (§5).
3. **Single Part:** čitanje stroja iz `Part.Machine` (zamjena `Document.Machine`).
4. **Properties:** Machine kao urediva korekcija (uz Material/Thickness/Quantity).
5. Build-gate + ručni smoke: uvoz više DXF-ova s različitim strojevima → save/load → svaki zadržava svoj stroj.

---

## 14. Zaključane odluke i invarijante (za ACCEPTED)

- `Machine + Material + Thickness` = klasifikacija potrebna za TechnologyProfile lookup.
- `Quantity` je podatak Parta, ali **nije** dio Manufacturing Group ključa.
- Više strojeva u jednom JOB-u je legitimno i podržano.
- Import vrijednosti su **batch default**, ne zaključane vrijednosti.
- Properties ostaje **korektivni editor**, ne obavezna stanica.
- Single Part **nikad** ne ide po `Document.Machine`.
- ADR-031 lookup se **ne mijenja**.
- ADR-032 pipeline se **ne mijenja**.
- Nema promjene generatora, postprocesora ni PausePolicy.
- `Part.Machine` je **jedini** proizvodni autoritet stroja; `Document.Machine` nakon migracije **nije** proizvodni autoritet i nijedan servis ne čita oba izvora.
- **Promjena `Part.Machine` invalidira** tehnologiju (G2 nekompatibilan), Toolpath i G-code; Ready pada dok se eksplicitno ne primijeni odgovarajući profil i ponovno izračuna putanja. Snapshot se NE mijenja automatski.
- **Stroj je obavezan pri uvozu** kad biblioteka strojeva nije prazna (§10); prazna biblioteka je jedina iznimka.

**Obavezna invarijanta (test):** nakon migracije i **save/load**, svaki Part zadržava svoj `Machine`, neovisno o eventualnoj staroj vrijednosti `Document.Machine`. JOB s više strojeva (npr. P01/P02 Everlast, P03/P04 Parkside) mora preživjeti round-trip **bez implicitne normalizacije** na jedan stroj.

---

## 15. Riješena pitanja (ACCEPTED)

1. **§2 reprezentacija:** `Part.Machine : MachineProfile` — **vrijednosni snapshot**. Bez `MachineProfileId` + resolvera u ovom MVP-u (izbjegava problem životnog ciklusa profila stroja). Ista filozofija kao TechnologyProfile: što je potrebno za reprodukciju posla sprema se uz Part.
2. **§10 obaveznost stroja:** stroj **obavezan** za `UVEZI` ako biblioteka strojeva nije prazna; prazna biblioteka je jedina iznimka (dopušten `Part.Machine = null`).
3. **`Document.Machine`:** ostaje kao **legacy seed / migracijski izvor**; nije proizvodni autoritet. Potpuno uklanjanje odgađa se za zaseban migration/cleanup ADR.
