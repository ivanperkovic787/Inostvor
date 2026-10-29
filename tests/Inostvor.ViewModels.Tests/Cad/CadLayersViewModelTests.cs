using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Upravljanje slojevima u pregledniku: boja u sceni, novi/preimenovani/obrisani sloj, trenutni i prethodni sloj.</summary>
public sealed class CadLayersViewModelTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open()
    {
        var doc = new CadDocument("a.dxf");
        doc.AddLayer(new CadLayer("0"));
        doc.AddLayer(new CadLayer("CUT", 1));
        doc.AddLayer(new CadLayer("A"));
        doc.Add(new CadLine(0, "CUT", new CadPoint(0, 0), new CadPoint(100, 0)));
        doc.Add(new CadLine(0, "A", new CadPoint(0, 10), new CadPoint(100, 10)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        return vm;
    }

    [Fact]
    public void Scena_NosiBojuSlojaIZamrznutiSlojNestajeIzPrikaza()
    {
        var vm = Open();

        vm.Viewport.Scene.LayerColors["CUT"].ShouldBe(0xFF0000u);
        vm.Viewport.Scene.Contours.Count.ShouldBe(2);

        vm.SetLayer(vm.LayerModels.Single(l => l.Name == "A") with { Frozen = true }).ShouldBeNull();

        vm.Viewport.Scene.Contours.Count.ShouldBe(1);
        vm.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void NoviSloj_DobivaAutomatskiNazivADuplikatSeOdbija()
    {
        var vm = Open();

        vm.NewLayer().ShouldBeNull();
        vm.NewLayer("CUT").ShouldNotBeNull();

        vm.LayerModels.Select(l => l.Name).ShouldContain("Layer1");
        vm.ActiveLayerName.ShouldBe("0"); // novi sloj ne mijenja trenutni
    }

    [Fact]
    public void TrenutniISlojPrethodni_ZamjenjujuSeIZamrznutiSeNeMozeUcinitiTrenutnim()
    {
        var vm = Open();
        vm.MakeLayerCurrent("CUT").ShouldBeNull();
        vm.MakeLayerCurrent("A").ShouldBeNull();
        vm.CanLayerPrevious.ShouldBeTrue();

        vm.LayerPrevious().ShouldBeTrue();
        vm.ActiveLayerName.ShouldBe("CUT");
        vm.LayerPrevious().ShouldBeTrue();
        vm.ActiveLayerName.ShouldBe("A");

        vm.SetLayer(vm.ActiveLayer! with { Frozen = true }).ShouldNotBeNull(); // trenutni se ne zamrzava
    }

    [Fact]
    public void Preimenovanje_TrenutnogSlojaOdrzavaGaTrenutnimABrisanjeTrenutnogSeOdbija()
    {
        var vm = Open();
        vm.MakeLayerCurrent("A");

        vm.RenameLayer("A", "NOVI").ShouldBeNull();

        vm.ActiveLayerName.ShouldBe("NOVI");
        vm.DeleteLayer("NOVI").ShouldNotBeNull();
        vm.DeleteLayer("0").ShouldNotBeNull();
        vm.Document!.Entities.Count(e => e.Layer == "NOVI").ShouldBe(1);
    }

    [Fact]
    public void SlojOdabranogObjekta_PostajeTrenutni()
    {
        var vm = Open();
        vm.MakeObjectLayerCurrent().ShouldNotBeNull(); // nema odabira

        vm.SelectAll();
        vm.MakeObjectLayerCurrent().ShouldBeNull();

        vm.ActiveLayerName.ShouldBe("CUT"); // prvi odabrani objekt (najmanji Id) je na CUT
    }
}
