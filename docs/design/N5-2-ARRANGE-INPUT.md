# N5.2 — ulazni zapis raspoređivača (`ArrangeInput`)

Definicija **podataka**, ne sučelja. Sučelje i provider izvode se mehanički nakon ovoga.

Podloga: `N5-2-AUTOMATSKI-RASPORED.md` (ugovor operacije), `N5-DEFINICIJE.md` (transformacijski
identitet, Inner Fit, ε), inventar implementacijske granice.

---

## 0. Nalaz koji mijenja mjesto validacije

Provjereno je može li se `HasCollision` / `IsOutsideSheet` iz `NestingViewModel` koristiti kao
commit-validacija. Kod je:

```csharp
var collides = corrected.Any(other => other.Placement.Id != placement.Id
    && other.Placement.BoundingBox.Intersects(placement.BoundingBox));

IsOutsideSheet = sheetBox is { } b && !b.Contains(placement.BoundingBox);
```

**Čisto je i determinističko** — samo gabariti, nikakav UI tip, nikakvo stanje prozora. Ali je
**semantički nedovoljno** za ovu ulogu, i to na dva mjesta:

- **ne zna za `SpacingBetweenParts`.** Dva komada koja se dotiču gabarit-na-gabarit (razmak 0 mm)
  prolaze kao „bez kolizije". Raspoređivač bi isti rezultat smatrao neispravnim.
- **ne zna za `MarginFromEdge`.** `sheetBox` je `OpenSheetBounds`, dakle **cijeli** lim, a ne
  korisna ploha. Komad unutar margine prolazi kao „na limu".

To je **prikazno upozorenje operateru**, ne kriterij valjanosti. Proširiti ga značilo bi
promijeniti što UI javlja i za ručno postavljene komade — izvan opsega N5.2.

### Posljedica: podjela odgovornosti

| tko | što provjerava |
|---|---|
| **raspoređivač** | geometrijsku valjanost. Po §5 ugovora vraća potpun rezultat samo ako je za **svaki** placement našao valjanu poziciju; inače ne vraća raspored. |
| **VM, prije commita** | **invariant identiteta** (§4): isti multiset `Placement.Id`. Ništa geometrijsko. |
| **VM, poslije commita** | postojeće `HasCollision`/`IsOutsideSheet` — nastavljaju raditi kao prikaz, nepromijenjeni. |

Dvije geometrijske vlasti nad istim rezultatom bile bi gore od jedne: slabija bi tiho prihvaćala
ono što je jača odbila.

---

## 1. Polja

Legenda dosega: **S** = skalar/po-limu, **P** = po placementu, **P×O** = po placementu i
orijentaciji.

### 1.1 `UsableSheetBounds` — `Aabb`, doseg **S**

- **Koordinatni sustav:** koordinate lima, isti u kojem živi `Placement.Position`.
- **Značenje:** ploha na kojoj komadi smiju stajati, **s marginom već odbijenom**.
- **Odakle:** `OpenSheetBounds` (izveden iz `OpenSheetStock`, autoritet je zaliha) umanjen za
  `NestingProfile.MarginFromEdge` **po strani**.
- **Zašto:** raspoređivač mora znati granicu unutar koje traži mjesta.
- **Zašto margina NIJE zasebno polje:** `N5-DEFINICIJE` §3.2 zaključava da je margina geometrija,
  a ne skalar koji se primjenjuje na kraju. Dva polja (`SheetBounds` + `Margin`) znače dvije
  točke gdje se margina može zaboraviti ili primijeniti dvaput.

### 1.2 `SpacingBetweenPartsMm` — `double`, doseg **S**

- **Značenje:** **UKUPAN** razmak između dva komada (zaključano u N1 iz
  `ShelfNestingStrategy: cursorX += w + spacing` i testova).
- **Odakle:** `NestingProfile.SpacingBetweenParts`.
- **Kako se primjenjuje — različito po izvedbi, ista vrijednost:**
  - **N5.2 (gabariti):** izravno kao praznina između dva okvira.
  - **N5.4 (NFP):** kao napuhivanje **svakog** obrisa za `spacing/2`.

  Ovo stoji zapisano jer je upravo mjesto gdje se vrijednost može udvostručiti: napuhati obrise
  *i* ostaviti prazninu znači dvostruki razmak.

### 1.3 `AllowedRotationsDegrees` — `IReadOnlyList<double>`, doseg **S**

- **Značenje:** diskretan skup dopuštenih rotacija, **već kanoniziran** — normaliziran u
  [0°, 360°) i kvantiziran na rešetku iz `N5-DEFINICIJE` §1.3a / §6.2.
- **Odakle:** `NestingProfile.AllowedRotations` (`IReadOnlyList<int>`), kroz kanonizaciju u
  adapteru.
- **Zašto `double`, a profil ima `int`:** `Placement.RotationDegrees` je `double`, i ključ iz
  §1.5 mora se poklapati s njim **točno**. Dvije reprezentacije u istom zapisu značile bi
  pretvorbu na nepoznatom mjestu. Kanonizacija se dogodi jednom, u adapteru.
- **Zašto ne slobodan kut:** odluka o trošku iz `N5-DEFINICIJE` §1.3c — jedan par
  LUBANJA-klase košta 28 s.

### 1.4 `Placements` — `IReadOnlyList<Placement>`, doseg **P**, **ureden**

- **Koordinatni sustav:** `Position` je translacija **ishodišta dijela** u koordinate lima. To
  **nije** kut gabarita (vidi §2).
- **Odakle:** `sheet.Placements`, bez izmjene.
- **Zašto postojeći `Placement`, a ne novi DTO:** §4 ugovora zahtijeva očuvanje identiteta, a
  `Placement` je `sealed record` koji nosi točno ono što treba — `Id`, `PartId`, trenutnu
  orijentaciju i položaj. Trenutna orijentacija je korisna: dopušta izvedbi da zadrži postojeći
  položaj kad je već dobar, i daje determinističku početnu točku. DTO bi bio kopija bez dodane
  informacije.
- **Zašto UREĐENA lista:** redoslijed je autoritet redoslijeda rezanja (`NestedSheet.Placements`).
  Raspoređivač **mora** iterirati ovu listu, nikada rječnik iz §1.5 — iteracija rječnika nije
  stabilna, a determinizam je uvjet iz §7 ugovora.

### 1.5 `OrientedBoundsByPlacement` — `IReadOnlyDictionary<(Guid PlacementId, double RotationDegrees), Aabb>`, doseg **P×O**

Ovo je polje koje tražiš da se razriješi precizno, pa dobiva vlastiti odjeljak (§2).

---

## 2. Geometrija — što točno sadrži i zašto je ključ stabilniji od vrijednosti

### 2.1 Zašto ključ mora biti **(placement, orijentacija)**, a ne samo placement

Gabarit **ovisi o orijentaciji**: komad 100 × 40 rotiran 90° ima gabarit 40 × 100. Da zapis nosi
jedan `Aabb` po placementu, raspoređivač ne bi mogao isprobati ni jednu rotaciju — a
`AllowedRotations` mu je ulaz.

Skup je konačan i malen (`Placements` × `AllowedRotationsDegrees`), pa ga adapter **predračuna
cijeloga**. Nema potrebe za pozivnom funkcijom u zapisu, čime ulaz ostaje čisto podatkovan.

### 2.2 Koordinatni sustav vrijednosti: **orijentirani dio, `Position = 0`**

Iz `PlacementTransform`: `p_lim = R·M·p_dio + Position`.

Vrijednost u rječniku je gabarit skupa `{ R·M·p }`, dakle **prije translacije**. Nazovimo ga
orijentirani lokalni gabarit.

Iz njega raspoređivač dobiva **oboje** što mu treba:

- **veličinu** (`Width`, `Height`) — za pakiranje;
- **`Min`** — za izvod položaja po §6 ugovora: `Position = željeniKut − orijentiraniGabarit.Min`.

Zato je jedan `Aabb` dovoljan i nije potrebno zasebno polje za pomak ishodišta.

### 2.3 Kako ga adapter izračuna — postojećim produkcijskim kodom

`PlacementOrientation.Bounds(placement, contours)` vraća gabarit za zadani placement. S
`Position = (0,0)` to je **točno** orijentirani lokalni gabarit:

```
probni = placement with { Position = (0,0), RotationDegrees = θ }
vrijednost = PlacementOrientation.Bounds(probni, contours)
```

Nikakva nova matematika. Konture dolaze iz istog izvora kojim `RebuildPlacements` već računa
`DrawnBounds`.

### 2.4 `Placement.BoundingBox` se NE koristi

Izvedeni podatak koji je već zastario u stvarnim projektima — izmjereno: `okvir [394..594]` uz
`crtež [294..494]`. `RebuildPlacements` ga ispravlja **samo u VM kopiju**, ne natrag u layout.
Adapter računa svježe iz kontura, kao i sve ostalo.

### 2.5 Je li `Aabb` prikladan oblik, i veže li N5.4

**Za N5.2 je dovoljan i točan** — izvedba radi s gabaritima, `Aabb` je gabarit.

**N5.4 ne veže**, jer je stabilan dio **ključ**, ne vrijednost:

| | ključ | vrijednost |
|---|---|---|
| N5.2 | (placement, orijentacija) | `Aabb` |
| N5.4 | (placement, orijentacija) | transformirani nesting obris |

Naziv polja zato **ne smije** biti generički (`Geometry…`), nego doslovno `OrientedBounds…` — jer
to jest gabarit i ništa više. N5.4 dobiva vlastiti ulazni zapis s vlastitim poljem; ne uvodi se
zajednički apstraktni tip da bi se NFP riješio unaprijed.

Zajedničko i zapisano ostaje ono što se ne mijenja: **konvencija ključa** (placement ×
orijentacija), **koordinatni sustav** (orijentirano, `Position = 0`) i **pravilo izvoda položaja**
(`Position = kut − Min`). To je dovoljno da adapter u N5.4 ne raste — mijenja se čime puni
vrijednost, ne kako je ključi.

> **Ažurirano u N5.4 (korak 4.2).** Predviđeni „vlastiti ulazni zapis s obrisom po placementu" nije
> uveden. Odluka o predaji (`N5-4-ODLUKA-PREDAJA.md`) postavila je identitet varijante na
> **(PartId, kut)**, a NFP-ove u nepromjenjiv `PreparedNfpSet`. NFP strategija
> (`INfpSheetArrangeStrategy`) zato prima `Arrange(SheetArrangeInput, PreparedNfpSet)` — **bez novog
> zapisa i bez omotača**: `SheetArrangeInput` nosi sve što ne ovisi o NFP-u, a skup je zaseban objekt
> s vlastitim životnim ciklusom. Veza placement → varijanta je `placement.PartId` + odabrani kut.
>
> `OrientedBounds` ostaje gabarit i u NFP izvedbi ima dvije uloge: **IFP prema rubu korisne plohe**
> (odluka A, `N5-4-INVENTAR-PRETRAGA.md` §5a — sirova geometrija, razmak samo među komadima) i
> izlazni `Placement.BoundingBox`. Konvencije ključa, koordinatnog sustava i `Position = 0` vrijede
> nepromijenjene.

### 2.6 Zrcaljenje — zašto zasad nije u ključu

`NestingProfile` nema polje za dopušteno zrcaljenje, pa je u V1 `Mirror` izvan dopuštenih
orijentacija (§4 ugovora). Kad ga dobije, ključ se **proširuje** na (placement, rotacija,
zrcaljenje), u kanonskom obliku iz `N5-DEFINICIJE` §1.3b — zrcaljenje ∈ {None, Horizontal}, jer
je `Vertical ≡ Horizontal + 180°` dokazano u N5.1.1.

---

## 3. Izričito IZVAN ulaza

| što | zašto |
|---|---|
| `NestingLayout`, `NestedSheet` | raspoređivač ne smije znati o drugim limovima ni stvarati ih (§1, §9.5 ugovora) |
| `ProjectDocument`, `SheetStock` | ploha dolazi razriješena; zaliha je adapterov posao |
| `MachineId`, `WorkOrigin`, `CutOrderStrategyId`, `SheetStockId`, `NestedSheet.Id` | netaknuti podaci lima (§1 ugovora); raspoređivač ih ne može promijeniti ako ih ne vidi |
| `MarginFromEdge` kao skalar | već ugrađen u `UsableSheetBounds` (§1.1) |
| `LockedByUser` | ugovor glasi „ništa nije zaključano" (§3 ugovora). Kad UI dobije zaključavanje, ulaz dobiva popis nepomičnih prepreka — zasebna odluka. |
| `PlacementStatus` | nema skrivenog stanja (§5 ugovora) |
| dostupni komadi koji nisu na limu | operacija je PRESLOŽI, ne NAPUNI (§0 ugovora) |
| provideri, VM, UI stanje, `PartItemViewModel` | zapis je podatak, ne pristup |
| `PathEnds` | to je ulaz redoslijeda rezanja, nema veze s rasporedom |

---

## 4. Invarijante zapisa

1. `UsableSheetBounds` ima **pozitivnu** širinu i visinu.

   **Ali to nije iznimka nego domenski ishod.** Lim manji od dvostruke margine (ili obrisana
   zaliha) je legitimno korisničko stanje — operater je postavio marginu 200 mm na lim od 300 mm —
   a ne greška našeg koda. Zato ga **adapter otkriva PRIJE sastavljanja zapisa** i vraća ishod
   `InvalidSheet`, ne pozvavši raspoređivač. Invariant time ostaje istinit: raspoređivač nikada ne
   vidi neispravnu plohu.

   Prva verzija ovog odjeljka glasila je „inače operacija ne počinje", što je uz pravilo
   „loš zapis = iznimka" značilo rušenje na ispravnom korisničkom stanju.
2. `SpacingBetweenPartsMm >= 0`.
3. `AllowedRotationsDegrees` nije prazan, bez duplikata nakon kanonizacije, svaka vrijednost u
   [0°, 360°).
4. Za **svaki** `Placement.Id` iz `Placements` i **svaku** rotaciju iz
   `AllowedRotationsDegrees` postoji unos u `OrientedBoundsByPlacement`. Nepotpun rječnik je
   programska greška adaptera, ne domenski neuspjeh — dakle iznimka, ne outcome.
5. `Placements` nema duplikata `Id` (vrijedi u modelu; time je `Count` + `SetEquals` valjana
   provjera multiseta, potvrđeno u inventaru).
6. Zapis je nepromjenjiv i potpun: sve što raspoređivač treba dolazi ovdje, i on ne poseže nikamo
   drugdje. Time je „raspoređivač ne može djelomično promijeniti layout" zajamčeno **tipovima**, a
   ne disciplinom.

---

## 4a. ZAKLJUČANI oblik

```
ArrangeInput
├── UsableSheetBounds          Aabb        S     margina već odbijena
├── SpacingBetweenPartsMm      double      S     UKUPAN razmak
├── AllowedRotationsDegrees    double[]    S     diskretno, kanonizirano
├── Placements                 Placement[] P     uređeno, autoritet redoslijeda
└── OrientedBoundsByPlacement   P×O
    └── (PlacementId, Rotation) → Aabb           Position = 0, orijentirano
```

I ništa više. Izvan zapisa ostaju `MarginFromEdge`, cijeli `OpenSheetBounds`,
`Placement.BoundingBox`, delegat/funkcija za geometriju, `LockedByUser`, `SheetStockId`,
`MachineId`, `CutOrderStrategyId`, `PlacementStatus`, NFP podaci i svaki generički geometrijski
tip.

Zapis je time potpuno podatkovan: bez pristupa VM-u, projektu i geometrijskom resolveru.

## 4b. Ishodi — DVA tipa, po dvije stvarne granice odgovornosti

### Rezultat raspoređivača

```
uspjeh (nova lista placementa)
NoChange
PieceDoesNotFit(PlacementId)
CannotArrangeAll
```

### Rezultat operacije

```
uspjeh (commit je dopušten)
NoChange
InvalidSheet
PieceDoesNotFit(PlacementId)
CannotArrangeAll
StrategyContractViolation
```

### Zašto dva, a ne jedan

`InvalidSheet` i `StrategyContractViolation` **nisu** članovi rezultata raspoređivača, jer ih
raspoređivač ne može proizvesti: prvi nastaje prije njegova poziva, drugi nakon. Jedan zajednički
tip nosio bi vrijednosti koje nijedan legitiman proizvođač ne može vratiti — **ista greška kao
`LockedByUser` i `PlacementStatus.Collision`**: model tvrdi da nešto postoji, a nitko to ne piše.

Dva tipa znače da svaki enum ima **potpunu proizvođačku odgovornost**.

### Tko što proizvodi

```
Adapter
  ├─ loš vlastiti zapis        → IZNIMKA
  ├─ prazna korisna ploha      → InvalidSheet   (raspoređivač se ne zove)
  └─ ArrangeInput
          ↓
      Raspoređivač             → uspjeh · NoChange · PieceDoesNotFit(id) · CannotArrangeAll
          ↓
      VM: invariant identiteta (multiset Placement.Id)
          ├─ poklapa se        → uspjeh / NoChange → ReplaceSheet
          └─ ne poklapa se     → StrategyContractViolation
```

### `NoChange` u oba tipa je ispravno

Adapter ga zna kad nema placementa; raspoređivač kad je izračunao isti raspored. **Isti
semantički ishod operacije, dva sloja detekcije** — za pozivatelja nema razlike, pa se ne
razdvaja.

### `PieceDoesNotFit` nosi `PlacementId`, `CannotArrangeAll` ne nosi ništa

Kod prvog postoji jedan konkretan komad koji ne stane ni sam; svaka izvedba zna na kojem je pala,
i UI ga može označiti i dovesti u vidokrug. Kod drugog je uzrok **kolektivan** — tvrditi da postoji
jedan krivac bilo bi izmišljanje, a zahtijevati broj nerazmještenih znači tjerati algoritam da
nastavi tražiti nakon što je već odustao, što je u sukobu s all-or-nothing (§5 ugovora).

## 5. Što slijedi

Sučelje i provider izvode se iz ovoga mehanički, po uzoru `ISheetCutOrderStrategy` /
`ISheetCutOrderStrategyProvider` (`Id`, `DisplayName`, jedna čista metoda, provider s
determinističkim fallbackom). Imena se biraju tada, ne prije.

Prije toga treba odlučiti samo još jedno: **oblik ishoda** (§5 ugovora traži razlučiv outcome, ne
tihi izlaz, po uzoru `SheetPropertiesOutcome`) — što je odluka o izlazu, a ovaj dokument je o
ulazu.
