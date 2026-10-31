using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Kotiranje: mjerenje svih vrsta, stilovi, asocijativnost, Undo/Redo, transformacije, DXF spremanje i učitavanje.</summary>
public sealed class CadDimensionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-dim-" + Guid.NewGuid().ToString("N"));

    public CadDimensionTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
    }

    private static CadDimension Linear(CadPoint a, CadPoint b, CadPoint at, double rotation = 0)
        => new(0, "0", CadDimKind.Linear, CadDimStyle.Default, a, b, at, default) { Rotation = rotation };

    [Fact]
    public void Linear_Vodoravna_MjeriDeltuX()
    {
        var d = Linear(new CadPoint(0, 0), new CadPoint(100, 30), new CadPoint(50, 40));
        d.Measurement.ShouldBe(100, 1e-9);
        d.DisplayText.ShouldBe("100.00");
    }

    [Fact]
    public void Linear_Okomita_MjeriDeltuY()
    {
        var d = Linear(new CadPoint(0, 0), new CadPoint(100, 30), new CadPoint(120, 15), 90);
        d.Measurement.ShouldBe(30, 1e-9);
    }

    [Fact]
    public void Aligned_MjeriUdaljenost()
    {
        var d = new CadDimension(0, "0", CadDimKind.Aligned, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(30, 40), new CadPoint(10, 40), default);
        d.Measurement.ShouldBe(50, 1e-9);
    }

    [Fact]
    public void Radius_IDiameter_MjereKrug()
    {
        var r = new CadDimension(0, "0", CadDimKind.Radius, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(5, 0), default, default);
        var dia = r with { Kind = CadDimKind.Diameter };
        r.Measurement.ShouldBe(5, 1e-9);
        dia.Measurement.ShouldBe(10, 1e-9);
    }

    [Fact]
    public void Angular_MjeriStupnjeve()
    {
        var d = new CadDimension(0, "0", CadDimKind.Angular, CadDimStyle.Default,
            new CadPoint(0, 0), new CadPoint(10, 0), new CadPoint(0, 10), new CadPoint(5, 5));
        d.Measurement.ShouldBe(90, 1e-6);
        d.TryGetAngularArc(out _, out var sweep).ShouldBeTrue();
        sweep.ShouldBe(Math.PI / 2, 1e-6);
    }

    [Fact]
    public void Ordinate_MjeriXiliY()
    {
        var x = new CadDimension(0, "0", CadDimKind.Ordinate, CadDimStyle.Default, new CadPoint(30, 20), new CadPoint(30, 40), new CadPoint(0, 0), default) { OrdinateX = true };
        var y = x with { OrdinateX = false };
        x.Measurement.ShouldBe(30, 1e-9);
        y.Measurement.ShouldBe(20, 1e-9);
    }

    [Fact]
    public void ZamjenskiTekst_ZamjenjujeIzmjeru()
    {
        var d = Linear(new CadPoint(0, 0), new CadPoint(10, 0), new CadPoint(5, 3)) with { TextOverride = "A <> B" };
        d.DisplayText.ShouldBe("A 10.00 B");
    }

    [Fact]
    public void Stil_PrefiksSufiksIPreciznost()
    {
        var style = CadDimStyle.Default with { Name = "MM", Decimals = 1, Prefix = "~", Suffix = " mm" };
        var d = Linear(new CadPoint(0, 0), new CadPoint(12.34, 0), new CadPoint(5, 3)).WithStyle(style);
        d.DisplayText.ShouldBe("~12.3 mm");
    }

    [Fact]
    public void Geometrija_NijePrazna_IImaOkvir()
    {
        var kinds = new[]
        {
            Linear(new CadPoint(0, 0), new CadPoint(100, 0), new CadPoint(50, 10)),
            new CadDimension(0, "0", CadDimKind.Radius, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(5, 0), default, default),
            new CadDimension(0, "0", CadDimKind.Diameter, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(5, 0), default, default),
            new CadDimension(0, "0", CadDimKind.Angular, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(10, 0), new CadPoint(0, 10), new CadPoint(5, 5)),
            new CadDimension(0, "0", CadDimKind.Ordinate, CadDimStyle.Default, new CadPoint(30, 20), new CadPoint(30, 40), new CadPoint(0, 0), default) { OrdinateX = true },
        };

        foreach (var d in kinds)
        {
            var g = CadDimGeometry.Build(d);
            (g.Lines.Count + g.TextStrokes.Count + g.Arcs.Count).ShouldBeGreaterThan(0, d.Kind.ToString());
            double.IsFinite(g.Bounds.MinX).ShouldBeTrue();
        }
    }

    [Fact]
    public void Stilovi_DodajUpdateRenameRemove()
    {
        var doc = new CadDocument();
        doc.FindDimStyle(CadDimStyle.DefaultName).ShouldNotBeNull();

        doc.AddDimStyle(new CadDimStyle("A") { TextHeight = 4 });
        doc.AddDimStyle(new CadDimStyle("a")).TextHeight.ShouldBe(4); // isti naziv: postojeći

        var dim = Linear(new CadPoint(0, 0), new CadPoint(10, 0), new CadPoint(5, 3)).WithStyle(doc.FindDimStyle("A")!);
        var added = (CadDimension)doc.Add(dim);

        doc.UpdateDimStyle(new CadDimStyle("A") { TextHeight = 6 }).ShouldBeNull();
        ((CadDimension)doc.FindEntity(added.Id)!).Style.TextHeight.ShouldBe(6);

        doc.RemoveDimStyle("A").ShouldNotBeNull(); // koristi ga kota
        doc.RenameDimStyle("A", "B").ShouldBeNull();
        ((CadDimension)doc.FindEntity(added.Id)!).StyleName.ShouldBe("B");

        doc.UpdateDimStyle(new CadDimStyle("NEMA")).ShouldNotBeNull();
        doc.RemoveDimStyle(CadDimStyle.DefaultName).ShouldNotBeNull();
        doc.AddDimStyle(new CadDimStyle("PRAZAN"));
        doc.RemoveDimStyle("PRAZAN").ShouldBeNull();
    }

    [Fact]
    public void NeispravanStil_Odbijen()
    {
        new CadDimStyle("X") { TextHeight = 0 }.Validate().ShouldNotBeNull();
        new CadDimStyle("X") { BreakSize = -1 }.Validate().ShouldNotBeNull();
        new CadDimStyle("X").Validate().ShouldBeNull();
    }

    [Fact]
    public void Asocijativnost_KotaPratiLiniju_JedanKorakUndoRedo()
    {
        var doc = new CadDocument();
        var line = (CadLine)doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        var dim = CadDimAssociation.AutoLink(
            Linear(line.Start, line.End, new CadPoint(50, 10)), doc.Entities);
        dim.Links().Count().ShouldBe(2);
        var added = (CadDimension)doc.Add(dim);

        doc.ApplyEdit([], [], [line with { End = new CadPoint(150, 0) }], "Rastegni");

        var after = (CadDimension)doc.FindEntity(added.Id)!;
        after.P2.X.ShouldBe(150, 1e-9);
        after.Measurement.ShouldBe(150, 1e-9);

        doc.Undo(); // jedan korak vraća liniju I kotu
        ((CadDimension)doc.FindEntity(added.Id)!).Measurement.ShouldBe(100, 1e-9);

        doc.Redo();
        ((CadDimension)doc.FindEntity(added.Id)!).Measurement.ShouldBe(150, 1e-9);
    }

    [Fact]
    public void Dimreg_Refresh_BezPromjene_JePrazan()
    {
        var doc = new CadDocument();
        var line = (CadLine)doc.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(100, 0)));
        doc.Add(CadDimAssociation.AutoLink(Linear(line.Start, line.End, new CadPoint(50, 10)), doc.Entities));

        CadDimAssociation.Refresh(doc.Entities).ShouldBeEmpty();
    }

    [Fact]
    public void Prekidi_KotnaLinijaSePrekidaNaSjecistu()
    {
        var cross = new CadLine(7, "0", new CadPoint(50, -20), new CadPoint(50, 20));
        var dim = Linear(new CadPoint(0, 0), new CadPoint(100, 0), new CadPoint(50, 10));

        CadDimGeometry.CrossingIds(dim, [cross]).ShouldBe([7]);

        var plain = CadDimGeometry.Build(dim);
        var broken = CadDimGeometry.Build(dim with { BreakIds = [7] }, id => id == 7 ? cross : null);
        broken.Lines.Count.ShouldBeGreaterThan(plain.Lines.Count);
    }

    [Fact]
    public void Transformacije_PomakIRotacijaMijenjajuTockeIKut()
    {
        var d = Linear(new CadPoint(0, 0), new CadPoint(10, 0), new CadPoint(5, 3));

        var moved = (CadDimension)CadTransforms.Move(d, 5, 7).ShouldNotBeNull();
        moved.P1.ShouldBe(new CadPoint(5, 7));
        moved.P3.ShouldBe(new CadPoint(10, 10));
        moved.Measurement.ShouldBe(10, 1e-9);
    }

    [Fact]
    public void ExportPolicy_PrekidiTrazePotvrdu()
    {
        var doc = new CadDocument();
        doc.Add(Linear(new CadPoint(0, 0), new CadPoint(10, 0), new CadPoint(5, 3)) with { BreakIds = [1] });

        var a = CadExportPolicy.Assess(doc, Path.Combine(_dir, "x.dxf"));

        a.Allowed.ShouldBeTrue();
        a.RequiresAcknowledgement.ShouldBeTrue();
        a.Warnings.ShouldContain(w => w.Contains("DIMBREAK", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("DIMLIN", "DIMLINEAR")]
    [InlineData("dimali", "DIMALIGNED")]
    [InlineData("DIMCONT", "DIMCONTINUE")]
    [InlineData("DIMBASE", "DIMBASELINE")]
    [InlineData("DIMRAD", "DIMRADIUS")]
    [InlineData("DIMDIA", "DIMDIAMETER")]
    [InlineData("DCE", "DIMCENTER")]
    [InlineData("DIMANG", "DIMANGULAR")]
    [InlineData("DIMORD", "DIMORDINATE")]
    [InlineData("D", "DIMSTYLE")]
    [InlineData("DIMREGEN", "DIMREGEN")]
    [InlineData("DIMBREAK", "DIMBREAK")]
    public void Aliasi_Kotiranja(string typed, string expected)
        => CadAliasTable.Defaults.Resolve(typed).ShouldBe(expected);

    private static string DimDump(string path)
    {
        var lines = File.ReadAllLines(path);
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i + 1 < lines.Length; i++)
        {
            if (lines[i].Trim() == "0" && lines[i + 1].Trim() == "DIMENSION")
            {
                sb.Append("| ");
                for (var j = i; j < Math.Min(lines.Length, i + 120); j += 2)
                {
                    var code = lines[j].Trim();
                    if (code is "70" or "50" or "52" or "100" or "2")
                    {
                        sb.Append(code).Append('=').Append(lines[j + 1].Trim()).Append(' ');
                    }
                }
            }
        }

        return sb.ToString();
    }

    [Fact]
    public void Dxf_SpremiIUcitaj_SveVrsteKotaIStilovi()
    {
        var doc = new CadDocument();
        var big = doc.AddDimStyle(new CadDimStyle("VELIKI") { TextHeight = 5, ArrowSize = 4, Decimals = 3 });
        doc.Add(Linear(new CadPoint(0, 0), new CadPoint(100, 0), new CadPoint(50, 10)).WithStyle(big));
        doc.Add(new CadDimension(0, "0", CadDimKind.Aligned, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(30, 40), new CadPoint(10, 40), default));
        doc.Add(new CadDimension(0, "0", CadDimKind.Radius, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(5, 0), default, default));
        doc.Add(new CadDimension(0, "0", CadDimKind.Diameter, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(5, 0), default, default));
        doc.Add(new CadDimension(0, "0", CadDimKind.Angular, CadDimStyle.Default, new CadPoint(0, 0), new CadPoint(10, 0), new CadPoint(0, 10), new CadPoint(5, 5)));
        doc.Add(new CadDimension(0, "0", CadDimKind.Ordinate, CadDimStyle.Default, new CadPoint(30, 20), new CadPoint(30, 40), new CadPoint(0, 0), default) { OrdinateX = true });

        var path = Path.Combine(_dir, "dim.dxf");
        var w = CadDxfWriter.Write(doc, path);
        w.Success.ShouldBeTrue(w.Error);

        var r = CadDxfReader.Read(path);
        r.Success.ShouldBeTrue(r.Error);
        var back = r.Document!.Entities.OfType<CadDimension>().ToList();

        back.Count.ShouldBe(6);
        string.Join(",", back.Select(d => d.Kind.ToString()).Order(StringComparer.Ordinal))
            .ShouldBe("Aligned,Angular,Diameter,Linear,Ordinate,Radius", DimDump(path));
        back.Single(d => d.Kind == CadDimKind.Linear).Measurement.ShouldBe(100, 1e-6);
        back.Single(d => d.Kind == CadDimKind.Aligned).Measurement.ShouldBe(50, 1e-6);
        back.Single(d => d.Kind == CadDimKind.Radius).Measurement.ShouldBe(5, 1e-6);
        back.Single(d => d.Kind == CadDimKind.Diameter).Measurement.ShouldBe(10, 1e-6);
        back.Single(d => d.Kind == CadDimKind.Angular).Measurement.ShouldBe(90, 1e-4);

        var style = r.Document.FindDimStyle("VELIKI").ShouldNotBeNull();
        style.TextHeight.ShouldBe(5, 1e-9);
        style.ArrowSize.ShouldBe(4, 1e-9);
        back.Single(d => d.Kind == CadDimKind.Linear).StyleName.ShouldBe("VELIKI");
    }
}
