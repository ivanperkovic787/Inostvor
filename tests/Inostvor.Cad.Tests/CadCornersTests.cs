using Inostvor.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>FILLET, CHAMFER, STRETCH, POLYGON i produženje luka (EXTEND): čista geometrija nad entitetima.</summary>
public sealed class CadCornersTests
{
    private const double Tol = 1e-6;

    private static CadLine Line(int id, double x1, double y1, double x2, double y2) => new(id, "0", new CadPoint(x1, y1), new CadPoint(x2, y2));

    private static CadPolyline Rect(double w, double h, int id = 5)
        => new(id, "0", [new CadVertex(0, 0, 0), new CadVertex(w, 0, 0), new CadVertex(w, h, 0), new CadVertex(0, h, 0)], true);

    // ------------------------------------------------------------------------------------------------ FILLET

    [Fact]
    public void Fillet_DvijeOkomiteDuzine_DajeLukITrimaDuzine()
    {
        var a = Line(1, 0, 0, 100, 0);
        var b = Line(2, 0, 0, 0, 100);

        var result = CadCorners.FilletLines(a, new CadPoint(50, 0), b, new CadPoint(0, 50), 10, trim: true);

        result.Success.ShouldBeTrue(result.Failure);
        var arc = result.Add.ShouldHaveSingleItem().ShouldBeOfType<CadArc>();
        arc.Center.X.ShouldBe(10, Tol);
        arc.Center.Y.ShouldBe(10, Tol);
        arc.Radius.ShouldBe(10, Tol);
        arc.StartAngle.ShouldBe(180, Tol);
        arc.EndAngle.ShouldBe(270, Tol);
        var first = result.Replace.OfType<CadLine>().Single(l => l.Id == 1);
        first.Start.X.ShouldBe(10, Tol);
        first.End.X.ShouldBe(100, Tol);
        var second = result.Replace.OfType<CadLine>().Single(l => l.Id == 2);
        second.Start.Y.ShouldBe(10, Tol);
        second.End.Y.ShouldBe(100, Tol);
    }

    [Fact]
    public void Fillet_PolumjerNula_ProduzujeDuzineDoSjecista()
    {
        var a = Line(1, 0, 0, 40, 0);
        var b = Line(2, 60, 10, 60, 50);

        var result = CadCorners.FilletLines(a, new CadPoint(20, 0), b, new CadPoint(60, 30), 0, trim: true);

        result.Success.ShouldBeTrue(result.Failure);
        result.Add.ShouldBeEmpty();
        result.Replace.OfType<CadLine>().Single(l => l.Id == 1).End.X.ShouldBe(60, Tol);
        result.Replace.OfType<CadLine>().Single(l => l.Id == 2).Start.Y.ShouldBe(0, Tol);
    }

    [Fact]
    public void Fillet_BezTrim_DodajeSamoLuk()
    {
        var a = Line(1, 0, 0, 100, 0);
        var b = Line(2, 0, 0, 0, 100);

        var result = CadCorners.FilletLines(a, new CadPoint(50, 0), b, new CadPoint(0, 50), 10, trim: false);

        result.Success.ShouldBeTrue();
        result.Replace.ShouldBeEmpty();
        result.Add.ShouldHaveSingleItem().ShouldBeOfType<CadArc>();
    }

    [Fact]
    public void Fillet_PrevelikPolumjer_Odbija()
    {
        var a = Line(1, 0, 0, 5, 0);
        var b = Line(2, 0, 0, 0, 5);

        var result = CadCorners.FilletLines(a, new CadPoint(2, 0), b, new CadPoint(0, 2), 10, trim: true);

        result.Success.ShouldBeFalse();
        result.Failure.ShouldNotBeNull();
    }

    [Fact]
    public void Fillet_UsporedneDuzine_Odbija()
    {
        var result = CadCorners.FilletLines(Line(1, 0, 0, 10, 0), new CadPoint(5, 0), Line(2, 0, 5, 10, 5), new CadPoint(5, 5), 1, trim: true);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public void Fillet_IstaDuzinaDvaput_Odbija()
    {
        var a = Line(1, 0, 0, 10, 0);

        CadCorners.FilletLines(a, new CadPoint(2, 0), a, new CadPoint(8, 0), 1, trim: true).Success.ShouldBeFalse();
    }

    [Fact]
    public void Fillet_Kut45Stupnjeva_DodirneTockeNaTangentnojUdaljenosti()
    {
        var a = Line(1, 0, 0, 100, 0);
        var b = Line(2, 0, 0, 70.7106781, 70.7106781);

        var result = CadCorners.FilletLines(a, new CadPoint(60, 0), b, new CadPoint(30, 30), 5, trim: true);

        result.Success.ShouldBeTrue(result.Failure);
        var expected = 5 / Math.Tan(Math.PI / 8); // θ = 45°
        result.Replace.OfType<CadLine>().Single(l => l.Id == 1).Start.X.ShouldBe(expected, 1e-5);
    }

    // ------------------------------------------------------------------------------------------------ CHAMFER

    [Fact]
    public void Chamfer_DvijeUdaljenosti_DajeKosuDuzinu()
    {
        var a = Line(1, 0, 0, 100, 0);
        var b = Line(2, 0, 0, 0, 100);

        var result = CadCorners.ChamferLines(a, new CadPoint(50, 0), b, new CadPoint(0, 50), CadChamferMethod.Distance, 10, 20, trim: true);

        result.Success.ShouldBeTrue(result.Failure);
        var chamfer = result.Add.ShouldHaveSingleItem().ShouldBeOfType<CadLine>();
        chamfer.Start.X.ShouldBe(10, Tol);
        chamfer.Start.Y.ShouldBe(0, Tol);
        chamfer.End.X.ShouldBe(0, Tol);
        chamfer.End.Y.ShouldBe(20, Tol);
        result.Replace.OfType<CadLine>().Single(l => l.Id == 1).Start.X.ShouldBe(10, Tol);
        result.Replace.OfType<CadLine>().Single(l => l.Id == 2).Start.Y.ShouldBe(20, Tol);
    }

    [Fact]
    public void Chamfer_DuljinaIKut45_JednakeUdaljenosti()
    {
        var result = CadCorners.ChamferLines(
            Line(1, 0, 0, 100, 0), new CadPoint(50, 0), Line(2, 0, 0, 0, 100), new CadPoint(0, 50), CadChamferMethod.Angle, 10, 45, trim: true);

        result.Success.ShouldBeTrue(result.Failure);
        var chamfer = result.Add.ShouldHaveSingleItem().ShouldBeOfType<CadLine>();
        chamfer.End.Y.ShouldBe(10, 1e-5);
    }

    [Fact]
    public void Chamfer_NulaNula_OstarKut()
    {
        var result = CadCorners.ChamferLines(
            Line(1, 0, 0, 40, 0), new CadPoint(20, 0), Line(2, 60, 10, 60, 50), new CadPoint(60, 30), CadChamferMethod.Distance, 0, 0, trim: true);

        result.Success.ShouldBeTrue(result.Failure);
        result.Add.ShouldBeEmpty();
        result.Replace.OfType<CadLine>().Single(l => l.Id == 1).End.X.ShouldBe(60, Tol);
    }

    [Fact]
    public void Chamfer_PrevelikeUdaljenosti_Odbija()
    {
        var result = CadCorners.ChamferLines(
            Line(1, 0, 0, 5, 0), new CadPoint(2, 0), Line(2, 0, 0, 0, 5), new CadPoint(0, 2), CadChamferMethod.Distance, 10, 10, trim: true);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public void Chamfer_NemoguciKut_Odbija()
    {
        var result = CadCorners.ChamferLines(
            Line(1, 0, 0, 100, 0), new CadPoint(50, 0), Line(2, 0, 0, 0, 100), new CadPoint(0, 50), CadChamferMethod.Angle, 10, 95, trim: true);

        result.Success.ShouldBeFalse(); // 90° + 95° >= 180°
    }

    // ------------------------------------------------------------------------------------------------ polilinije

    [Fact]
    public void FilletPolyline_Pravokutnik_ZaobljujeSveVrhove()
    {
        var result = CadCorners.FilletPolyline(Rect(100, 50), 5, out var count);

        result.Success.ShouldBeTrue(result.Failure);
        count.ShouldBe(4);
        var polyline = result.Replace.ShouldHaveSingleItem().ShouldBeOfType<CadPolyline>();
        polyline.Id.ShouldBe(5);
        polyline.Closed.ShouldBeTrue();
        polyline.Vertices.Count.ShouldBe(8);
        polyline.Vertices.Count(v => Math.Abs(v.Bulge - Math.Tan(Math.PI / 8)) < 1e-9).ShouldBe(4);
    }

    [Fact]
    public void FilletPolyline_OtvorenaPolilinija_PreskacePrviIZadnjiVrh()
    {
        var open = new CadPolyline(7, "0", [new CadVertex(0, 0, 0), new CadVertex(10, 0, 0), new CadVertex(10, 10, 0)], false);

        var result = CadCorners.FilletPolyline(open, 2, out var count);

        result.Success.ShouldBeTrue(result.Failure);
        count.ShouldBe(1);
        result.Replace.ShouldHaveSingleItem().ShouldBeOfType<CadPolyline>().Vertices.Count.ShouldBe(4);
    }

    [Fact]
    public void FilletPolyline_PrevelikPolumjer_Odbija()
    {
        var result = CadCorners.FilletPolyline(Rect(10, 10), 100, out var count);

        result.Success.ShouldBeFalse();
        count.ShouldBe(0);
    }

    [Fact]
    public void FilletPolyline_SLukovima_ZaobljujeVrhoveIzmeduDuzinaILukova()
    {
        var shape = new CadPolyline(1, "0", [new CadVertex(0, 0, 0), new CadVertex(100, 0, 0.5), new CadVertex(100, 100, 0)], true);

        var result = CadCorners.FilletPolyline(shape, 5, out var count);

        result.Success.ShouldBeTrue(result.Failure);
        count.ShouldBe(3);
        var polyline = result.Replace.ShouldHaveSingleItem().ShouldBeOfType<CadPolyline>();
        polyline.Vertices.Count.ShouldBe(6);
        polyline.Vertices.Count(v => Math.Abs(v.Bulge) > 1e-9).ShouldBe(4);
        polyline.Vertices.Where(v => Math.Abs(v.Bulge) > 1e-9).All(v => v.Bulge > 0).ShouldBeTrue(); // obris je CCW, svi lukovi pozitivni
        polyline.Vertices.Where(v => Math.Abs(v.Bulge) > 1e-9).Min(v => v.Bulge).ShouldBeLessThan(0.5); // skraćeni luk ima manji bulge od izvornog
        polyline.Closed.ShouldBeTrue();
    }

    [Fact]
    public void ChamferPolyline_SLukovima_PreskaceVrhoveUzLuk()
    {
        var shape = new CadPolyline(1, "0", [new CadVertex(0, 0, 0), new CadVertex(100, 0, 0.5), new CadVertex(100, 100, 0), new CadVertex(0, 100, 0)], true);

        var result = CadCorners.ChamferPolyline(shape, 5, 5, out var count);

        result.Success.ShouldBeTrue(result.Failure);
        count.ShouldBe(2); // samo vrhovi (100,100)->(0,100) i (0,100)->(0,0) nemaju luk
    }

    [Fact]
    public void Chamfer_Luk_Odbija()
    {
        var arc = new CadArc(1, "0", new CadPoint(50, 50), 20, 180, 360);

        var result = CadCorners.ChamferLines(arc, new CadPoint(36, 35), Line(2, 0, 0, 100, 0), new CadPoint(10, 0), CadChamferMethod.Distance, 5, 5, trim: true);

        result.Success.ShouldBeFalse();
    }

    [Fact]
    public void Fillet_DuzinaIKruznica_DajeTangentniLukIKruznicaOstajeCijela()
    {
        var line = Line(1, 0, 0, 100, 0);
        var circle = new CadCircle(2, "0", new CadPoint(50, 50), 20);

        var result = CadCorners.FilletLines(line, new CadPoint(10, 0), circle, new CadPoint(36, 35), 20, trim: true);

        result.Success.ShouldBeTrue(result.Failure);
        var arc = result.Add.ShouldHaveSingleItem().ShouldBeOfType<CadArc>();
        arc.Radius.ShouldBe(20, Tol);
        arc.Center.X.ShouldBe(50 - Math.Sqrt(700), 1e-6);
        arc.Center.Y.ShouldBe(20, Tol);
        var trimmed = result.Replace.ShouldHaveSingleItem().ShouldBeOfType<CadLine>();
        trimmed.Id.ShouldBe(1);
        trimmed.Start.X.ShouldBe(0, Tol);
        trimmed.End.X.ShouldBe(50 - Math.Sqrt(700), 1e-6);
    }

    [Fact]
    public void Fillet_DuzinaILuk_SkracujeLukNaStraniKlika()
    {
        var line = Line(1, 0, 0, 100, 0);
        var arc = new CadArc(2, "0", new CadPoint(50, 50), 20, 180, 360);

        var result = CadCorners.FilletLines(line, new CadPoint(10, 0), arc, new CadPoint(36, 35), 20, trim: true);

        result.Success.ShouldBeTrue(result.Failure);
        result.Add.ShouldHaveSingleItem().ShouldBeOfType<CadArc>().Center.Y.ShouldBe(20, Tol);
        var trimmed = result.Replace.OfType<CadArc>().Single();
        trimmed.Id.ShouldBe(2);
        trimmed.StartAngle.ShouldBe(180, Tol);
        var expectedEnd = (Math.Atan2(-15, -Math.Sqrt(700) / 2) * 180.0 / Math.PI) + 360.0;
        trimmed.EndAngle.ShouldBe(expectedEnd, 1e-6);
    }

    [Fact]
    public void Fillet_PolumjerNula_DuzinaIKruznica_ProduzujeDuzinuDoKruznice()
    {
        var line = Line(1, 0, 0, 10, 0);
        var circle = new CadCircle(2, "0", new CadPoint(50, 0), 20);

        var result = CadCorners.FilletLines(line, new CadPoint(5, 0), circle, new CadPoint(32, 1), 0, trim: true);

        result.Success.ShouldBeTrue(result.Failure);
        result.Add.ShouldBeEmpty();
        var extended = result.Replace.ShouldHaveSingleItem().ShouldBeOfType<CadLine>();
        extended.End.X.ShouldBe(30, Tol);
        extended.Start.X.ShouldBe(0, Tol);
    }

    [Fact]
    public void Fillet_DvijeKruznice_DajeVanjskiTangentniLuk()
    {
        var a = new CadCircle(1, "0", new CadPoint(0, 0), 10);
        var b = new CadCircle(2, "0", new CadPoint(40, 0), 10);

        var result = CadCorners.FilletLines(a, new CadPoint(5, 8), b, new CadPoint(35, 8), 15, trim: true);

        result.Success.ShouldBeTrue(result.Failure);
        result.Replace.ShouldBeEmpty();
        var arc = result.Add.ShouldHaveSingleItem().ShouldBeOfType<CadArc>();
        arc.Center.X.ShouldBe(20, Tol);
        arc.Center.Y.ShouldBe(15, Tol);
        arc.Radius.ShouldBe(15, Tol);
    }

    [Fact]
    public void ChamferPolyline_Pravokutnik_UkosujeSveVrhoveBezLukova()
    {
        var result = CadCorners.ChamferPolyline(Rect(100, 50), 5, 5, out var count);

        result.Success.ShouldBeTrue(result.Failure);
        count.ShouldBe(4);
        var polyline = result.Replace.ShouldHaveSingleItem().ShouldBeOfType<CadPolyline>();
        polyline.Vertices.Count.ShouldBe(8);
        polyline.Vertices.All(v => v.Bulge == 0).ShouldBeTrue();
    }

    // ------------------------------------------------------------------------------------------------ STRETCH

    private static readonly CadBounds Window = new(80, -10, 120, 10);

    [Fact]
    public void Stretch_Duzina_PomicePamoKrajUProzoru()
    {
        var stretched = CadStretch.Stretch(Line(1, 0, 0, 100, 0), [Window], 20, 5).ShouldBeOfType<CadLine>();

        stretched.Start.ShouldBe(new CadPoint(0, 0));
        stretched.End.ShouldBe(new CadPoint(120, 5));
    }

    [Fact]
    public void Stretch_DuzinaCijelaUProzoru_PomicuSeObaKraja()
    {
        var stretched = CadStretch.Stretch(Line(1, 90, 0, 110, 0), [Window], 5, 0).ShouldBeOfType<CadLine>();

        stretched.Start.X.ShouldBe(95, Tol);
        stretched.End.X.ShouldBe(115, Tol);
    }

    [Fact]
    public void Stretch_DuzinaIzvanProzora_OstajeNetaknuta()
    {
        var line = Line(1, 0, 0, 50, 0);

        CadStretch.Stretch(line, [Window], 20, 0).ShouldBeSameAs(line);
    }

    [Fact]
    public void Stretch_BezProzora_PomicePuno()
    {
        var stretched = CadStretch.Stretch(Line(1, 0, 0, 50, 0), [], 3, 4).ShouldBeOfType<CadLine>();

        stretched.Start.ShouldBe(new CadPoint(3, 4));
        stretched.End.ShouldBe(new CadPoint(53, 4));
    }

    [Fact]
    public void Stretch_Polilinija_PomicuSeSamoVrhoviUProzoru()
    {
        var rect = Rect(100, 50);

        var stretched = CadStretch.Stretch(rect, [new CadBounds(90, -10, 110, 60)], 20, 0).ShouldBeOfType<CadPolyline>();

        stretched.Id.ShouldBe(5);
        stretched.Vertices[0].X.ShouldBe(0, Tol);
        stretched.Vertices[1].X.ShouldBe(120, Tol);
        stretched.Vertices[2].X.ShouldBe(120, Tol);
        stretched.Vertices[3].X.ShouldBe(0, Tol);
    }

    [Fact]
    public void Stretch_Kruznica_PomiceSeSamoAkoJeSredisteUProzoru()
    {
        var inside = new CadCircle(1, "0", new CadPoint(100, 0), 5);
        var outside = new CadCircle(2, "0", new CadPoint(0, 0), 5);

        CadStretch.Stretch(inside, [Window], 10, 0).ShouldBeOfType<CadCircle>().Center.X.ShouldBe(110, Tol);
        CadStretch.Stretch(outside, [Window], 10, 0).ShouldBeSameAs(outside);
    }

    [Fact]
    public void Stretch_Luk_JedanKraj_ZadrzavaObuhvaceniKut()
    {
        var arc = new CadArc(1, "0", new CadPoint(0, 0), 10, 0, 90); // krajevi (10,0) i (0,10)
        var window = new CadBounds(5, -5, 15, 5); // obuhvaća samo početak (10,0)

        var stretched = CadStretch.Stretch(arc, [window], 0, -4).ShouldBeOfType<CadArc>();

        stretched.ShouldNotBeSameAs(arc);
        Math.Abs(stretched.SweepRadians - arc.SweepRadians).ShouldBeLessThan(1e-6);
        var s = stretched.StartAngle * Math.PI / 180.0;
        var start = new CadPoint(stretched.Center.X + (stretched.Radius * Math.Cos(s)), stretched.Center.Y + (stretched.Radius * Math.Sin(s)));
        start.X.ShouldBe(10, 1e-5);
        start.Y.ShouldBe(-4, 1e-5);
    }

    [Fact]
    public void Stretch_Spline_PomiceKontrolneTockeUProzoruIzvanNetaknut()
    {
        CadPoint[] points = [new CadPoint(0, 0), new CadPoint(1, 1), new CadPoint(2, 0), new CadPoint(3, 1)];
        var spline = new CadSpline(1, "0", 3, [0, 0, 0, 0, 1, 1, 1, 1], points, null, false, points, 0.01);

        var moved = CadStretch.Stretch(spline, [new CadBounds(-1, -1, 10, 10)], 1, 0).ShouldBeOfType<CadSpline>();
        moved.Id.ShouldBe(1);
        moved.ControlPoints[0].X.ShouldBe(1, Tol);
        moved.ControlPoints[3].X.ShouldBe(4, Tol);
        CadStretch.Stretch(spline, [new CadBounds(100, 100, 110, 110)], 1, 0).ShouldBeSameAs(spline);
    }

    // ------------------------------------------------------------------------------------------------ POLYGON

    [Fact]
    public void Polygon_Upisan_PrviVrhUSmjeruKuta()
    {
        var polygon = CadShapes.Polygon("0", 4, new CadPoint(10, 10), 5, 0, circumscribed: false).ShouldNotBeNull();

        polygon.Closed.ShouldBeTrue();
        polygon.Vertices.Count.ShouldBe(4);
        polygon.Vertices[0].X.ShouldBe(15, Tol);
        polygon.Vertices[0].Y.ShouldBe(10, Tol);
        polygon.Vertices[1].X.ShouldBe(10, Tol);
        polygon.Vertices[1].Y.ShouldBe(15, Tol);
    }

    [Fact]
    public void Polygon_Opisan_PolumjerJeDoSredineStranice()
    {
        var polygon = CadShapes.Polygon("0", 4, new CadPoint(0, 0), 5, 0, circumscribed: true).ShouldNotBeNull();

        // Kvadrat opisan oko kružnice polumjera 5: stranica 10, vrhovi (±5, ±5), sredina desne stranice u smjeru 0°.
        polygon.Vertices.All(v => Math.Abs(Math.Abs(v.X) - 5) < Tol && Math.Abs(Math.Abs(v.Y) - 5) < Tol).ShouldBeTrue();
    }

    [Fact]
    public void Polygon_NeispravanUnos_Null()
    {
        CadShapes.Polygon("0", 2, new CadPoint(0, 0), 5, 0, false).ShouldBeNull();
        CadShapes.Polygon("0", 2000, new CadPoint(0, 0), 5, 0, false).ShouldBeNull();
        CadShapes.Polygon("0", 5, new CadPoint(0, 0), 0, 0, false).ShouldBeNull();
        CadShapes.PolygonFromEdge("0", 5, new CadPoint(1, 1), new CadPoint(1, 1)).ShouldBeNull();
    }

    [Fact]
    public void Polygon_ZadanStranicom_LezeLijevoOdSmjeraStranice()
    {
        var polygon = CadShapes.PolygonFromEdge("0", 5, new CadPoint(0, 0), new CadPoint(10, 0)).ShouldNotBeNull();

        polygon.Vertices.Count.ShouldBe(5);
        polygon.Vertices[0].X.ShouldBe(0, Tol);
        polygon.Vertices[0].Y.ShouldBe(0, Tol);
        polygon.Vertices[1].X.ShouldBe(10, Tol);
        polygon.Vertices[1].Y.ShouldBe(0, Tol);
        polygon.Vertices.All(v => v.Y >= -Tol).ShouldBeTrue();
    }

    // ------------------------------------------------------------------------------------------------ aliasi

    [Fact]
    public void Aliasi_NoveNaredbe_RjesavajuSeIPostojeKaoNaredbe()
    {
        CadAliasTable.Defaults.Resolve("EX").ShouldBe("EXTEND");
        CadAliasTable.Defaults.Resolve("POL").ShouldBe("POLYGON");
        CadAliasTable.Defaults.Resolve("F").ShouldBe("FILLET");
        CadAliasTable.Defaults.Resolve("S").ShouldBe("STRETCH");
        CadAliasTable.Defaults.Resolve("CHA").ShouldBe("CHAMFER");
        foreach (var command in new[] { "EXTEND", "POLYGON", "FILLET", "STRETCH", "CHAMFER" })
        {
            CadAliasTable.Commands.ShouldContain(command);
            CadAliasTable.Defaults.Resolve(command.ToLowerInvariant()).ShouldBe(command);
        }
    }

    // ------------------------------------------------------------------------------------------------ EXTEND (luk)

    [Fact]
    public void Extend_Luk_ProduzujeSKrajaBlizegKlikuDoRuba()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadArc(0, "0", new CadPoint(0, 0), 10, 0, 90));
        var y = 10 * Math.Sin(135 * Math.PI / 180.0);
        doc.Add(new CadLine(0, "0", new CadPoint(-20, y), new CadPoint(0, y))); // siječe kružnicu u 135° (i 45°, ali taj je unutar luka)

        var result = CadTrim.Extend(doc, doc.Entities[0], new CadPoint(0, 10));

        result.Success.ShouldBeTrue(result.Failure);
        var arc = result.Pieces.ShouldHaveSingleItem().ShouldBeOfType<CadArc>();
        arc.StartAngle.ShouldBe(0, Tol);
        arc.EndAngle.ShouldBe(135, 1e-5);
    }

    [Fact]
    public void Extend_Luk_SPocetka_ProduzujeUnatrag()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadArc(0, "0", new CadPoint(0, 0), 10, 0, 90));
        var y = -10 * Math.Sin(30 * Math.PI / 180.0);
        doc.Add(new CadLine(0, "0", new CadPoint(0, y), new CadPoint(20, y))); // siječe kružnicu u -30° (330°)

        var result = CadTrim.Extend(doc, doc.Entities[0], new CadPoint(10, 0));

        result.Success.ShouldBeTrue(result.Failure);
        var arc = result.Pieces.ShouldHaveSingleItem().ShouldBeOfType<CadArc>();
        arc.StartAngle.ShouldBe(330, 1e-5);
        arc.EndAngle.ShouldBe(90, Tol);
    }

    [Fact]
    public void Extend_Luk_BezRuba_Neuspjeh()
    {
        var doc = new CadDocument("a.dxf");
        doc.Add(new CadArc(0, "0", new CadPoint(0, 0), 10, 0, 90));

        CadTrim.Extend(doc, doc.Entities[0], new CadPoint(0, 10)).Success.ShouldBeFalse();
    }
}
