using Inostvor.Cad.Dxf;
using Inostvor.Core.Model.Import;
using Inostvor.Import.NetDxf;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// E1b: crtež spremljen kroz CAD zadržava deklarirane jedinice, pa ga uvoz u Job skalira jednako kao izvornik. Prije E1b je spremljen
/// crtež u cm/in dobivao <c>$INSUNITS=0</c> i uvozio se bez skaliranja (10 × 5 umjesto 100 × 50 mm).
/// </summary>
public sealed class E1bCadSavePreservesUnitsJobImportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-e1b-job-" + Guid.NewGuid().ToString("N"));

    public E1bCadSavePreservesUnitsJobImportTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string TestData(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
            {
                return Path.Combine(dir.FullName, "tests", "TestData", relative.Replace('/', Path.DirectorySeparatorChar));
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Korijen repozitorija (Inostvor.sln) nije pronađen iznad " + AppContext.BaseDirectory);
    }

    /// <summary>Čita crtež kroz CAD i sprema ga kroz CAD (Spremi kao); vraća putanju spremljene datoteke.</summary>
    private string CadRoundTrip(string relative, string name)
    {
        var read = CadDxfReader.Read(TestData(relative));
        read.Error.ShouldBeNull();
        read.Document.ShouldNotBeNull();

        var path = Path.Combine(_dir, name + ".dxf");
        var written = CadDxfWriter.Write(read.Document, path, acknowledgeUnsupported: true);
        written.Error.ShouldBeNull();
        written.Success.ShouldBeTrue();
        return path;
    }

    private static (double Width, double Height) Extent(ImportResult result)
    {
        var points = result.Entities.SelectMany(e => e.Segments).SelectMany(s => new[] { s.StartPoint, s.EndPoint }).ToList();
        points.ShouldNotBeEmpty();
        return (points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y));
    }

    [Fact]
    public void S6Cm_SpremljenKrozCad_UvozUJobDajeIstihStotinuPutPedesetMm()
    {
        var original = new NetDxfImporter().Import(TestData("ByVendor/dwg dopuna/S6_cm.dxf"));
        var saved = new NetDxfImporter().Import(CadRoundTrip("ByVendor/dwg dopuna/S6_cm.dxf", "s6-cm"));

        original.UnitScaleToMm.ShouldBe(10.0, 1e-9);
        saved.UnitScaleToMm.ShouldBe(10.0, 1e-9);
        saved.SourceUnits.ShouldBe(original.SourceUnits);
        saved.Warnings.ShouldNotContain(w => w.Code == ImportWarningCodes.UnitlessAssumedMm);

        var (ow, oh) = Extent(original);
        var (sw, sh) = Extent(saved);
        ow.ShouldBe(100.0, 1e-6);
        oh.ShouldBe(50.0, 1e-6);
        sw.ShouldBe(100.0, 1e-6);
        sh.ShouldBe(50.0, 1e-6);
    }

    [Fact]
    public void S6M_SpremljenKrozCad_ZadrzavaSkaluMetara()
    {
        var original = new NetDxfImporter().Import(TestData("ByVendor/dwg dopuna/S6_m.dxf"));
        var saved = new NetDxfImporter().Import(CadRoundTrip("ByVendor/dwg dopuna/S6_m.dxf", "s6-m"));

        original.UnitScaleToMm.ShouldBe(1000.0, 1e-9);
        saved.UnitScaleToMm.ShouldBe(1000.0, 1e-9);
        var (ow, oh) = Extent(original);
        var (sw, sh) = Extent(saved);
        sw.ShouldBe(ow, 1e-6);
        sh.ShouldBe(oh, 1e-6);
    }

    [Fact]
    public void Inci_SpremljeniKrozCad_DuzinaOstaje101Koma6Mm()
    {
        var saved = new NetDxfImporter().Import(CadRoundTrip("Simple/units_inches_line4in.dxf", "inches"));

        saved.UnitScaleToMm.ShouldBe(25.4, 1e-9);
        saved.Entities.ShouldHaveSingleItem().Segments.ShouldHaveSingleItem().Length.ShouldBe(101.6, 1e-6);
    }

    [Fact]
    public void Unitless_SpremljenKrozCad_OstajeBezJedinica_UzIstoUpozorenje()
    {
        var saved = new NetDxfImporter().Import(CadRoundTrip("Simple/units_unitless.dxf", "unitless"));

        saved.UnitScaleToMm.ShouldBe(1.0);
        saved.Warnings.ShouldContain(w => w.Code == ImportWarningCodes.UnitlessAssumedMm);
        saved.Entities.ShouldHaveSingleItem().Segments.ShouldHaveSingleItem().Length.ShouldBe(10.0, 1e-6);
    }
}
