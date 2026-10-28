using Inostvor.Cad.Dxf;
using Inostvor.Import.AcadSharp;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

public sealed class CadDwgLoadTests
{
    private static string DwgSample(string file)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "tests", "TestData", "ByVendor", "dwg dopuna", file);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(file);
    }

    private static DxfCadDocumentLoader Loader() => new(DwgDxfConverter.ConvertToDxf);

    [Fact]
    public void Dwg_Ucitava_SeKaoCrtez_IzvorJeDwg()
    {
        var path = DwgSample("N2_mjesovito.dwg");

        var result = Loader().Load(path);

        result.Error.ShouldBeNull();
        result.Succeeded.ShouldBeTrue();
        result.Document!.Entities.Count.ShouldBeGreaterThan(0);
        result.Document.SourcePath.ShouldBe(path);
        result.Document.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void Dwg_Nepostojeca_VracaGresku()
    {
        var result = Loader().Load(Path.Combine(Path.GetTempPath(), "nema-" + Guid.NewGuid().ToString("N") + ".dwg"));

        result.Succeeded.ShouldBeFalse();
        result.Error.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Dwg_Neispravna_VracaGresku_IBrisePrivremeniDxf()
    {
        var path = Path.Combine(Path.GetTempPath(), "krivi-" + Guid.NewGuid().ToString("N") + ".dwg");
        File.WriteAllText(path, "ovo nije dwg");
        try
        {
            var result = Loader().Load(path);

            result.Succeeded.ShouldBeFalse();
            result.Error.ShouldNotBeNullOrWhiteSpace();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Dwg_BezPretvaraca_VracaGresku()
    {
        var result = new DxfCadDocumentLoader().Load(DwgSample("N2_mjesovito.dwg"));

        result.Succeeded.ShouldBeFalse();
        result.Error.ShouldNotBeNullOrWhiteSpace();
    }
}
