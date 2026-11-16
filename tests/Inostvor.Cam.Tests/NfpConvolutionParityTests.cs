using Inostvor.Cam.Offset;
using Inostvor.Kernel.Primitives;
using Xunit;

namespace Inostvor.Cam.Tests;

/// <summary>
/// NFP konvolucijom mora dati ISTI vanjski prsten kao <c>MinkowskiDiffBlocks</c> (geometrijska jednakost = površina simetrične razlike, relativni
/// prag), ili vratiti <c>null</c> (pozivatelj tada koristi Clipper). Nikad drukčiji oblik.
/// </summary>
public sealed class NfpConvolutionParityTests
{
    private const double Tol = 0.01;

    private static Point2[] Poly(params double[] xy)
    {
        var r = new Point2[xy.Length / 2];
        for (var i = 0; i < r.Length; i++)
        {
            r[i] = new Point2(xy[2 * i], xy[(2 * i) + 1]);
        }

        return r;
    }

    private static readonly Point2[] Square = Poly(0, 0, 10, 0, 10, 10, 0, 10);
    private static readonly Point2[] Triangle = Poly(0, 0, 8, 0, 3, 7);
    private static readonly Point2[] LShape = Poly(0, 0, 20, 0, 20, 5, 5, 5, 5, 20, 0, 20);
    private static readonly Point2[] UShape = Poly(0, 0, 30, 0, 30, 20, 22, 20, 22, 6, 8, 6, 8, 20, 0, 20);
    private static readonly Point2[] Cross = Poly(5, 0, 10, 0, 10, 5, 15, 5, 15, 10, 10, 10, 10, 15, 5, 15, 5, 10, 0, 10, 0, 5, 5, 5);
    private static readonly Point2[] Comb = Poly(0, 0, 40, 0, 40, 10, 35, 10, 35, 4, 30, 4, 30, 10, 25, 10, 25, 4, 20, 4, 20, 10, 15, 10, 15, 4, 10, 4, 10, 10, 5, 10, 5, 4, 0, 4);

    private static Point2[] Translate(Point2[] p, double dx, double dy) => [.. p.Select(q => new Point2(q.X + dx, q.Y + dy))];

    private static void AssertParity(Point2[] pattern, Point2[] path)
    {
        var rings = ClipperAdapter.MinkowskiDiffBlocks(pattern, path);
        var reference = rings.OrderByDescending(ClipperAdapter.RingAreaMm2).First();

        var conv = ClipperAdapter.MinkowskiDiffConvolutionOuter(pattern, path, out _);
        Assert.NotNull(conv);
        var d = ClipperAdapter.SymmetricDifferenceAreaMm2(conv, reference);
        var limit = Math.Max(Tol, ClipperAdapter.RoundingLimitMm2(reference));
        if (d >= limit)
        {
            // Dijagnostika: isti lanci, ali unija bez praćenja obrisa — odakle razlika?
            var union = ClipperAdapter.MinkowskiDiffConvolutionOuter(pattern, path, out _, allowTrace: false);
            var extra = union is null
                ? "unija null"
                : FormattableString.Invariant(
                    $"praćenje↔unija {ClipperAdapter.SymmetricDifferenceAreaMm2(conv, union):0.0000} mm² ({ClipperAdapter.DescribeDifference(conv, union)}); unija↔Blokovi {ClipperAdapter.SymmetricDifferenceAreaMm2(union, reference):0.0000} mm²; vrhova praćenje {conv.Count}, unija {union.Count}, Blokovi {reference.Count}");
            Assert.Fail(
                FormattableString.Invariant($"konvolucija se razlikuje od Clippera: razlika {d:0.0000} mm², Clipper {ClipperAdapter.RingAreaMm2(reference):0.00}, konvolucija {ClipperAdapter.RingAreaMm2(conv):0.00}. {extra}"));
        }
    }

    public static TheoryData<string, int, int> Shapes()
    {
        var names = new[] { "kvadrat", "trokut", "L", "U", "križ", "češalj" };
        var data = new TheoryData<string, int, int>();
        for (var i = 0; i < names.Length; i++)
        {
            for (var j = 0; j < names.Length; j++)
            {
                data.Add(names[i] + "×" + names[j], i, j);
            }
        }

        return data;
    }

    private static Point2[] ByIndex(int i) => i switch
    {
        0 => Square,
        1 => Triangle,
        2 => LShape,
        3 => UShape,
        4 => Cross,
        _ => Comb,
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void SviParoviOblika_IstiKaoClipper(string name, int moving, int stationary)
    {
        Assert.NotNull(name);
        AssertParity(ByIndex(moving), ByIndex(stationary));
    }

    [Fact]
    public void IstiOblikPreko_Sebe_DodirniBridovi() => AssertParity(Square, Translate(Square, 0, 0));

    [Fact]
    public void ObrnutaOrijentacija_Cw_Ulaz()
    {
        var cw = Enumerable.Reverse(Square).ToArray();
        AssertParity(cw, LShape);
        AssertParity(LShape, cw);
    }

    [Fact]
    public void KolinearniIDuplicirani_Vrhovi()
        => AssertParity(Poly(0, 0, 5, 0, 5, 0, 10, 0, 10, 10, 5, 10, 0, 10), UShape);

    [Fact]
    public void Degenerirano_VracaNull_NeLaze()
    {
        Assert.Null(ClipperAdapter.MinkowskiDiffConvolutionOuter(Poly(0, 0, 5, 0, 10, 0), Square, out _));
        Assert.Null(ClipperAdapter.MinkowskiDiffConvolutionOuter(Poly(0, 0, 10, 0, 5, 0, 5, 5), Square, out _));
    }

    [Fact]
    public void SlucajniZvjezdastiPoligoni_IstiKaoClipper()
    {
        var rnd = new Random(12345);
        for (var k = 0; k < 40; k++)
        {
            AssertParity(RandomStar(rnd), Translate(RandomStar(rnd), rnd.NextDouble() * 5, rnd.NextDouble() * 5));
        }
    }

    private static Point2[] RandomStar(Random rnd)
    {
        var n = 5 + rnd.Next(25);
        var r = new Point2[n];
        for (var i = 0; i < n; i++)
        {
            var radius = 5 + (rnd.NextDouble() * 20);
            var a = 2 * Math.PI * i / n;
            r[i] = new Point2(Math.Round(radius * Math.Cos(a), 3), Math.Round(radius * Math.Sin(a), 3));
        }

        return r;
    }
}
