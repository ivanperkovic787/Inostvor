using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Izrez „gubitak atributa": viewer prikazuje upozorenje postojecim mehanizmom (WarningsText) samo kad gubitak postoji.</summary>
public sealed class CadAttributeLossViewerTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadDocument Doc(string path, bool withLoss)
    {
        var doc = new CadDocument(path);
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        if (withLoss)
        {
            doc.RegisterEntityAttributeLoss(["boja", "debljina"]);
            doc.RegisterLayerAttributeLoss("tip linije sloja");
        }

        return doc;
    }

    [Fact]
    public void Otvaranje_SGubitkom_PrikazujeUpozorenjeEntitetaISlojeva()
    {
        var vm = new CadViewerViewModel(new FuncLoader(p => new CadLoadResult(Doc(p, withLoss: true), null)));

        vm.Open("a.dxf");

        vm.HasWarnings.ShouldBeTrue();
        vm.WarningsText.ShouldContain("boja × 1");
        vm.WarningsText.ShouldContain("debljina × 1");
        vm.WarningsText.ShouldContain("zahvaćeno entiteta: 1 od 1");
        vm.WarningsText.ShouldContain("tip linije sloja × 1");
    }

    [Fact]
    public void Otvaranje_BezGubitka_NemaUpozorenja()
    {
        var vm = new CadViewerViewModel(new FuncLoader(p => new CadLoadResult(Doc(p, withLoss: false), null)));

        vm.Open("a.dxf");

        vm.HasWarnings.ShouldBeFalse();
        vm.WarningsText.ShouldBeEmpty();
    }

    [Fact]
    public async Task OpenAsync_DajeIstoUpozorenjeKaoSinkroniOpen()
    {
        var loader = new FuncLoader(p => new CadLoadResult(Doc(p, withLoss: true), null));
        var sync = new CadViewerViewModel(loader);
        sync.Open("a.dxf");
        var asyncVm = new CadViewerViewModel(loader);

        (await asyncVm.OpenAsync("a.dxf")).ShouldBeTrue();

        asyncVm.WarningsText.ShouldBe(sync.WarningsText);
    }
}
