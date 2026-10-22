using Inostvor.Core.Model.Import;
using Shouldly;
using Xunit;

namespace Inostvor.Import.Common.Tests;

/// <summary>
/// B1 W1, popravci R-1 … R-3 (artifacts/c6/w1/zaokruzivanje-analiza.md): ciljani testovi za domenu međurezultata
/// (R-1), apsolutni član zaokruživanja homogenih točaka u racionalnoj ogradi (R-2) i a posteriori provjeru stvarnih
/// koraka parametara (R-3). Provjera implementacije, ne dokaz (dokaz je u analizi).
/// </summary>
public sealed class R53SplineRoundingTests
{
    private const double Epsilon = 0.005;
    private const double Unit = 1.1102230246251565E-16; // 2⁻⁵³

    private static CadSpline Spline(double[] knots, CadPoint3[] points, double[]? weights = null, string handle = "S")
        => new(handle, "0", false, true, new CadPoint3(0, 0, 1), "Spline", 2, knots, points, weights ?? [],
            CadClosure.Open, CadClosureSource.SourceFlag);

    private static ImportResult Convert(params CadEntity[] entities)
        => CadConversion.Convert(new CadDocument(CadUnits.Millimeters, "Millimeters", entities), ImportSettings.Default);

    private static CadPoint3 P(double x, double y) => new(x, y, 0);

    // ------------------------------------------------------------------ R-1

    [Fact]
    public void R1_RazlikaKoordinataIspodDomene_OdbijenaSRazlogom()
    {
        double[] knots = [0, 0, 0, 1, 1, 1];
        CadPoint3[] points = [P(0, 0), P(1e-160, 0), P(2e-160, 1e-160)];
        SplineTessellation.TrySpanBounds(NurbsCurve.Create(2, knots, points), out _).ShouldBeFalse();

        var r = Convert(Spline(knots, points, handle: "TINY"));
        r.Entities.ShouldBeEmpty();
        var w = r.Warnings.ShouldHaveSingleItem();
        w.Code.ShouldBe(ImportWarningCodes.UnsupportedEntity);
        w.Handle.ShouldBe("TINY");
        w.Message.ShouldBe("SPLINE: ograda zakrivljenosti izvan podržanog numeričkog raspona, preskočen.");
    }

    [Fact]
    public void R1_NazivnikIspodDomene_Odbijen()
    {
        double[] knots = [0, 0, 0, 1e-160, 1e-160, 1e-160];
        CadPoint3[] points = [P(0, 0), P(10, 10), P(20, 0)];
        SplineTessellation.TrySpanBounds(NurbsCurve.Create(2, knots, points), out _).ShouldBeFalse();
    }

    [Fact]
    public void R1_GranicaDomene_IsOperand()
    {
        var lo = Math.ScaleB(1.0, -500);
        var hi = Math.ScaleB(1.0, 500);
        SafeTessellation.IsOperand(0.0).ShouldBeTrue();
        SafeTessellation.IsOperand(lo).ShouldBeTrue();
        SafeTessellation.IsOperand(-lo).ShouldBeTrue();
        SafeTessellation.IsOperand(hi).ShouldBeTrue();
        SafeTessellation.IsOperand(Math.BitDecrement(lo)).ShouldBeFalse();
        SafeTessellation.IsOperand(Math.BitIncrement(hi)).ShouldBeFalse();
        SafeTessellation.IsOperand(double.Epsilon).ShouldBeFalse();
        SafeTessellation.IsOperand(double.NaN).ShouldBeFalse();
        SafeTessellation.IsOperand(double.PositiveInfinity).ShouldBeFalse();
    }

    [Fact]
    public void R1_UobicajeniPodaci_ProlazeDomenu()
    {
        double[] knots = [0, 0, 0, 2, 3, 7, 7, 7];
        CadPoint3[] points = [P(0, 0), P(20, 50), P(40, -20), P(60, 10), P(90, 0)];
        SplineTessellation.TrySpanBounds(NurbsCurve.Create(2, knots, points), out var bounds).ShouldBeTrue();
        bounds.Where(b => b != 0).ShouldAllBe(b => double.IsFinite(b) && b > 0);
    }

    [Fact]
    public void R1_RacionalniPut_RazlikaIspodDomene_Odbijen()
    {
        double[] knots = [0, 0, 0, 1, 1, 1];
        CadPoint3[] points = [P(0, 0), P(1e-160, 0), P(2e-160, 0)];
        double[] weights = [1, 2, 1];
        var curve = NurbsCurve.Create(2, knots, points, weights);
        curve.IsRational.ShouldBeTrue();
        SplineTessellation.TrySpanBounds(curve, out _).ShouldBeFalse();
    }

    // ------------------------------------------------------------------ R-2

    /// <summary>
    /// Kolinearne, jednako razmaknute točke, sve težine 2: egzaktno M = 0. Ograda je tada samo zbroj dodataka:
    /// a2 = 8u(p−1)·max‖D̂‖₁/den2 + 2(p−1)·(4pu·max‖Ĥ‖₁/den1)/den2 = 32 000u + 64 000u; M̂ = a2/w_min·(1 + 2⁻⁴⁰) = 48 000u·(…).
    /// Bez R-2 člana bilo bi 16 000u — test razlikuje.
    /// </summary>
    [Fact]
    public void R2_RacionalnaOgrada_SadrziClanZaokruzivanjaHomogenihTocaka()
    {
        double[] knots = [0, 0, 0, 1, 1, 1];
        CadPoint3[] points = [P(0, 0), P(1000, 0), P(2000, 0)];
        double[] weights = [2, 2, 2];
        var curve = NurbsCurve.Create(2, knots, points, weights);
        curve.IsRational.ShouldBeTrue();
        SplineTessellation.TrySpanBounds(curve, out var bounds).ShouldBeTrue();

        var expected = 48000.0 * Unit;
        bounds[2].ShouldBeGreaterThanOrEqualTo(expected);
        bounds[2].ShouldBeLessThanOrEqualTo(expected * (1 + 1e-9));
    }

    // ------------------------------------------------------------------ R-3

    [Fact]
    public void R3_StvarniKorakVeciOdNazivnog_ProvjeraGaHvata()
    {
        var a = 1e6;
        var b = 1e6 + 1e-6;
        var h = (b - a) / 7;

        var strict = new List<double>();
        SplineTessellation.TryAppendSpan(strict, a, b, 7, h * (1 + 1e-12)).ShouldBeFalse();

        var loose = new List<double>();
        SplineTessellation.TryAppendSpan(loose, a, b, 7, h * 1.01).ShouldBeTrue();
        loose.Count.ShouldBe(7);
        loose[0].ShouldBe(a);
        for (var i = 1; i < loose.Count; i++)
        {
            loose[i].ShouldBeGreaterThan(loose[i - 1]);
        }
    }

    [Fact]
    public void R3_RezolucijaParametraIscrpljena_OdbijenaSRazlogom()
    {
        var a = 1e6;
        var b = Math.BitIncrement(Math.BitIncrement(a));
        double[] knots = [a, a, a, b, b, b];
        CadPoint3[] points = [P(0, 0), P(1, 1), P(2, 0)];
        var r = Convert(Spline(knots, points, handle: "ULP"));
        r.Entities.ShouldBeEmpty();
        var w = r.Warnings.ShouldHaveSingleItem();
        w.Code.ShouldBe(ImportWarningCodes.UnsupportedEntity);
        w.Message.ShouldBe("SPLINE: koraci parametra ne mogu se dokazati unutar ograde tetive, preskočen.");
    }

    /// <summary>
    /// R-3 grana povećanja m_j: raspon od 100 ulp-ova oko 10⁶; q ≈ 6,9 → TryChordCount daje 7, Δ̂ ≈ 14,49 ulp-a. Uz m = 7
    /// stvarni koraci su 14 ili 15 ulp-ova (zaokruživanje parametara), pa 15 &gt; Δ̂ i provjera pada; m = 8 daje korake 12–13
    /// ulp-ova i prolazi. Python zrcalo istog propisa: [(7, ne), (8, da)].
    /// </summary>
    [Fact]
    public void R3_KorakPremasuje_MSePovecavaIProvjeraProlazi()
    {
        var a = 1e6;
        var b = a + (100 * Math.ScaleB(1.0, -33)); // ulp(10⁶) = 2⁻³³
        double[] knots = [a, a, a, b, b, b];
        CadPoint3[] points = [P(0, 0), P(1, 0), P(2, 0.9522)];
        var curve = NurbsCurve.Create(2, knots, points);
        var sigma = SafeTessellation.SigmaUpper(Inostvor.Kernel.Transforms.Matrix3x2d.Identity, 1.0);
        SplineTessellation.TrySpanBounds(curve, out var bounds).ShouldBeTrue();
        SafeTessellation.TryChordCount(b - a, sigma, bounds[2], Epsilon, 1, out var initial, out _).ShouldBeTrue();
        initial.ShouldBe(7);

        SplineTessellation.TryParameters(curve, false, sigma, Epsilon, out var u, out var chords, out var rejection).ShouldBeTrue(rejection);
        chords.ShouldBe(8);
        u.Count.ShouldBe(9);
        var limit = SplineTessellation.StepLimit(sigma, bounds[2], Epsilon);
        for (var i = 1; i < u.Count; i++)
        {
            var step = u[i] - u[i - 1];
            step.ShouldBeGreaterThan(0.0);
            (step * (1 + Math.ScaleB(1.0, -50)) * SafeTessellation.SafetyFactor).ShouldBeLessThanOrEqualTo(limit);
        }
    }

    [Fact]
    public void R3_StepLimit_RavniRasponBeskonacan_InaceKaoTryChordCount()
    {
        SplineTessellation.StepLimit(1.0, 0.0, Epsilon).ShouldBe(double.PositiveInfinity);
        var limit = SplineTessellation.StepLimit(1.0, 400.0, Epsilon);
        limit.ShouldBe(Math.Sqrt((8.0 * Epsilon) / (1.0 * 400.0)));
    }
}
