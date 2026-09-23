using System.Collections.ObjectModel;
using System.ComponentModel;
using NSubstitute;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.ViewModels.Explorer;
using Inostvor.ViewModels.Workspace;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Nalaz iz smokea 10.2: Properties panel je prikazivao dio iz PRETHODNOG projekta nad praznim
/// canvasom. Uzrok je bio guard <c>if (node is not null)</c> u <c>RefreshFromSelection</c> — kad se
/// payload ne nađe u stablu (otvoren drugi projekt, Undo koji je uklonio dio), primarni čvor je
/// ostajao na mrtvom objektu, a <c>SelectedProperties => SelectedNode?.Properties</c>.
///
/// Testovi IDU KROZ <see cref="PropertiesPanelViewModel"/>, jer je to ono što korisnik gleda.
/// Raniji testovi provjeravali su <c>ISelectionService</c> — drugu granu — i zato su bili zeleni
/// dok je panel pokazivao duha.
/// </summary>
public sealed class ExplorerSelectedNodeTests
{
    /// <summary>Minimalan čvor s payloadom — dovoljan da stablo ima što naći (ili ne naći).</summary>
    private sealed class FakeNode : IExplorerNode
    {
        public FakeNode(string title, object? payload, object? properties)
        {
            Title = title;
            Payload = payload;
            Properties = properties;
        }

        public string Title { get; }

        public string Glyph => "";

        public ObservableCollection<IExplorerNode> Children { get; } = [];

        public bool IsExpanded { get; set; }

        public bool IsSelected { get; set; }

        public bool IsActive { get; set; }

        public bool IsCheckable => Payload is Part;

        public object? Properties { get; }

        public object? Payload { get; }

        public IReadOnlyList<ExplorerCommand> Commands => [];

        public PartBadge? Badge => null;

        public event PropertyChangedEventHandler? PropertyChanged;

        internal void Touch() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
    }

    private sealed class FakeProvider(IReadOnlyList<IExplorerNode> nodes) : IExplorerNodeProvider
    {
        public int Order => 0;

        public IReadOnlyList<IExplorerNode> CreateNodes() => nodes;
    }

    private static Part NewPart(string name) =>
        new() { Name = name, Source = PartSource.FromShape("s", new Dictionary<string, double>()) };

    private static JobViewModel EmptyJob()
    {
        var processor = Substitute.For<IJobProcessor>();
        processor.Process(Arg.Any<ProjectDocument>()).Returns(new JobResult());
        var shapes = Substitute.For<IShapeTemplateCatalog>();
        shapes.Templates.Returns([]);
        var technologies = Substitute.For<ITechnologyRepository>();
        technologies.GetAll().Returns([]);
        var report = Substitute.For<IManufacturingReportBuilder>();
        report.Build(Arg.Any<ReportContext>()).Returns(new ManufacturingReport { Scope = ReportScope.Job });
        return new JobViewModel(processor, shapes, technologies, report,
            Substitute.For<IFileHashService>(), new PartStageResolver());
    }

    [Fact]
    public void SelekcijaDijelaKojiNijeUStablu_CistiProperties()
    {
        // Točan scenarij iz smokea: DXFPAR0102 je ostao u panelu nakon otvaranja drugog projekta.
        var stari = NewPart("DXFPAR0102");
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new FakeProvider([new FakeNode("DXFPAR0102", stari, "svojstva starog")])], selection);
        var panel = new PropertiesPanelViewModel(explorer, EmptyJob(), selection, Substitute.For<IMachineProfileRepository>());

        selection.SelectItem(stari);
        panel.Content.ShouldBe("svojstva starog");

        // Novi projekt: stablo više ne sadrži taj dio, a selekcija pokazuje na dio koji ne postoji.
        explorer.RootNodes.Clear();
        selection.SelectItem(NewPart("hajduk_210x210_plasma"));

        explorer.SelectedNode.ShouldBeNull();
        panel.Content.ShouldBeNull();
    }

    [Fact]
    public void UndoKojiUkloniDio_CistiProperties()
    {
        // Undo koji ukloni odabrani dio: stablo se pregradi BEZ tog čvora, pa ApplyDocumentCore zove
        // SelectItem(null). Čvor je mrtav → panel se mora isprazniti.
        var part = NewPart("A");
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new FakeProvider([new FakeNode("A", part, "svojstva A")])], selection);
        var panel = new PropertiesPanelViewModel(explorer, EmptyJob(), selection, Substitute.For<IMachineProfileRepository>());

        selection.SelectItem(part);
        panel.Content.ShouldBe("svojstva A");

        explorer.RootNodes.Clear(); // dio je nestao iz dokumenta
        selection.SelectItem(null);

        explorer.SelectedNode.ShouldBeNull();
        panel.Content.ShouldBeNull();
    }

    [Fact]
    public void SelekcijaDrugogCvora_MijenjaProperties()
    {
        // Regresijska zaštita za uklonjeni guard: normalna izmjena odabira i dalje radi.
        var a = NewPart("A");
        var b = NewPart("B");
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new FakeProvider([new FakeNode("A", a, "svojstva A"), new FakeNode("B", b, "svojstva B")])],
            selection);
        var panel = new PropertiesPanelViewModel(explorer, EmptyJob(), selection, Substitute.For<IMachineProfileRepository>());

        selection.SelectItem(a);
        panel.Content.ShouldBe("svojstva A");

        selection.SelectItem(b);
        panel.Content.ShouldBe("svojstva B");
    }

    [Fact]
    public void KlikNaSekciju_ZadrzavaOdabraniCvor()
    {
        // GRANICA ISPRAVKE: sekcija nema Payload, pa TreeView postavi SelectedNode izravno, a to okine
        // SelectItem(null). Čvor JEST u stablu → mora ostati odabran. Da čistimo bezuvjetno, klik na
        // sekciju bi sam sebe poništio. Ovo je scenarij koji je oborio WorkspaceViewModelTests.
        var sekcija = new FakeNode("Pozicije", null, "svojstva sekcije");
        var part = NewPart("A");
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new FakeProvider([sekcija, new FakeNode("A", part, "svojstva A")])], selection);
        var panel = new PropertiesPanelViewModel(explorer, EmptyJob(), selection, Substitute.For<IMachineProfileRepository>());

        explorer.SelectedNode = sekcija; // isto kao TreeView.SelectedItem na klik

        explorer.SelectedNode.ShouldBeSameAs(sekcija);
        panel.Content.ShouldBe("svojstva sekcije");
    }

    [Fact]
    public void BrisanjeDijela_CistiProperties_BezObziraNaRedoslijedPretplata()
    {
        // SMOKE #2: korisnik je obrisao dio, a Properties je ostao na njemu. Uzrok nije bila logika
        // nego REDOSLIJED: MainViewModel je pretplaćen na Parts.CollectionChanged prije provider-a, pa
        // njegov SelectItem(null) odradi dok je stari čvor JOŠ u stablu. Ovdje se točno to reproducira:
        // prvo se čisti selekcija, pa tek onda stablo gubi čvor.
        var part = NewPart("DXFPAR10");
        var mrtvi = new FakeNode("DXFPAR10", part, "svojstva DXFPAR10");
        var sekcija = new FakeNode("Pozicije", null, null);
        sekcija.Children.Add(mrtvi);

        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel([new FakeProvider([sekcija])], selection);
        var panel = new PropertiesPanelViewModel(explorer, EmptyJob(), selection, Substitute.For<IMachineProfileRepository>());

        selection.SelectItem(part);
        panel.Content.ShouldBe("svojstva DXFPAR10");

        selection.SelectItem(null);   // 1. MainViewModel: dio više nije u Job.Parts
        sekcija.Children.Clear();     // 2. tek sad provider pregradi stablo

        explorer.SelectedNode.ShouldBeNull();
        panel.Content.ShouldBeNull();
    }

    [Fact]
    public void MrtavCvorNakonPregradnjeStabla_SeCisti_IKadJePayloadIsti()
    {
        // Suprotan slučaj od gornjeg: isti dio, ali stablo je pregrađeno novim čvorovima. Stari čvor
        // više nije u RootNodes, pa mora otići — inače panel drži referencu na VM iz prošlog stanja.
        var part = NewPart("A");
        var selection = new SelectionService();
        var explorer = new ProjectExplorerViewModel(
            [new FakeProvider([new FakeNode("A", part, "stari VM")])], selection);
        var panel = new PropertiesPanelViewModel(explorer, EmptyJob(), selection, Substitute.For<IMachineProfileRepository>());

        selection.SelectItem(part);
        panel.Content.ShouldBe("stari VM");

        explorer.RootNodes.Clear();
        explorer.RootNodes.Add(new FakeNode("A", part, "novi VM")); // pregradnja nakon reobrade
        selection.SelectItem(part);

        panel.Content.ShouldBe("novi VM");
    }
}
