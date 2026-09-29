# N5.4 S7 — ishod za dio bez jednoznačnog NFP obrisa (pregled opcija, bez koda)

Status: **ZAKLJUČANO** — odluka u §4. Pregled opcija (§0–§3) ostaje kao obrazloženje.

---

## 0. Činjenice iz postojećeg modela koje ograničavaju izbor

1. **Kada nastaje `UnresolvedPartIds`.** `FromContours` vraća `null` kad dio:
   - ima **više vanjskih kontura** (više tijela), ili
   - ima vanjsku konturu čiji je obris **degeneriran** (manje od 3 točke nakon tessellacije, ili
     napuhivanje ne vrati prsten).

   Dio **bez ijednog segmenta** ne stiže do S7: VM ga zaustavlja ranije, prije `Task.Run`, kao
   `PieceDoesNotFit` s tekstom „nema mjerljivu geometriju" (`NestingViewModel`, rana provjera). Taj
   slučaj S7 ne dira.
2. **Row takve dijelove danas slaže.** Dio s više tijela ima gabarit (`PlacementOrientation.Bounds`)
   i Row ga slaže po okviru. Dakle NFP strategija bi bez ikakve odluke odbila lim koji Row prihvaća.
3. **N1 ugovor je o ovome već nešto rekao** (`INestingGeometryService.Resolve`): za dio s više tijela
   vraća se `null` „namjerno odbijen umjesto da se uzme najveće tijelo … Pozivatelj tada ostaje na
   **okviru**, što je lošije slaganje ali nije neispravno". Ta rečenica je napisana prije N5.4 i nikad
   nije provedena; ali je postojeći zapisani stav.
4. **Semantika postojećih ishoda (doslovno iz koda):**
   - `PieceDoesNotFit` — „Jedan komad ne stane ni na prazan lim, u nijednoj dopuštenoj orijentaciji.
     TRAJNO nemoguće: operater mora promijeniti lim, marginu ili dopuštene rotacije."
   - `CannotArrangeAll` — „Svi komadi pojedinačno stanu, ali ne svi zajedno."
   - `Cancelled`, `Stale` — **ishodi operacije**, ne raspoređivača (dodani u N5.4 kao članovi
     `SheetArrangeOperationOutcome`, bez člana u `SheetArrangeOutcome`).
5. **Dva odvojena događaja** koja S7 ne smije spojiti:
   - **(N) ne možemo napraviti NFP** za dio — svojstvo geometrije + izabrane izvedbe;
   - **(S) dio geometrijski ne stane** — svojstvo dijela + lima + rotacija, neovisno o izvedbi.

---

## 1. Opcije

### A — `PieceDoesNotFit` (VM, s vlastitim tekstom)

| | |
|---|---|
| 1. lim / placementi | ništa se ne mijenja |
| 2. operater vidi | npr. „Pozicija X: dio ima više tijela — NFP raspored ga ne podržava." |
| 3. undo / commit | nema commita, nema koraka povijesti |
| 4. uklapanje | koristi postojeći član; **treći** uzrok pod istim enumom (uz „dio obrisan" i „nema mjerljivu geometriju") — VM komentar već kaže da je to „kandidat za vlastiti ishod" |
| 5. NFP ugovor / 4.4 | pretraga nikad ne vidi neriješen dio; skup ostaje potpun |
| 6. trajan / tehnički | predstavljen kao trajan poslovni ishod |
| 7a. više tijela | odbijen dio koji Row slaže |
| 7b. degeneriran | odbijen; poruka ne kaže što je s geometrijom |

**Spaja (N) i (S):** enum kaže „ne stane — promijeni lim, marginu ili rotacije", a nijedno od toga
problem ne rješava. Tekst to ispravlja, ali ishod koji čita kod (i testovi) laže.

### B — `CannotArrangeAll`

| | |
|---|---|
| 1–3 | kao A |
| 4. uklapanje | **proturječi definiciji** — „svi pojedinačno stanu" ovdje nije utvrđeno |
| 5–7 | kao A |

Spaja (N) s kolektivnim neuspjehom. Naveden samo zato da bude izričito odbačen po definiciji.

### C — novi član `SheetArrangeOperationOutcome` (ishod operacije, npr. „geometrija nije podržana za NFP")

| | |
|---|---|
| 1. lim / placementi | ništa se ne mijenja |
| 2. operater vidi | tekst koji imenuje poziciju/dio i uzrok (više tijela / neispravan obris) i što može: popraviti DXF ili izabrati gabaritni raspored |
| 3. undo / commit | nema commita, nema koraka povijesti |
| 4. uklapanje | **isti obrazac kao `Cancelled` i `Stale`**: proizvodi ga operacija (VM, u već postojećoj točki nakon `ResolveVariants`), nema člana u `SheetArrangeOutcome` jer ga raspoređivač ne može proizvesti. `PieceDoesNotFit` / `CannotArrangeAll` ostaju čisti |
| 5. NFP ugovor / 4.4 | pretraga nikad ne vidi neriješen dio; 4.4 ne zna za S7 |
| 6. trajan / tehnički | trajan **za ovu izvedbu i ovu geometriju** — nije greška koda; mijenja se tek promjenom geometrije ili strategije |
| 7a. više tijela | odbijen, ali s istinitim razlogom; Row ga i dalje slaže → **razlika u ponašanju dviju izvedbi istog ugovora** ostaje vidljiva operateru |
| 7b. degeneriran | odbijen s istinitim razlogom |

Razdvaja (N) od (S). Cijena: jedna nova enum vrijednost i jedan tekst; nema novog mehanizma.

### D — dio ostaje „na okviru" (provedba N1 rečenice)

Neriješen dio dobiva NFP varijantu iz **napuhanog sirovog orijentiranog okvira** umjesto iz obrisa.

| | |
|---|---|
| 1. lim / placementi | raspored se normalno izračuna; taj dio je slagan kao pravokutnik |
| 2. operater vidi | uspjeh, i — **ako se tako odluči** — napomenu da je N dijelova složeno po okviru |
| 3. undo / commit | normalan commit, jedan korak povijesti |
| 4. uklapanje | nema novog ishoda; (S) se nakon toga utvrđuje normalno, preko IFP-a, kao za sve ostale |
| 5. NFP ugovor / 4.4 | `UnresolvedPartIds` za ove slučajeve **nestaje**; pretraga vidi samo potpune varijante. Mijenja se producent (faza varijanti dobiva drugi izvor obrisa) i identitet varijante (otisak mora razlikovati obris od okvira) |
| 6. trajan / tehnički | nije neuspjeh — degradacija gustoće, ispravna geometrijski |
| 7a. više tijela | slaže se kao Row: **ista izvedba ugovora za taj dio** |
| 7b. degeneriran | također se slaže po okviru — ali to može **sakriti neispravnu geometriju** koja bi inače bila signal operateru |

Razdvaja (N) od (S) tako da (N) ne postoji kao neuspjeh. Cijena: novi put u producentu i pitanje
treba li degradaciju prikazati.

### E — privremena `NotSupportedException` (današnje stanje nakon 4.3)

Samo za potpunost: odluka S7 postoji upravo da ovo nestane. Dostižno je stvarnim DXF-om s više
tijela čim se u 4.4 registrira NFP strategija, pa nije prihvatljivo kao konačno.

---

## 2. Razdvajanje (N) i (S) po opcijama

| opcija | (N) „nema NFP-a" | (S) „ne stane" |
|---|---|---|
| A | prijavljen kao (S) | (S) |
| B | prijavljen kao kolektivni neuspjeh | (S) |
| C | **vlastiti ishod** | (S), nepromijenjen |
| D | **ne nastaje** — zamijenjen okvirom | (S), utvrđen normalno |
| E | iznimka | (S) |

---

## 3. Arhitektonski smjer (bez rangiranja)

Postojeći model čuvaju **dvije** opcije, svaka na svojoj osi:

- **C** čuva **model ishoda**. Isti obrazac kao `Cancelled`/`Stale` (ishod operacije, ne
  raspoređivača), ne mijenja značenje `PieceDoesNotFit` ni `CannotArrangeAll`, ne dira producent ni
  pretragu. (N) i (S) ostaju strogo razdvojeni. Nedostatak: NFP odbija ono što Row slaže.
- **D** čuva **zapisani N1 stav** („ostaje na okviru — lošije, ali ispravno") i jednakost ponašanja s
  Row-om za dio s više tijela. Nedostatak: mijenja producent i identitet varijante, i za degenerirani
  obris može prešutjeti signal o neispravnoj geometriji.

A i B ne čuvaju model: oba mijenjaju značenje postojećeg ishoda. E je privremen po definiciji.

**Dva pitanja koja S7 mora eksplicitno odgovoriti:**

1. Je li za **više tijela** ispravno ponašanje „ne podržano" (C) ili „po okviru, kao Row" (D)?
2. Vrijedi li isti odgovor za **degenerirani obris**, ili je to drugi slučaj (geometrija je vjerojatno
   neispravna, pa je signal vrjedniji od gustoće)?

Ako su odgovori različiti, S7 je kombinacija — ali tada **svaki slučaj ima jedan ishod**, i to se
zapisuje u odluku, a ne izvodi iz praktičnosti.

---

## 4. ODLUKA S7 (zaključano)

S7 **nije jedna odluka za sve** — slučajevi se razdvajaju:

| slučaj | ponašanje | ishod |
|---|---|---|
| **više vanjskih tijela** | **D** — okvir (AABB) umjesto obrisa, kao Row; NFP gdje postoji | normalan raspored, commit, jedan korak povijesti |
| **degeneriran obris** | **C** — operacija se prekida prije commita | **novi ishod operacije**, u rangu `Cancelled`/`Stale` |
| **nema segmenata** | nije S7 | postojeći VM `PieceDoesNotFit` („nema mjerljivu geometriju") |

**Obrazloženje:**

- Više tijela nije greška geometrije: geometrija postoji i AABB je obuhvaća; samo NFP reprezentacija
  ne može jednoznačno predstaviti takav dio. To je izravno zapisani N1 stav („ostaje na okviru —
  lošije, ali ispravno"). Nema razloga operaciju pretvarati u neuspjeh.
- Degeneriran obris je signal da za dio nema valjane geometrijske osnove za slaganje. Okvir bi
  tehnički problem pretvorio u naizgled valjan raspored. Ali to **nije** `PieceDoesNotFit` — dio možda
  savršeno stane; nema valjane geometrije za ovu operaciju.
- `PieceDoesNotFit` i `CannotArrangeAll` ostaju značenjski netaknuti.

**Naziv novog ishoda se NE izmišlja ovdje** — zaključava se prema postojećem obrascu
`SheetArrangeOperationOutcome` (engleske imenice, PascalCase: `InvalidSheet`, `Cancelled`, `Stale`, …)
u dizajnu 4.4, s dokumentacijskim komentarom istog oblika kao `Cancelled`/`Stale` (proizvodi ga
isključivo operacija, nije član `SheetArrangeOutcome`).

### 4.1 Posljedice za 4.4 — činjenice iz koda koje dizajn mora riješiti

1. **Današnji ugovor ne razlikuje ta dva slučaja.** `INestingGeometryService.FromContours` vraća isti
   `null` za „više tijela" i za „degeneriran obris" (`NestingGeometryService.Build`). Odluka S7 zato
   **traži izmjenu ugovora** geometrijskog servisa ili producenta, tako da uzrok bude poznat — inače
   se ne može provesti.
2. **Fallback treba izričit identitet i put.** `PreparedNfpSet` danas namjerno nema varijantu za
   neriješen dio. Varijanta po okviru mora:
   - biti napuhana za razmak/2 (međudijelni NFP), dok IFP i dalje ide iz sirovog `OrientedBounds`
     (odluka A) — isto kao za sve ostale dijelove;
   - imati otisak geometrije **različit** od otiska obrisa (keš po otisku, N5.4 §0), da okvir i obris
     istog dijela nikad ne dijele NFP;
   - nastati u fazi varijanti, tako da `PreparedNfpSet` ostane potpun i nikad djelomičan.
3. **Degenerirani slučaj ostaje u postojećoj točki odluke** (VM, nakon `ResolveVariants`, nakon
   provjera zastarjelosti) — tamo gdje je danas privremena `NotSupportedException`, koja time nestaje.
4. **Otvoreno za dizajn 4.4:** vidi li operater da je dio složen po okviru (napomena u statusu uspjeha)
   — odluka o prikazu, ne o ishodu.

### 4.2 Dopuna nakon inventara 4.4 (zaključano: I1, I2)

**I1 — „nema vanjske konture" je degenerirani slučaj.** Nema valjanog tijela koje bi okvir
predstavljao; kod više `Outer` kontura geometrija postoji, pa je okvir smislen, kod nula ne.

| geometrijsko stanje | ponašanje |
|---|---|
| točno 1 `Outer`, valjan obris | NFP varijanta |
| > 1 `Outer` | okvirna varijanta (AABB) |
| 0 `Outer` | novi degenerirani ishod operacije |
| degeneracija tessellacije / napuhivanja | novi degenerirani ishod operacije |
| 0 segmenata ukupno | postojeći `PieceDoesNotFit`, prije S7 |

**I2 — `FromContours` vraća rezultat s razlogom**, ne „poligon ili `null`". Razlog je semantički
minimalan — tri stanja, ne katalog kvarova: *valjan jedan obris* → NFP varijanta; *više vanjskih
kontura* → okvirna varijanta; *nema valjanog obrisa* → neriješeno (S7). Pravilo ostaje u
geometrijskom servisu; Core ga ne ponavlja, i nema drugog poziva koji bi se morao sinkronizirati.
