using CommunityToolkit.Mvvm.Input;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.ViewModels;
using Inostvor.ViewModels.Explorer;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Project Explorer (ADR-013): stablo se slaže iz providera (otvoren skup), redoslijed sekcija
/// je determinističan, PartNode odražava živi status iz backenda, komande čvora idu kroz
/// JobViewModel, a odabir čvora puni desni Properties panel. Sve bez XAML-a.
/// </summary>
public sealed class ProjectExplorerTests
{
    private const string RingId = "inostvor.shape.ring";

    [Fact]
    public void Stablo_ImaKorijenISekcijeUDeterministickomRedoslijedu()
    {
        var explorer = BuildExplorer(out _);

        explorer.RootNodes.Count.ShouldBe(1);
        var root = explorer.RootNodes[0];
        root.Title.ShouldStartWith("Projekt");
        root.Children.Select(c => c.Title)
            .ShouldBe(["Pozicije", "Limovi", "Tehnologije", "Profili strojeva", "Manufacturing Report"]);
    }

    [Fact]
    public void DodavanjeDijela_ZivoOsvjeziCvorDijela()
    {
        var explorer = BuildExplorer(out var job);
        var dijelovi = Section(explorer, "Pozicije");

        dijelovi.Children.Count.ShouldBe(0);
        job.AddShapePart(RingId);

        dijelovi.Children.Count.ShouldBe(1);
        dijelovi.Children[0].Title.ShouldBe("Prsten");
    }

    [Fact]
    public void PartNode_Properties_JeIstiPartItemViewModel()
    {
        var explorer = BuildExplorer(out var job);
        var item = job.AddShapePart(RingId);

        var node = Section(explorer, "Pozicije").Children[0];
        node.Properties.ShouldBeSameAs(item);
    }

    [Fact]
    public async Task KomandaObrisi_UzPotvrdu_MicheDioKrozJobViewModel()
    {
        var explorer = BuildExplorer(out var job); // messages.ConfirmAsync → true (default)
        job.AddShapePart(RingId);
        var dijelovi = Section(explorer, "Pozicije");
        var obrisi = dijelovi.Children[0].Commands.Single(c => c.Title == "Obriši");

        await ((IAsyncRelayCommand)obrisi.Command).ExecuteAsync(null);

        job.Parts.Count.ShouldBe(0);
        dijelovi.Children.Count.ShouldBe(0);
    }

    [Fact]
    public async Task KomandaDodajDxf_UvoziDioKrozPicker()
    {
        var job = BuildJob(null);
        var picker = Substitute.For<IFilePickerService>();
        picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>())
            .Returns(Task.FromResult<IReadOnlyList<string>>([@"C:\p\Nosac.dxf"]));
        var messages = Substitute.For<IMessageService>();
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, picker, messages, selection, Substitute.For<IShapeCatalogPicker>())], selection);
        var dodaj = explorer.RootNodes[0].Children
            .Single(c => c.Title == "Pozicije").Commands.Single(c => c.Title == ImportFormats.AddDrawingLabel); // R3-E (B): „Dodaj crtež (DXF/DWG)"

        await ((IAsyncRelayCommand)dodaj.Command).ExecuteAsync(null);

        job.Parts.Count.ShouldBe(1);
        job.Parts[0].Name.ShouldBe("Nosac");
    }

    /// <summary>R3-E E2 (R3-D20): birač dobiva ekstenzije iz usmjerivača; DWG dio nosi format DWG (po ekstenziji).</summary>
    [Fact]
    public async Task KomandaDodajCrtez_SUsmjerivacem_DxfIDwg_FormatPoEkstenziji()
    {
        var job = BuildJob(null);
        var picker = Substitute.For<IFilePickerService>();
        picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>())
            .Returns(Task.FromResult<IReadOnlyList<string>>([@"C:\p\Nosac.DWG"]));
        var selection = new SelectionService();
        var router = new Inostvor.Sdk.Import.ImportRouter([new FakeFormatPlugin("t.dxf", ".dxf"), new FakeFormatPlugin("t.dwg", ".dwg")]);
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, picker, Substitute.For<IMessageService>(), selection, Substitute.For<IShapeCatalogPicker>(), router)], selection);
        var dodaj = explorer.RootNodes[0].Children
            .Single(c => c.Title == "Pozicije").Commands.Single(c => c.Title == "Dodaj crtež (DXF/DWG)");

        await ((IAsyncRelayCommand)dodaj.Command).ExecuteAsync(null);

        await picker.Received(1).PickOpenFilesAsync(Arg.Is<IReadOnlyList<string>>(e => e.SequenceEqual(DwgAndDxf)));
        var part = job.Parts.ShouldHaveSingleItem();
        part.TypeLabel.ShouldBe("DWG");
        part.Part.Provenance!.Format.ShouldBe("DWG");
    }

    [Fact]
    public async Task KomandaDodajCrtez_BezUsmjerivaca_SamoDxfKaoPrije()
    {
        var job = BuildJob(null);
        var picker = Substitute.For<IFilePickerService>();
        picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>()).Returns(Task.FromResult<IReadOnlyList<string>>([@"C:\p\Nosac.dxf"]));
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, picker, Substitute.For<IMessageService>(), selection, Substitute.For<IShapeCatalogPicker>())], selection);
        var dodaj = explorer.RootNodes[0].Children.Single(c => c.Title == "Pozicije").Commands.Single(c => c.Title == ImportFormats.AddDrawingLabel);

        await ((IAsyncRelayCommand)dodaj.Command).ExecuteAsync(null);

        await picker.Received(1).PickOpenFilesAsync(Arg.Is<IReadOnlyList<string>>(e => e.SequenceEqual(DxfOnly)));
        job.Parts.ShouldHaveSingleItem().TypeLabel.ShouldBe("DXF");
    }

    /// <summary>
    /// R3-E2b (R3-D21): uvoz kroz Explorer „Dodaj crtež" javlja ISTI statusni sažetak preskočenih entiteta kao alatna
    /// traka — razlog nije samo u konzoli. Regresija ručne provjere E2 (točka 2b).
    /// </summary>
    [Fact]
    public async Task KomandaDodajCrtez_NepodrzaniEntitet_StatusDobivaSazetak()
    {
        var job = BuildJob(null);
        var picker = Substitute.For<IFilePickerService>();
        picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>())
            .Returns(Task.FromResult<IReadOnlyList<string>>([@"C:\p\ellipse_full.dwg"]));
        var withEllipse = Core.Model.Import.ImportResult.Ok(
            [],
            [new Core.Model.Import.ImportWarning(Core.Model.Import.ImportWarningCodes.UnsupportedEntity,
                "Entitet tipa 'Ellipse' nije podržan (ELLIPSE iz DWG-a još nije podržan, čeka odluku R3-D15) i preskočen je.", "1F")],
            "Millimeters", 1.0, []);
        var router = new Inostvor.Sdk.Import.ImportRouter(
            [new FakeFormatPlugin("t.dxf", ".dxf"), new FakeFormatPlugin("t.dwg", ".dwg", withEllipse)]);
        var status = new RecordingStatusSink();
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, picker, Substitute.For<IMessageService>(), selection, Substitute.For<IShapeCatalogPicker>(), router, status)],
            selection);
        var dodaj = explorer.RootNodes[0].Children.Single(c => c.Title == "Pozicije").Commands.Single(c => c.Title == ImportFormats.AddDrawingLabel);

        await ((IAsyncRelayCommand)dodaj.Command).ExecuteAsync(null);

        var reported = status.Reports.ShouldHaveSingleItem().ShouldHaveSingleItem();
        reported.Path.ShouldBe(@"C:\p\ellipse_full.dwg");
        ImportFormats.LoadedStatus(status.Reports[0])
            .ShouldBe("Učitano: ellipse_full.dwg — preskočeno entiteta: 1 (nepodržano ili neispravno, razlozi u konzoli)");
        job.Parts.ShouldHaveSingleItem().TypeLabel.ShouldBe("DWG");
    }

    private sealed class RecordingStatusSink : IImportStatusSink
    {
        public List<IReadOnlyList<ImportedDrawing>> Reports { get; } = [];

        public void ReportImported(IReadOnlyList<ImportedDrawing> imports) => Reports.Add(imports);
    }

    private static readonly string[] DwgAndDxf = [".dwg", ".dxf"];
    private static readonly string[] DxfOnly = [".dxf"];

    private sealed class FakeFormatPlugin(string id, string extension, Core.Model.Import.ImportResult? result = null)
        : Inostvor.Sdk.Import.IImportPlugin, Inostvor.Sdk.Import.IImportIdentitySource
    {
        public string Id => id;

        public string Name => id;

        public Version Version => new(1, 0, 0);

        public IReadOnlyList<string> FileExtensions { get; } = [extension];

        public void Initialize(Inostvor.Sdk.IPluginHost host)
        {
        }

        public IDxfImporter CreateImporter()
        {
            var importer = Substitute.For<IDxfImporter>();
            importer.Name.Returns(id);
            if (result is not null)
            {
                importer.Import(Arg.Any<string>()).Returns(result);
            }

            return importer;
        }

        public IImportIdentityProvider CreateIdentityProvider() => Substitute.For<IImportIdentityProvider>();
    }

    [Fact]
    public async Task KomandaDodajDxf_Duplikat_JaviObavijest()
    {
        var job = BuildJob(null);
        var picker = Substitute.For<IFilePickerService>();
        picker.PickOpenFilesAsync(Arg.Any<IReadOnlyList<string>>())
            .Returns(Task.FromResult<IReadOnlyList<string>>([@"C:\p\Nosac.dxf"]));
        var messages = Substitute.For<IMessageService>();
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, picker, messages, selection, Substitute.For<IShapeCatalogPicker>())], selection);
        var dodaj = explorer.RootNodes[0].Children
            .Single(c => c.Title == "Pozicije").Commands.Single(c => c.Title == ImportFormats.AddDrawingLabel); // R3-E (B): „Dodaj crtež (DXF/DWG)"

        await ((IAsyncRelayCommand)dodaj.Command).ExecuteAsync(null); // prvi uvoz
        await ((IAsyncRelayCommand)dodaj.Command).ExecuteAsync(null); // isti DXF — duplikat

        job.Parts.Count.ShouldBe(1); // nije dodan drugi
        await messages.Received(1).ShowAsync("Uvoz DXF-a", Arg.Is<string>(m => m.Contains("Preskočeno")));
    }

    [Fact]
    public void SelekcijaIzGalerije_OznaciKvacicuUStablu()
    {
        var job = BuildJob(null);
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, Substitute.For<IFilePickerService>(), Substitute.For<IMessageService>(), selection, Substitute.For<IShapeCatalogPicker>())],
            selection);
        var item = job.AddShapePart(RingId);
        var node = explorer.RootNodes[0].Children.Single(n => n.Title == "Pozicije").Children[0];

        node.IsSelected.ShouldBeFalse();
        selection.SelectItem(item.Part); // kao klik u galeriji (isti SelectionService)

        node.IsSelected.ShouldBeTrue(); // kvačica u stablu se pojavi
    }

    [Fact]
    public void AktivnaOznaka_PratiCurrent_NeOstajeNaStarom()
    {
        var job = BuildJob(null);
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, Substitute.For<IFilePickerService>(), Substitute.For<IMessageService>(), selection, Substitute.For<IShapeCatalogPicker>())],
            selection);
        var a = job.AddShapePart(RingId);
        var b = job.AddShapePart(RingId);
        var dijelovi = explorer.RootNodes[0].Children.Single(n => n.Title == "Pozicije");

        selection.SelectItem(a.Part); // aktivan a
        selection.SelectItem(b.Part); // aktivan b — oznaka mora prijeći na b

        dijelovi.Children[0].IsSelected.ShouldBeFalse(); // a više nije označen
        dijelovi.Children[0].IsActive.ShouldBeFalse();
        dijelovi.Children[1].IsSelected.ShouldBeTrue();
        dijelovi.Children[1].IsActive.ShouldBeTrue();
    }

    [Fact] // ADR-037 O2: desni klik (SetActivePart) → Current, Selection NEPROMIJENJEN
    public void SetActivePart_PostaviCurrent_NeDiraSelection()
    {
        var job = BuildJob(null);
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, Substitute.For<IFilePickerService>(), Substitute.For<IMessageService>(), selection, Substitute.For<IShapeCatalogPicker>())],
            selection);
        job.AddShapePart(RingId);
        job.AddShapePart(RingId);
        job.AddShapePart(RingId);
        var pozicije = explorer.RootNodes[0].Children.Single(n => n.Title == "Pozicije");

        selection.SetSelection([pozicije.Children[0].Payload!, pozicije.Children[1].Payload!]); // označeni A,B
        explorer.SetActivePart(pozicije.Children[2]);                                            // desni klik na C

        selection.SelectedItems.Count.ShouldBe(2);       // Selection {A,B} nepromijenjen
        pozicije.Children[0].IsSelected.ShouldBeTrue();  // A i dalje označen
        pozicije.Children[1].IsSelected.ShouldBeTrue();  // B i dalje označen
        pozicije.Children[2].IsSelected.ShouldBeFalse(); // C nije u Selection
        pozicije.Children[2].IsActive.ShouldBeTrue();    // ali JEST Active/Current
    }

    [Fact] // ADR-036: SHIFT-klik odabire RASPON od sidra do cilja (redoslijed stabla)
    public void SelectRange_OdSidraDoCilja_OznaciRaspon()
    {
        var job = BuildJob(null);
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, Substitute.For<IFilePickerService>(), Substitute.For<IMessageService>(), selection, Substitute.For<IShapeCatalogPicker>())],
            selection);
        job.AddShapePart(RingId);
        job.AddShapePart(RingId);
        job.AddShapePart(RingId);
        job.AddShapePart(RingId);
        var pozicije = explorer.RootNodes[0].Children.Single(n => n.Title == "Pozicije");

        explorer.SelectedNode = pozicije.Children[0]; // sidro = prvi
        explorer.SelectRange(pozicije.Children[2]);   // SHIFT → raspon 0..2

        pozicije.Children[0].IsSelected.ShouldBeTrue();
        pozicije.Children[1].IsSelected.ShouldBeTrue();
        pozicije.Children[2].IsSelected.ShouldBeTrue();
        pozicije.Children[3].IsSelected.ShouldBeFalse();
    }

    [Fact] // ADR-036: CTRL-klik toggle pojedinačno (dodaj pa makni)
    public void ToggleSelect_DodajPaMakni()
    {
        var job = BuildJob(null);
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, Substitute.For<IFilePickerService>(), Substitute.For<IMessageService>(), selection, Substitute.For<IShapeCatalogPicker>())],
            selection);
        job.AddShapePart(RingId);
        job.AddShapePart(RingId);
        var pozicije = explorer.RootNodes[0].Children.Single(n => n.Title == "Pozicije");

        explorer.SelectedNode = pozicije.Children[0];  // {0}
        explorer.ToggleSelect(pozicije.Children[1]);   // CTRL → {0,1}
        pozicije.Children[0].IsSelected.ShouldBeTrue();
        pozicije.Children[1].IsSelected.ShouldBeTrue();

        explorer.ToggleSelect(pozicije.Children[1]);   // CTRL ponovno → makni 1
        pozicije.Children[0].IsSelected.ShouldBeTrue();
        pozicije.Children[1].IsSelected.ShouldBeFalse();
    }

    [Fact] // ADR-036: CTRL pomakne sidro, SHIFT širi raspon od NOVOG sidra (zamjenjuje)
    public void CtrlPaShift_SidroSePomaklo()
    {
        var job = BuildJob(null);
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, Substitute.For<IFilePickerService>(), Substitute.For<IMessageService>(), selection, Substitute.For<IShapeCatalogPicker>())],
            selection);
        job.AddShapePart(RingId);
        job.AddShapePart(RingId);
        job.AddShapePart(RingId);
        job.AddShapePart(RingId);
        var pozicije = explorer.RootNodes[0].Children.Single(n => n.Title == "Pozicije");

        explorer.SelectedNode = pozicije.Children[0]; // sidro = 0
        explorer.ToggleSelect(pozicije.Children[1]);  // {0,1}, sidro = 1
        explorer.SelectRange(pozicije.Children[3]);   // SHIFT od sidra(1)..3 → {1,2,3}

        pozicije.Children[0].IsSelected.ShouldBeFalse(); // izvan novog raspona
        pozicije.Children[1].IsSelected.ShouldBeTrue();
        pozicije.Children[2].IsSelected.ShouldBeTrue();
        pozicije.Children[3].IsSelected.ShouldBeTrue();
    }

    [Fact]
    public void KvacicaSamoNaDijelovima_NeNaTehnologijama()
    {
        // BUG: kvačica se prikazivala na svim čvorovima; označavanje tehnologije nije mijenjalo selekciju
        // pa je „Obriši" brisao otvoreni dio. Kvačica smije SAMO na dijelovima.
        var explorer = BuildExplorer(out var job, technologies: [new TechnologyEntry { Name = "Čelik 3 mm" }]);
        job.AddShapePart(RingId);

        var dio = Section(explorer, "Pozicije").Children[0];
        var tehnologija = Section(explorer, "Tehnologije").Children[0];

        dio.IsCheckable.ShouldBeTrue();
        tehnologija.IsCheckable.ShouldBeFalse();
    }

    [Fact]
    public void KvacicaClick_ToggleSelekciju()
    {
        var job = BuildJob(null);
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, Substitute.For<IFilePickerService>(), Substitute.For<IMessageService>(), selection, Substitute.For<IShapeCatalogPicker>())],
            selection);
        var a = job.AddShapePart(RingId);
        var dijelovi = explorer.RootNodes[0].Children.Single(n => n.Title == "Pozicije");

        explorer.ToggleNodeSelection(dijelovi.Children[0]); // označi
        selection.SelectedItems.OfType<Part>().Any(p => p.Id == a.Part.Id).ShouldBeTrue();
        dijelovi.Children[0].IsSelected.ShouldBeTrue();

        explorer.ToggleNodeSelection(dijelovi.Children[0]); // odznači
        dijelovi.Children[0].IsSelected.ShouldBeFalse();
    }

    [Fact]
    public void ViseselektiranoIzGalerije_OznaciSveKvacice()
    {
        var job = BuildJob(null);
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, Substitute.For<IFilePickerService>(), Substitute.For<IMessageService>(), selection, Substitute.For<IShapeCatalogPicker>())],
            selection);
        var a = job.AddShapePart(RingId);
        var b = job.AddShapePart(RingId);
        job.AddShapePart(RingId);
        var dijelovi = explorer.RootNodes[0].Children.Single(n => n.Title == "Pozicije");

        selection.SetSelection([a.Part, b.Part]); // Ctrl-klik u galeriji

        dijelovi.Children[0].IsSelected.ShouldBeTrue();
        dijelovi.Children[1].IsSelected.ShouldBeTrue();
        dijelovi.Children[2].IsSelected.ShouldBeFalse();
    }

    [Fact]
    public async Task KomandaObrisi_ViseSelektiranih_BriseCijeliSkup_UzJednuPotvrdu()
    {
        var job = BuildJob(null);
        var selection = new SelectionService();
        var messages = Substitute.For<IMessageService>();
        messages.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult(true));
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, Substitute.For<IFilePickerService>(), messages, selection, Substitute.For<IShapeCatalogPicker>())],
            selection);

        var a = job.AddShapePart(RingId);
        var b = job.AddShapePart(RingId);
        var c = job.AddShapePart(RingId);
        selection.SetSelection([a.Part, b.Part]); // višestruka selekcija (a + b)

        var dijelovi = explorer.RootNodes[0].Children.Single(n => n.Title == "Pozicije");
        var obrisiA = dijelovi.Children[0].Commands.Single(x => x.Title == "Obriši");
        await ((IAsyncRelayCommand)obrisiA.Command).ExecuteAsync(null);

        job.Parts.Count.ShouldBe(1);
        job.Parts[0].ShouldBeSameAs(c);
        await messages.Received(1).ConfirmAsync("Brisanje dijelova", Arg.Is<string>(m => m.Contains('2')));
    }

    /// <summary>
    /// Tipka Delete (job mod / popis grupa u nestingu) ide ISTIM putem kao „Obriši": jedna potvrda, cijela
    /// višestruka selekcija, isti RemoveParts.
    /// </summary>
    [Fact]
    public async Task TipkaDelete_IstiPutKaoObrisi_CijelaSelekcija()
    {
        var job = BuildJob(null);
        var selection = new SelectionService();
        var messages = Substitute.For<IMessageService>();
        messages.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult(true));
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, Substitute.For<IFilePickerService>(), messages, selection, Substitute.For<IShapeCatalogPicker>())],
            selection);

        var a = job.AddShapePart(RingId);
        var b = job.AddShapePart(RingId);
        var c = job.AddShapePart(RingId);
        selection.SetSelection([a.Part, b.Part]);

        // `ShouldNotBeNull` nad Task-om vraća sam Task (CS4014), pa se postojanje provjerava izričito.
        var zadatak = explorer.DeleteCurrentPart();
        (zadatak is not null).ShouldBeTrue("odabran je dio, komanda mora krenuti");
        await zadatak!;

        job.Parts.ShouldHaveSingleItem().ShouldBeSameAs(c);
        await messages.Received(1).ConfirmAsync("Brisanje dijelova", Arg.Is<string>(m => m.Contains('2')));
    }

    /// <summary>Delete bez odabranog dijela ne radi ništa; odustajanje od potvrde ne briše ništa.</summary>
    [Fact]
    public async Task TipkaDelete_BezOdabiraIliOdustajanja_NistaSeNeBrise()
    {
        var job = BuildJob(null);
        var selection = new SelectionService();
        var messages = Substitute.For<IMessageService>();
        messages.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult(false));
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, Substitute.For<IFilePickerService>(), messages, selection, Substitute.For<IShapeCatalogPicker>())],
            selection);
        var a = job.AddShapePart(RingId);
        selection.SetSelection([]);

        explorer.DeleteCurrentPart().ShouldBeNull("ništa nije odabrano");
        await messages.DidNotReceive().ConfirmAsync(Arg.Any<string>(), Arg.Any<string>());

        selection.SetSelection([a.Part]);
        await explorer.DeleteCurrentPart()!;

        job.Parts.Count.ShouldBe(1, "odustao od potvrde");
        await messages.Received(1).ConfirmAsync(Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public async Task KomandaObrisi_JedanSelektiran_BriseSamoNjega()
    {
        var job = BuildJob(null);
        var selection = new SelectionService();
        var messages = Substitute.For<IMessageService>();
        messages.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult(true));
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, Substitute.For<IFilePickerService>(), messages, selection, Substitute.For<IShapeCatalogPicker>())],
            selection);

        job.AddShapePart(RingId);
        var b = job.AddShapePart(RingId);
        selection.SetSelection([b.Part]);

        var dijelovi = explorer.RootNodes[0].Children.Single(n => n.Title == "Pozicije");
        var obrisiB = dijelovi.Children[1].Commands.Single(x => x.Title == "Obriši");
        await ((IAsyncRelayCommand)obrisiB.Command).ExecuteAsync(null);

        job.Parts.Count.ShouldBe(1);
        await messages.Received(1).ConfirmAsync("Brisanje dijela", Arg.Is<string>(m => m.Contains("Obrisati dio")));
    }

    [Fact]
    public void PartNode_Payload_JeDomenskiPart()
    {
        var explorer = BuildExplorer(out var job);
        var item = job.AddShapePart(RingId);

        var node = Section(explorer, "Pozicije").Children[0];

        node.Payload.ShouldBeSameAs(item.Part);
    }

    [Fact]
    public void OdabirCvora_PostavljaSelekcijuNaPayload()
    {
        var job = BuildJob(null);
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new JobExplorerProvider(job, Substitute.For<IFilePickerService>(), Substitute.For<IMessageService>(), selection, Substitute.For<IShapeCatalogPicker>()),
             new ReportExplorerProvider(job)], selection);
        var item = job.AddShapePart(RingId);
        var node = explorer.RootNodes[0].Children.Single(c => c.Title == "Pozicije").Children[0];

        explorer.SelectedNode = node;

        selection.Current.ShouldBeSameAs(item.Part);
    }

    [Fact]
    public void OdabirCvora_PuniProperties()
    {
        var explorer = BuildExplorer(out var job);
        var item = job.AddShapePart(RingId);
        var node = Section(explorer, "Pozicije").Children[0];

        explorer.SelectedNode = node;

        explorer.SelectedProperties.ShouldBeSameAs(item);
    }

    [Fact]
    public void Biblioteke_PostajuCvorovi()
    {
        var explorer = BuildExplorer(out _,
            technologies: [new TechnologyEntry { Name = "Čelik 3 mm" }],
            machines: [Machine("Plazma A")]);

        Section(explorer, "Tehnologije").Children.Select(c => c.Title).ShouldContain("Čelik 3 mm");
        Section(explorer, "Profili strojeva").Children.Select(c => c.Title).ShouldContain("Plazma A");
    }

    // ---- tvornice ----

    private static IExplorerNode Section(ProjectExplorerViewModel explorer, string title)
        => explorer.RootNodes[0].Children.Single(c => c.Title == title);

    private static ProjectExplorerViewModel BuildExplorer(
        out JobViewModel job,
        IReadOnlyList<TechnologyEntry>? technologies = null,
        IReadOnlyList<MachineProfile>? machines = null)
    {
        job = BuildJob(technologies);

        var techRepo = Substitute.For<ITechnologyRepository>();
        techRepo.GetAll().Returns(technologies ?? []);
        var machineRepo = Substitute.For<IMachineProfileRepository>();
        machineRepo.GetAll().Returns(machines ?? []);

        var picker = Substitute.For<IFilePickerService>();
        var messages = Substitute.For<IMessageService>();
        messages.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult(true));
        var selection = new SelectionService();

        IExplorerNodeProvider[] providers =
        [
            new JobExplorerProvider(job, picker, messages, selection, Substitute.For<IShapeCatalogPicker>()),
            new LibraryExplorerProvider(techRepo, machineRepo),
            new ReportExplorerProvider(job),
        ];

        return new ProjectExplorerViewModel(providers, selection);
    }

    private static JobViewModel BuildJob(IReadOnlyList<TechnologyEntry>? technologies)
    {
        var jobProcessor = Substitute.For<IJobProcessor>();
        jobProcessor.Process(Arg.Any<ProjectDocument>()).Returns(ci =>
        {
            var doc = ci.Arg<ProjectDocument>();
            return new JobResult
            {
                Parts = doc.Parts.Select(p => new JobPartResult
                {
                    Part = p,
                    Result = new PartResult
                    {
                        PartId = p.Id,
                        Validation = new ValidationReport([]),
                        Review = [],
                        Toolpaths = [new PartToolpath { Program = ToolpathProgram.Empty }],
                    },
                }).ToList(),
            };
        });

        var catalog = Substitute.For<IShapeTemplateCatalog>();
        var ring = Substitute.For<IShapeTemplate>();
        ring.Id.Returns(RingId);
        ring.DisplayName.Returns("Prsten");
        ring.Parameters.Returns([]);
        catalog.Templates.Returns([ring]);
        catalog.Find(RingId).Returns(ring);

        var techRepo = Substitute.For<ITechnologyRepository>();
        techRepo.GetAll().Returns(technologies ?? []);

        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });

        var hash = Substitute.For<IFileHashService>();
        hash.HashFile(Arg.Any<string>()).Returns(ci => ci.Arg<string>()); // realno: hash po sadržaju (≈putanji)

        return new JobViewModel(jobProcessor, catalog, techRepo, report, hash, new Inostvor.Core.Services.PartStageResolver());
    }

    private static MachineProfile Machine(string name) => new()
    {
        Name = name,
        PostProcessorId = "inostvor.post.mach3",
    };
}
