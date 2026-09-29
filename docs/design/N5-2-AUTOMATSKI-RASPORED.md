# N5.2 — Operacija „Automatski rasporedi otvoreni lim"

Dizajn operacije, **bez koda i bez NFP-a**. Algoritam rasporeda nije predmet ovog dokumenta —
predmet je granica: što ulazi, što izlazi, što se ne smije dogoditi, i kako se rezultat predaje
postojećoj infrastrukturi.

Podloga: inventar N5.2 (ovaj razgovor), `N5-DEFINICIJE.md`, `ZAKLJUCAK-N4.md`.

---

## 0. Napetost u specifikaciji koju treba razriješiti prije §1

Zadano je dvoje što se ne može oboje održati:

- ulaz uključuje **„dostupne dijelove/komade koji pripadaju tom limu"**;
- izlaz **ne smije dodati ni izgubiti `PartId`**, ni promijeniti broj komada.

Ako su dostupni dijelovi ulaz, operacija smije dodavati komade na lim — a to je zabranjeno
drugim pravilom. Dvije su moguće operacije i nisu ista stvar:

| operacija | ulaz | mijenja broj komada |
|---|---|---|
| **PRESLOŽI** — ono što već stoji na limu | postojeći placementi | ne |
| **NAPUNI** — dodaj s liste dok ima mjesta | placementi + dostupni komadi | da |

**Ovaj dokument definira PRESLOŽI**, jer je to ono što pravilo o istom skupu opisuje, i jer je
to uže. „Napuni lim" je legitimna zasebna operacija (i vjerojatno ona koju operater češće
želi), ali traži vlastiti ugovor: odakle dolazi lista, u kojem redoslijedu, i što kad ne stane
sve. To nije N5.2.

> Ako je namjera bila NAPUNI, §1–§5 se mijenjaju i dokument treba prepisati. Zato ovo stoji prvo.

---

## 1. Operacija

**„Automatski rasporedi otvoreni lim"** — eksplicitna naredba operatera nad jednim limom.

Ne cijeli projekt, ne zaliha, ne više limova. Obrazac je već u kodu: `ApplyCutOrderStrategy`
razriješi strategiju, pozove je, **provjeri da je vratila isti skup**, i preda kroz jedan
`ReplaceSheet`. Ova operacija je isto, s drugom vrstom strategije.

### Ulaz

- postojeći `NestedSheet` (isti objekt, isti `Id`);
- njegovi postojeći `Placement`-i;
- korisna ploha lima: dimenzije iz `SheetStock` (autoritet je zaliha, ne kopija na limu) umanjene
  za `NestingProfile.MarginFromEdge` po strani;
- `NestingProfile.SpacingBetweenParts` kao **ukupan** razmak između dva komada;
- `NestingProfile.AllowedRotations` kao diskretan skup dopuštenih rotacija;
- geometrija svakog dijela — u ovoj fazi dovoljan je **gabarit** (`Aabb`), jer algoritam još nije
  NFP.

### Izlaz

Nova lista `Placement` za **isti** `NestedSheet.Id`.

Netaknuto ostaje sve ostalo na limu: `MachineId`, `WorkOrigin`, `CutOrderStrategyId`,
`SheetStockId`, `Id`. Lim se ne stvara, ne briše i ne prespaja.

### Što više NIJE ulaz

`SpacingBetweenParts` iz profila zamjenjuje hardkodirani `NestingViewModel.PlacementGapMm = 10.0`
**samo za ovu operaciju**. Ručni `NextFreePosition` se u N5.2 ne dira — to je N5.3. Time u N5.2
privremeno postoje dvije vrijednosti razmaka, jedna u naredbi i jedna u ručnom dodavanju, i to
je svjesno: mijenjati oboje u istom koraku znači mijenjati ponašanje geste koju operater
koristi svaki dan, bez zasebnog smoke testa.

---

## 2. Undo — postojeća infrastruktura, bez ijednog novog pojma

```
auto raspored → ReplaceSheet(layout, sheet with { Placements = … },
                             countsChanged: false, commitPath: true,
                             description: "Automatski raspored lima")
             → _job.NotifyEditedWithoutReprocess(description)
             → UndoCoordinator snima CIJELI dokument
```

Undo je snapshot dokumenta, ne command s inverzom. Zato je promjena **bilo koje veličine jedan
korak**, i nikakav command, transaction, `AutoNestingLayout` ni novi undo mehanizam nije potreban.

`countsChanged: false` — broj komada na limu se ne mijenja (§4), pa traka ne treba obnovu.
`commitPath: true` — raspored je potvrđen, putanja lima se preračunava jednom.

**Neuspjeh ne dolazi do ovdje.** `ReplaceSheet` se zove isključivo za potpun i provjeren rezultat
(§5), pa neuspjela naredba ne stvara korak povijesti — ni prazan.

**Naziv koraka povijesti:** `Automatski raspored lima`. Nastaje na mjestu geste, kao i svi
ostali opisi.

---

## 3. `LockedByUser` — ugovor NE ovisi o njemu

Polje postoji u modelu, jedini čitač je nespojeni `NestingService`, **pisača i UI-ja nema**.

Za N5.2: **svi postojeći placementi na otvorenom limu su kandidati za raspoređivanje.** Ugovor
glasi „ništa nije zaključano", i to je izgovoreno, ne prešućeno.

Kad UI dobije zaključavanje, ugovor se **proširuje**: zaključani placementi postaju nepomične
prepreke i izuzeti su iz raspoređivanja. To je zasebna odluka sa zasebnim testom, a ne implicitna
semantika današnjeg mrtvog polja.

---

## 4. „Isti skup" — obavezna zaštita, i strože od zadanog

Zadana je provjera nad **multisetom** `PartId` (ne `Distinct()`, jer duplikati postoje).
Predlažem strože: provjera nad **multisetom `Placement.Id`**.

Razlog nije čistoća nego dva konkretna posljedka:

- **selekcija** (`_selected`) drži `Placement.Id`; da raspored vrati nove objekte s novim Id-evima,
  odabir bi nakon naredbe nestao bez objašnjenja;
- **redoslijed reza** je redoslijed liste, i vezan je na te iste objekte.

Multiset `Placement.Id` **implicira** multiset `PartId`, pa je zadana zaštita time pokrivena.
Operacija dakle vraća **iste placemente s promijenjenim položajem**, ne nove placemente.

### Smije mijenjati

- `Position`
- `RotationDegrees` — samo vrijednosti iz `AllowedRotations`
- `Mirror` — samo ako je zrcaljenje dopuštena orijentacija; u V1 **nije**, jer profil nema polje
  za to i `AllowedRotations` govori samo o rotaciji
- `BoundingBox` — izvedena vrijednost, mora slijediti novi položaj

### Ne smije

dodati ni izgubiti `Placement.Id` ili `PartId` · promijeniti broj komada · promijeniti `SheetId` ·
stvoriti lim · dirati `Id`, `SheetStockId`, `MachineId`, `WorkOrigin`, `CutOrderStrategyId` ·
postavljati `LockedByUser` · dirati `Status` (§5).

Ako provjera padne — **ne mijenja se ništa**, po uzoru na `ApplyCutOrderStrategy`. Tiho izgubljen
ili udvostručen komad je gora greška od naredbe koja nije odradila.

---

## 5. Kad nema dovoljno mjesta — ALL-OR-NOTHING

Operacija je **transakcijska**: ako se za bilo koji postojeći placement ne može naći valjana nova
pozicija, **djelomični rezultat se ne predaje** i `ReplaceSheet` se ne zove. Postojeći layout
ostaje bit-za-bit netaknut.

### Zašto djelomični rezultat nije blaža varijanta nego greška

Prva verzija ovog odjeljka glasila je „komadi koji ne stanu ostaju na svojim dosadašnjim
položajima". To je **neispravno**, i protuprimjer je jednostavan:

> Na limu su A, B, C. Algoritam presloži A i B, a C ne stane. A i B su smješteni **ne znajući da
> C ostaje gdje je bio** — jer C nije bio prepreka u njihovom izračunu. Rezultat može imati
> preklapanje, ili C može stajati na mjestu koje algoritam nije uzeo u obzir.

Djelomična primjena dakle proizvodi layout koji nijedan dio sustava nije provjerio. Očuvan
multiset `Placement.Id` to ne spašava — invariant o identitetima ne kaže ništa o valjanosti
položaja.

### Undo nije zaštita od lošeg rezultata

Snapshot čini promjenu poništivom, ali ne čini je ispravnom. Operacija mora imati transakcijsku
semantiku **sama**, neovisno o tome što povijest postoji. Ovo je opće pravilo, ne detalj ove
operacije.

### Što operacija vraća

Ishod je razlučiv, ne puko „nije uspjelo":

- **uspjeh** — nova lista placementa, predaje se kroz `ReplaceSheet`;
- **nije moguće rasporediti sve** — koliko ih je ostalo bez valjane pozicije, i razlog ako ga
  algoritam može dati (npr. komad ne stane ni na prazan lim — to je drukčija informacija od
  „nema više mjesta");
- layout u oba neuspješna slučaja ostaje netaknut.

### Posljedica: nikakav novi status ne treba

`PlacementStatus.Unplaced` (postoji, koristi se u `SinglePartLayoutFactory`) i `Collision`
(postoji, **ne koristi se nigdje**) ostaju netaknuti. Nema nevidljivog stanja, nema polja koje
`NestingViewModel` ne čita, i nema druge zamke iste vrste kao `LockedByUser`.

---

## 6. Offset gabarita — greška koja se ne smije vratiti

`PlaceOnOpenSheet` nosi popravak prave greške:

```csharp
Position = new Point2(corner.X - box.MinX, corner.Y - box.MinY)
```

uz zapis da su bez toga „komadi uredno na limu prijavljivali izvan lima", jer DXF geometrija ne
počinje u (0,0). **`ShelfNestingStrategy` tu grešku još ima** — postavlja `Position = margin + cursorX`.

Zato je **dio ugovora**, ne detalj izvedbe:

> Algoritam radi u prostoru **gabarita**: odlučuje gdje će pasti `Aabb` komada. `Position` je
> **izvedena** vrijednost — `željeniKut − gabarit.Min`. Algoritam nikada ne vraća `Position`
> izravno.

Time se pitanje „gdje je ishodište dijela" uopće ne postavlja algoritmu, pa ga ne može promašiti.
Ovo je zapisano i za N5.4.

---

## 7. Gdje operacija živi — granica, još ne API

**Ne proširivati `INestingService.Nest(project)`.** Njegova semantika je „iz projekta napravi
kompletan `NestingLayout`"; ova je „na ovom limu presloži njegove placemente". Pet dodatnih
parametara da prva odigra drugu daje stari ugovor s gomilom posebnih slučajeva.

**`ShelfNestingStrategy` ostaje potpuno izvan N5.2** i ne popravlja se da bi je se moglo pozvati.
Ima vlastitu semantiku više limova, troši `Quantity`, generira nove limove, pogrešno tretira
offset gabarita i nije spojena na aktivni UI model. Njezina sudbina je zasebna tema.

Granica koju N5.2 uvodi, izražena semantički:

```
                    adapter na razini layouta
                              ↓
        korisna ploha lima · razmak · dopuštene rotacije
        placementi + razriješena geometrija po dijelu
                              ↓
                   raspoređivač placementa
                              ↓
        isti identiteti placementa + nove transformacije
```

- **jedna operacija**: uzmi opis lima (korisna ploha, razmak, dopuštene rotacije) i postojeće
  placemente → vrati iste placemente s novim položajima;
- **bez pojma projekta, zalihe, stroja i UI-ja** — sve što joj treba dolazi kao ulaz. Identitet
  placementa (`Placement.Id`) **jest** dio ulaza i izlaza, jer se vraćaju isti placementi (§4);
  to nije propuštanje pojma nego njegova svrha;
- **deterministična**: isti ulaz, isti izlaz, uključujući redoslijed liste;
- **transakcijska** (§5): ili potpun rezultat, ili nikakav;
- **zamjenjiva izvedba**: gabaritni raspored u N5.2, NFP u N5.4, bez promjene granice. N5.4
  mijenja samo ono što stoji pod „razriješena geometrija" — umjesto `Aabb` dolazi transformirana
  nesting geometrija — a §6 (gabarit → položaj) ostaje isti princip.

Je li to novo sučelje ili proširenje postojećeg tipa — odlučuje se na kraju, kad su §1–§6
zaključani, i tek nakon što se vidi koliko je ulaz stvarno malen. Sučelje koje se imenuje prije
toga imenuje se prerano.

---

## 8. Posljedica koju treba prihvatiti svjesno

`CutOrderStrategyId` ostaje na limu netaknut, a raspored se promijenio. Ako je primijenjena
strategija bila geometrijska (npr. najbliži sljedeći), **zapisani redoslijed više ne odgovara
geometriji**.

Operacija ga namjerno ne primjenjuje ponovno: to bi značilo da naredba mijenja i redoslijed reza,
što §4 zabranjuje, i sakrilo bi promjenu unutar druge promjene.

Redoslijed liste se **čuva**, pa rez i dalje radi i ništa nije nekonzistentno — samo možda nije
više optimalan. Ispravlja se jednim klikom na postojeću naredbu „Primijeni redoslijed".

Je li to dovoljno ili N5.2 treba vidljivo upozorenje da je redoslijed zastario — otvoreno, i
prije je pitanje UI-ja nego ugovora.

---

## 9. Zaključani ugovor — dvanaest točaka

1. Jedan postojeći lim, ne projekt i ne zaliha.
2. **PRESLOŽI**, ne NAPUNI (§0).
3. Prije i poslije postoji **isti multiset `Placement.Id`**.
4. Nema dodavanja ni gubitka komada.
5. Nema novih limova; identitet lima i njegovi podaci netaknuti.
6. **Nema `LockedByUser` semantike** — ugovor glasi „ništa nije zaključano".
7. Nema skrivenog `Unplaced` ni `Collision` stanja.
8. **Neuspjeh ne mijenja layout** (all-or-nothing, §5).
9. Uspjeh ide kroz postojeći `ReplaceSheet` i **jedan** Undo snapshot.
10. Gabarit → položaj preko `Aabb.Min`; `Position` je izvedena (§6).
11. `ShelfNestingStrategy` i `INestingService.Nest(project)` ostaju izvan.
12. NFP je odvojen i kasnije je druga izvedba **iste** semantičke granice (§7).

## 10. Što N5.2 izričito NE radi

- Ne dira NFP (to je N5.4).
- Ne dira `NextFreePosition` ni hardkodirani `PlacementGapMm` u ručnom dodavanju (to je N5.3).
- Ne uvodi prelijevanje na drugi lim ni potrošnju `Quantity`.
- Ne uvodi UI za zaključavanje.
- Ne popravlja `ShelfNestingStrategy`.
- Ne mijenja storage: rezultat je nova vrijednost postojećeg `NestingLayout` polja.

Skyline ostaje kandidat za kasniju zamjenu shelf heuristike; prije implementacije obavezno je
izmjeriti dobitak na istom limu i istim komadima, a uvodi se samo ako dobitak opravdava dodatnu
složenost.
