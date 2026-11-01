using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>PROPERTIES (prozor Svojstva se zatvara i vraća) i pokretanje MATCHPROP-a; aliasi MA i PR.</summary>
public sealed class CadPropertiesCommandTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    [Fact]
    public void Svojstva_ZadanoPrikazana_ZatvaranjeIPonovniPrikazNaredbom()
    {
        var vm = Open();
        vm.IsPropertiesVisible.ShouldBeTrue();

        vm.HideProperties();
        vm.IsPropertiesVisible.ShouldBeFalse();

        vm.EnterCoordinates("PROPERTIES").ShouldBeTrue();
        vm.IsPropertiesVisible.ShouldBeTrue();
    }

    [Fact]
    public void Svojstva_AliasPR_VracaProzor()
    {
        var vm = Open();
        vm.HideProperties();

        vm.EnterCoordinates("PR").ShouldBeTrue();

        vm.IsPropertiesVisible.ShouldBeTrue();
    }

    [Fact]
    public void Matchprop_AliasMA_PokrecheNaredbu()
    {
        var vm = Open();

        vm.EnterCoordinates("MA").ShouldBeTrue();

        vm.ActiveToolName.ShouldBe("MATCHPROP");
        vm.IsDirty.ShouldBeFalse();
    }
}
