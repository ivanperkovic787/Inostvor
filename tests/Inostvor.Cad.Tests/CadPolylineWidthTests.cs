using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>Širina polilinije (PLINE W/H): model, popunjeni oblik, okvir, transformacije i DXF round-trip.</summary>
public sealed class CadPolylineWidthTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-width-" + Guid.NewGuid().ToString("N"));

    public CadPolylineWidthTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private static double Area(IReadOnlyList<CadPoint> polygon)
    {
        var sum = 0.0;
        for (var i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            sum += (a.X * b.Y) - (b.X * a.Y);
        }

        return Math.Abs(sum) / 2;
    }

    private static CadPolyline Line(double startWidth, double endWidth)
        => new(1, "0", [new CadVertex(0, 0, 0, startWidth, endWidth), new CadVertex(10, 0, 0)], false);

    [Fact]
    public void BezSirine_NemaPoligonaIHasWidthJeLaz()
    {
        var p = Line(0, 0);

        CadPolylineWidth.HasWidth(p).ShouldBeFalse();
        CadPolylineWidth.Polygons(p).ShouldBeEmpty();
        CadPolylineWidth.MaxWidth(p).ShouldBe(0);
    }

    [Fact]
    public void JednakaSirina_JePravokutnikSirineKrazeDuljine()
    {
        var polygons = CadPolylineWidth.Polygons(Line(4, 4));

        polygons.Count.ShouldBe(1);
        Area(polygons[0]).ShouldBe(40, 1e-9);
    }

    [Fact]
    public void RazlicitePocetnaIZavrsnaSirina_JeTrapez()
    {
        var polygons = CadPolylineWidth.Polygons(Line(2, 4));

        Area(polygons.ShouldHaveSingleItem()).ShouldBe(30, 1e-9);
    }

    [Fact]
    public void NultaPocetnaSirina_JeSiljakBezPoliLinije()
    {
        var p = Line(0, 4);

        CadPolylineWidth.HasWidth(p).ShouldBeTrue();
        Area(CadPolylineWidth.Polygons(p).ShouldHaveSingleItem()).ShouldBe(20, 1e-9);
        CadPolylineWidth.TryRange(p, out var min, out var max).ShouldBeTrue();
        min.ShouldBe(0);
        max.ShouldBe(4);
    }

    [Fact]
    public void LukSKonstantnomSirinom_PovrsinaJeKolutnaTraka()
    {
        // Polukrug polumjera 10, širina 2: traka između polumjera 9 i 11 → π · (121 − 81) / 2.
        var p = new CadPolyline(1, "0", [new CadVertex(0, 0, 1, 2, 2), new CadVertex(20, 0, 0)], false);

        var polygons = CadPolylineWidth.Polygons(p);

        Area(polygons.ShouldHaveSingleItem()).ShouldBe(Math.PI * 40 / 2, 0.3);
    }

    [Fact]
    public void ZavojSDvaSegmenta_DodajeTrokuteNaSpoju()
    {
        var p = new CadPolyline(1, "0", [new CadVertex(0, 0, 0, 2, 2), new CadVertex(10, 0, 0, 2, 2), new CadVertex(10, 10, 0)], false);

        CadPolylineWidth.Polygons(p).Count.ShouldBe(4); // 2 segmenta + 2 trokuta spoja
    }

    [Fact]
    public void ZatvorenaPolilinija_SpojeImaNaSvakomVrhu()
    {
        CadVertex[] square = [new(0, 0, 0, 1, 1), new(10, 0, 0, 1, 1), new(10, 10, 0, 1, 1), new(0, 10, 0, 1, 1)];
        var p = new CadPolyline(1, "0", square, true);

        CadPolylineWidth.Polygons(p).Count.ShouldBe(4 + (4 * 2));
    }

    [Fact]
    public void Okvir_UkljucujePolaSirine()
    {
        var bounds = Line(4, 4).Bounds;

        bounds.MinY.ShouldBe(-2, 1e-9);
        bounds.MaxY.ShouldBe(2, 1e-9);
        bounds.MinX.ShouldBe(-2, 1e-9);
        bounds.MaxX.ShouldBe(12, 1e-9);
    }

    [Fact]
    public void Okvir_BezSirineNijePromijenjen()
    {
        var bounds = Line(0, 0).Bounds;

        bounds.MinY.ShouldBe(0, 1e-9);
        bounds.MaxX.ShouldBe(10, 1e-9);
    }

    [Fact]
    public void Scale_MnoziSirine()
    {
        var scaled = CadTransforms.Scale(Line(2, 4), new CadPoint(0, 0), 3).ShouldBeOfType<CadPolyline>();

        scaled.Vertices[0].StartWidth.ShouldBe(6, 1e-9);
        scaled.Vertices[0].EndWidth.ShouldBe(12, 1e-9);
        scaled.Vertices[1].X.ShouldBe(30, 1e-9);
    }

    [Fact]
    public void MoveRotateMirror_ZadrzavajuSirineIMijenjajuSamoGeometriju()
    {
        var source = new CadPolyline(1, "0", [new CadVertex(0, 0, 0.5, 2, 4), new CadVertex(10, 0, 0)], false);

        var moved = CadTransforms.Move(source, 5, 5).ShouldBeOfType<CadPolyline>();
        var rotated = CadTransforms.Rotate(source, new CadPoint(0, 0), Math.PI / 2).ShouldBeOfType<CadPolyline>();
        var mirrored = CadTransforms.Mirror(source, new CadPoint(0, 0), new CadPoint(1, 0)).ShouldBeOfType<CadPolyline>();

        foreach (var result in new[] { moved, rotated, mirrored })
        {
            result.Vertices[0].StartWidth.ShouldBe(2, 1e-9);
            result.Vertices[0].EndWidth.ShouldBe(4, 1e-9);
        }

        mirrored.Vertices[0].Bulge.ShouldBe(-0.5, 1e-9);
    }

    [Fact]
    public void Dxf_Sirine_PrezivljavajuExportImportExport()
    {
        var doc = new CadDocument();
        doc.Add(new CadPolyline(0, "0", [new CadVertex(0, 0, 0, 0, 4), new CadVertex(10, 0, 0.3, 2, 2), new CadVertex(10, 10, 0, 1, 3), new CadVertex(0, 10, 0, 0, 0)], true));

        var first = ReadBack(doc, "a.dxf");
        var second = ReadBack(Wrap(first), "b.dxf");

        foreach (var back in new[] { first, second })
        {
            back.Closed.ShouldBeTrue();
            back.Vertices.Count.ShouldBe(4);
            back.Vertices[0].StartWidth.ShouldBe(0, 1e-9);
            back.Vertices[0].EndWidth.ShouldBe(4, 1e-9);
            back.Vertices[1].StartWidth.ShouldBe(2, 1e-9);
            back.Vertices[1].EndWidth.ShouldBe(2, 1e-9);
            back.Vertices[1].Bulge.ShouldBe(0.3, 1e-6);
            back.Vertices[2].StartWidth.ShouldBe(1, 1e-9);
            back.Vertices[2].EndWidth.ShouldBe(3, 1e-9);
            back.Vertices[3].StartWidth.ShouldBe(0, 1e-9);
        }
    }

    [Fact]
    public void Dxf_PolilinijaBezSirine_OstajeBezSirine()
    {
        var doc = new CadDocument();
        doc.Add(Line(0, 0));

        var back = ReadBack(doc, "plain.dxf");

        CadPolylineWidth.HasWidth(back).ShouldBeFalse();
    }

    private static CadDocument Wrap(CadPolyline p)
    {
        var doc = new CadDocument();
        doc.Add(p);
        return doc;
    }

    private CadPolyline ReadBack(CadDocument doc, string name)
    {
        var path = Path.Combine(_dir, name);
        var written = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true);
        written.Success.ShouldBeTrue(written.Error);
        var read = CadDxfReader.Read(path);
        read.Success.ShouldBeTrue(read.Error);
        return read.Document!.Entities.OfType<CadPolyline>().ShouldHaveSingleItem();
    }
}
