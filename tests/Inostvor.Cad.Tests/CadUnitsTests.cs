using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>
/// E1a: jedinice crteža (<c>$INSUNITS</c>) — čitanje iz zaglavlja, razlika „deklarirano 0" / „varijable nema", neprepoznate vrijednosti
/// i činjenica da jedinice ne ulaze u reviziju, stanje „izmijenjeno" ni povijest. CAD ništa ne skalira.
/// </summary>
public sealed class CadUnitsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-units-" + Guid.NewGuid().ToString("N"));

    public CadUnitsTests() => Directory.CreateDirectory(_dir);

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

    /// <summary>Kopija S6_cm.dxf u kojoj je zapis varijable <c>$INSUNITS</c> (kodovi 9, ime, 70, vrijednost) uklonjen ili zamijenjen.</summary>
    private string Variant(string name, int? replacementValue)
    {
        var lines = File.ReadAllLines(TestData("ByVendor/dwg dopuna/S6_cm.dxf")).ToList();
        var i = lines.FindIndex(1, l => l.Trim() == "$INSUNITS");
        i.ShouldBeGreaterThan(0);
        lines[i - 1].Trim().ShouldBe("9");
        if (replacementValue is { } value)
        {
            lines[i + 2] = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        else
        {
            lines.RemoveRange(i - 1, 4);
        }

        var path = Path.Combine(_dir, name + ".dxf");
        File.WriteAllLines(path, lines);
        return path;
    }

    [Theory]
    [InlineData("Simple/units_unitless.dxf", CadDrawingUnits.Unitless)]
    [InlineData("Simple/units_inches_line4in.dxf", CadDrawingUnits.Inches)]
    [InlineData("Simple/rectangle_lines_R2004.dxf", CadDrawingUnits.Millimeters)]
    [InlineData("ByVendor/dwg dopuna/S6_cm.dxf", CadDrawingUnits.Centimeters)]
    [InlineData("ByVendor/dwg dopuna/S6_m.dxf", CadDrawingUnits.Meters)]
    public void StvarneDatoteke_JediniceSePrepoznaju(string relative, CadDrawingUnits expected)
    {
        var doc = ReadOk(TestData(relative));

        doc.SourceUnits.ShouldBe(expected);
        doc.SourceUnitsName.ShouldBeNull();
    }

    [Fact]
    public void BezVarijableInsUnits_JeNedeklarirano_ARazlikujeSeOdDeklariranogNula()
    {
        var undeclared = ReadOk(Variant("bez-varijable", replacementValue: null));
        var declaredZero = ReadOk(TestData("Simple/units_unitless.dxf"));

        undeclared.SourceUnits.ShouldBe(CadDrawingUnits.Undeclared);
        declaredZero.SourceUnits.ShouldBe(CadDrawingUnits.Unitless);
    }

    [Fact]
    public void NepoznataVrijednost_JeOther_SImenom_BezPada()
    {
        var doc = ReadOk(Variant("nepoznato-99", replacementValue: 99));

        doc.SourceUnits.ShouldBe(CadDrawingUnits.Other);
        doc.SourceUnitsName.ShouldBe("99");
    }

    [Fact]
    public void PrepoznataAliNepodrzanaJedinica_Kilometri_JeOther_SImenom()
    {
        var doc = ReadOk(Variant("kilometri-7", replacementValue: 7));

        doc.SourceUnits.ShouldBe(CadDrawingUnits.Other);
        doc.SourceUnitsName.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void CitanjeJedinica_NeSkaliraGeometriju()
    {
        var cm = ReadOk(TestData("ByVendor/dwg dopuna/S6_cm.dxf"));
        var noVar = ReadOk(Variant("isti-crtez-bez-varijable", replacementValue: null));

        cm.SourceUnits.ShouldBe(CadDrawingUnits.Centimeters);
        noVar.SourceUnits.ShouldBe(CadDrawingUnits.Undeclared);
        var a = cm.DrawnBounds();
        var b = noVar.DrawnBounds();
        a.ShouldNotBeNull();
        b.ShouldNotBeNull();
        a.Value.Width.ShouldBe(b.Value.Width);
        a.Value.Height.ShouldBe(b.Value.Height);
    }

    [Fact]
    public void DokumentBezDatoteke_NemaPodatkaOJedinicama()
    {
        var doc = new CadDocument();

        doc.SourceUnits.ShouldBeNull();
        doc.SourceUnitsName.ShouldBeNull();
    }

    [Fact]
    public void SetSourceUnits_DrugiPoziv_JeGreska_INeispravnaVrijednostSeOdbija()
    {
        var doc = new CadDocument();
        doc.SetSourceUnits(CadDrawingUnits.Inches);

        Should.Throw<InvalidOperationException>(() => doc.SetSourceUnits(CadDrawingUnits.Meters));
        doc.SourceUnits.ShouldBe(CadDrawingUnits.Inches);
        Should.Throw<ArgumentOutOfRangeException>(() => new CadDocument().SetSourceUnits((CadDrawingUnits)999));
    }

    [Fact]
    public void SetSourceUnits_NeMijenjaRevizijuStanjeIzmijenjenoNiPovijest()
    {
        var doc = new CadDocument();
        doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        doc.Add(new CadLine(0, "0", new CadPoint(0, 5), new CadPoint(10, 5)));
        doc.RemoveRange([doc.Entities[0].Id], "test");
        doc.MarkSaved(doc.Revision);
        var revision = doc.Revision;
        doc.CanUndo.ShouldBeTrue();

        doc.SetSourceUnits(CadDrawingUnits.Centimeters);

        doc.Revision.ShouldBe(revision);
        doc.IsDirty.ShouldBeFalse();
        doc.CanUndo.ShouldBeTrue(); // povijest je netaknuta
        doc.CanRedo.ShouldBeFalse();
        doc.Undo();
        doc.Entities.Count.ShouldBe(2);
        doc.SourceUnits.ShouldBe(CadDrawingUnits.Centimeters); // Undo ne dira jedinice
    }

    [Theory]
    [InlineData(null, CadDrawingUnits.Undeclared)]
    [InlineData(0, CadDrawingUnits.Unitless)]
    [InlineData(1, CadDrawingUnits.Inches)]
    [InlineData(2, CadDrawingUnits.Feet)]
    [InlineData(4, CadDrawingUnits.Millimeters)]
    [InlineData(5, CadDrawingUnits.Centimeters)]
    [InlineData(6, CadDrawingUnits.Meters)]
    [InlineData(3, CadDrawingUnits.Other)]
    [InlineData(7, CadDrawingUnits.Other)]
    [InlineData(-1, CadDrawingUnits.Other)]
    public void KodUJedinice(int? code, CadDrawingUnits expected)
        => CadDrawingUnitsInfo.FromInsUnitsCode(code).ShouldBe(expected);

    [Theory]
    [InlineData(CadDrawingUnits.Millimeters, "mm")]
    [InlineData(CadDrawingUnits.Centimeters, "cm")]
    [InlineData(CadDrawingUnits.Meters, "m")]
    [InlineData(CadDrawingUnits.Inches, "in")]
    [InlineData(CadDrawingUnits.Feet, "ft")]
    [InlineData(CadDrawingUnits.Unitless, "jed.")]
    [InlineData(CadDrawingUnits.Undeclared, "jed.")]
    [InlineData(CadDrawingUnits.Other, "jed.")]
    public void OznakaJedinica(CadDrawingUnits units, string expected)
        => CadDrawingUnitsInfo.Label(units).ShouldBe(expected);

    // ---- sirovo čitanje zaglavlja ----

    private static string[] Header(params string[] variablePairs)
        => ["0", "SECTION", "2", "HEADER", .. variablePairs, "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES", "0", "ENDSEC", "0", "EOF"];

    [Fact]
    public void ZaglavljeScanner_CitaVrijednost()
        => DxfHeaderScanner.ReadInsUnits(Header("9", "$ACADVER", "1", "AC1018", "9", "$INSUNITS", "70", "     5")).ShouldBe(5);

    [Fact]
    public void ZaglavljeScanner_DeklariranoNula_JeNula_ANeNull()
        => DxfHeaderScanner.ReadInsUnits(Header("9", "$INSUNITS", "70", "0")).ShouldBe(0);

    [Fact]
    public void ZaglavljeScanner_BezVarijable_JeNull()
        => DxfHeaderScanner.ReadInsUnits(Header("9", "$ACADVER", "1", "AC1018")).ShouldBeNull();

    [Fact]
    public void ZaglavljeScanner_BezHeaderSekcije_JeNull()
        => DxfHeaderScanner.ReadInsUnits(["0", "SECTION", "2", "ENTITIES", "9", "$INSUNITS", "70", "5", "0", "ENDSEC", "0", "EOF"]).ShouldBeNull();

    [Fact]
    public void ZaglavljeScanner_VarijablaIzvanHeadera_SeNeUzima()
        => DxfHeaderScanner.ReadInsUnits(
            ["0", "SECTION", "2", "HEADER", "0", "ENDSEC", "0", "SECTION", "2", "BLOCKS", "9", "$INSUNITS", "70", "5", "0", "ENDSEC", "0", "EOF"]).ShouldBeNull();

    [Fact]
    public void ZaglavljeScanner_NeispravanZapis_JeNull_BezIznimke()
    {
        DxfHeaderScanner.ReadInsUnits(Header("9", "$INSUNITS", "70", "abc")).ShouldBeNull();
        DxfHeaderScanner.ReadInsUnits(Header("9", "$INSUNITS", "40", "5")).ShouldBeNull();
        DxfHeaderScanner.ReadInsUnits(["0", "SECTION", "2", "HEADER", "9", "$INSUNITS"]).ShouldBeNull();
        DxfHeaderScanner.ReadInsUnits(Array.Empty<string>()).ShouldBeNull();
    }

    [Fact]
    public void ZaglavljeScanner_BajtoviSCRLF_Rade()
    {
        var text = string.Join("\r\n", Header("9", "$INSUNITS", "70", "     6")) + "\r\n";

        DxfHeaderScanner.ReadInsUnits(System.Text.Encoding.Latin1.GetBytes(text)).ShouldBe(6);
    }
}
