using Inostvor.Cad;
using Inostvor.Rendering.Scene;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Traka Object Properties: zadana svojstva novih objekata, izmjena odabranih objekata i biblioteka tipova linije.</summary>
public sealed class CadObjectBarTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 50)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static string Value(CadViewerViewModel vm, string key) => vm.ObjectBarProperties.Single(r => r.Key == key).Value;

    [Fact]
    public void Biblioteka_TipovaLinije_UskladjenaSUzorcimaPrikaza()
    {
        CadLinetypeLibrary.All.Count.ShouldBe(25);
        CadEntityStyle.Linetypes.ShouldBe(CadLinetypeLibrary.All.Select(d => d.Name));
        foreach (var def in CadLinetypeLibrary.All)
        {
            if (def.Pattern.Count == 0)
            {
                LinetypePatternLibrary.Patterns.ContainsKey(def.Name).ShouldBeFalse(def.Name);
                continue;
            }

            LinetypePatternLibrary.Patterns.TryGetValue(def.Name, out var pattern).ShouldBeTrue(def.Name);
            pattern!.Select(p => (double)p).ToArray().ShouldBe(def.Pattern.ToArray(), def.Name);
        }
    }

    [Fact]
    public void Traka_BezOdabira_PocinjeByLayerINovimObjektimaDajeZadanaSvojstva()
    {
        var vm = Open();
        Value(vm, "COLOR").ShouldBe("ByLayer");
        Value(vm, "LINETYPE").ShouldBe("ByLayer");

        vm.SetObjectBarProperty("COLOR", "1").ShouldBeNull();
        vm.SetObjectBarProperty("LINETYPE", "Hidden").ShouldBeNull();
        vm.SetObjectBarProperty("LINEWEIGHT", "0.35 mm").ShouldBeNull();
        vm.EnterCoordinates("LINE").ShouldBeTrue();
        vm.EnterCoordinates("0,0");
        vm.EnterCoordinates("10,0");
        vm.EnterCoordinates(string.Empty);

        var drawn = vm.Document!.Entities[vm.Document.Entities.Count - 1];
        drawn.Color.ShouldBe(1);
        drawn.Linetype.ShouldBe("Hidden");
        drawn.Lineweight.ShouldBe(35);
        vm.Document.Entities[0].Color.ShouldBe(CadEntity.ByLayerColor); // postojeći objekt se ne dira
    }

    [Fact]
    public void Traka_SOdabirom_PokazujeIMijenjaOdabraneObjekte()
    {
        var vm = Open();
        vm.SelectAll();

        vm.SetObjectBarProperty("COLOR", "3").ShouldBeNull();

        vm.Document!.Entities.Single().Color.ShouldBe(3);
        Value(vm, "COLOR").ShouldBe("3");
    }

    [Fact]
    public void LayerPrevious_JednaSesijaIzbornikaJeJedanKorak()
    {
        var vm = Open();
        vm.NewLayer("A").ShouldBeNull();
        vm.NewLayer("B").ShouldBeNull();

        vm.BeginLayerSession();
        vm.SetLayer(vm.LayerModels.Single(l => l.Name == "A") with { Visible = false }).ShouldBeNull();
        vm.SetLayer(vm.LayerModels.Single(l => l.Name == "B") with { Locked = true }).ShouldBeNull();
        vm.EndLayerSession();

        vm.CanLayerPrevious.ShouldBeTrue();
        vm.LayerPrevious().ShouldBeTrue();
        vm.LayerModels.Single(l => l.Name == "A").Visible.ShouldBeTrue();
        vm.LayerModels.Single(l => l.Name == "B").Locked.ShouldBeFalse();
    }

    [Fact]
    public void Traka_NulaDebljina_PostajeZadanaINacrtaSeBezPada()
    {
        var vm = Open();

        vm.SetObjectBarProperty("LINEWEIGHT", "0.00 mm").ShouldBeNull();
        Value(vm, "LINEWEIGHT").ShouldBe("0.00 mm");
        vm.SetObjectBarProperty("LINEWEIGHT", "0.35 mm").ShouldBeNull();
        vm.SetObjectBarProperty("LINEWEIGHT", "ByLayer").ShouldBeNull();

        Value(vm, "LINEWEIGHT").ShouldBe("ByLayer");
    }

    [Fact]
    public void Traka_NepoznatTipLinije_Odbija()
    {
        var vm = Open();

        vm.SetObjectBarProperty("LINETYPE", "NEPOSTOJI").ShouldNotBeNull();

        Value(vm, "LINETYPE").ShouldBe("ByLayer");
    }
}
