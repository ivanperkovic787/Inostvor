using System.Globalization;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Transforms;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// R3-B (docs/design/R3-DWG-PLAN.md §10.2): izričita zatvorenost splinea u neutralnom modelu, nad SINTETSKIM
/// primitivom (kubni, uniformni stegnuti vektor čvorova, P0 = P6). Provjerava:
/// <list type="bullet">
/// <item>Closed i Open daju točno isti izlaz kao R2 funkcije s bool zastavicom (DXF semantika nepromijenjena);</item>
/// <item>porijeklo vrijednosti ne mijenja geometriju;</item>
/// <item>Unknown se PRIVREMENO odbija (R3-D7 otvoren) — ne pretpostavlja se ni otvorenim ni zatvorenim.</item>
/// </list>
/// </summary>
public sealed class R3ClosureTests
{
    private static readonly CadPoint3 Up = new(0, 0, 1);

    private static readonly double[] Knots = [0, 0, 0, 0, 1, 2, 3, 4, 4, 4, 4];

    private static readonly CadPoint3[] ControlPoints =
    [
        new(0, 0, 0), new(10, 0, 0), new(20, 10, 0), new(10, 20, 0), new(0, 20, 0), new(-10, 10, 0), new(0, 0, 0),
    ];

    private static CadSpline Spline(CadClosure closure, CadClosureSource source, int degree = 3)
        => new("S1", "0", false, true, Up, "Spline", degree, Knots, ControlPoints, Array.Empty<double>(), closure, source);

    private static ImportResult Convert(CadSpline spline)
        => CadConversion.Convert(new CadDocument(CadUnits.Millimeters, "Millimeters", [spline]), ImportSettings.Default);

    private static string Signature(ImportResult result)
        => string.Join(";", result.Entities.ShouldHaveSingleItem().Segments.Select(s => string.Create(
            CultureInfo.InvariantCulture, $"{s.StartPoint.X:R},{s.StartPoint.Y:R}>{s.EndPoint.X:R},{s.EndPoint.Y:R}")));

    private static string Expected(bool isClosed)
    {
        CadConversion.TryCreateCurve(Spline(CadClosure.Open, CadClosureSource.ParserRule), out var curve).ShouldBeTrue();
        var segments = CadConversion.BuildSampledSegments(CadConversion.SampleSpline(curve!, isClosed), isClosed, Matrix3x2d.Identity);
        return string.Join(";", segments.Select(s => string.Create(
            CultureInfo.InvariantCulture, $"{s.StartPoint.X:R},{s.StartPoint.Y:R}>{s.EndPoint.X:R},{s.EndPoint.Y:R}")));
    }

    [Fact]
    public void Closed_IstiIzlazKaoR2SaZatvorenimUzorkovanjem()
        => Signature(Convert(Spline(CadClosure.Closed, CadClosureSource.ParserRule))).ShouldBe(Expected(isClosed: true));

    [Fact]
    public void Open_IstiIzlazKaoR2SOtvorenimUzorkovanjem()
        => Signature(Convert(Spline(CadClosure.Open, CadClosureSource.ParserRule))).ShouldBe(Expected(isClosed: false));

    /// <summary>
    /// B1 (§16.20, namjerna promjena B): ova krivulja je geometrijski zatvorena (P0 = P6). Pravilo po rasponima daje iste
    /// parametre za Closed i Open; Open završava točkom C(b) = C(a), Closed segmentom zatvaranja do iste točke — izlaz je
    /// isti. (R2 je ovdje imao različit korak (b − a)/n prema (b − a)/(n − 1).)
    /// </summary>
    [Fact]
    public void ClosedIOpen_GeometrijskiZatvorena_IstiIzlaz()
        => Expected(isClosed: true).ShouldBe(Expected(isClosed: false));

    /// <summary>
    /// Općenita razlika zastavice ostaje: za geometrijski OTVORENU krivulju Closed dodaje segment zatvaranja (posljednja →
    /// prva točka), Open ne; ostali segmenti su isti (isti parametri, uz krajnju točku kod Open).
    /// </summary>
    [Fact]
    public void ClosedIOpen_GeometrijskiOtvorena_ZatvaranjeSamoKodClosed()
    {
        CadPoint3[] points = [.. ControlPoints[..^1], new(-5, 5, 0)];
        CadSpline Make(CadClosure c) => new("S2", "0", false, true, Up, "Spline", 3, Knots, points, Array.Empty<double>(), c, CadClosureSource.ParserRule);
        var closed = Convert(Make(CadClosure.Closed)).Entities.ShouldHaveSingleItem().Segments;
        var open = Convert(Make(CadClosure.Open)).Entities.ShouldHaveSingleItem().Segments;

        closed.Count.ShouldBe(open.Count);
        open[^1].EndPoint.DistanceTo(open[0].StartPoint).ShouldBeGreaterThan(1.0);
        closed[^1].EndPoint.ShouldBe(closed[0].StartPoint);
        for (var i = 0; i < open.Count - 1; i++)
        {
            closed[i].StartPoint.ShouldBe(open[i].StartPoint);
            closed[i].EndPoint.ShouldBe(open[i].EndPoint);
        }

        // Open: zadnji segment završava u C(b) = (−5, 5); Closed: zadnji segment je zatvaranje do C(a) = (0, 0).
        open[^1].EndPoint.DistanceTo(new Point2(-5, 5)).ShouldBeLessThanOrEqualTo(1e-12);
        closed[^1].StartPoint.ShouldBe(open[^1].StartPoint);
    }

    // Parametar je bool, ne CadClosure: javna test metoda ne smije imati internal tip u potpisu (CS0051).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Porijeklo_NeMijenjaGeometriju(bool closed)
    {
        var closure = closed ? CadClosure.Closed : CadClosure.Open;
        Signature(Convert(Spline(closure, CadClosureSource.SourceFlag)))
            .ShouldBe(Signature(Convert(Spline(closure, CadClosureSource.ParserRule))));
    }

    [Fact]
    public void Unknown_PrivremenoOdbijen_BezGeometrije()
    {
        var r = Convert(Spline(CadClosure.Unknown, CadClosureSource.None));

        r.Entities.ShouldBeEmpty();
        var w = r.Warnings.ShouldHaveSingleItem();
        w.Code.ShouldBe(ImportWarningCodes.UnsupportedEntity);
        w.Message.ShouldBe("SPLINE nepoznate zatvorenosti preskočen.");
        w.Handle.ShouldBe("S1");
    }

    [Fact]
    public void Unknown_ProvjeraPrijeValjanostiPodataka()
    {
        // Neispravan stupanj (vektor čvorova ne odgovara) — i dalje razlog odbijanja je nepoznata zatvorenost, ne degeneracija.
        var r = Convert(Spline(CadClosure.Unknown, CadClosureSource.None, degree: 9));

        r.Entities.ShouldBeEmpty();
        r.Warnings.ShouldHaveSingleItem().Code.ShouldBe(ImportWarningCodes.UnsupportedEntity);
    }
}
