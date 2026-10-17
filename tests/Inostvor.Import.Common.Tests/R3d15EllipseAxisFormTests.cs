using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// R3-D15 (docs/design/R3-DWG-PLAN.md §16.17): ELLIPSE u obliku zapisa (središte, vektor velike osi, omjer, parametri)
/// → <see cref="CadEllipse"/> isključivo u Common-u (D15-a); neispravni zapisi → <c>DEGENERATE_ENTITY</c> bez geometrije
/// (D15-b, D15-c); parametar raste, kraj manji od početka = luk preko nule, INSERT čuva geometriju i smjer (D15-d).
/// Provjerava se GEOMETRIJA PRETVORBE (točke leže na elipsi, krajevi na zadanim parametrima, smjer), ne tolerancija
/// teselacije — ona je poznato ograničenje postojećeg uzorkovanja (Common v5) i zasebna faza (§16.17).
/// </summary>
public sealed class R3d15EllipseAxisFormTests
{
    private const double OnCurve = 1e-9;
    private static readonly CadPoint3 Up = new(0, 0, 1);
    private static readonly CadPoint3 Center = new(5, -3, 0);

    private static CadEntity Create(
        CadPoint3 axis, double ratio, double start, double end, CadPoint3? center = null, CadPoint3? normal = null, string handle = "E")
        => CadEllipseAxisForm.Create(handle, "0", false, true, normal ?? Up, "Ellipse", center ?? Center, axis, ratio, start, end);

    private static ImportResult Convert(params CadEntity[] entities)
        => CadConversion.Convert(new CadDocument(CadUnits.Millimeters, "Millimeters", entities), ImportSettings.Default);

    private static CadPoint3 Axis(double length, double angleDeg)
    {
        var r = angleDeg * Math.PI / 180.0;
        return new CadPoint3(length * Math.Cos(r), length * Math.Sin(r), 0);
    }

    /// <summary>Točka elipse za parametar t (vektor velike osi v, omjer k): C + v·cos t + (k·v⊥)·sin t.</summary>
    private static Point2 At(CadPoint3 axis, double ratio, double t, CadPoint3? center = null)
    {
        var c = center ?? Center;
        return new Point2(
            c.X + (axis.X * Math.Cos(t)) - (ratio * axis.Y * Math.Sin(t)),
            c.Y + (axis.Y * Math.Cos(t)) + (ratio * axis.X * Math.Sin(t)));
    }

    /// <summary>Parametar točke na elipsi (u [0, 2π)) i odstupanje od implicitne jednadžbe (x/a)² + (y/b)² = 1.</summary>
    private static (double T, double Residual) Locate(CadPoint3 axis, double ratio, Point2 p)
    {
        var a = Math.Sqrt((axis.X * axis.X) + (axis.Y * axis.Y));
        var b = a * ratio;
        var ux = axis.X / a;
        var uy = axis.Y / a;
        var dx = p.X - Center.X;
        var dy = p.Y - Center.Y;
        var x = (dx * ux) + (dy * uy);
        var y = (-dx * uy) + (dy * ux);
        var t = Math.Atan2(y / b, x / a);
        return (t < 0 ? t + Math.Tau : t, ((x / a) * (x / a)) + ((y / b) * (y / b)) - 1.0);
    }

    private static List<Point2> Vertices(ImportedEntity e)
    {
        var points = new List<Point2> { e.Segments[0].StartPoint };
        points.AddRange(e.Segments.Select(s => s.EndPoint));
        return points;
    }

    private static double Distance(Point2 p, Point2 q) => Math.Sqrt(((p.X - q.X) * (p.X - q.X)) + ((p.Y - q.Y) * (p.Y - q.Y)));

    private static double SignedArea(List<Point2> closed)
    {
        var sum = 0.0;
        for (var i = 0; i < closed.Count - 1; i++)
        {
            sum += (closed[i].X * closed[i + 1].Y) - (closed[i + 1].X * closed[i].Y);
        }

        return sum / 2.0;
    }

    // ------------------------------------------------------------------ pretvorba (D15-a)

    [Theory]
    [InlineData(0.0)]
    [InlineData(37.0)]
    [InlineData(90.0)]
    [InlineData(180.0)]
    [InlineData(270.0)]
    [InlineData(323.0)]
    public void Pretvorba_OsIOmjer_PuneOsiKutIGraniceKaoParametar(double angleDeg)
    {
        var axis = Axis(20.0, angleDeg);
        var ellipse = Create(axis, 0.4, 0.3, 2.1).ShouldBeOfType<CadEllipse>();

        ellipse.MajorAxisFull.ShouldBe(40.0, 1e-12);
        ellipse.MinorAxisFull.ShouldBe(16.0, 1e-12);
        Math.Cos((ellipse.RotationDeg - angleDeg) * Math.PI / 180.0).ShouldBe(1.0, 1e-12);
        ellipse.Bounds.ShouldBe(CadEllipseBounds.ParameterRadians);
        ellipse.Start.ShouldBe(0.3);
        ellipse.End.ShouldBe(2.1);
        ellipse.IsFull.ShouldBeFalse();
        ellipse.Center.ShouldBe(Center);

        var e = Convert(ellipse).Entities.ShouldHaveSingleItem();
        Distance(e.Segments[0].StartPoint, At(axis, 0.4, 0.3)).ShouldBeLessThan(OnCurve, "početak na parametru 0,3");
        Distance(e.Segments[^1].EndPoint, At(axis, 0.4, 2.1)).ShouldBeLessThan(OnCurve, "kraj na parametru 2,1");
        Vertices(e).All(p => Math.Abs(Locate(axis, 0.4, p).Residual) < OnCurve).ShouldBeTrue("sve točke na elipsi");
    }

    [Fact]
    public void LukPrekoNule_ParametarRaste_KrozNulu()
    {
        var axis = Axis(30.0, 37.0);
        var e = Convert(Create(axis, 0.5, 5.5, 0.5)).Entities.ShouldHaveSingleItem();
        var points = Vertices(e);

        Distance(points[0], At(axis, 0.5, 5.5)).ShouldBeLessThan(OnCurve, "početak");
        Distance(points[^1], At(axis, 0.5, 0.5)).ShouldBeLessThan(OnCurve, "kraj");

        // Parametar raste monotono (uz prijelaz 2π → 0) i ukupni raspon je 0,5 + 2π − 5,5.
        var swept = 0.0;
        for (var i = 1; i < points.Count; i++)
        {
            var step = Locate(axis, 0.5, points[i]).T - Locate(axis, 0.5, points[i - 1]).T;
            step = step < -Math.PI ? step + Math.Tau : step;
            step.ShouldBeGreaterThan(0.0, "parametar raste");
            swept += step;
        }

        swept.ShouldBe(0.5 + Math.Tau - 5.5, 1e-9);
    }

    [Theory]
    [InlineData(0.0, Math.Tau)]
    [InlineData(1.0, 1.0 + Math.Tau)]
    [InlineData(Math.Tau, 0.0)]
    public void PunaElipsa_SamoKanonskiRaspon2Pi_Zatvorena(double start, double end)
    {
        var ellipse = Create(Axis(30.0, 0.0), 0.5, start, end).ShouldBeOfType<CadEllipse>();
        ellipse.IsFull.ShouldBeTrue();

        var e = Convert(ellipse).Entities.ShouldHaveSingleItem();
        Distance(e.Segments[0].StartPoint, e.Segments[^1].EndPoint).ShouldBeLessThan(OnCurve, "zatvorena");
    }

    [Fact]
    public void GotovoPunaElipsa_OstajeLuk()
    {
        var ellipse = Create(Axis(30.0, 0.0), 0.5, 0.0, Math.Tau - 1e-3).ShouldBeOfType<CadEllipse>();
        ellipse.IsFull.ShouldBeFalse();
        var e = Convert(ellipse).Entities.ShouldHaveSingleItem();
        Distance(e.Segments[0].StartPoint, e.Segments[^1].EndPoint).ShouldBeGreaterThan(1e-3);
    }

    [Fact]
    public void Omjer1_TockeNaKruznici()
    {
        var e = Convert(Create(Axis(10.0, 25.0), 1.0, 0.0, Math.Tau)).Entities.ShouldHaveSingleItem();
        Vertices(e).All(p => Math.Abs(Distance(p, new Point2(Center.X, Center.Y)) - 10.0) < OnCurve).ShouldBeTrue("sve točke na kružnici");
    }

    // ------------------------------------------------------------------ neispravni zapisi (D15-b, D15-c)

    /// <summary>Slučaj → (os, omjer, početak, kraj, središte, očekivani razlog). Javni potpis testa koristi samo naziv.</summary>
    private static (CadPoint3 Axis, double Ratio, double Start, double End, CadPoint3 Center, string Reason) Case(string name) => name switch
    {
        "NaN središte" => (new CadPoint3(10, 0, 0), 0.5, 0.0, Math.Tau, new CadPoint3(double.NaN, 0, 0), "vrijednost zapisa nije konačan broj"),
        "beskonačan omjer" => (new CadPoint3(10, 0, 0), double.PositiveInfinity, 0.0, Math.Tau, Center, "vrijednost zapisa nije konačan broj"),
        "NaN parametar" => (new CadPoint3(10, 0, 0), 0.5, double.NaN, Math.Tau, Center, "vrijednost zapisa nije konačan broj"),
        "os nula" => (new CadPoint3(0, 0, 0), 0.5, 0.0, Math.Tau, Center, "velika os duljine nula"),
        "os izvan ravnine" => (new CadPoint3(10, 0, 1), 0.5, 0.0, Math.Tau, Center, "velika os nije u ravnini elipse"),
        "omjer nula" => (new CadPoint3(10, 0, 0), 0.0, 0.0, Math.Tau, Center, "omjer osi 0 izvan intervala (0, 1]"),
        "omjer negativan" => (new CadPoint3(10, 0, 0), -0.5, 0.0, Math.Tau, Center, "omjer osi -0.5 izvan intervala (0, 1]"),
        "omjer veći od 1" => (new CadPoint3(10, 0, 0), 1.5, 0.0, Math.Tau, Center, "omjer osi 1.5 izvan intervala (0, 1]"),
        "mala os nula" => (new CadPoint3(1, 0, 0), 1e-7, 0.0, Math.Tau, Center, "mala os duljine nula"),
        "jednaki parametri" => (new CadPoint3(10, 0, 0), 0.5, 1.0, 1.0, Center, "početni i završni parametar su jednaki, a zapis nije kanonska puna elipsa"),
        "nula-nula" => (new CadPoint3(10, 0, 0), 0.5, 0.0, 0.0, Center, "početni i završni parametar su jednaki, a zapis nije kanonska puna elipsa"),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "nepoznat slučaj"),
    };

    [Theory]
    [InlineData("NaN središte")]
    [InlineData("beskonačan omjer")]
    [InlineData("NaN parametar")]
    [InlineData("os nula")]
    [InlineData("os izvan ravnine")]
    [InlineData("omjer nula")]
    [InlineData("omjer negativan")]
    [InlineData("omjer veći od 1")]
    [InlineData("mala os nula")]
    [InlineData("jednaki parametri")]
    [InlineData("nula-nula")]
    public void NeispravanZapis_DegenerateEntity_BezGeometrije_OstaloNetaknuto(string slucaj)
    {
        var c = Case(slucaj);
        var rejected = Create(c.Axis, c.Ratio, c.Start, c.End, c.Center).ShouldBeOfType<CadRejected>(slucaj);
        rejected.Message.ShouldBe("ELLIPSE: " + c.Reason + " — preskočena.");

        var line = new CadLine("L", "0", false, true, Up, "Line", new CadPoint3(0, 0, 0), new CadPoint3(10, 0, 0));
        var result = Convert(rejected, line);
        result.Entities.ShouldHaveSingleItem().Handle.ShouldBe("L");
        var warning = result.Warnings.ShouldHaveSingleItem();
        warning.Code.ShouldBe(ImportWarningCodes.DegenerateEntity);
        warning.Handle.ShouldBe("E");
        warning.Message.ShouldBe(rejected.Message);
    }

    /// <summary>Kosa normala: pretvorba (ne tvornica) odbija postojećim razlogom UNSUPPORTED_NORMAL.</summary>
    [Fact]
    public void KosaNormala_UnsupportedNormal_KaoOstaliEntiteti()
    {
        var ellipse = Create(new CadPoint3(10, 0, 3), 0.5, 0.0, Math.Tau, normal: new CadPoint3(0, 0.6, 0.8)).ShouldBeOfType<CadEllipse>();
        var result = Convert(ellipse);
        result.Entities.ShouldBeEmpty();
        result.Warnings.ShouldHaveSingleItem().Code.ShouldBe(ImportWarningCodes.UnsupportedNormal);
    }

    // ------------------------------------------------------------------ INSERT (D15-d)

    [Theory]
    [InlineData(2.0, 2.0, 90.0)]
    [InlineData(-1.0, 1.0, 0.0)]
    [InlineData(2.0, 1.0, 30.0)]
    [InlineData(1.5, -1.5, 210.0)]
    public void Insert_TockeNaTransformiranojElipsi_SmjerPratiZrcaljenje(double sx, double sy, double rotationDeg)
    {
        var axis = Axis(20.0, 37.0);
        var origin = new CadPoint3(2, 3, 0);
        var position = new CadPoint3(100, 50, 0);
        var block = new CadBlock("B", origin, [Create(axis, 0.4, 0.0, Math.Tau)]);
        var insert = new CadInsert("I", "0", false, true, Up, "Insert", new Lazy<CadBlock>(() => block), position, sx, sy, rotationDeg);

        var e = Convert(insert).Entities.ShouldHaveSingleItem();
        var r = rotationDeg * Math.PI / 180.0;

        // Neovisno o pretvorbi: lokalna točka = S⁻¹·R⁻¹·(w − pozicija) + ishodište bloka mora ležati na elipsi.
        var local = Vertices(e).Select(w =>
        {
            var dx = w.X - position.X;
            var dy = w.Y - position.Y;
            var ux = ((dx * Math.Cos(r)) + (dy * Math.Sin(r))) / sx;
            var uy = ((-dx * Math.Sin(r)) + (dy * Math.Cos(r))) / sy;
            return new Point2(ux + origin.X, uy + origin.Y);
        }).ToList();

        local.All(p => Math.Abs(Locate(axis, 0.4, p).Residual) < 1e-9).ShouldBeTrue("sve točke na transformiranoj elipsi");
        Distance(local[0], At(axis, 0.4, 0.0)).ShouldBeLessThan(1e-9, "početak na parametru 0");
        Math.Sign(SignedArea(Vertices(e))).ShouldBe(Math.Sign(sx * sy), "zrcaljenje obrće smjer");
        SignedArea(local).ShouldBeGreaterThan(0.0, "u lokalnom okviru parametar raste (CCW)");
    }
}
