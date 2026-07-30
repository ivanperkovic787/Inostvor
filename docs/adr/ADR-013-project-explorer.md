# ADR-013 — Project Explorer i UI-infrastruktura (rev.2)

**Status:** PRIHVAĆENO rev.2 (odluka vlasnika projekta, 2026-07-29)
**Datum:** 2026-07-29
**Zamjenjuje:** rev.1 (prihvaćena 2026-07-29) — rev.1 odluke o rasporedu ostaju; rev.2
ispravlja coupling (shell↔moduli), uvodi document-centric istinu, TabControl desni panel,
neutralnu selekciju i `ICanvasRenderer`.
**Kontekst:** Prva vidljiva V2 UI faza. Explorer je NOSIVI dio cijele aplikacije (kao
Solution Explorer u Visual Studiju) i mora podnijeti sve buduće module bez refaktora.

## Načela (obvezujuća)

1. **Explorer je isključivo navigator projekta** — prikazuje STRUKTURU, ne stanje i ne
   poslovnu logiku.
2. **UI ne posjeduje stanje.** Jedini izvor istine ostaje `ProjectDocument` (ADR-005).
   Svi VM-ovi, čvorovi i paneli su PROJEKCIJE nad dokumentom; mutacije mijenjaju dokument,
   projekcije se osvježavaju.
3. **Jedan plugin/provider obrazac kroz cijeli UI** (isti kao `IPostProcessorPlugin`,
   `IReportContributor`, `INestingStrategy`): Explorer → `IExplorerNodeProvider`, desni
   paneli → `IWorkspacePanelProvider`, Properties → `DataTemplateSelector`, Canvas →
   `ICanvasRenderer`. Svi su OTVORENI SKUPOVI registrirani preko DI.
4. **Shell ne poznaje module.** Ljuska (Explorer/paneli/canvas host) vidi SAMO sučelja
   providera. Provider vidi ISKLJUČIVO svoj modul; ovisnosti dobiva preko DI, nikad preko
   konteksta koji imenuje tuđi ViewModel.
5. **UI-interakcije preko malog servisnog seama** (`IFilePickerService`, `IMessageService`,
   …) injektiranog u provider/komandu — BEZ eventa na shellu, BEZ `IInteractionRequest`.
6. **Novi modul = registracija**, ništa više: novi provider(i) + node(s) + Property-VM +
   renderer. Nula izmjena postojeće infrastrukture.
7. **Validation i Manufacturing Review NISU u Exploreru.** Struktura (Explorer) i stanje
   (Validation/Review) su različiti koncepti; Review/Validation su zasebni Workspace paneli.
8. **`ProjectSession` je kratkoživući** (`IDisposable`): stvara se pri OTVARANJU projekta i
   potpuno dispose-a pri ZATVARANJU. Nema globalnog dugoživućeg stanja.
9. **`ICanvasRenderer` je isključivo read-only** — nikada ne mijenja domenski model (samo crta).
10. **`ISelectionService` od početka podržava KOLEKCIJU selekcije** (`SelectedItems`), iako
    RC1 koristi samo jednu stavku (`Current` = primarna).
11. **`IWorkspacePanelProvider` definira redoslijed** panela (`Order`/`Priority`).

## 1. Izvor istine: `ProjectSession` nad `ProjectDocument`

Uvodi se `ProjectSession` (`IDisposable`, KRATKOŽIVUĆI — načelo #8) koji drži AKTUALNI
`ProjectDocument` i javlja promjene (`event`/observable, uvijek na UI threadu). Stvara se pri
otvaranju projekta, potpuno dispose-a pri zatvaranju (otpušta sve pretplate). Sve mutacije
(dodaj/obriši dio, promijeni količinu, nest, …) prolaze kroz session i proizvode novi/ažurirani
dokument. Explorer, Properties
i paneli se PRETPLATE na session i preslože se na promjenu.

Time se rješavaju i tri tihe zamke: (a) **rebuild pri open/close projekta** = promjena sessiona;
(b) **thread-affinitet** = session javlja na UI thread; (c) **curenje pretplata** = provideri se
vežu na session, ne na pojedine kolekcije, i odjavljuju se pri promjeni sessiona.

Posljedica na postojeći kod: `JobViewModel` prestaje BITI vlasnik istine (živa
`ObservableCollection` kao izvor) i postaje **command-facade + projekcija** nad sessionom —
izlaže operacije i projicirane retke, ali istina je `ProjectDocument` u sessionu.

## 2. Model čvora — polimorfan, s `Payload`

```
IExplorerNode
  string Title { get; }
  string Glyph { get; }
  ObservableCollection<IExplorerNode> Children { get; }
  bool IsExpanded { get; set; }
  object? Properties { get; }   // Property-VM za desni panel (DataTemplateSelector po tipu)
  object? Payload { get; }       // GOLI backend model (Part/Sheet/…) za selekciju + canvas
  IReadOnlyList<ExplorerCommand> Commands { get; }
```

`Payload` je novo (rev.2): neutralan handle na backend model koji Canvas i SelectionService
koriste BEZ poznavanja tipa čvora. Konkretni čvorovi (PartNode, SheetNode, …) ostaju interni.

## 3. Provideri — neutralan kontekst

```
IExplorerNodeProvider
  int Order { get; }
  IReadOnlyList<IExplorerNode> CreateNodes(ExplorerContext context);

ExplorerContext { ProjectSession Session; ISelectionService Selection; }
```

Kontekst NE imenuje nijedan modulski VM (ispravak rev.1, gdje je nosio `JobViewModel`).
Provider svoje ovisnosti (repozitorije, servise) dobiva kroz vlastiti konstruktor (DI).
RC1 provideri: Job (Parts/Sheets), Library (Technologies/Machine Profiles), Report. Budući
(bez izmjene ljuske): Nesting, Remnants, Shape Catalog, Machine…

## 4. Selekcija i Canvas — `ISelectionService` + `ICanvasRenderer`

```
ISelectionService {
    object? Current { get; }                       // primarna selekcija (RC1 koristi samo ovo)
    IReadOnlyList<object> SelectedItems { get; }    // kolekcija od početka (načelo #10)
    event ... Changed;
    void SelectItem(object? payload);               // postavi jednu (primarnu); "Select" je VB keyword (CA1716)
    void SetSelection(IReadOnlyList<object> payloads);
}
ICanvasRenderer   { bool CanRender(object payload); void Render(object payload, <canvas ctx>); }
```

`ICanvasRenderer` je READ-ONLY (načelo #9): prima payload i crta, NIKAD ne mijenja domenski
model. `ISelectionService` od početka nosi `SelectedItems` (višestruka selekcija) — RC1 puni
samo jednu, ali multi-select ne traži kasniji refaktor.

Explorer pri odabiru čvora poziva `Selection.Select(node.Payload)` — i NIŠTA više (nema logike
crtanja u Exploreru, načelo #1/#9). Viewport je pretplaćen na `ISelectionService`, iz DI skupa
`IEnumerable<ICanvasRenderer>` nađe onaj koji `CanRender(payload)` i nacrta. Nema `switch`/`if`
po tipu payloada (načelo #3). Novi tip objekta na canvasu = novi `ICanvasRenderer` registriran
u DI.

## 5. Desni panel — `TabControl` iz `IWorkspacePanelProvider`

```
IWorkspacePanelProvider
  int Order { get; }
  string Title { get; }         // npr. "Properties", "Review", "Validation"
  object CreatePanel(ProjectSession session, ISelectionService selection);
```

Desni panel je `TabControl` čiji tabovi dolaze iz otvorenog skupa providera — bez ugrađenog
popisa tabova, bez `switch`. Dvije vrste taba po prirodi podataka:

- **Properties** — SELECTION-DRIVEN: sadržaj = `DataTemplateSelector` nad `Selection.Current`
  (tj. nad `node.Properties`). Mijenja se s odabirom.
- **Validation / Review / (buduće: Output, Statistics, Nesting Info, Machine Info)** —
  GLOBALNI alati: vežu vlastite VM-ove, ne ovise o selekciji (načelo #7).

Tako Validation i Review OSTAJU zasebni (ne sele se u Explorer), a panel ne raste u beskonačnu
listu.

## 6. Properties — `DataTemplateSelector` po tipu Property-VM-a

Čvor izlaže `Properties` (Property-VM). Selektor (App resursi) preslikava TIP Property-VM-a →
`DataTemplate`. Novi modul → novi Property-VM + novi template; selektor jezgre se ne dira.
Properties čitaju gotove backend vrijednosti — ništa se ne preračunava (načelo #2).

## 7. Komande — toolbar + desni klik, kroz servisni seam

Komanda čvora = naslov + glif + `ICommand`. Prikazuje se u **toolbaru** (za odabrani čvor) I u
**desni-klik `MenuFlyout`** (načelo #8 iz rasprave). Akcija komande koristi servisni seam
(`IFilePickerService` za „Add DXF", `IMessageService` za potvrde) i mutira `ProjectSession`;
NE diže evente na shellu. `CanExecute` se re-evaluira na promjenu sessiona (npr. „Generate
G-code" tek kad je nestano, „Nest" tek kad ima limova). Primjeri: Add DXF, Add Shape, Delete,
Duplicate, Rename, Generate Toolpath, Nest, Generate G-code, Properties.

## 8. Raspored (potvrđen rev.1, dorada rev.2)

```
+------------------+----------------------------+----------------------+
| Project Explorer |          Canvas            |  Desni TabControl    |
| (IExplorerNode   |   (postojeći, ICanvas-     |  [Properties][Review]|
|  Provider skup)  |    Renderer po payloadu)   |  [Validation] …      |
+------------------+----------------------------+----------------------+
```

Explorer lijevo, Canvas u sredini (ostaje), desno `TabControl`. Validation/Review su tabovi
desno — NE u Exploreru.

## 9. Sloj i testabilnost

Model čvorova, provideri, paneli i Property-VM-ovi → `Inostvor.ViewModels` (ili modulski
projekti s `AddInostvorX` ekstenzijama). `ICanvasRenderer` → `Inostvor.Rendering`.
`ProjectSession`/`ISelectionService` → aplikacijska/Core razina (bez WinUI). App drži SAMO
XAML, `DataTemplateSelector` i DI kompoziciju. Sve (session, provideri, selekcija, paneli) je
testabilno bez XAML-a.

## 10. Delta na postojećem (zelenom) rev.1 kodu

Ostaje: provideri, konkretni čvorovi, `DataTemplateSelector`, PartItemViewModel, testovi
(uz prilagodbu na neutralni kontekst). Mijenja se:

- **Ukloniti** `ExplorerContext.Job`, `ProjectExplorerViewModel.Job`, evente
  `AddDxfRequested`/`AddShapeRequested` (curenja modula u shell).
- **Uvesti** `ProjectSession` kao izvor istine; `JobViewModel` → command-facade/projekcija.
- **Dodati** `Payload` na `IExplorerNode`.
- **Dodati** `ISelectionService` + `ICanvasRenderer` seam.
- **Dodati** `IWorkspacePanelProvider` + desni `TabControl`.
- **Servisni seam** za komande (`IFilePickerService` postoji; dodati `IMessageService` po potrebi).

## 11. Redoslijed implementacije (nakon odobrenja)

1. `ProjectSession` (izvor istine) + notifikacija + testovi.
2. Neutralni Explorer core (kontekst bez modula) + `Payload` + prilagođeni provideri + testovi.
3. `ISelectionService` + `ICanvasRenderer` seam (renderer za Part; ostali kasnije) + testovi.
4. `IWorkspacePanelProvider` + `TabControl` (Properties + Validation + Review).
5. Servisni seam komandi (picker/message) + komande na čvorovima (toolbar + desni klik).
6. XAML ljuska + `DataTemplateSelector` + integracija u MainWindow.
7. Smoke test: 5 DXF + 2 oblika → čvorovi + status; uredi u Properties; spremi/otvori →
   stablo i dokument identični.

## 12. Rizik

Najveći dio je document-centric preustroj (`JobViewModel` prestaje biti vlasnik istine).
Radi se POSTUPNO: prvo `ProjectSession` kao istina, pa projekcije čitaju iz njega — bez
diranja backenda (ADR-010/011/012 ostaju netaknuti).
