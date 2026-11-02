using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>DIMSCALE/DIMLFAC u naredbenom retku, DIMUPDATE i svojstva pojedine kote; sve je u povijesti (Undo/Redo).</summary>
public sealed class CadDimVariableTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadDimension(0, "0", CadDimKind.Linear, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(100, 0), new CadPoint(50, 10), default));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static CadDimension Dim(CadViewerViewModel vm) => vm.Document!.Entities.OfType<CadDimension>().Single();

    private static CadDimStyle Table(CadViewerViewModel vm) => vm.Document!.FindDimStyle(CadDimStyle.DefaultName)!;

    [Fact]
    public void Dimscale_MijenjaStilAliNePostojeceKote_IJeUndoljiv()
    {
        var vm = Open();

        vm.StartTool("DIMSCALE").ShouldBeTrue();
        vm.EnterCoordinates("2").ShouldBeTrue();

        Table(vm).OverallScale.ShouldBe(2);
        Dim(vm).Style.OverallScale.ShouldBe(1);

        vm.Document!.Undo();
        Table(vm).OverallScale.ShouldBe(1);
    }

    [Fact]
    public void Dimlfac_MijenjaStilAliNePostojeceKote()
    {
        var vm = Open();

        vm.StartTool("DIMLFAC").ShouldBeTrue();
        vm.EnterCoordinates("0.5").ShouldBeTrue();

        Table(vm).LinearScale.ShouldBe(0.5, 1e-9);
        Dim(vm).Style.LinearScale.ShouldBe(1);
    }

    [Fact]
    public void Dimupdate_BezOdabranihKota_NeMijenjaNista()
    {
        var vm = Open();
        vm.StartTool("DIMSCALE");
        vm.EnterCoordinates("2");

        vm.EnterCoordinates("DIMUPDATE");

        Dim(vm).Style.OverallScale.ShouldBe(1);
    }

    [Fact]
    public void Dimupdate_OdabraneKote_PostavljaTrenutniStil()
    {
        var vm = Open();
        vm.StartTool("DIMSCALE");
        vm.EnterCoordinates("2");
        vm.SelectAll();

        vm.EnterCoordinates("DIMUPDATE");

        Dim(vm).Style.OverallScale.ShouldBe(2);
    }

    [Fact]
    public void SvojstvoKote_MijenjaSamoOdabranuKotu_IUndoGaVraca()
    {
        var vm = Open();
        vm.SelectAll();

        vm.SelectionDimProperties.Single(r => r.Key == "DIMTXT").Value.ShouldNotBeEmpty();
        vm.SetSelectionDimProperty("DIMTXT", "7").ShouldBeNull();

        Dim(vm).Style.TextHeight.ShouldBe(7);
        Table(vm).TextHeight.ShouldBe(CadDimStyle.Default.TextHeight);

        vm.Document!.Undo();
        Dim(vm).Style.TextHeight.ShouldBe(CadDimStyle.Default.TextHeight);
    }

    [Fact]
    public void SvojstvoKote_NeispravanUnos_VracaPorukuIBezIzmjene()
    {
        var vm = Open();
        vm.SelectAll();

        vm.SetSelectionDimProperty("DIMTXT", "abc").ShouldNotBeNull();
        vm.SetSelectionDimProperty("DIMSCALE", "0").ShouldNotBeNull();

        Dim(vm).Style.ShouldBe(CadDimStyle.Default);
    }

    [Fact]
    public void SvojstvaKote_SuUGrupamaKaoUAutoCadu()
    {
        var vm = Open();
        vm.SelectAll();

        var groups = vm.SelectionDimProperties.Select(r => r.Group).Distinct().ToList();

        groups.ShouldBe(["Mjerilo", "Razno", "Geometrija", "Linije i strelice", "Tekst", "Prilagodba", "Primarne jedinice"]);
        vm.SelectionDimProperties.Single(r => r.Key == "DIMKIND").ReadOnly.ShouldBeTrue();
        vm.SelectionDimProperties.Single(r => r.Key == "DIMBLK").Options.Count.ShouldBe(5);
    }

    [Fact]
    public void SvojstvoKote_IzbornaPolja_MijenjajuStilIZamjenskiTekst()
    {
        var vm = Open();
        vm.SelectAll();

        vm.SetSelectionDimProperty("DIMSE1", "Ne").ShouldBeNull();
        vm.SetSelectionDimProperty("DIMBLK", "Kosa crtica").ShouldBeNull();
        vm.SetSelectionDimProperty("DIMTEXTOVR", "R<>").ShouldBeNull();

        Dim(vm).Style.SuppressExtension1.ShouldBeTrue();
        Dim(vm).Style.Arrow.ShouldBe(CadDimArrow.Oblique);
        Dim(vm).TextOverride.ShouldBe("R<>");
        vm.SetSelectionDimProperty("DIMSE1", "možda").ShouldNotBeNull();
        vm.SetSelectionDimProperty("DIMKIND", "Radijus").ShouldNotBeNull();
    }

    [Fact]
    public void SvojstvoKote_PrazanZamjenskiTekst_VracaIzmjerenuVrijednost()
    {
        var vm = Open();
        vm.SelectAll();
        vm.SetSelectionDimProperty("DIMTEXTOVR", "X").ShouldBeNull();

        vm.SetSelectionDimProperty("DIMTEXTOVR", string.Empty).ShouldBeNull();

        Dim(vm).TextOverride.ShouldBeNull();
        vm.SelectionDimProperties.Single(r => r.Key == "DIMTEXTOVR").IsMixed.ShouldBeFalse();
    }

    [Fact]
    public void OpceSvojstvo_Boja_PonudaSadrziBojeSlojevaCrteza()
    {
        var vm = Open();
        vm.SelectAll();

        var options = vm.SelectionGeneralProperties.Single(r => r.Key == "COLOR").Options;

        options[0].ShouldBe("ByLayer");
        options.ShouldContain("7"); // sloj 0 ima bijelu boju (ACI 7)
    }

    [Fact]
    public void OpceSvojstvo_Debljina_UndoVracaPrethodnuVrijednost()
    {
        var vm = Open();
        vm.SelectAll();
        var before = Dim(vm).Lineweight;

        vm.SetSelectionGeneralProperty("LINEWEIGHT", "0.33").ShouldBeNull();
        Dim(vm).Lineweight.ShouldBe(35);

        vm.Document!.Undo();
        Dim(vm).Lineweight.ShouldBe(before);
    }

    [Fact]
    public void OpceSvojstvo_Debljina_VlastitaVrijednostSeZaokruzujeNaStandardnu()
    {
        var vm = Open();
        vm.SelectAll();

        vm.SetSelectionGeneralProperty("LINEWEIGHT", "0.33").ShouldBeNull();

        Dim(vm).Lineweight.ShouldBe(35);
        vm.SetSelectionGeneralProperty("LINEWEIGHT", "5").ShouldNotBeNull();
    }
}
