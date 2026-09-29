# N5.4 — inventar za search algoritam i model napretka/otkazivanja (samo čitanje)

Ništa nije mijenjano. Nastavak `N5-4-INVENTAR.md` §4, koji je utvrdio da `CancellationToken` i
`IProgress` nemaju ni jedan pogodak u `src/`.

Oznake: **[I]** postoji i koristi se · **[D]** postoji u ovisnosti, u projektu se ne koristi ·
**[N]** ne postoji.

---

## 1. Što za asinkroni rad već postoji

| što | stanje | gdje |
|---|---|---|
| `CommunityToolkit.Mvvm` **8.4.0** | **[I]** | `Directory.Packages.props:14` |
| `[RelayCommand]` nad `async Task` → `AsyncRelayCommand` | **[I]**, 10 komandi | `MainViewModel` (5), `NestingViewModel` (3), `SinglePartViewModel` (2) |
| `AsyncRelayCommand.IsRunning`, `ExecutionTask` | **[D]** | toolkit ih generira za svaku async komandu |
| `CancellationToken` parametar u `[RelayCommand]` metodi | **[D]** | toolkit ga podržava; nijedna komanda ga ne koristi |
| `IncludeCancelCommand = true` → generirani `…CancelCommand` | **[D]** | nula pogodaka u `src/` |
| `AllowConcurrentExecutions` | **[D]** | nula pogodaka; zadano `false` — toolkit sam blokira drugo pokretanje |
| CPU rad izvan UI dretve | **[I]**, jedno mjesto | `MainViewModel.ProcessDxfAsync`: `await Task.Run(() => _importer.Import(path)).ConfigureAwait(true)` |
| povratak na UI kontekst | **[I]** | obrazac `ConfigureAwait(true)` u svim async komandama |
| `IDispatcherService.Enqueue(Action)` | **[I]** | `src/Inostvor.App/Services/DispatcherService.cs` — provjerava `HasThreadAccess` |
| `IProgress<T>` | **[N]** | BCL tip; ne treba infrastruktura, ali nitko ga ne koristi |

**Ključni nalaz:** otkazivanje i stanje „u tijeku" **postoje u alatu koji projekt već koristi** —
`AsyncRelayCommand` nudi `CancellationToken`, generiranu naredbu za otkaz i `IsRunning`. Nisu
nova infrastruktura nego neiskorištena mogućnost postojeće ovisnosti.

## 2. Postojeći async obrazac — i zašto ne pokriva ovaj slučaj

`NestingViewModel.ExportSheetGCodeAsync` (linija ~767):

```csharp
if (TryGenerateSheetGCode() is not { } result) { return; }   // CPU rad — SINKRONO, na UI dretvi
await _fileSave!.SaveTextAsync(...).ConfigureAwait(true);      // samo I/O je async
```

Obrazac svih 10 async komandi: **izračun sinkrono, await samo za I/O**. Jedina iznimka je DXF
import (`Task.Run`). Nijedna ne nosi dugotrajni CPU rad izvan UI dretve s napretkom.

Za N5.4 to ne vrijedi: predračun NFP-a je desetci sekundi po paru, a pretraga ~1,7 s po komadu
pri N = 16 (`ZAKLJUCAK-N5-4.md`). Oboje mora izvan UI dretve.

## 3. UI za dugotrajne operacije — ne postoji

`ProgressRing`, `ProgressBar`, `IsBusy`, `IsRunning`, `IsProcessing` — **nula pogodaka** u
`src/Inostvor.App` i `src/Inostvor.ViewModels`.

Jedini „zauzet" pojam u projektu je `JobViewModel.IsLoadingDocument` — sinkrona zastavica
atomarnog učitavanja, ne napredak.

## 4. Ugovor strategije je sinkron

`src/Inostvor.Core/Abstractions/SheetArrange.cs:261`:

```csharp
SheetArrangeResult Arrange(SheetArrangeInput input);
```

Bez `CancellationToken`, bez `IProgress`, sinkron povrat. Za gabaritnu izvedbu (N5.2) to je
ispravno — milisekunde. Za NFP izvedbu nije.

## 5. Opasnosti istodobnosti — ovdje su stvarni nalazi

### 5.1 Nema verzije rasporeda

Pretraga `Generation|Revision|_version|LayoutVersion|Stamp` po `src/` — nula relevantnih pogodaka.
`NestingLayout` je nepromjenjiv zapis, ali **ništa ne kaže je li se promijenio između početka i
kraja operacije.**

Danas to nije problem jer je `ArrangeOpenSheet` sinkron: operater ne može ništa napraviti dok se
izvodi. Čim pretraga postane asinkrona, operater smije za to vrijeme:

- pomaknuti, obrisati ili dodati komad na istom limu;
- pritisnuti Undo;
- otvoriti drugi lim ili drugi projekt.

Rezultat pretrage tada je izračunat nad **zastarjelim** rasporedom, a `ReplaceSheet` bi ga
bezuvjetno upisao. `StrategyContractViolation` to **ne hvata** ako je samo pomak — multiset
`Placement.Id` ostaje isti, a položaji se tiho prepišu preko operaterove izmjene.

### 5.2 Utrka u `NestingCollisionService`

`src/Inostvor.Cam/Nesting/NestingCollisionService.cs`, `GetForbiddenTranslations`:

```csharp
if (_cache.TryGetValue(key, out var cached)) { CacheHits++; return cached; }
CacheMisses++;
var region = Compute(stationary, moving);   // desetci sekundi
_cache[key] = region;
```

`ConcurrentDictionary` čini pojedinačne operacije sigurnima, ali **provjera i upis nisu atomarni**.
Dvije dretve koje traže isti ključ obje promaše i obje računaju. Rezultat je ispravan (isti NFP),
ali **trošak se udvostručuje** — a jedan LUBANJA par je 28–56 s.

Uz to `CacheHits++` / `CacheMisses++` nisu atomarni. Mjerni su brojači, ne ugovor, ali pod
paralelnim predračunom lažu.

Paralelni predračun time nije „besplatan": ili ga ne raditi paralelno, ili dohvat mora postati
atomaran po ključu.

### 5.3 Sigurnost Clippera za dretve — neprovjereno

`ClipperAdapter` koristi statičke metode `Clipper2Lib` (`Clipper.InflatePaths`,
`Clipper.MinkowskiDiff`) i instancu `ClipperOffset`. Izvor Clippera nije u repozitoriju, pa
sigurnost za istodobne pozive **nije utvrđena**. Ne pretpostavljam ni da jest ni da nije.

## 6. Undo i commit

`ReplaceSheet` → `_job.NestingLayout = …` → `NotifyEditedWithoutReprocess` → `UndoCoordinator`
snima dokument. Sve to piše u stanje koje dijele UI, canvas i povijest, dakle **mora biti na UI
dretvi**.

Postojeći `ConfigureAwait(true)` obrazac to rješava za kontinuaciju nakon `await` — dovoljno za
commit, ako se commit dogodi nakon što se pozadinski rad vrati.

Otvoreno: ako operater pritisne **Undo dok pretraga traje**, vraća se korak prije pokretanja, a
pretraga nakon toga upiše rezultat izračunat nad stanjem koje više ne postoji. Isti problem kao
§5.1, drugi okidač.

## 7. Otvorena dizajnerska pitanja

1. **Gdje živi dugotrajnost — u strategiji ili oko nje?** Dvije opcije:
   - proširiti `ISheetArrangeStrategy.Arrange` tokenom i napretkom (mijenja ugovor N5.2 i
     `RowSheetArrangeStrategy`);
   - odvojiti **predračun** (jedini zaista dugi dio, zatvoren skup) kao zaseban korak s tokenom i
     napretkom, a `Arrange` ostaviti sinkronim nad već popunjenim kešom.

   Mjerenje kaže da ni druga opcija nije dovoljna sama: pretraga pri N = 16 je ~1,7 s po komadu,
   dakle i ona treba biti izvan UI dretve i otkaziva.

2. **Kako se otkriva zastarjeli rezultat** (§5.1, §6). Opcije koje vidim, bez preporuke:
   usporedba referentne jednakosti `NestedSheet` na početku i kraju (zapis je nepromjenjiv, pa
   svaka izmjena daje novi objekt); ili zaključavanje uređivanja lima dok operacija traje.

3. **Paralelni predračun** (§5.2) — da ili ne, i ako da, atomaran dohvat po ključu.

4. **Što operater vidi** — dvije faze s različitom jedinicom napretka: predračun u **parovima**
   („37 / 144 parova"), pretraga u **komadima** („komad 5 / 16"). Obje su izbrojive unaprijed
   (§4.5 `N5-2-ARRANGE-INPUT.md`; zatvoren skup, `ZAKLJUCAK-N5-4.md`).

5. **Djelomičan predračun nakon otkazivanja** — ostaje li u kešu? Keš je po ključu i ključ nosi
   sve o čemu rezultat ovisi, pa djelomično popunjen keš nije netočan. Ali `ZAKLJUCAK-N4.md` je
   trajni keš izričito odgodio.

## 8. Sljedeći uski prolaz — prijedlog

**Najmanji dokaz modela otkazivanja i zastarjelosti, s gabaritnim raspoređivačem.** Pretvoriti
postojeću `AutoArrange` u `AsyncRelayCommand` s `CancellationToken`, pokrenuti postojeću
`RowSheetArrangeStrategy` preko `Task.Run`, i riješiti §5.1: prije `ReplaceSheet` provjeriti da je
`OpenSheet` isti objekt kao na početku.

Zašto s gabaritnim, a ne s NFP-om: gabaritni raspoređivač je gotov, testiran i brz, pa se
**model** (otkazivanje, zastarjelost, commit na UI dretvi, `IsRunning` u UI-ju) može dokazati i
dimiti bez 30-sekundnih čekanja — a svaka greška u modelu vidi se odmah, a ne nakon što NFP
izračun završi. NFP izvedba tada ulazi u **već dokazan** okvir.

Rizik te opcije koji treba izgovoriti: `RowSheetArrangeStrategy` je prebrz da bi otkazivanje imalo
što prekinuti. Za dokaz otkazivanja trebat će umjetno spora strategija u testu.
