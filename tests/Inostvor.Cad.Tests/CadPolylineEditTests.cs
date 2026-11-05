using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>PEDIT geometrija: Reverse, Close/Open, širina, pomak/umetanje/brisanje vrha, pretvorba u polilineju i DXF round-trip.</summary>
public sealed class CadPolylineEditTests : IDisposable
{
    private const double Tol = 1e-9;
    private static readonly double QuarterBulge = Math.Tan(Math.PI / 8);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-pedit-" + Guid.NewGuid().ToString("N"));

    public CadPolylineEditTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private static CadPolyline P(bool closed, params CadVertex[] vertices) => new(1, "0", vertices, closed);

    private static void V(CadVertex v, double x, double y, double bulge, double sw, double ew, double tol = Tol)
    {
        v.X.ShouldBe(x, tol);
        v.Y.ShouldBe(y, tol);
        v.Bulge.ShouldBe(bulge, tol);
        v.StartWidth.ShouldBe(sw, tol);
        v.EndWidth.ShouldBe(ew, tol);
    }

    // ------------------------------------------------------------------ Reverse

    [Fact]
    public void Reverse_OtvorenaSLukom_ZamijeniBulgeISirine()
    {
        var p = P(false, new CadVertex(0, 0, 0.5, 1, 2), new CadVertex(10, 0, 0, 3, 4), new CadVertex(10, 10, 0, 0, 0));

        var r = CadPolylineEdit.Reverse(p);

        r.Closed.ShouldBeFalse();
        r.Vertices.Count.ShouldBe(3);
        V(r.Vertices[0], 10, 10, 0, 4, 3);
        V(r.Vertices[1], 10, 0, -0.5, 2, 1);
        V(r.Vertices[2], 0, 0, 0, 0, 0);
        r.Id.ShouldBe(p.Id);
    }

    [Fact]
    public void Reverse_Zatvorena_ZadrzavaPrviVrhIGeometriju()
    {
        var p = P(true, new CadVertex(0, 0, 0, 0, 0), new CadVertex(10, 0, 0, 0, 0), new CadVertex(10, 10, 0, 0, 0), new CadVertex(0, 10, 0.4, 1, 2));

        var r = CadPolylineEdit.Reverse(p);

        r.Closed.ShouldBeTrue();
        V(r.Vertices[0], 0, 0, -0.4, 2, 1);
        V(r.Vertices[1], 0, 10, 0, 0, 0);
        V(r.Vertices[2], 10, 10, 0, 0, 0);
        V(r.Vertices[3], 10, 0, 0, 0, 0);
        r.Bounds.MinX.ShouldBe(p.Bounds.MinX, 1e-6);
        r.Bounds.MinY.ShouldBe(p.Bounds.MinY, 1e-6);
        r.Bounds.MaxX.ShouldBe(p.Bounds.MaxX, 1e-6);
        r.Bounds.MaxY.ShouldBe(p.Bounds.MaxY, 1e-6);
    }

    [Fact]
    public void Reverse_DvaPutaDajeIzvornik()
    {
        var open = P(false, new CadVertex(0, 0, 0.5, 1, 2), new CadVertex(10, 0, -0.3, 3, 4), new CadVertex(10, 10, 0, 0, 0));
        var closed = P(true, new CadVertex(0, 0, 0.2, 1, 1), new CadVertex(10, 0, 0, 2, 3), new CadVertex(10, 10, -0.7, 0, 0));

        CadPolylineEdit.Reverse(CadPolylineEdit.Reverse(open)).Vertices.SequenceEqual(open.Vertices).ShouldBeTrue();
        CadPolylineEdit.Reverse(CadPolylineEdit.Reverse(closed)).Vertices.SequenceEqual(closed.Vertices).ShouldBeTrue();
    }

    // ------------------------------------------------------------------ Close / Open

    [Fact]
    public void Close_DodajeRavanSegmentSNeprekinutomSirinom_ASusjedniSegmentiOstaju()
    {
        var p = P(false, new CadVertex(0, 0, 0.3, 1, 2), new CadVertex(10, 0, 0, 3, 3), new CadVertex(10, 10, 0, 0, 0));

        var c = CadPolylineEdit.TryClose(p, out var reason);

        reason.ShouldBeNull();
        c.ShouldNotBeNull();
        c.Closed.ShouldBeTrue();
        V(c.Vertices[0], 0, 0, 0.3, 1, 2);
        V(c.Vertices[1], 10, 0, 0, 3, 3);
        V(c.Vertices[2], 10, 10, 0, 3, 3); // zatvarajući segment: širina kraja prethodnog
    }

    [Fact]
    public void Close_ZadnjiVrhNaPrvom_ZatvaraPostojeciLuk()
    {
        var p = P(false, new CadVertex(0, 0, 0, 0, 0), new CadVertex(10, 0, 0, 0, 0), new CadVertex(10, 10, 0.5, 2, 2), new CadVertex(0, 0, 0, 0, 0));

        var c = CadPolylineEdit.TryClose(p, out _);

        c.ShouldNotBeNull();
        c.Closed.ShouldBeTrue();
        c.Vertices.Count.ShouldBe(3);
        V(c.Vertices[2], 10, 10, 0.5, 2, 2);
    }

    [Fact]
    public void Close_VecZatvorenaIliPremaloVrhova_Odbija()
    {
        var closed = P(true, new CadVertex(0, 0, 0), new CadVertex(10, 0, 0), new CadVertex(10, 10, 0));
        var two = P(false, new CadVertex(0, 0, 0), new CadVertex(10, 0, 0));

        CadPolylineEdit.TryClose(closed, out var r1).ShouldBeNull();
        r1.ShouldNotBeNullOrEmpty();
        CadPolylineEdit.TryClose(two, out var r2).ShouldBeNull();
        r2.ShouldNotBeNullOrEmpty();
        CadPolylineEdit.TryOpen(two, out var r3).ShouldBeNull();
        r3.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void CloseZatimOpen_VracaIzvornik()
    {
        var p = P(false, new CadVertex(0, 0, 0.3, 1, 2), new CadVertex(10, 0, -0.4, 3, 3), new CadVertex(10, 10, 0, 0, 0));

        var closed = CadPolylineEdit.TryClose(p, out _);
        closed.ShouldNotBeNull();
        var reopened = CadPolylineEdit.TryOpen(closed, out _);

        reopened.ShouldNotBeNull();
        reopened.Closed.ShouldBeFalse();
        reopened.Vertices.SequenceEqual(p.Vertices).ShouldBeTrue();
    }

    // ------------------------------------------------------------------ širina

    [Fact]
    public void SetWidth_PostavljaSveSegmente_ZadnjiVrhOtvoreneOstajeBezPodataka()
    {
        var p = P(false, new CadVertex(0, 0, 0.5, 0, 0), new CadVertex(10, 0, 0, 0, 0), new CadVertex(10, 10, 0, 0, 0));

        var w = CadPolylineEdit.TrySetWidth(p, 2, 6, out _);

        w.ShouldNotBeNull();
        V(w.Vertices[0], 0, 0, 0.5, 2, 6);
        V(w.Vertices[1], 10, 0, 0, 2, 6);
        V(w.Vertices[2], 10, 10, 0, 0, 0);
        CadPolylineEdit.TrySetWidth(p, -1, 2, out var reason).ShouldBeNull();
        reason.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void SetSegmentWidth_MijenjaSamoJedanSegment()
    {
        var p = P(true, new CadVertex(0, 0, 0, 1, 1), new CadVertex(10, 0, 0, 1, 1), new CadVertex(10, 10, 0, 1, 1));

        var w = CadPolylineEdit.TrySetSegmentWidth(p, 1, 4, 0, out _);

        w.ShouldNotBeNull();
        V(w.Vertices[0], 0, 0, 0, 1, 1);
        V(w.Vertices[1], 10, 0, 0, 4, 0);
        V(w.Vertices[2], 10, 10, 0, 1, 1);
        CadPolylineEdit.TrySetSegmentWidth(P(false, new CadVertex(0, 0, 0), new CadVertex(1, 0, 0)), 1, 1, 1, out _).ShouldBeNull();
    }

    // ------------------------------------------------------------------ vrhovi

    [Fact]
    public void MoveVertex_ZadrzavaBulgeISirine()
    {
        var p = P(false, new CadVertex(0, 0, 0.5, 1, 2), new CadVertex(10, 0, -0.3, 3, 4), new CadVertex(10, 10, 0, 0, 0));

        var m = CadPolylineEdit.TryMoveVertex(p, 1, new CadPoint(12, 3), out _);

        m.ShouldNotBeNull();
        V(m.Vertices[0], 0, 0, 0.5, 1, 2);
        V(m.Vertices[1], 12, 3, -0.3, 3, 4);
        V(m.Vertices[2], 10, 10, 0, 0, 0);
        CadPolylineEdit.TryMoveVertex(p, 5, new CadPoint(0, 0), out _).ShouldBeNull();
        CadPolylineEdit.TryMoveVertex(p, 0, new CadPoint(double.NaN, 0), out _).ShouldBeNull();
    }

    [Fact]
    public void InsertVertex_RavniSegment_DijeliSirinuLinearno()
    {
        var p = P(false, new CadVertex(0, 0, 0, 2, 6), new CadVertex(10, 0, 0, 0, 0));

        var r = CadPolylineEdit.TryInsertVertex(p, 0, new CadPoint(4, 3), out _);

        r.ShouldNotBeNull();
        r.Vertices.Count.ShouldBe(3);
        V(r.Vertices[0], 0, 0, 0, 2, 3.6);
        V(r.Vertices[1], 4, 3, 0, 3.6, 6);
        V(r.Vertices[2], 10, 0, 0, 0, 0);
    }

    [Fact]
    public void InsertVertex_Luk_DijeliLukIsteKruzniceBezPromjeneGeometrije()
    {
        var p = P(false, new CadVertex(0, 0, 1, 0, 0), new CadVertex(10, 0, 0, 0, 0)); // donji polukrug, središte (5,0), r = 5

        var r = CadPolylineEdit.TryInsertVertex(p, 0, new CadPoint(5, -5.3), out var reason);

        reason.ShouldBeNull();
        r.ShouldNotBeNull();
        r.Vertices.Count.ShouldBe(3);
        V(r.Vertices[0], 0, 0, QuarterBulge, 0, 0);
        V(r.Vertices[1], 5, -5, QuarterBulge, 0, 0);
        r.Bounds.MinX.ShouldBe(p.Bounds.MinX, 1e-6);
        r.Bounds.MinY.ShouldBe(p.Bounds.MinY, 1e-6);
        r.Bounds.MaxX.ShouldBe(p.Bounds.MaxX, 1e-6);
        r.Bounds.MaxY.ShouldBe(p.Bounds.MaxY, 1e-6);
    }

    [Fact]
    public void InsertVertex_NegativniBulge_PreracunavaBulgeSuprotnogPredznaka()
    {
        var p = P(false, new CadVertex(0, 0, -1, 2, 6), new CadVertex(10, 0, 0, 0, 0)); // gornji polukrug, prolaz od (0,0) u smjeru kazaljke

        var r = CadPolylineEdit.TryInsertVertex(p, 0, new CadPoint(5 + (5.5 * Math.Cos(Math.PI / 4)), 5.5 * Math.Sin(Math.PI / 4)), out _);

        r.ShouldNotBeNull();
        // Točka na 45°: put od (0,0) do nje je 3/4 polukruga, ostatak 1/4.
        r.Vertices[0].Bulge.ShouldBe(-Math.Tan(3 * Math.PI / 16), 1e-9);
        r.Vertices[1].Bulge.ShouldBe(-Math.Tan(Math.PI / 16), 1e-9);
        r.Vertices[1].X.ShouldBe(5 + (5 * Math.Cos(Math.PI / 4)), 1e-9);
        r.Vertices[1].Y.ShouldBe(5 * Math.Sin(Math.PI / 4), 1e-9);
        r.Vertices[0].EndWidth.ShouldBe(2 + (4 * 0.75), 1e-9);
        r.Vertices[1].StartWidth.ShouldBe(2 + (4 * 0.75), 1e-9);
        r.Vertices[1].EndWidth.ShouldBe(6, 1e-9);
    }

    [Fact]
    public void InsertVertex_IzvanRasponaLukaIliNaVrhu_Odbija()
    {
        var p = P(false, new CadVertex(0, 0, 1, 0, 0), new CadVertex(10, 0, 0, 0, 0)); // donji polukrug

        CadPolylineEdit.TryInsertVertex(p, 0, new CadPoint(5, 5), out var outside).ShouldBeNull();
        outside.ShouldNotBeNullOrEmpty();
        CadPolylineEdit.TryInsertVertex(p, 0, new CadPoint(0, 0), out var onVertex).ShouldBeNull();
        onVertex.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void InsertVertex_NaZadnjemVrhuOtvorene_DodajeNoviSegmentSNeprekinutomSirinom()
    {
        var p = P(false, new CadVertex(0, 0, 0, 2, 2), new CadVertex(10, 0, 0, 0, 0));

        var r = CadPolylineEdit.TryInsertVertex(p, 1, new CadPoint(10, 10), out _);

        r.ShouldNotBeNull();
        r.Vertices.Count.ShouldBe(3);
        V(r.Vertices[1], 10, 0, 0, 2, 2);
        V(r.Vertices[2], 10, 10, 0, 0, 0);
    }

    [Fact]
    public void DeleteVertex_Sredina_SpajaSusjedneRavnimSegmentom()
    {
        var p = P(false, new CadVertex(0, 0, 0.5, 1, 2), new CadVertex(10, 0, 0, 3, 4), new CadVertex(10, 10, 0.2, 5, 6), new CadVertex(0, 10, 0, 0, 0));

        var r = CadPolylineEdit.TryDeleteVertex(p, 1, out _);

        r.ShouldNotBeNull();
        r.Vertices.Count.ShouldBe(3);
        V(r.Vertices[0], 0, 0, 0, 1, 4);
        V(r.Vertices[1], 10, 10, 0.2, 5, 6);
        V(r.Vertices[2], 0, 10, 0, 0, 0);
    }

    [Fact]
    public void DeleteVertex_KrajeviIOgranicenja()
    {
        var p = P(false, new CadVertex(0, 0, 0.5, 1, 2), new CadVertex(10, 0, 0, 3, 4), new CadVertex(10, 10, 0.2, 5, 6), new CadVertex(0, 10, 0, 0, 0));

        var first = CadPolylineEdit.TryDeleteVertex(p, 0, out _);
        var last = CadPolylineEdit.TryDeleteVertex(p, 3, out _);

        first.ShouldNotBeNull();
        first.Vertices.Count.ShouldBe(3);
        V(first.Vertices[0], 10, 0, 0, 3, 4);
        last.ShouldNotBeNull();
        last.Vertices.Count.ShouldBe(3);
        V(last.Vertices[2], 10, 10, 0, 0, 0); // novi zadnji vrh nema podataka segmenta
        CadPolylineEdit.TryDeleteVertex(P(false, new CadVertex(0, 0, 0), new CadVertex(1, 0, 0)), 0, out var r1).ShouldBeNull();
        r1.ShouldNotBeNullOrEmpty();
        CadPolylineEdit.TryDeleteVertex(P(true, new CadVertex(0, 0, 0), new CadVertex(1, 0, 0), new CadVertex(1, 1, 0)), 0, out var r2).ShouldBeNull();
        r2.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void DeleteVertex_Zatvorena_ZadrzavaZatvorenost()
    {
        var p = P(true, new CadVertex(0, 0, 0, 1, 1), new CadVertex(10, 0, 0, 2, 2), new CadVertex(10, 10, 0, 3, 3), new CadVertex(0, 10, 0.4, 4, 4));

        var r = CadPolylineEdit.TryDeleteVertex(p, 0, out _);

        r.ShouldNotBeNull();
        r.Closed.ShouldBeTrue();
        r.Vertices.Count.ShouldBe(3);
        V(r.Vertices[2], 0, 10, 0, 4, 1); // zatvarajući segment: početak (4) i kraj izbrisanog vrha (1)
    }

    [Fact]
    public void NearestVertex_VracaNajblizi()
    {
        var p = P(false, new CadVertex(0, 0, 0), new CadVertex(10, 0, 0), new CadVertex(10, 10, 0));

        CadPolylineEdit.NearestVertex(p, new CadPoint(9, 1)).ShouldBe(1);
        CadPolylineEdit.NearestVertex(p, new CadPoint(-5, -5)).ShouldBe(0);
    }

    // ------------------------------------------------------------------ pretvorba

    [Fact]
    public void FromEntity_DuzinaILuk_PostajuPolilinijaSIstimSvojstvima()
    {
        var line = new CadLine(7, "L", new CadPoint(0, 0), new CadPoint(5, 5)) { Color = 3, Linetype = "Dashed" };
        var arc = new CadArc(8, "0", new CadPoint(0, 0), 10, 0, 90);

        var fromLine = CadPolylineEdit.TryFromEntity(line, out _);
        var fromArc = CadPolylineEdit.TryFromEntity(arc, out _);

        fromLine.ShouldNotBeNull();
        fromLine.Id.ShouldBe(7);
        fromLine.Layer.ShouldBe("L");
        fromLine.Color.ShouldBe(3);
        fromLine.Linetype.ShouldBe("Dashed");
        fromLine.Closed.ShouldBeFalse();
        V(fromLine.Vertices[1], 5, 5, 0, 0, 0);
        fromArc.ShouldNotBeNull();
        V(fromArc.Vertices[0], 10, 0, QuarterBulge, 0, 0);
        V(fromArc.Vertices[1], 0, 10, 0, 0, 0);
    }

    [Fact]
    public void FromEntity_PuniKrugIKruznica_Odbija()
    {
        CadPolylineEdit.TryFromEntity(new CadArc(1, "0", new CadPoint(0, 0), 10, 0, 360), out var r1).ShouldBeNull();
        r1.ShouldNotBeNullOrEmpty();
        CadPolylineEdit.TryFromEntity(new CadCircle(2, "0", new CadPoint(0, 0), 5), out var r2).ShouldBeNull();
        r2.ShouldNotBeNullOrEmpty();
    }

    // ------------------------------------------------------------------ DXF

    [Fact]
    public void Dxf_ObrnutaOtvorenaPolilinijaSLukovimaISirinom_Prezivljava()
    {
        var p = P(false, new CadVertex(0, 0, 0.5, 1, 2), new CadVertex(10, 0, -0.3, 2, 2), new CadVertex(10, 10, 0, 0, 0));
        var reversed = CadPolylineEdit.Reverse(p);

        var back = ReadBack(reversed, "open.dxf");

        back.Closed.ShouldBeFalse();
        back.Vertices.Count.ShouldBe(3);
        for (var i = 0; i < 3; i++)
        {
            V(back.Vertices[i], reversed.Vertices[i].X, reversed.Vertices[i].Y, reversed.Vertices[i].Bulge, reversed.Vertices[i].StartWidth, reversed.Vertices[i].EndWidth, 1e-6);
        }
    }

    [Fact]
    public void Dxf_ObrnutaZatvorenaPolilinijaSLukovimaISirinom_Prezivljava()
    {
        var p = P(true, new CadVertex(0, 0, 0.2, 1, 1), new CadVertex(10, 0, 0, 2, 3), new CadVertex(10, 10, -0.7, 4, 4), new CadVertex(0, 10, 0.4, 1, 2));
        var reversed = CadPolylineEdit.Reverse(p);

        var back = ReadBack(reversed, "closed.dxf");

        back.Closed.ShouldBeTrue();
        back.Vertices.Count.ShouldBe(4);
        for (var i = 0; i < 4; i++)
        {
            V(back.Vertices[i], reversed.Vertices[i].X, reversed.Vertices[i].Y, reversed.Vertices[i].Bulge, reversed.Vertices[i].StartWidth, reversed.Vertices[i].EndWidth, 1e-6);
        }
    }

    private CadPolyline ReadBack(CadPolyline polyline, string name)
    {
        var doc = new CadDocument();
        doc.Add(polyline);
        var path = Path.Combine(_dir, name);
        var written = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true);
        written.Success.ShouldBeTrue(written.Error);
        var read = CadDxfReader.Read(path);
        read.Success.ShouldBeTrue(read.Error);
        return read.Document!.Entities.OfType<CadPolyline>().ShouldHaveSingleItem();
    }
}
