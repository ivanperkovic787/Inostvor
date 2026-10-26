using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>
/// E1b: spremanje čuva deklarirane jedinice (<c>$INSUNITS</c>) bez ikakve promjene geometrije. Undeclared se zapisuje kao 0 i nakon
/// ponovnog učitavanja je Unitless (netDxf ne može izostaviti varijablu); Other nosi izvorni numerički kod.
/// </summary>
public sealed class CadUnitsSaveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-units-save-" + Guid.NewGuid().ToString("N"));

    public CadUnitsSaveTests() => Directory.CreateDirectory(_dir);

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

    private static CadDocument ReadOk(string path)
    {
        var result = CadDxfReader.Read(path);
        result.Error.ShouldBeNull();
        result.Document.ShouldNotBeNull();
        return result.Document;
    }

    /// <summary>Dokument s dvije dužine točno prikazivih koordinata (zapis ih mora vratiti bit-identične).</summary>
    private static CadDocument Doc(CadDrawingUnits? units, string? name = null, int? code = null)
    {
        var doc = new CadDocument();
        doc.Add(new CadLine(0, "0", new CadPoint(0.5, 0.25), new CadPoint(12.5, 7.75)));
        doc.Add(new CadLine(0, "0", new CadPoint(-3.0, 4.5), new CadPoint(100.0, 50.0)));
        if (units is { } u)
        {
            doc.SetSourceUnits(u, name, code);
        }

        return doc;
    }

    private string SaveAs(CadDocument doc, string name, CadDxfVersion version = CadDxfVersion.R2004)
    {
        var path = Path.Combine(_dir, name + ".dxf");
        var result = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true, version: version);
        result.Error.ShouldBeNull();
        result.Success.ShouldBeTrue();
        return path;
    }

    private static string RawInsUnits(string path)
    {
        var l = File.ReadAllLines(path, System.Text.Encoding.Latin1);
        for (var i = 0; i + 3 < l.Length; i++)
        {
            if (l[i].Trim() == "9" && l[i + 1].Trim() == "$INSUNITS")
            {
                l[i + 2].Trim().ShouldBe("70");
                return l[i + 3].Trim();
            }
        }

        return "(nema)";
    }

    public static TheoryData<CadDxfVersion> AllVersions() => new()
    {
        CadDxfVersion.R2000, CadDxfVersion.R2004, CadDxfVersion.R2007, CadDxfVersion.R2010, CadDxfVersion.R2013, CadDxfVersion.R2018,
    };

    [Theory]
    [InlineData(CadDrawingUnits.Millimeters, "4")]
    [InlineData(CadDrawingUnits.Centimeters, "5")]
    [InlineData(CadDrawingUnits.Meters, "6")]
    [InlineData(CadDrawingUnits.Inches, "1")]
    [InlineData(CadDrawingUnits.Feet, "2")]
    [InlineData(CadDrawingUnits.Unitless, "0")]
    [InlineData(CadDrawingUnits.Undeclared, "0")]
    public void ZapisanKod_OdgovaraMapiranju(CadDrawingUnits units, string expectedCode)
    {
        var path = SaveAs(Doc(units), "map-" + units);

        RawInsUnits(path).ShouldBe(expectedCode);
    }

    [Theory]
    [MemberData(nameof(AllVersions))]
    public void PoznateJedinice_SpremiIPonovnoOtvori_JediniceSeCuvaju_USvimVerzijama(CadDxfVersion version)
    {
        foreach (var units in new[] { CadDrawingUnits.Millimeters, CadDrawingUnits.Centimeters, CadDrawingUnits.Meters, CadDrawingUnits.Inches, CadDrawingUnits.Feet, CadDrawingUnits.Unitless })
        {
            var path = SaveAs(Doc(units), $"rt-{version}-{units}", version);

            var back = ReadOk(path);

            back.SourceUnits.ShouldBe(units);
            back.SourceUnitsCode.ShouldBe(CadDrawingUnitsInfo.KnownInsUnitsCode(units));
            back.SourceUnitsName.ShouldBeNull();
        }
    }

    [Theory]
    [MemberData(nameof(AllVersions))]
    public void Other_Kod99_SeCuvaIzvorno_USvimVerzijama(CadDxfVersion version)
    {
        var path = SaveAs(Doc(CadDrawingUnits.Other, "99", 99), "other99-" + version, version);

        RawInsUnits(path).ShouldBe("99");
        var back = ReadOk(path);
        back.SourceUnits.ShouldBe(CadDrawingUnits.Other);
        back.SourceUnitsCode.ShouldBe(99);
    }

    [Theory]
    [MemberData(nameof(AllVersions))]
    public void Undeclared_ZapisujeSeKao0_APonovnoJeUnitless_USvimVerzijama(CadDxfVersion version)
    {
        var path = SaveAs(Doc(CadDrawingUnits.Undeclared), "undeclared-" + version, version);

        RawInsUnits(path).ShouldBe("0");
        var back = ReadOk(path);
        back.SourceUnits.ShouldBe(CadDrawingUnits.Unitless);
        back.SourceUnitsCode.ShouldBe(0);
    }

    [Fact]
    public void DokumentBezPodatkaOJedinicama_Null_ZapisujeKaoDanas_0()
    {
        var path = SaveAs(Doc(units: null), "null-units");

        RawInsUnits(path).ShouldBe("0");
        ReadOk(path).SourceUnits.ShouldBe(CadDrawingUnits.Unitless);
    }

    [Fact]
    public void Geometrija_JeBitIdenticnaNakonSpremanja_BezSkaliranja()
    {
        var doc = Doc(CadDrawingUnits.Centimeters);

        var back = ReadOk(SaveAs(doc, "geom"));

        back.Entities.Count.ShouldBe(2);
        var a = back.Entities.OfType<CadLine>().ToList();
        a[0].Start.ShouldBe(new CadPoint(0.5, 0.25));
        a[0].End.ShouldBe(new CadPoint(12.5, 7.75));
        a[1].Start.ShouldBe(new CadPoint(-3.0, 4.5));
        a[1].End.ShouldBe(new CadPoint(100.0, 50.0));
    }

    [Fact]
    public void StvarniCrtezUCm_SpremiIPonovnoOtvori_JedinicaICrtezSuNepromijenjeni()
    {
        var original = ReadOk(TestData("ByVendor/dwg dopuna/S6_cm.dxf"));

        var back = ReadOk(SaveAs(original, "s6-cm-roundtrip"));

        back.SourceUnits.ShouldBe(CadDrawingUnits.Centimeters);
        back.SourceUnitsCode.ShouldBe(5);
        CadDocumentComparer.Compare(original, back, 1e-9).Describe().ShouldBe("jednaki");
        var a = original.DrawnBounds();
        var b = back.DrawnBounds();
        a.ShouldNotBeNull();
        b.ShouldNotBeNull();
        b.Value.Width.ShouldBe(a.Value.Width, 1e-9);
        b.Value.Height.ShouldBe(a.Value.Height, 1e-9);
    }

    [Theory]
    [InlineData("Simple/units_unitless.dxf", CadDrawingUnits.Unitless)]
    [InlineData("Simple/units_inches_line4in.dxf", CadDrawingUnits.Inches)]
    [InlineData("Simple/rectangle_lines_R2004.dxf", CadDrawingUnits.Millimeters)]
    [InlineData("ByVendor/dwg dopuna/S6_cm.dxf", CadDrawingUnits.Centimeters)]
    [InlineData("ByVendor/dwg dopuna/S6_m.dxf", CadDrawingUnits.Meters)]
    public void StvarneDatoteke_JediniceSePrenoseKrozSpremanje(string relative, CadDrawingUnits expected)
    {
        var original = ReadOk(TestData(relative));

        var back = ReadOk(SaveAs(original, "real-" + expected));

        back.SourceUnits.ShouldBe(expected);
    }

    [Fact]
    public void StvarnaDatotekaBezVarijable_NakonSpremanjaJeUnitless_GeometrijaIsta()
    {
        var lines = File.ReadAllLines(TestData("ByVendor/dwg dopuna/S6_cm.dxf")).ToList();
        var i = lines.FindIndex(1, l => l.Trim() == "$INSUNITS");
        lines.RemoveRange(i - 1, 4);
        var src = Path.Combine(_dir, "src-bez-varijable.dxf");
        File.WriteAllLines(src, lines);
        var original = ReadOk(src);
        original.SourceUnits.ShouldBe(CadDrawingUnits.Undeclared);

        var back = ReadOk(SaveAs(original, "bez-varijable-saved"));

        back.SourceUnits.ShouldBe(CadDrawingUnits.Unitless);
        CadDocumentComparer.Compare(original, back, 1e-9).Describe().ShouldBe("jednaki");
    }

    [Fact]
    public void Spremi_NaVezanuDatoteku_TakoderCuvaJedinice()
    {
        // Izvorna datoteka se nikad ne prepisuje: Spremi je moguće tek nakon što je dokument jednom spremljen kao nova datoteka (vezan uz nju).
        var doc = ReadOk(TestData("ByVendor/dwg dopuna/S6_cm.dxf"));
        var path = SaveAs(doc, "bound");
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(1, 1)));

        var result = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true, mode: CadSaveMode.Save);

        result.Error.ShouldBeNull();
        result.Success.ShouldBeTrue();
        RawInsUnits(path).ShouldBe("5");
        ReadOk(path).SourceUnits.ShouldBe(CadDrawingUnits.Centimeters);
    }

    [Fact]
    public void Other_SKodom99_IzCitaca_SpremaSeKaoIzvorniKod()
    {
        var lines = File.ReadAllLines(TestData("ByVendor/dwg dopuna/S6_cm.dxf")).ToList();
        var i = lines.FindIndex(1, l => l.Trim() == "$INSUNITS");
        lines[i + 2] = "99";
        var src = Path.Combine(_dir, "src99.dxf");
        File.WriteAllLines(src, lines);
        var original = ReadOk(src);
        original.SourceUnitsCode.ShouldBe(99);

        var path = SaveAs(original, "src99-saved");

        RawInsUnits(path).ShouldBe("99");
        var back = ReadOk(path);
        back.SourceUnits.ShouldBe(CadDrawingUnits.Other);
        back.SourceUnitsCode.ShouldBe(99);
    }

    [Fact]
    public void SetSourceUnits_KodSePoklapaSJedinicamaIZaOtherJeObavezan()
    {
        Should.Throw<ArgumentException>(() => new CadDocument().SetSourceUnits(CadDrawingUnits.Other, "x")); // Other traži kod
        Should.Throw<ArgumentException>(() => new CadDocument().SetSourceUnits(CadDrawingUnits.Other, "x", 4)); // 4 je mm, ne Other
        Should.Throw<ArgumentException>(() => new CadDocument().SetSourceUnits(CadDrawingUnits.Centimeters, null, 6)); // ne odgovara
        Should.Throw<ArgumentException>(() => new CadDocument().SetSourceUnits(CadDrawingUnits.Undeclared, null, 0)); // Undeclared nema kod

        var ok = new CadDocument();
        ok.SetSourceUnits(CadDrawingUnits.Centimeters, null, 5);
        ok.SourceUnitsCode.ShouldBe(5);
        var undeclared = new CadDocument();
        undeclared.SetSourceUnits(CadDrawingUnits.Undeclared);
        undeclared.SourceUnitsCode.ShouldBeNull();
        var other = new CadDocument();
        other.SetSourceUnits(CadDrawingUnits.Other, "Kilometers", 7);
        other.SourceUnitsCode.ShouldBe(7);
    }

    [Fact]
    public void Spremanje_NeMijenjaJediniceDokumentaKojiSeSprema()
    {
        var doc = Doc(CadDrawingUnits.Inches);

        SaveAs(doc, "unchanged");

        doc.SourceUnits.ShouldBe(CadDrawingUnits.Inches);
        doc.SourceUnitsCode.ShouldBe(1);
    }
}
