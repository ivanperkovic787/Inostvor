using System.Globalization;
using Inostvor.Import.Common.Acis;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// R2 korak B (docs/design/R2-TESELACIJA-PLAN.md): zajednički evaluator <see cref="NurbsCurve"/>. Referenca je NEOVISNA
/// definicija (Cox–de Boor bazne funkcije, racionalni oblik) u testu — ne dijeli algoritam ni kod s de Boorom.
/// Tvrdnje su ograničene na ono što testovi dokazuju (R2 uvjet 5).
/// </summary>
public sealed class NurbsCurveTests
{
    private const double Eps = 1e-12;
    private static readonly double Half = Math.Sqrt(0.5);

    // ---- neracionalno: de Boor = Cox–de Boor ----

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Neracionalni_JednakCoxDeBooru_NejednolikiCvorovi(int degree)
    {
        CadPoint3[] points = [new(0, 0, 0), new(2, 4, 0), new(5, 6, 0), new(8, 4, 0), new(10, 0, 0), new(13, -2, 0)];
        double[] interior = [0.1, 0.3, 0.45, 0.5];
        var knots = Clamped(degree, points.Length, interior);
        var curve = NurbsCurve.Create(degree, knots, points);

        curve.IsRational.ShouldBeFalse();
        AssertMatchesReference(curve, degree, knots, points, null);
    }

    /// <summary>Sve težine 1 = neracionalno: rezultat BIT-identičan krivulji bez težina.</summary>
    [Fact]
    public void TezineJedan_BitIdenticnoBezTezina()
    {
        CadPoint3[] points = [new(0, 0, 0), new(3, 5, 0), new(7, 5, 0), new(10, 0, 0)];
        double[] knots = [0, 0, 0, 0, 1, 1, 1, 1];
        double[] unitWeights = [1, 1, 1, 1];
        var plain = NurbsCurve.Create(3, knots, points);
        var ones = NurbsCurve.Create(3, knots, points, unitWeights);

        ones.IsRational.ShouldBeFalse();
        for (var k = 0; k <= 50; k++)
        {
            ones.Evaluate(k / 50.0).ShouldBe(plain.Evaluate(k / 50.0));
        }
    }

    /// <summary>RG (R2-D2): AcisBSpline je omotač zajedničkog evaluatora — bit-identičan izlaz.</summary>
    [Fact]
    public void AcisBSpline_KoristiZajednickiEvaluator_BitIdenticno()
    {
        CadPoint3[] points = [new(0, 0, 0), new(2, 4, 0), new(5, 6, 0), new(8, 4, 0), new(10, 0, 0)];
        double[] knots = [0, 0, 0, 0, 0.5, 1, 1, 1, 1];
        var acis = new AcisBSpline(3, knots, points);
        var shared = NurbsCurve.Create(3, knots, points);

        acis.Start.ShouldBe(shared.Start);
        acis.End.ShouldBe(shared.End);
        for (var k = 0; k <= 64; k++)
        {
            acis.Evaluate(k / 64.0).ShouldBe(shared.Evaluate(k / 64.0));
        }
    }

    // ---- racionalno ----

    [Fact]
    public void Racionalna_CetvrtinaKruznice_TockeNaKruznici()
    {
        CadPoint3[] points = [new(1, 0, 0), new(1, 1, 0), new(0, 1, 0)];
        double[] weights = [1, Half, 1];
        double[] knots = [0, 0, 0, 1, 1, 1];
        var curve = NurbsCurve.Create(2, knots, points, weights);

        curve.IsRational.ShouldBeTrue();
        for (var k = 0; k <= 100; k++)
        {
            var p = curve.Evaluate(k / 100.0);
            Math.Sqrt((p.X * p.X) + (p.Y * p.Y)).ShouldBe(1.0, Eps);
        }

        AssertMatchesReference(curve, 2, knots, points, weights);
    }

    [Fact]
    public void Racionalna_PunaKruznica_DevetTocaka_ZatvorenaINaKruznici()
    {
        CadPoint3[] points =
        [
            new(1, 0, 0), new(1, 1, 0), new(0, 1, 0), new(-1, 1, 0), new(-1, 0, 0),
            new(-1, -1, 0), new(0, -1, 0), new(1, -1, 0), new(1, 0, 0),
        ];
        double[] weights = [1, Half, 1, Half, 1, Half, 1, Half, 1];
        double[] knots = [0, 0, 0, 0.25, 0.25, 0.5, 0.5, 0.75, 0.75, 1, 1, 1];
        var curve = NurbsCurve.Create(2, knots, points, weights);

        for (var k = 0; k <= 200; k++)
        {
            var p = curve.Evaluate(k / 200.0);
            Math.Sqrt((p.X * p.X) + (p.Y * p.Y)).ShouldBe(1.0, Eps);
        }

        Distance(curve.Evaluate(curve.Start), curve.Evaluate(curve.End)).ShouldBeLessThan(Eps);
        AssertMatchesReference(curve, 2, knots, points, weights);
    }

    // ---- uzorkovanje: otvoreno i zatvoreno (R2-D6) ----

    [Fact]
    public void Uzorak_Otvoreni_UkljucujeObaKraja()
    {
        CadPoint3[] points = [new(0, 0, 0), new(3, 5, 0), new(7, 5, 0), new(10, 0, 0)];
        double[] knots = [0, 0, 0, 0, 1, 1, 1, 1];
        var curve = NurbsCurve.Create(3, knots, points);

        var samples = curve.Sample(5, closed: false);

        samples.Count.ShouldBe(5);
        samples[0].X.ShouldBe(0.0, Eps);
        samples[^1].X.ShouldBe(10.0, Eps);
        samples[2].X.ShouldBe(5.0, Eps, "u = 0.5");
        samples[2].Y.ShouldBe(3.75, Eps);
    }

    /// <summary>
    /// R2-D6: geometrijski zatvoren spline (po uzoru na <c>Decorative/spline_closed.dxf</c>: isti čvorovi, prva = zadnja
    /// kontrolna točka; srednja točka je sintetska)
    /// uzorkuje se korakom (b − a)/n bez ponovljene krajnje točke — isto pravilo koje je korak A izmjerio kod netDxf-a.
    /// </summary>
    [Fact]
    public void Uzorak_Zatvoreni_KorakBezKrajnjeTocke()
    {
        CadPoint3[] points =
        [
            new(2.9605947323337506e-16, 0, 0), new(8.571428571428571, 10, 0), new(25.714285714285715, 30, 0),
            new(40, 0, 0),
            new(25.714285714285715, -30.000000000000004, 0), new(8.571428571428573, -10.000000000000002, 0), new(0, 0, 0),
        ];
        double[] knots = [0, 0, 0, 0, 0.25, 0.5, 0.75, 1, 1, 1, 1];
        var curve = NurbsCurve.Create(3, knots, points);

        var samples = curve.Sample(8, closed: true);

        samples.Count.ShouldBe(8);
        for (var j = 0; j < 8; j++)
        {
            var expected = Reference(3, knots, points, null, j / 8.0);
            samples[j].X.ShouldBe(expected.X, Eps, "j = " + j.ToString(CultureInfo.InvariantCulture));
            samples[j].Y.ShouldBe(expected.Y, Eps);
        }

        Distance(new CadPoint3(samples[^1].X, samples[^1].Y, 0), curve.Evaluate(curve.End)).ShouldBeGreaterThan(1.0, "krajnja točka se ne ponavlja");
    }

    /// <summary>
    /// Periodični (omotani) kubni spline: jednoliki čvorovi, prve p kontrolne točke ponovljene na kraju. Dokazuje se SAMO
    /// evaluacija nad zadanim čvorovima (jednako referenci) i zatvorenost krivulje — ne DXF semantika periodičnosti.
    /// </summary>
    [Fact]
    public void Periodicni_OmotaneKontrolneTocke_JednakReferenciIZatvoren()
    {
        CadPoint3[] basePoints = [new(0, 0, 0), new(10, 0, 0), new(10, 10, 0), new(0, 10, 0)];
        CadPoint3[] points = [.. basePoints, basePoints[0], basePoints[1], basePoints[2]];
        var knots = Enumerable.Range(0, points.Length + 4).Select(i => (double)i).ToArray();
        var curve = NurbsCurve.Create(3, knots, points);

        Distance(curve.Evaluate(curve.Start), curve.Evaluate(curve.End)).ShouldBeLessThan(Eps);
        AssertMatchesReference(curve, 3, knots, points, null);
    }

    // ---- neispravni podaci (R2-D3) ----

    [Theory]
    [InlineData("stupanj0")]
    [InlineData("malo-tocaka")]
    [InlineData("broj-cvorova")]
    [InlineData("padajuci-cvorovi")]
    [InlineData("prazna-domena")]
    [InlineData("nan-cvor")]
    [InlineData("nan-tocka")]
    [InlineData("tezina-nula")]
    [InlineData("tezina-negativna")]
    [InlineData("broj-tezina")]
    public void Neispravni_PodaciOdbijeniSRazlogomBezIznimke(string what)
    {
        CadPoint3[] points = [new(0, 0, 0), new(3, 5, 0), new(7, 5, 0), new(10, 0, 0)];
        double[] knots = [0, 0, 0, 0, 1, 1, 1, 1];
        double[]? weights = null;
        var degree = 3;
        switch (what)
        {
            case "stupanj0": degree = 0; break;
            case "malo-tocaka": points = [new(0, 0, 0), new(1, 1, 0)]; knots = [0, 0, 0, 0, 1, 1]; break;
            case "broj-cvorova": knots = [0, 0, 0, 0, 1, 1, 1]; break;
            case "padajuci-cvorovi": knots = [0, 0, 0, 0, 1, 0.5, 1, 1]; break;
            case "prazna-domena": knots = [0, 0, 0, 0, 0, 0, 0, 0]; break;
            case "nan-cvor": knots = [0, 0, 0, 0, double.NaN, 1, 1, 1]; break;
            case "nan-tocka": points[1] = new CadPoint3(double.NaN, 0, 0); break;
            case "tezina-nula": weights = [1, 0, 1, 1]; break;
            case "tezina-negativna": weights = [1, -1, 1, 1]; break;
            default: weights = [1, 1, 1]; break;
        }

        NurbsCurve.TryCreate(degree, knots, points, weights, out var curve, out var problem).ShouldBeFalse();
        curve.ShouldBeNull();
        problem.ShouldNotBeNullOrWhiteSpace();
        Should.Throw<ArgumentException>(() => NurbsCurve.Create(degree, knots, points, weights));
    }

    // ---- referenca ----

    private static void AssertMatchesReference(NurbsCurve curve, int degree, double[] knots, CadPoint3[] points, double[]? weights)
    {
        for (var k = 0; k <= 40; k++)
        {
            var u = curve.Start + ((curve.End - curve.Start) * k / 40.0);
            var actual = curve.Evaluate(u);
            var expected = Reference(degree, knots, points, weights, u);
            Distance(actual, expected).ShouldBeLessThan(Eps, "u = " + u.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Definicija: C(u) = Σ Nᵢ,ₚ(u)·wᵢ·Pᵢ / Σ Nᵢ,ₚ(u)·wᵢ, Nᵢ,ₚ rekurzijom Cox–de Boor.</summary>
    private static CadPoint3 Reference(int degree, double[] knots, CadPoint3[] points, double[]? weights, double u)
    {
        var end = knots[points.Length];
        double x = 0, y = 0, z = 0, w = 0;
        for (var i = 0; i < points.Length; i++)
        {
            var b = Basis(knots, i, degree, u, end) * (weights?[i] ?? 1.0);
            x += b * points[i].X;
            y += b * points[i].Y;
            z += b * points[i].Z;
            w += b;
        }

        return new CadPoint3(x / w, y / w, z / w);
    }

    private static double Basis(double[] knots, int i, int p, double u, double end)
    {
        if (p == 0)
        {
            if (u >= end)
            {
                return knots[i] < end && knots[i + 1] >= end ? 1.0 : 0.0;
            }

            return knots[i] <= u && u < knots[i + 1] ? 1.0 : 0.0;
        }

        var left = knots[i + p] - knots[i];
        var right = knots[i + p + 1] - knots[i + 1];
        var a = left > 0 ? (u - knots[i]) / left * Basis(knots, i, p - 1, u, end) : 0.0;
        var b = right > 0 ? (knots[i + p + 1] - u) / right * Basis(knots, i + 1, p - 1, u, end) : 0.0;
        return a + b;
    }

    private static double[] Clamped(int degree, int count, double[] interior)
        => [.. Enumerable.Repeat(0.0, degree + 1), .. interior.Take(count - degree - 1), .. Enumerable.Repeat(1.0, degree + 1)];

    private static double Distance(CadPoint3 a, CadPoint3 b)
        => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)) + ((a.Z - b.Z) * (a.Z - b.Z)));
}
