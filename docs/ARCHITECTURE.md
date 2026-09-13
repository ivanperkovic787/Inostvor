# Inostvor — Arhitektura sustava (v1.1 — KONAČNA, za obostranu potvrdu)

**Status:** Ažurirano prema odobrenju + 6 izmjena. Čeka finalnu potvrdu → zatim M0.
**Datum:** 2026-07-09
**Promjene u odnosu na v1.0:** zamjenjiv DXF parser, novi Kernel projekt, ToolpathValidator, Undo/Redo (Command pattern), Plugin API (SDK), odluka o koordinatnom sustavu (ADR-001).

---

## 1. Načela arhitekture (nepromijenjeno + dopune)

1. Hexagonalna arhitektura — domena bez vanjskih ovisnosti, adapteri kroz interfejse.
2. CAM pipeline = čista, deterministička, testabilna funkcija.
3. UI tanak; ViewModeli bez matematike.
4. Postprocesor = dijalekt + quirkovi (EC300Post : Mach3Post).
5. **Novo:** Svaka točka proširenja (import, post, toolpath operacija, validacijska pravila) ima interfejs u SDK-u od prvog dana — plugin sustav u V3 je tada samo loader, ne refaktoring.
6. **Novo:** Sve mutacije dokumenta (CutJob) idu kroz Command objekte od prvog dana — Undo/Redo je tada samo stack, ne refaktoring.

---

## 2. ADR-001: Koordinatni sustav — double u domeni, Int64 na Clipper2 granici

**Odluka:** Domena i cijeli pipeline rade u `double` (mm). Cjelobrojne koordinate (Int64, 1 µm = ×1000) koriste se **isključivo unutar Clipper2 adaptera**.

**Obrazloženje:**

1. **Clipper2 je iznutra već Int64.** Njegov `PathsD` API prima double + parametar preciznosti, interno skalira u `Paths64`, radi robusnu integer aritmetiku i vraća double. Numeričku stabilnost integer pristupa dobivamo besplatno, točno tamo gdje je kritična (offset, booleove operacije) — bez da je propagiramo kroz sustav.
2. **Potpuno integer jezgra ubija lukove.** Centri lukova, radijusi, tangente leadova, biarc fitting, rotacijske transformacije — ništa od toga ne leži na integer mreži. Svaka operacija bi zahtijevala konverziju i zaokruživanje, što KUMULIRA grešku umjesto da je smanjuje. Integer jezgra ima smisla za čisto poligonalne CAM-ove (laser/glodanje 2D bez lukova u izlazu) — mi izričito želimo G2/G3.
3. **Preciznost doublea je dovoljna s ogromnom rezervom.** Double ima ~15,9 značajnih znamenki. Za tablu 3000 mm to znači rezoluciju ispod nanometra. DXF je double na ulazu, G-kod je decimalni mm (3-4 decimale) na izlazu — integer međusloj ne bi ništa dodao.
4. **Rizik doublea nije preciznost nego usporedbe** — i to rješavamo centralizirano: `Kernel.Tolerance` klasa je JEDINO mjesto s epsilon konstantama (geometrijska tolerancija 1e-6 mm, tolerancija spajanja kontura podesiva, default 0.05 mm). Zabranjeno je pisanje `a == b` ili lokalnih epsilona po kodu — analyzer pravilo.

**Implementacijska posljedica:** `KerfOffsetService` interno koristi `ClipperAdapter` koji radi konverziju mm↔µm (×1000, Int64) eksplicitno, s testovima rubnih slučajeva (koordinate > 10 m, kerf < 0.5 mm, rupe blizu veličine kerfa).

---

## 3. Konačna struktura solutiona

```
Inostvor.sln
│
├── src/
│   ├── Inostvor.Kernel/           # ★NOVO — čista matematika. Ovisnosti: NIŠTA.
│   ├── Inostvor.Core/             # Domena + apstrakcije. Ovisi: Kernel.
│   ├── Inostvor.Sdk/              # ★NOVO — javni Plugin API. Ovisi: Kernel, Core.
│   ├── Inostvor.Geometry/         # Konture, offset, leadovi. Ovisi: Kernel, Core, Clipper2.
│   ├── Inostvor.Import.NetDxf/    # ★PREIMENOVANO — prva IDxfImporter implementacija. Ovisi: Core, netDxf.
│   ├── Inostvor.Cam/              # Toolpath pipeline, VALIDATOR, redoslijed, simulacija. Ovisi: Kernel, Core, Geometry.
│   ├── Inostvor.Post/             # G-kod + postprocesori. Ovisi: Core.
│   ├── Inostvor.Data/             # SQLite. Ovisi: Core, Microsoft.Data.Sqlite, Dapper.
│   ├── Inostvor.Rendering/        # SkiaSharp scena. Ovisi: Kernel, Core, SkiaSharp.
│   ├── Inostvor.ViewModels/       # MVVM. Ovisi: Core, Sdk, CommunityToolkit.Mvvm. Bez WinUI!
│   └── Inostvor.App/              # WinUI 3 host + PluginLoader infrastruktura. Ovisi: sve.
│
├── tests/
│   ├── Inostvor.Kernel.Tests/     # ★NOVO
│   ├── Inostvor.Geometry.Tests/
│   ├── Inostvor.Cam.Tests/        # uključuje Validation testove
│   ├── Inostvor.Import.NetDxf.Tests/
│   ├── Inostvor.Post.Tests/
│   └── Inostvor.ViewModels.Tests/ # uključuje Undo/Redo testove
│
├── docs/adr/                       # ADR-001 (koordinate), ADR-002 (plugin izolacija)...
├── tools/
├── Directory.Build.props
├── .editorconfig
└── .gitignore
```

**Graf ovisnosti (smjer strelice = "ovisi o"):**

```
App ──► ViewModels ──► Sdk ──► Core ──► Kernel
 │                              ▲
 └──► { Import.NetDxf, Geometry, Cam, Post, Data, Rendering } ──┘
        (svi implementiraju Core/Sdk apstrakcije; App ih spaja kroz DI)
```

---

## 4. Novi/izmijenjeni moduli u detalje

### 4.1 Inostvor.Kernel (točka 2)

```
Inostvor.Kernel/
├── Primitives/
│   ├── Point2.cs, Vector2.cs          readonly struct, double
│   ├── LineSeg.cs, ArcSeg.cs          segmenti kao primitivi (lukovi first-class!)
│   ├── Polyline2.cs                   niz segmenata + iteracija, duljina, bounds
│   └── Aabb.cs                        axis-aligned bounding box, union/intersect/inflate
├── Transforms/
│   └── Matrix3x2d.cs                  2D afine transformacije (translate/rotate/scale/mirror), kompozicija
├── Intersections/
│   ├── LineLine.cs, LineArc.cs, ArcArc.cs
│   └── SelfIntersection.cs            sweep-line za polylines (koristi ga Validator)
├── Spatial/
│   ├── ISpatialIndex.cs
│   └── AabbTree.cs                    dinamični AABB tree (V1); KD-Tree/R-Tree dodati kad zatreba (nesting u V2)
├── Tolerance.cs                       JEDINO mjesto s epsilonima (ADR-001)
└── MathUtil.cs                        clamp, lerp, normalizacija kutova, signed area
```

**Napomena o prostornim strukturama:** za V1 je dovoljan AABB tree (kolizije leadova, pick/selekcija na canvasu). KD/R-Tree dolaze s nestingom u V2 — interfejs `ISpatialIndex` postoji od početka, pa je zamjena lokalna.

### 4.2 Zamjenjiv DXF parser (točka 1)

- `Core.Abstractions.IDxfImporter` ostaje jedina ovisnost ostatka sustava.
- `Inostvor.Import.NetDxf.NetDxfImporter` = prva implementacija. netDxf NuGet referenca postoji SAMO u tom projektu.
- Budući `AcadSharpImporter` = novi projekt `Inostvor.Import.AcadSharp`, registracija u DI (ili kroz `IImportPlugin`), nula izmjena drugdje.
- `ImportResult` je parser-neutralan: `Segment[]` + upozorenja + metapodaci (INSUNITS, layeri) — nijedan netDxf tip ne izlazi iz Import projekta.

### 4.3 ToolpathValidator (točka 3)

```
Inostvor.Cam/Validation/
├── ToolpathValidator.cs               orkestrator: izvršava sva registrirana pravila
├── ValidationReport.cs                nalazi s Severity (Error | Warning | Info) + referencom na entitet + pozicijom
└── Rules/
    ├── OpenContourRule.cs             otvorene konture (gap > tolerancija spajanja)
    ├── SelfIntersectionRule.cs        samopresijecanja (Kernel sweep-line)
    ├── MinRadiusRule.cs               radijus < min. izvediv za zadani kerf/stroj
    ├── MinHoleRule.cs                 rupa premala nakon kerf offseta (degenerira ili < prag, tipično < debljina lima)
    ├── LeadCollisionRule.cs           lead siječe vlastitu ili susjednu konturu
    ├── OvercutRule.cs                 overcut dulji od preostale geometrije / izlazi iz konture
    ├── DuplicateSegmentRule.cs        dupli/preklapajući segmenti (čest DXF artefakt)
    └── ZeroLengthSegmentRule.cs       degenerirani segmenti
```

- Pravila implementiraju `IValidationRule` (u Sdk-u → validacijska pravila su i plugin točka).
- **Policy:** `Error` blokira generiranje G-koda; `Warning` se ispisuje u Output Console i označava na canvasu (crveni/žuti marker na poziciji problema), ali ne blokira.
- Validator se izvršava u dvije faze: nakon importa (geometrijska pravila) i nakon generiranja putanja (lead/overcut pravila).

### 4.4 Undo/Redo — Command pattern (točka 4)

```
Inostvor.Core/
├── Abstractions/IUndoableCommand.cs   Execute() / Undo() / string Description
├── Abstractions/IUndoService.cs      Do(cmd), Undo(), Redo(), CanUndo/CanRedo, events
└── Services/UndoRedoService.cs        dva stacka, limit dubine, transakcije (CompositeCommand)
```

- **Pravilo od M0:** ViewModeli NIKAD ne mutiraju `CutJob` direktno — svaka izmjena (promjena kerf-a, redoslijeda, lead pozicije, brisanje konture) je `IUndoableCommand` kroz `IUndoService.Do()`.
- V1 implementira infrastrukturu + komande koje ionako nastaju u M5-M8 (izmjene ToolSettings, per-contour override, redoslijed). Puna pokrivenost svih operacija dolazi prirodno jer drugog puta za mutaciju nema.
- `CompositeCommand` za grupirane operacije (npr. "Generate toolpaths" = jedna undo jedinica).

### 4.5 Plugin API — Inostvor.Sdk (točka 5)

```
Inostvor.Sdk/
├── IPlugin.cs                         Id, Name, Version, Initialize(IPluginHost)
├── IPluginHost.cs                     ono što aplikacija nudi pluginu: logger, settings, registracije
├── Import/IImportPlugin.cs            ekstenzije datoteka + factory za IDxfImporter/IGeometryImporter
├── Post/IPostProcessorPlugin.cs       factory za IPostProcessor + opis dijalekta
├── Toolpath/IToolpathPlugin.cs        custom toolpath operacije (npr. marking, dodatne strategije)
└── Validation/IValidationRule.cs      (koristi ga i Cam interno — ugrađena pravila su "first-party plugini")
```

- **Ključni princip:** ugrađene implementacije (NetDxfImporter, Mach3Post, EC300Post, validacijska pravila) registriraju se kroz ISTE interfejse kao budući plugini. Time je Plugin API testiran od prvog dana vlastitim kodom — kad u V3 dođe `PluginLoader` (AssemblyLoadContext, izolacija, manifest), kontrakti su već dokazani.
- ADR-002 (piše se u V3): izolacija plugina, verzioniranje SDK-a, potpisivanje.

---

## 5. Ažurirani plan modula V1

| # | Modul | Dopune u odnosu na v1.0 |
|---|---|---|
| M0 | Skeleton | + Sdk i Kernel projekti, + UndoRedoService (infrastruktura + testovi), + prazan ToolpathValidator pipeline registriran u DI |
| M1 | Kernel | preimenovan iz "Geometry primitives": primitivi, transformacije, intersekcije, Aabb, AabbTree, Tolerance — 100% test coverage, ovo je temelj svega |
| M2 | DXF import | NetDxfImporter kroz IImportPlugin registraciju |
| M3 | Konture | + geometrijska validacijska pravila (OpenContour, SelfIntersection, Duplicate, ZeroLength) |
| M4 | Rendering | + prikaz validacijskih markera na canvasu |
| M5 | CAM jezgra | ClipperAdapter (ADR-001), kerf, arc-fit, leadovi, overcut — sve izmjene parametara kao Commands |
| M6 | Redoslijed + simulacija | + toolpath validacijska pravila (MinRadius, MinHole, LeadCollision, Overcut) |
| M7 | G-kod + postovi | Validator gate prije emita (Error blokira); postovi kroz IPostProcessorPlugin registraciju |
| M8 | Persistencija + polish | nepromijenjeno |

---

## 6. Sve ostalo iz v1.0 ostaje na snazi

Tehnološke odluke (§2 v1.0), NuGet paketi, klasne odgovornosti, MVVM struktura, postprocesorska hijerarhija, testna strategija — bez izmjena, uz gore navedene dopune. Odobrene odluke iz §9 v1.0: SkiaSharp ✔, Dapper ✔, Arc-fitting u V1 ✔, EC300Post : Mach3Post ✔, mm interno ✔.

**Otvoreno prije M0:** konačni naziv aplikacije (namespace lock) — radni naziv ostaje **Inostvor** ako ne kažeš drukčije.

---

## 7. Dopuna Baseline v1.1 (odobreno 2026-07-09)

**Arhitektura je ZAMRZNUTA kao Architecture Baseline v1.1.** Sve buduće izmjene
isključivo kroz ADR zapise u `docs/adr/`.

### 7.1 Inostvor.Benchmarks

Zaseban projekt (`benchmarks/`), BenchmarkDotNet, NIJE dio aplikacije. Mjeri:
DXF import, detekciju kontura, kerf offset, arc fitting, ToolpathGenerator,
ToolpathValidator, renderiranje velikih DXF datoteka, generiranje G-koda.
Svaki modul (M1+) dodaje svoje benchmarke zajedno s implementacijom.

### 7.2 tests/TestData/

Referentne DXF datoteke za automatske testove, kategorije:
Simple, Holes, Nested, OpenContours, Decorative, LargeFiles, Invalid, Regression.
**Politika:** svaki ispravljeni bug dobiva regression DXF + test (vidi tests/TestData/README.md).

## Dopuna plana razvoja (2026-07-11)

- **About dijalog** (budući modul, nakon M8): naziv aplikacije, verzija, godina,
  autor, autorska prava, kratki opis, pozdravna poruka korisnicima. Ime autora
  nije dio naziva programa (Inostvor).
- **Plugin DLL distribucija** postprocesora: vidi ADR-004.
- **About dijalog** (model gotov u M8: ViewModels/AboutInfo.cs — naziv, verzija,
  autor, godina, copyright, pozdravna poruka, licence otvorenog koda). Preostaje UI.
- **Budući moduli kroz ProjectDocument.Extensions** (ADR-005), bez promjene formata:
  nesting, tabovi (micro-joints), višestruki limovi, ostaci lima, baza materijala,
  optimizacija proizvodnje.
- **Grafički editor postprocesora** (nakon V1): vizualno uređivanje dijalekta s
  live pregledom generiranog G-koda. Preduvjet ugrađen u dizajn M7: deklarativni
  opis dijalekta (predlošci kao podaci) umjesto isključivo koda.

## Lekcija: izvedeno stanje nad tuđim repozitorijem mora imati pretplatu (2026-09-03)

**Pravilo.** Ako svojstvo ViewModela svoju vrijednost izvodi iz repozitorija koji taj ViewModel ne posjeduje
(`=> _repo.GetAll()...`, `=> Compare(mojSnapshot, tudjiZapis)`), mora postojati pretplata na `Changed` tog
repozitorija koja podiže `PropertyChanged` za to svojstvo. Bez toga logika je ispravna, ali je nitko ne pročita
ponovno — UI prikazuje zamrznutu vrijednost i **laže korisniku**.

**Zašto je zapisano.** Isti propust otkriven je četiri puta, svaki put tek ručnim smoke testom, nikad testom:

| Mjesto | Izvedeno stanje | Kako se očitovalo |
|---|---|---|
| `PathRuleSetLibraryViewModel` | `CanApplyToTechnology` | gumb „Primijeni" izgledao aktivno, klik tiho bez učinka |
| `TechnologyEditorViewModel` | `SnapshotStatus` (`CompareSnapshot`) | „snimka odgovara biblioteci" i nakon izmjene biblioteke |
| `PartItemViewModel` | `IsTechnologyStale` | „Primijeni ponovno" se nije pojavljivalo |
| `SinglePartViewModel` | — | pojam zastarjelosti **uopće nije postojao**; G-kod se izvozio iz stare snimke |

**Kako provjeriti.** Pri svakom novom izvedenom svojstvu postaviti pitanje: *tko ga mijenja, a nije ovaj VM?*
Ako odgovor nije „nitko", treba pretplata i test koji dokazuje da se notifikacija digne **bez ijedne radnje na
samom objektu**.

**Gdje pretplata živi.** Na razini koja već ima lifecycle (panel, `JobViewModel`), a ne po pojedinom djetetu —
inače se pretplate gomilaju pri rekreiranju. Za osvježavanje se bira **najuži zahvat**: kad puni rebuild ruši
efemerno stanje (npr. „putanja napravljena" u Single Partu), osvježava se samo dotično izvedeno svojstvo,
zasebnim događajem umjesto općeg `Reprocessed`.

### Druga polovica pravila: notifikacija samo tamo gdje je stvarno treba (2026-09-03)

Pravilo iznad kaže **kada** treba pretplata. Ovo je nadopuna koja kaže **što** se tada smije notificirati — jer je
prva primjena gornjeg pravila odmah proizvela regresiju.

**Što se dogodilo.** Uz `IsTechnologyStale` je u istu metodu ubačen i `AvailableMaterials`, „jer se i on izvodi iz
iste biblioteke". Popis materijala međutim ne ovisi o debljini dijela, a metoda se zove i pri promjeni debljine.
Getter je vraćao NOVU instancu liste, pa je WinUI ComboBox preslagao `ItemsSource`, izgubio `SelectedItem` i preko
TwoWay bindinga upisao `null` natrag u `Material` — korisniku je promjenom debljine nestajao materijal.

**Pravilo.**

1. Notificiraj **samo** svojstva koja ovise o TOJ promjeni. Zajednički izvor podataka nije razlog za zajedničku
   notifikaciju.
2. Za svojstva koja vraćaju **kolekciju**, notificiraj tek kad se sadržaj stvarno promijenio, i vraćaj **stabilnu
   instancu** dok se nije. U WinUI-ju svako preslagivanje `ItemsSource` ruši `SelectedItem`; uz TwoWay binding to
   nije samo vizualni treptaj nego **upis `null` u model**.
3. Prije dodavanja notifikacije provjeri kako je svojstvo vezano u XAML-u. `OneWay` skalar podnosi suvišnu
   notifikaciju; `ItemsSource` uz `SelectedItem`/`SelectedValue` ne podnosi.

## WinUI 3 zamke naučene kroz rad (2026-09-03)

Sve tri su nas u istom ciklusu stajale po nekoliko krugova builda, a nijedna se ne vidi iz koda dok ne pukne.
WinUI 3 nije WPF — obrasci preneseni iz WPF-a tiho ne rade ili ruše aplikaciju u runtimeu.

### Path mini-jezik ima konverter SAMO na `Path.Data`

```xml
<PathGeometry x:Key="..." Figures="M3,5 H21 V19 H3 Z" />   <!-- WMC0055, ne kompajlira -->
<Path Data="M3,5 H21 V19 H3 Z" />                          <!-- radi -->
```

U WPF-u `Figures="M…"` radi. U WinUI ne. Ako geometrija treba i iz code-behinda, jedini put je parsiranje
kroz `XamlReader` nad minimalnim `<Path Data="…"/>`.

### `Geometry` je `DependencyObject` i smije imati SAMO JEDNOG roditelja

Nema `Freezable` dijeljenja kao u WPF-u. Drugo `Path.Data = ista instanca` baca
`ArgumentException: Value does not fall within the expected range` — u runtimeu, ne pri buildu. Posljedice:

- **Ne keširati** instancu geometrije; keširati izvorni niz i graditi svježu instancu po pozivu.
- Geometrija koju vrati `XamlReader` **već je pridružena** privremenom elementu — treba je odspojiti
  (`parsed.Data = null`) prije nego se doda stvarnom `Path`-u.

Padne tek kad se ista ikona pojavi drugi put (dvije kartice, ili otvaranje ComboBoxa), pa lako prođe prvi test.

### Kod file-scoped namespacea alias ne može nadjačati zatvarajući namespace

```csharp
using Geometry = Microsoft.UI.Xaml.Media.Geometry;   // NE POMAŽE
namespace Inostvor.App.Controls;                     // → nađe NAMESPACE Inostvor.Geometry (CS0118)
```

`using` direktive stoje ISPRED deklaracije, dakle na globalnoj razini, a razrješavanje imena prvo pretraži
članove zatvarajućih namespaceova. Rješenje je alias pod **drugim** imenom (`XamlGeometry`, `XamlPath`).
Isto vrijedi za `Path` (`ImplicitUsings` uvlači `System.IO` → CS0104).

### Već poznato od ranije, ponavlja se

- Enum ComboBox: `SelectedItem` OneWay + `SelectionChanged` u code-behindu. TwoWay `x:Bind` na value-type enum
  zna upisati `null` pri zamjeni izvora.
- Klasični `{Binding}` u `DataTemplate`-u razrješava SAMO instancne članove — `static` razbije `ItemsSource`.
- `x:Bind` u `DataTemplate`-u razrješava samo članove `x:DataType`-a; za sve ostalo treba konverter.
- `MenuFlyout` nema `ItemsSource` — stavke se grade u code-behindu, i to na `Opening` ako se izvor mijenja.

### `TextWrapping="Wrap"` ne radi unutar horizontalnog `StackPanel`-a (2026-09-06, nalaz 7.1)

`StackPanel` djetetu daje **neograničenu** raspoloživu širinu u smjeru slaganja, pa `TextBlock` nikad ne dođe
do točke prelamanja — tekst se produži i odreže na rubu roditelja. Svojstvo je postavljeno, izgleda ispravno u
kodu, a vizualno ne radi ništa.

Konkretna šteta: u checklisti spremnosti bila je odrezana upravo najvažnija poruka
(„Tehnologija nije kompatibilna s klasifikacijom **— odaberite odgovarajući profil**"), pa je izgledalo kao da
aplikacija ne kaže što učiniti — a govorila je.

Rješenje: `Grid` s `Auto` + `*` stupcem umjesto horizontalnog `StackPanel`-a kad god jedno dijete mora prelamati.

## Jedan pojam — jedno svojstvo (2026-09-06, nalaz 7.1)

`SinglePartViewModel` je imao dva svojstva koja su oba odgovarala na „postoji li putanja", ali s različitim
značenjem: `HasToolpath` (proizvodno stanje: je li izračunata) i `PlacedToolpath` (prikaz: što nacrtati).
`PlacedToolpath` je uz to nosio *tihi fallback* — komponirao je putanju iz `_result` kad god dio nosi snimku
tehnologije.

Kad se klasifikacija promijenila, ta dva pojma su se **razišla**: gumb i statistika su ispravno rekli da putanje
nema, a crtež, legenda i simulacija su i dalje pokazivali rez izračunat za staru debljinu. Tri potrošača,
jedan pogrešan izvor.

Pravilo koje iz toga slijedi:

1. Ako dva svojstva odgovaraju na slično pitanje, **imenuj razliku eksplicitno** i napiši u dokumentaciji zašto
   postoje oba. Ovdje: „izračun postoji" ≠ „smije se prikazati".
2. Fallback koji *proizvodi* podatak (a ne samo bira između postojećih) mora imati vlastiti uvjet valjanosti.
   Tihi fallback je najlakši način da UI počne tvrditi nešto što domena ne tvrdi.
3. Izvedeno stanje prikaza (npr. „Putanja spremna") **ne smije se zaključivati iz rezultata crtanja**. Prije je
   HUD pisao status na temelju „je li nešto nacrtano", pa je lagao zajedno s crtežom.

## Izvedeno stanje ne smije ovisiti o redoslijedu pretplata (2026-09-11, nalaz 10.2)

**Pravilo.** Kad više komponenti reagira na istu promjenu, konačno stanje mora biti **determinističko neovisno
o redoslijedu registracije pretplata**. Ako ispravnost ovisi o tome tko se prvi pretplatio, to nije rješenje
nego slučajnost koja će pasti čim se promijeni redoslijed konstrukcije, DI registracija ili se doda četvrti
pretplatnik.

Praktične posljedice:

- Handler koji **čisti** izvedeno stanje ne smije se oslanjati na to da je drugi handler već ažurirao izvor.
  Umjesto toga: izvor sam javlja promjenu, a čišćenje se veže na taj događaj.
- Kad dvije komponente slušaju **istu** kolekciju/događaj, pretpostavi da mogu vidjeti **međustanje**.
- Ako redoslijed ipak mora biti određen (npr. seed cachea prije reobrade, ADR-035 6b-1), to je **invarijanta**
  i piše se kao takva, uz test — a ne kao tiha ovisnost o mjestu poziva.

Tri promašaja iz istog kruga, svi su prošli build i cijeli test suite:

1. **Čišćenje scene nakon crtanja.** `ApplyDocumentCore` je praznio `Viewport`/`LastToolpath` *nakon*
   `LoadDocument`, a `LoadDocument` kroz `Reprocessed → ShowSelectedPart` scenu upravo napuni. Undo je brisao
   crtež. Ispravak: čišćenje ide prije.
2. **Guard koji je gutao dva slučaja.** `RefreshFromSelection` je s `if (node is not null)` jednako tretirao
   „odabir nije Part" (čvor mora ostati) i „čvor više ne postoji" (mora otići), pa je Properties nudio
   uređivanje dijela iz prethodnog projekta.
3. **Dvije pretplate na `Parts.CollectionChanged`.** `MainViewModel` (čisti selekciju) i `JobExplorerProvider`
   (pregrađuje stablo) slušaju isti događaj; MainViewModel je registriran prvi, pa je čistio dok je mrtvi čvor
   još bio u stablu. Ispravak nije bio preurediti pretplate nego pustiti stablo da **samo javi** gubitak čvora.

Uz to, jedna metodološka pouka koja je ovdje došla na naplatu tri puta: **testiran je sloj na kojem se radilo,
a ne sloj koji korisnik gleda.** Testovi su provjeravali `ISelectionService`, dok Properties panel čita
`ProjectExplorerViewModel.SelectedProperties` — drugu granu. Test koji ne prolazi kroz potrošača ne dokazuje
da potrošač vidi istinu.

## Izvedeno stanje mora biti VIDLJIVO kad se promijeni (2026-09-11, nalazi 7.5 · 10.2 · 10.6)

**Pravilo.** Točan izračun nije dovoljan. Kad se ispravnost ili valjanost izvedenog stanja promijeni,
korisnik mora dobiti novu informaciju. Ako izračun kaže jedno, a zaslon i dalje pokazuje staro, sustav
lažе — bez obzira na to što je logika ispravna.

Ovo je blizanac pravila o redoslijedu pretplata iznad, ali je **različit kvar**: ondje je stanje bilo krivo,
ovdje je stanje točno a nitko ga nije pročitao.

**Četiri slučaja iz istog ciklusa** — u svakom je izračun bio ispravan, a UI nije saznao:

1. **7.5 — potvrda odstupanja.** `NeedsDeviationAcknowledgement` i `HasAcknowledgedDeviation` bila su
   računata svojstva bez `PropertyChanged`, dok je `Gates` bio `ObservableProperty`. Checklist se osvježio,
   gumbi nisu — korisnik je vidio „Poništi potvrdu" bez „Potvrđujem odstupanje".
2. **Properties nakon brisanja.** `SelectedNode` je ostajao na mrtvom čvoru; panel je nudio uređivanje
   dijela iz prethodnog projekta.
3. **Undo restore.** `_selection.Current` je držao stari `Part` record, pa se Properties nije preračunao i
   poništavanje debljine izgledalo je kao da ne radi.
4. **10.6 — gumb „Pregled".** `OnLastToolpathChanged` osvježavao je `CanExecute` samo za
   `ExportGCodeCommand`. Pregled dijeli isti gate, ali nije bio na popisu: `CanExecute` točan, gumb trajno
   siv.

**Praktične provjere pri pisanju izvedenog stanja:**

- računato svojstvo (`=>`) nema notifikaciju samo po sebi — mora ga netko eksplicitno dići
- kad dva svojstva dijele isti ulaz, moraju dijeliti i obavijest (slučaj 4)
- kad se kolekcija pregradi, reference na stare elemente su mrtve, ne zastarjele (slučajevi 2 i 3)
- ViewModel koji se **gradi nanovo** to dobiva besplatno; onaj koji **živi** mora sam javljati. Zato se isti
  kvar u Single Partu često ne vidi, a u Jobu se vidi.

**Ovo je kriterij za pregled, ne povod za refaktor.** Ne prepravljamo postojeći kod zbog njega; koristimo ga
kad ionako otvaramo neko područje.
