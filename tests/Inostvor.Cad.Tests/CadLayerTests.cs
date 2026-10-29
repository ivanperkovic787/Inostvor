using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Slojevi: zadana svojstva, preimenovanje, brisanje, boja ACI i vjernost DXF-a (tip linije, debljina, Plot).</summary>
public sealed class CadLayerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-layers-" + Guid.NewGuid().ToString("N"));

    public CadLayerTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ZadaniSloj_JeBijelContinuousDefaultDebljinaIspisUkljucen()
    {
        var layer = new CadLayer("X");

        layer.ColorIndex.ShouldBe(7);
        layer.Linetype.ShouldBe("Continuous");
        layer.LineweightHundredths.ShouldBe(CadLayer.DefaultLineweight);
        layer.Plot.ShouldBeTrue();
        layer.PlotStyle.ShouldBe("Normal");
        new CadLayer(CadDocument.DefaultLayerName).ColorIndex.ShouldBe(7);
    }

    [Fact]
    public void Preimenovanje_PrebacujeObjekteNaNoviNaziv()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("0"));
        doc.AddLayer(new CadLayer("A"));
        doc.Add(new CadLine(0, "A", new CadPoint(0, 0), new CadPoint(1, 1)));

        doc.RenameLayer("A", "B").ShouldBeNull();

        doc.FindLayer("A").ShouldBeNull();
        doc.FindLayer("B").ShouldNotBeNull();
        doc.Entities.ShouldHaveSingleItem().Layer.ShouldBe("B");
    }

    [Fact]
    public void Preimenovanje_NulaDuplikatIPrazanNazivSeOdbijaju()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("0"));
        doc.AddLayer(new CadLayer("A"));
        doc.AddLayer(new CadLayer("B"));

        doc.RenameLayer("0", "X").ShouldNotBeNull();
        doc.RenameLayer("A", "b").ShouldNotBeNull();
        doc.RenameLayer("A", "  ").ShouldNotBeNull();
        doc.FindLayer("A").ShouldNotBeNull();
    }

    [Fact]
    public void Brisanje_OdbijaNulaISlojSObjektima_PrazanSlojSeBrise()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("0"));
        doc.AddLayer(new CadLayer("PUN"));
        doc.AddLayer(new CadLayer("PRAZAN"));
        doc.Add(new CadLine(0, "PUN", new CadPoint(0, 0), new CadPoint(1, 1)));

        doc.RemoveLayer("0").ShouldNotBeNull();
        doc.RemoveLayer("PUN").ShouldNotBeNull();
        doc.RemoveLayer("PRAZAN").ShouldBeNull();

        doc.FindLayer("PRAZAN").ShouldBeNull();
        doc.FindLayer("PUN").ShouldNotBeNull();
    }

    [Fact]
    public void Dxf_ČuvaTipLinijeDebljinuPlotIBojuSloja()
    {
        var doc = new CadDocument();
        doc.AddLayer(new CadLayer("0"));
        doc.AddLayer(new CadLayer("A", 3, true, false, false, "Dashed", 50, false));
        var path = Path.Combine(_dir, "slojevi.dxf");
        CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true).Success.ShouldBeTrue();

        var back = CadDxfReader.Read(path).Document.ShouldNotBeNull().FindLayer("A").ShouldNotBeNull();

        back.ColorIndex.ShouldBe(3);
        back.Linetype.ShouldBe("Dashed", StringCompareShould.IgnoreCase);
        back.LineweightHundredths.ShouldBe(50);
        back.Plot.ShouldBeFalse();
    }

    [Fact]
    public void Aci_OsnovneBojeSiveNijanseIRasponSuIspravni()
    {
        CadAci.ToRgb(1).ShouldBe(0xFF0000u);
        CadAci.ToRgb(7).ShouldBe(0xFFFFFFu);
        CadAci.ToRgb(255).ShouldBe(0xFFFFFFu);
        CadAci.ToRgb(999).ShouldBe(0xFFFFFFu);
        for (var i = 0; i <= 255; i++)
        {
            CadAci.ToRgb(i).ShouldBeLessThanOrEqualTo(0xFFFFFFu);
        }
    }
}
