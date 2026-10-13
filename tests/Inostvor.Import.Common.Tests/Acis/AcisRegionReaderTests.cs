using System.Globalization;
using System.Text;
using Inostvor.Import.Common.Acis;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests.Acis;

/// <summary>
/// RG korak B (docs/design/RG-REGION-PLAN.md §2, §3, §5, §7): čitač SAT 400 u <c>Import.Common/Acis</c>, bez adaptera i
/// bez pipelinea.
/// <list type="bullet">
/// <item>RG-5 — više petlji / ploha / lumpova / tijela: REGION odbijen CIJELI (RG-D7), nula petlji.</item>
/// <item>RG-6 — podržani slučajevi: coedge reversed, ravnina ±Z, smjer kružnog luka, spline (de Boor), stvarni uzorak.</item>
/// <item>RG-7 — po jedan slučaj za svaki razlog odbijanja; skraćivanje bez iznimke; neovisnost REGION-a.</item>
/// </list>
/// </summary>
public sealed class AcisRegionReaderTests
{
    private const double Eps = 1e-9;

    // ---- RG-6: podržani slučajevi ----

    [Fact]
    public void RG6_Kvadrat_PlusZ_CetiriDuzineUlancanoZatvoreno()
    {
        var loop = Accepted(new SatBuilder().AddLoop(Square()).Encode());

        loop.Curves.Count.ShouldBe(4);
        loop.Curves.ShouldAllBe(c => c is AcisLine);
        Path(loop).ShouldBe("0,0 10,0 10,10 0,10");
    }

    [Fact]
    public void RG6_CoedgeReversed_ObilazakIstiKaoForward()
    {
        var loop = Accepted(new SatBuilder().AddLoop(Square(), reversedCoedges: true).Encode());

        loop.Curves.ShouldAllBe(c => c is AcisLine);
        Path(loop).ShouldBe("0,0 10,0 10,10 0,10");
    }

    [Fact]
    public void RG6_RavninaMinusZ_GeometrijaNepromijenjena()
    {
        var loop = Accepted(new SatBuilder(planeNz: -1.0).AddLoop(Square()).Encode());

        Path(loop).ShouldBe("0,0 10,0 10,10 0,10");
    }

    [Theory]
    [InlineData(1.0, false, 1.0)]
    [InlineData(-1.0, false, -1.0)]
    [InlineData(1.0, true, -1.0)]
    [InlineData(-1.0, true, 1.0)]
    public void RG6_KruzniLuk_SmjerPoNormaliISenseu(double curveNz, bool reversedCoedges, double expectedSign)
    {
        // A(10,0) → B(−10,0) po kružnici r = 10 oko ishodišta, pa dužina natrag. Uz reversed coedge rub je zapisan
        // B → A, pa krivulja (ista normala) ide drugim polukrugom, a obilazak ga obrće.
        var loop = Accepted(new SatBuilder().AddLoop(HalfDisk(curveNz), reversedCoedges).Encode());

        var arc = loop.Curves[0].ShouldBeOfType<AcisArc>();
        loop.Curves[1].ShouldBeOfType<AcisLine>();
        arc.Radius.ShouldBe(10.0, Eps);
        arc.Sweep.ShouldBe(expectedSign * Math.PI, Eps);
        var mid = arc.StartAngle + (arc.Sweep / 2.0);
        (arc.Center.X + (arc.Radius * Math.Cos(mid))).ShouldBe(0.0, 1e-9);
        (arc.Center.Y + (arc.Radius * Math.Sin(mid))).ShouldBe(expectedSign * 10.0, 1e-9);
        AssertCurveEnds(loop);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RG6_Spline_BezierIzmeduVrhova(bool reversedCoedges)
    {
        var control = new List<(double X, double Y)> { (0, 0), (3, 5), (7, 5), (10, 0) };
        if (reversedCoedges)
        {
            control.Reverse();
        }

        var edges = new List<(double X, double Y, SatCurve Curve)>
        {
            (0, 0, SatCurve.Spline(3, "2 0 3 1 3", control)),
            (10, 0, SatCurve.Line),
        };
        var loop = Accepted(new SatBuilder().AddLoop(edges, reversedCoedges).Encode());

        var spline = loop.Curves[0].ShouldBeOfType<AcisSpline>();
        var samples = spline.SamplePolygon(3);
        samples[0].X.ShouldBe(0.0, Eps);
        samples[0].Y.ShouldBe(0.0, Eps);
        samples[1].X.ShouldBe(5.0, Eps, "Bezier sredina: (P0 + 3P1 + 3P2 + P3) / 8");
        samples[1].Y.ShouldBe(3.75, Eps);
        samples[2].X.ShouldBe(10.0, Eps);
        samples[2].Y.ShouldBe(0.0, Eps);
        AssertCurveEnds(loop);
    }

    /// <summary>De Boor (produkcija) protiv neovisne Cox–de Boor rekurzije (test) na splineu s dva raspona.</summary>
    [Fact]
    public void RG6_Spline_DeBoorJednakCoxDeBoor()
    {
        double[] knots = [0, 0, 0, 0, 0.5, 1, 1, 1, 1];
        CadPoint3[] points = [new(0, 0, 0), new(2, 4, 0), new(5, 6, 0), new(8, 4, 0), new(10, 0, 0)];
        var spline = new AcisBSpline(3, knots, points);

        for (var k = 0; k <= 20; k++)
        {
            var u = k / 20.0;
            var expected = CoxDeBoor(knots, points, 3, u);
            var actual = spline.Evaluate(u);
            actual.X.ShouldBe(expected.X, 1e-12, "u = " + u.ToString(CultureInfo.InvariantCulture));
            actual.Y.ShouldBe(expected.Y, 1e-12, "u = " + u.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Stvarni uzorak: svih 14 REGION-a prihvaćeno; vrste rubova kao u inventuri (RG-2 testne reference).</summary>
    [Fact]
    public void RG6_StvarniUzorak_LubanjaSub_SvihCetrnaestPrihvaceno()
    {
        var regions = LubanjaRegions();
        regions.Count.ShouldBe(14);

        int lines = 0, arcs = 0, splines = 0;
        foreach (var region in regions)
        {
            var result = AcisRegionReader.Read(region);
            result.IsAccepted.ShouldBeTrue(result.RejectDetail);
            var loop = result.Loops.ShouldHaveSingleItem();
            AssertCurveEnds(loop);
            lines += loop.Curves.Count(c => c is AcisLine);
            arcs += loop.Curves.Count(c => c is AcisArc);
            splines += loop.Curves.Count(c => c is AcisSpline);
        }

        lines.ShouldBe(1517);
        arcs.ShouldBe(25);
        splines.ShouldBe(24);
    }

    /// <summary>
    /// Smjer kružnih lukova na stvarnom uzorku: svaki od 25 lukova ima u proročanstvu (REGION-i razloženi u AutoCAD-u)
    /// ARC s istim središtem, polumjerom i krajevima, a sredina našeg luka leži na CCW rasponu tog ARC-a — dakle
    /// pokriva ISTI dio kružnice (ne komplement).
    /// </summary>
    [Fact]
    public void RG6_StvarniUzorak_SmjerLukovaKaoProrocanstvo()
    {
        var oracle = OracleArcs();
        var matched = 0;
        foreach (var region in LubanjaRegions())
        {
            foreach (var arc in AcisRegionReader.Read(region).Loops.Single().Curves.OfType<AcisArc>())
            {
                var mid = OnCircle(arc, arc.StartAngle + (arc.Sweep / 2.0));
                var hit = oracle.Any(o =>
                {
                    if (Math.Abs(o.Cx - arc.Center.X) > 1e-6 || Math.Abs(o.Cy - arc.Center.Y) > 1e-6 || Math.Abs(o.R - arc.Radius) > 1e-6)
                    {
                        return false;
                    }

                    var s = new CadPoint3(o.Cx + (o.R * Math.Cos(o.A0)), o.Cy + (o.R * Math.Sin(o.A0)), 0);
                    var e = new CadPoint3(o.Cx + (o.R * Math.Cos(o.A1)), o.Cy + (o.R * Math.Sin(o.A1)), 0);
                    var sameEnds = (Distance(s, arc.Start) <= 1e-6 && Distance(e, arc.End) <= 1e-6)
                        || (Distance(s, arc.End) <= 1e-6 && Distance(e, arc.Start) <= 1e-6);
                    var span = PositiveAngle(o.A1 - o.A0);
                    var at = PositiveAngle(Math.Atan2(mid.Y - o.Cy, mid.X - o.Cx) - o.A0);
                    return sameEnds && at < span;
                });
                if (hit)
                {
                    matched++;
                }
            }
        }

        matched.ShouldBe(25, "svi lukovi pokrivaju isti dio kružnice kao ARC u proročanstvu");
    }

    // ---- RG-5: više petlji / ploha (RG-D7) ----

    [Fact]
    public void RG5_KvadratSRupom_OdbijenCijeli()
    {
        var b = new SatBuilder().AddLoop(Square(20)).AddLoop(Square(5, 5, 5), reversedCoedges: true);

        AssertRejected(AcisRegionReader.Read(b.Encode()), AcisRejectReason.MultipleLoops);
    }

    [Theory]
    [InlineData("ploha")]
    [InlineData("lump")]
    [InlineData("shell")]
    [InlineData("tijela")]
    public void RG5_ViseiPloha_OdbijenCijeli(string what)
    {
        var b = new SatBuilder().AddLoop(Square());
        var bodies = 1;
        switch (what)
        {
            case "ploha":
                b.Records[SatBuilder.Face] = "face $-1 $3 $4 $2 $-1 $5 forward double out";
                break;
            case "lump":
                b.Records[SatBuilder.Lump] = "lump $-1 $1 $2 $0";
                break;
            case "shell":
                b.Records[SatBuilder.Shell] = "shell $-1 $2 $-1 $3 $-1 $1";
                break;
            default:
                bodies = 2;
                break;
        }

        AssertRejected(AcisRegionReader.Read(b.Encode(bodies: bodies)), AcisRejectReason.MultipleFaces);
    }

    // ---- RG-7: odbijanje ----

    [Theory]
    [InlineData("verzija-700", AcisRejectReason.SatVersion)]
    [InlineData("sab", AcisRejectReason.SabBinary)]
    [InlineData("ploha-konus", AcisRejectReason.SurfaceUnsupported)]
    [InlineData("ravnina-nagnuta", AcisRejectReason.PlaneNotXy)]
    [InlineData("vrh-z", AcisRejectReason.PlaneNotXy)]
    [InlineData("krivulja-nepoznata", AcisRejectReason.CurveUnsupported)]
    [InlineData("intcurve-surfintcur", AcisRejectReason.CurveUnsupported)]
    [InlineData("intcurve-nurbs", AcisRejectReason.CurveUnsupported)]
    [InlineData("intcurve-reversed", AcisRejectReason.CurveUnsupported)]
    [InlineData("rub-reversed", AcisRejectReason.CurveUnsupported)]
    [InlineData("elipsa-omjer", AcisRejectReason.EllipseNotCircle)]
    [InlineData("krug-na-rubu", AcisRejectReason.CircleOnEdge)]
    [InlineData("vrh-izvan-pravca", AcisRejectReason.VertexNotOnCurve)]
    [InlineData("petlja-otvorena", AcisRejectReason.LoopNotClosed)]
    [InlineData("skraceno", AcisRejectReason.SatInvalid)]
    [InlineData("nezakljucen", AcisRejectReason.SatInvalid)]
    [InlineData("referenca", AcisRejectReason.SatInvalid)]
    [InlineData("pogresan-tip", AcisRejectReason.SatInvalid)]
    [InlineData("smece", AcisRejectReason.SatInvalid)]
    [InlineData("prazno", AcisRejectReason.SatInvalid)]
    [InlineData("znak-izvan", AcisRejectReason.SatInvalid)]
    public void RG7_Odbijanje_RazlogINulaPetlji(string name, string reason)
        => AssertRejected(AcisRegionReader.Read(Case(name)), reason);

    /// <summary>
    /// Svaki prefiks i svaki izbačeni redak valjanog SAT-a: nikad iznimka, nikad djelomična petlja. Prefiks je uvijek
    /// odbijen. Bez retka: ili odbijeno bez petlji, ili (redak nosi samo podatke koje čitač ne koristi, npr. rep
    /// <c>intcurve</c> zapisa) prihvaćeno s geometrijom IDENTIČNOM punom ulazu — nikad drukčija geometrija.
    /// </summary>
    [Fact]
    public void RG7_SkracivanjeIIzbacivanje_NikadIznimkaNikadDjelomicno()
    {
        var inputs = new List<List<string>> { new SatBuilder().AddLoop(HalfDisk(1.0)).Encode(), LubanjaRegions()[0] };
        foreach (var full in inputs)
        {
            var reference = Signature(Accepted(full));
            for (var k = 0; k < full.Count; k++)
            {
                var label = k.ToString(CultureInfo.InvariantCulture);
                var prefix = AcisRegionReader.Read(full.Take(k).ToList());
                prefix.IsAccepted.ShouldBeFalse("prefiks " + label);
                prefix.Loops.ShouldBeEmpty();

                var dropped = AcisRegionReader.Read(full.Where((_, i) => i != k).ToList());
                if (dropped.IsAccepted)
                {
                    Signature(dropped.Loops.ShouldHaveSingleItem()).ShouldBe(reference, "bez retka " + label + " prihvaćeno, ali geometrija se razlikuje");
                }
                else
                {
                    dropped.Loops.ShouldBeEmpty("bez retka " + label);
                }
            }
        }
    }

    private static string Signature(AcisLoop loop)
        => string.Join(" | ", loop.Curves.Select(c => c switch
        {
            AcisArc a => string.Create(CultureInfo.InvariantCulture, $"A {a.Start.X:R},{a.Start.Y:R} {a.End.X:R},{a.End.Y:R} {a.Sweep:R}"),
            AcisSpline s => "S " + string.Join(";", s.SamplePolygon(5).Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.X:R},{p.Y:R}"))),
            _ => string.Create(CultureInfo.InvariantCulture, $"L {c.Start.X:R},{c.Start.Y:R} {c.End.X:R},{c.End.Y:R}"),
        }));

    /// <summary>Neispravan REGION ne utječe na ostale: isti rezultat kao kad se čitaju sami.</summary>
    [Fact]
    public void RG7_Neovisnost_NeispravanNeZaustavljaOstale()
    {
        var square = new SatBuilder().AddLoop(Square()).Encode();
        var disk = new SatBuilder().AddLoop(HalfDisk(-1.0)).Encode();
        var inputs = new List<List<string>> { square, Case("referenca"), disk, Case("smece") };

        var results = inputs.Select(AcisRegionReader.Read).ToList();

        string.Join(",", results.Select(r => r.IsAccepted ? "da" : "ne")).ShouldBe("da,ne,da,ne");
        Path(results[0].Loops[0]).ShouldBe(Path(Accepted(square)));
        Path(results[2].Loops[0]).ShouldBe(Path(Accepted(disk)));
    }

    // ---- slučajevi ----

    private static List<string> Case(string name)
    {
        var b = new SatBuilder().AddLoop(Square());
        var c0 = b.Coedge(0, 0);
        switch (name)
        {
            case "verzija-700":
                return b.Encode(version: "700");
            case "sab":
                return ["ACIS BinaryFile", "a", "b", "c"];
            case "ploha-konus":
                b.Records[SatBuilder.Plane] = "cone-surface $-1 0 0 0 0 0 1 1 0 0 1 I I 0 1 forward I I I I";
                return b.Encode();
            case "ravnina-nagnuta":
                b.Records[SatBuilder.Plane] = "plane-surface $-1 0 0 0 0 1 0 1 0 0 forward_v I I I I";
                return b.Encode();
            case "vrh-z":
                b.Records[c0 + 3] = "point $-1 0 0 5";
                return b.Encode();
            case "krivulja-nepoznata":
                b.Records[c0 + 4] = "helix-curve $-1 0 0 0 I I";
                return b.Encode();
            case "intcurve-surfintcur":
                return SplineLoop("surfintcur nubs", "forward");
            case "intcurve-nurbs":
                return SplineLoop("exactcur nurbs", "forward");
            case "intcurve-reversed":
                return SplineLoop("exactcur nubs", "reversed");
            case "rub-reversed":
                b.Records[c0 + 1] = b.Records[c0 + 1].Replace(" forward", " reversed", StringComparison.Ordinal);
                return b.Encode();
            case "elipsa-omjer":
                return new SatBuilder().AddLoop(HalfDisk(1.0, ratio: 0.5)).Encode();
            case "krug-na-rubu":
                return new SatBuilder().AddLoop([(10, 0, SatCurve.Arc(0, 0, 1.0))]).Encode();
            case "vrh-izvan-pravca":
                b.Records[c0 + 4] = "straight-curve $-1 0 0.01 0 10 0 0 I I";
                return b.Encode();
            case "petlja-otvorena":
                var c1 = b.Coedge(0, 1);
                b.Records[c1 + 1] = "edge $-1 $" + SatBuilder.I(b.Coedge(0, 3) + 2) + " $" + SatBuilder.I(b.Coedge(0, 2) + 2)
                    + " $" + SatBuilder.I(c1) + " $" + SatBuilder.I(c1 + 4) + " forward";
                return b.Encode();
            case "skraceno":
                var lines = b.Encode();
                lines.RemoveAt(lines.Count - 1);
                return lines;
            case "nezakljucen":
                var plain = b.PlainLines();
                plain[^1] = plain[^1][..^2];
                return SatBuilder.EncodeLines(plain);
            case "referenca":
                b.Records[c0] = b.Records[c0].Replace(" $" + SatBuilder.I(c0 + 1) + " forward", " $999 forward", StringComparison.Ordinal);
                return b.Encode();
            case "pogresan-tip":
                b.Records[SatBuilder.Loop] = "loop $-1 $-1 $" + SatBuilder.I(c0 + 2) + " $3";
                return b.Encode();
            case "smece":
                return ["@@@", "a", "b", "c"];
            case "prazno":
                return [];
            case "znak-izvan":
                var encoded = b.Encode();
                encoded[5] += " ";
                return encoded;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "nepoznat slučaj");
        }
    }

    private static List<string> SplineLoop(string kind, string sense)
        => new SatBuilder().AddLoop(
        [
            (0, 0, SatCurve.Spline(3, "2 0 3 1 3", [(0, 0), (3, 5), (7, 5), (10, 0)], kind, sense)),
            (10, 0, SatCurve.Line),
        ]).Encode();

    private static List<(double X, double Y, SatCurve Curve)> Square(double size = 10, double ox = 0, double oy = 0)
        =>
        [
            (ox, oy, SatCurve.Line),
            (ox + size, oy, SatCurve.Line),
            (ox + size, oy + size, SatCurve.Line),
            (ox, oy + size, SatCurve.Line),
        ];

    private static List<(double X, double Y, SatCurve Curve)> HalfDisk(double nz, double ratio = 1.0)
        => [(10, 0, SatCurve.Arc(0, 0, nz, ratio)), (-10, 0, SatCurve.Line)];

    // ---- provjere ----

    private static AcisLoop Accepted(List<string> encoded)
    {
        var result = AcisRegionReader.Read(encoded);
        result.IsAccepted.ShouldBeTrue(result.RejectDetail);
        result.RejectReason.ShouldBeNull();
        var loop = result.Loops.ShouldHaveSingleItem();
        AssertCurveEnds(loop);
        return loop;
    }

    private static void AssertRejected(AcisRegionResult result, string reason)
    {
        result.IsAccepted.ShouldBeFalse();
        result.RejectReason.ShouldBe(reason, result.RejectDetail);
        result.Loops.ShouldBeEmpty("sve ili ništa: odbijeni REGION nema nijednu petlju");
        result.RejectDetail.ShouldNotBeNullOrWhiteSpace();
    }

    /// <summary>Ulančano i zatvoreno; krajevi lukova i splineova leže na krivulji.</summary>
    private static void AssertCurveEnds(AcisLoop loop)
    {
        var n = loop.Curves.Count;
        for (var i = 0; i < n; i++)
        {
            var c = loop.Curves[i];
            Distance(c.End, loop.Curves[(i + 1) % n].Start).ShouldBeLessThanOrEqualTo(1e-6, "ulančanost");
            Distance(c.Start, c.End).ShouldBeGreaterThan(0.0);
            switch (c)
            {
                case AcisArc arc:
                    Distance(OnCircle(arc, arc.StartAngle), arc.Start).ShouldBeLessThanOrEqualTo(1e-6);
                    Distance(OnCircle(arc, arc.StartAngle + arc.Sweep), arc.End).ShouldBeLessThanOrEqualTo(1e-6);
                    break;
                case AcisSpline spline:
                    var s = spline.SamplePolygon(2);
                    Distance(new CadPoint3(s[0].X, s[0].Y, 0), spline.Start).ShouldBeLessThanOrEqualTo(1e-6);
                    Distance(new CadPoint3(s[1].X, s[1].Y, 0), spline.End).ShouldBeLessThanOrEqualTo(1e-6);
                    break;
            }
        }
    }

    private static CadPoint3 OnCircle(AcisArc arc, double angle)
        => new(arc.Center.X + (arc.Radius * Math.Cos(angle)), arc.Center.Y + (arc.Radius * Math.Sin(angle)), 0);

    private static double Distance(CadPoint3 a, CadPoint3 b)
        => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)) + ((a.Z - b.Z) * (a.Z - b.Z)));

    private static string Path(AcisLoop loop)
        => string.Join(' ', loop.Curves.Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.Start.X},{c.Start.Y}")));

    /// <summary>Neovisna Cox–de Boor rekurzija (definicija baznih funkcija), za usporedbu s produkcijskim de Boorom.</summary>
    private static CadPoint3 CoxDeBoor(double[] knots, CadPoint3[] points, int degree, double u)
    {
        double x = 0, y = 0;
        for (var i = 0; i < points.Length; i++)
        {
            var w = Basis(knots, i, degree, u);
            x += w * points[i].X;
            y += w * points[i].Y;
        }

        return new CadPoint3(x, y, 0);
    }

    private static double Basis(double[] knots, int i, int p, double u)
    {
        if (p == 0)
        {
            var last = knots[^1];
            if (u >= last)
            {
                // Desni kraj domene pripada zadnjem nepraznom rasponu.
                return knots[i] < last && knots[i + 1] >= last ? 1.0 : 0.0;
            }

            return knots[i] <= u && u < knots[i + 1] ? 1.0 : 0.0;
        }

        var left = knots[i + p] - knots[i];
        var right = knots[i + p + 1] - knots[i + 1];
        var a = left > 0 ? (u - knots[i]) / left * Basis(knots, i, p - 1, u) : 0.0;
        var b = right > 0 ? (knots[i + p + 1] - u) / right * Basis(knots, i + 1, p - 1, u) : 0.0;
        return a + b;
    }

    // ---- stvarni uzorak (testno čitanje DXF-a; u produkciji to radi adapter u koraku C) ----

    internal static List<List<string>> LubanjaRegions()
    {
        var path = System.IO.Path.Combine(RepoRoot(), "tests", "TestData", "ByVendor", "LUBANJA_sub_200x190.dxf");
        var lines = File.ReadAllLines(path, Encoding.Latin1);
        var result = new List<List<string>>();
        string? section = null;
        List<string>? current = null;
        for (var i = 0; i + 1 < lines.Length; i += 2)
        {
            var code = lines[i].Trim();
            var value = lines[i + 1];
            if (code == "0")
            {
                current = null;
                if (value.Trim() == "SECTION" && i + 3 < lines.Length)
                {
                    section = lines[i + 3].Trim();
                }
                else if (section == "ENTITIES" && value.Trim() == "REGION")
                {
                    current = [];
                    result.Add(current);
                }
            }
            else if (current is not null && code == "1")
            {
                current.Add(Uncaret(value));
            }
            else if (current is not null && code == "3")
            {
                current[^1] += Uncaret(value);
            }
        }

        return result;
    }

    private static double PositiveAngle(double angle)
    {
        var a = angle % (2.0 * Math.PI);
        return a <= 0.0 ? a + (2.0 * Math.PI) : a;
    }

    /// <summary>ARC entiteti iz ENTITIES proročanstva (kutovi u radijanima, CCW, normala +Z u toj datoteci).</summary>
    private static List<(double Cx, double Cy, double R, double A0, double A1)> OracleArcs()
    {
        var path = System.IO.Path.Combine(RepoRoot(), "tests", "TestData", "ByVendor", "dwg dopuna", "LUBANJA_sub_200x190_no_regions.dxf");
        var lines = File.ReadAllLines(path, Encoding.Latin1);
        var result = new List<(double, double, double, double, double)>();
        string? section = null;
        Dictionary<string, string>? current = null;

        void Flush()
        {
            if (current is not null)
            {
                Dictionary<string, string> c = current;
                double D(string code) => double.Parse(c[code], NumberStyles.Float, CultureInfo.InvariantCulture);
                result.Add((D("10"), D("20"), D("40"), D("50") * Math.PI / 180.0, D("51") * Math.PI / 180.0));
            }
        }

        for (var i = 0; i + 1 < lines.Length; i += 2)
        {
            var code = lines[i].Trim();
            var value = lines[i + 1].Trim();
            if (code == "0")
            {
                Flush();
                current = null;
                if (value == "SECTION" && i + 3 < lines.Length)
                {
                    section = lines[i + 3].Trim();
                }
                else if (section == "ENTITIES" && value == "ARC")
                {
                    current = new Dictionary<string, string>(StringComparer.Ordinal);
                }
            }
            else if (current is not null)
            {
                current.TryAdd(code, value);
            }
        }

        return result;
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(System.IO.Path.Combine(dir.FullName, "Inostvor.sln")))
        {
            dir = dir.Parent;
        }

        dir.ShouldNotBeNull("korijen repozitorija");
        return dir.FullName;
    }

    private static string Uncaret(string value)
    {
        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '^' && i + 1 < value.Length)
            {
                var next = value[++i];
                sb.Append(next == ' ' ? '^' : (char)(next - 64));
            }
            else
            {
                sb.Append(value[i]);
            }
        }

        return sb.ToString();
    }
}
