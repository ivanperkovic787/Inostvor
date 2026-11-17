using Inostvor.Cam.Nesting;
using Inostvor.Cam.Offset;
using Inostvor.Kernel.Primitives;
using Xunit;

namespace Inostvor.Cam.Tests;

/// <summary>
/// Praćenje vanjskog obrisa konvolucije (<see cref="NfpOuterBoundary"/>) mora ILI dati isti obris kao <c>Clipper.Union</c> (geometrijska jednakost =
/// površina simetrične razlike) ILI odustati sa statusom ≠ Ok — nikad drukčiji oblik. Degeneracije (kolinearno preklapanje, T-spoj, prazan ulaz)
/// moraju biti prepoznate.
/// </summary>
public sealed class NfpOuterBoundaryTests
{
    private static (long X, long Y)[] Square(long x0, long y0, long x1, long y1) => [(x0, y0), (x1, y0), (x1, y1), (x0, y1)];

    private static List<(long X, long Y)[]> Cycles(params (long X, long Y)[][] cycles) => [.. cycles];

    [Fact]
    public void DvaKvadrataKojiSeSijeku_DajuOsamVrhova()
    {
        var cycles = Cycles(Square(0, 0, 10_000, 10_000), Square(5_000, 5_000, 15_000, 15_000));

        var status = NfpOuterBoundary.TryTrace(cycles, out var ring);

        Assert.Equal(OuterTraceStatus.Ok, status);
        (long, long)[] expected =
        [
            (0, 0), (10_000, 0), (10_000, 5_000), (15_000, 5_000), (15_000, 15_000), (5_000, 15_000), (5_000, 10_000), (0, 10_000),
        ];
        Assert.Equal(expected, ring.Select(p => (p.X, p.Y)).ToArray());
    }

    private static (long, long)[] RingOf(List<(long X, long Y)> ring) => ring.Select(p => (p.X, p.Y)).ToArray();

    [Fact]
    public void Kolinearno_DjelomicnoPreklapanjeIstogSmjera_Uspijeva()
    {
        // Donji bridovi (0,0)-(10,0) i (5,0)-(15,0) leže na istom pravcu i preklapaju se na [5,10].
        var status = NfpOuterBoundary.TryTrace(Cycles(Square(0, 0, 10_000, 10_000), Square(5_000, 0, 15_000, 10_000)), out var ring);

        Assert.Equal(OuterTraceStatus.Ok, status);
        Assert.Equal(new (long, long)[] { (0, 0), (15_000, 0), (15_000, 10_000), (0, 10_000) }, RingOf(ring));
    }

    [Fact]
    public void Kolinearno_PotpunoPokrivenBrid_Uspijeva()
    {
        // Donji brid manjeg kvadrata [2,8] leži cijeli unutar donjeg brida većeg [0,10].
        var status = NfpOuterBoundary.TryTrace(Cycles(Square(0, 0, 10_000, 10_000), Square(2_000, 0, 8_000, 5_000)), out var ring);

        Assert.Equal(OuterTraceStatus.Ok, status);
        Assert.Equal(SquareRing, RingOf(ring));
    }

    [Fact]
    public void Kolinearno_SuprotniSmjeroviPoCijelomBridu_Uspijeva()
    {
        // Zajednički brid x=10 prolazi u suprotnim smjerovima (neto 0) — izbacuje se, ostaje pravokutnik.
        var status = NfpOuterBoundary.TryTrace(Cycles(Square(0, 0, 10_000, 10_000), Square(10_000, 0, 20_000, 10_000)), out var ring);

        Assert.Equal(OuterTraceStatus.Ok, status);
        Assert.Equal(new (long, long)[] { (0, 0), (20_000, 0), (20_000, 10_000), (0, 10_000) }, RingOf(ring));
    }

    [Fact]
    public void Kolinearno_SuprotniSmjeroviDjelomicno_Uspijeva()
    {
        // Lijevi brid desnog pravokutnika preklapa desni brid kvadrata na [3,8] u suprotnom smjeru.
        var status = NfpOuterBoundary.TryTrace(Cycles(Square(0, 0, 10_000, 10_000), Square(10_000, 3_000, 20_000, 8_000)), out var ring);

        Assert.Equal(OuterTraceStatus.Ok, status);
        (long, long)[] expected =
        [
            (0, 0), (10_000, 0), (10_000, 3_000), (20_000, 3_000), (20_000, 8_000), (10_000, 8_000), (10_000, 10_000), (0, 10_000),
        ];
        Assert.Equal(expected, RingOf(ring));
    }

    [Fact]
    public void Kolinearno_IdenticniLanciIstogSmjera_Uspijeva()
    {
        var status = NfpOuterBoundary.TryTrace(Cycles(Square(0, 0, 10_000, 10_000), Square(0, 0, 10_000, 10_000)), out var ring);

        Assert.Equal(OuterTraceStatus.Ok, status);
        Assert.Equal(SquareRing, RingOf(ring));
    }

    [Fact]
    public void Kolinearno_SviBridoviSePonistavaju_Odustaje()
    {
        // Isti kvadrat u oba smjera: namotaj je posvuda 0, nema obrisa.
        var status = NfpOuterBoundary.TryTrace(Cycles(Square(0, 0, 10_000, 10_000), Enumerable.Reverse(Square(0, 0, 10_000, 10_000)).ToArray()), out _);

        Assert.Equal(OuterTraceStatus.Empty, status);
    }

    private static List<(long X, long Y)[]> GridCycles(int seed, bool randomOrientation)
    {
        var rng = new Random(seed);
        var cycles = new List<(long X, long Y)[]>();
        for (var k = 0; k < 3; k++)
        {
            var x0 = rng.Next(0, 4) * 1_000L;
            var y0 = rng.Next(0, 4) * 1_000L;
            var w = rng.Next(2, 5) * 1_000L;
            var h = rng.Next(2, 5) * 1_000L;
            var sq = Square(x0, y0, x0 + w, y0 + h);
            cycles.Add(randomOrientation && rng.Next(2) == 0 ? Enumerable.Reverse(sq).ToArray() : sq);
        }

        return cycles;
    }

    public static TheoryData<int> GridSeeds()
    {
        var data = new TheoryData<int>();
        for (var i = 1; i <= 40; i++)
        {
            data.Add(i);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(GridSeeds))]
    public void SlucajniPravokutniciNaResetki_AkoJeOk_PodudaraSeSaClipperom(int seed)
        => AssertSameAsUnion(GridCycles(seed, randomOrientation: true), out _);

    [Fact]
    public void SlucajniPravokutniciNaResetki_VecinomUspije()
    {
        var ok = 0;
        for (var seed = 1; seed <= 40; seed++)
        {
            AssertSameAsUnion(GridCycles(seed, randomOrientation: false), out var traced);
            if (traced)
            {
                ok++;
            }
        }

        Assert.True(ok * 2 >= 40, $"praćenje je uspjelo samo za {ok} od 40 rešetkastih slučajeva");
    }

    [Fact]
    public void RazlikaVrhova_RedundantanKolinearniVrh()
    {
        Point2[] a = [new(0, 0), new(10, 0), new(10, 10), new(0, 10)];
        Point2[] b = [new(0, 0), new(5, 0), new(10, 0), new(10, 10), new(0, 10)];

        var d = ClipperAdapter.VertexDifference(a, b);

        Assert.Equal(1, d.RefOnly);
        Assert.Equal(1, d.RefRedundant);
        Assert.Equal(0, d.TraceOnly);
        Assert.Equal(0, d.TraceSelfX);
        Assert.Equal(0, d.RefSelfX);
    }

    [Fact]
    public void RazlikaVrhova_StvarnaRazlikaSeBroji()
    {
        Point2[] a = [new(0, 0), new(10, 0), new(10, 10), new(0, 10)];
        Point2[] b = [new(0, 0), new(5, -1), new(10, 0), new(10, 10), new(0, 10)];

        var d = ClipperAdapter.VertexDifference(a, b);

        Assert.Equal(1, d.RefOnly);
        Assert.Equal(0, d.RefRedundant);
        Assert.Equal(1.0, d.RefMaxOffMm, 6);
    }

    [Fact]
    public void Samopresjecanje_LeptirMasnaImaJednoSjeciste()
    {
        Point2[] bowTie = [new(0, 0), new(10, 10), new(10, 0), new(0, 10)];

        Assert.Equal(1, ClipperAdapter.CountSelfIntersections(bowTie));
        Assert.Equal(0, ClipperAdapter.CountSelfIntersections([new(0, 0), new(10, 0), new(10, 10), new(0, 10)]));
    }

    private static readonly (long, long)[] SquareRing = [(0, 0), (10_000, 0), (10_000, 10_000), (0, 10_000)];

    [Fact]
    public void TSpoj_TrokutUnutra_Uspijeva()
    {
        // Vrh trokuta (5,0) leži u unutrašnjosti donjeg brida kvadrata; trokut je unutra.
        (long X, long Y)[] triangle = [(5_000, 0), (9_000, 6_000), (2_000, 6_000)];

        var status = NfpOuterBoundary.TryTrace(Cycles(Square(0, 0, 10_000, 10_000), triangle), out var ring);

        Assert.Equal(OuterTraceStatus.Ok, status);
        Assert.Equal(SquareRing, ring.Select(p => (p.X, p.Y)).ToArray());
    }

    [Fact]
    public void TSpoj_DvaTrokutaSZajednickimVrhom_Uspijeva()
    {
        (long X, long Y)[] t1 = [(5_000, 0), (9_000, 6_000), (2_000, 6_000)];
        (long X, long Y)[] t2 = [(5_000, 0), (5_500, 2_000), (4_000, 1_500)];

        var status = NfpOuterBoundary.TryTrace(Cycles(Square(0, 0, 10_000, 10_000), t1, t2), out var ring);

        Assert.Equal(OuterTraceStatus.Ok, status);
        Assert.Equal(SquareRing, ring.Select(p => (p.X, p.Y)).ToArray());
    }

    [Fact]
    public void TSpoj_VrhJednogITocnoKrozTuTockuPrologDrugog_UspijevaIPodudaraSeSaClipperom()
    {
        // Donji brid kvadrata: vrh t1 u (5000, 0) (događaj tipa 2) i brid t2 koji prolazi točno kroz (5000, 0) (događaj tipa 1) u ISTOJ točki.
        (long X, long Y)[] t1 = [(5_000, 0), (9_000, 6_000), (2_000, 6_000)];
        (long X, long Y)[] t2 = [(3_000, -2_000), (7_000, 2_000), (3_000, 2_000)];
        var cycles = Cycles(Square(0, 0, 10_000, 10_000), t1, t2);

        var status = NfpOuterBoundary.TryTrace(cycles, out _);

        Assert.Equal(OuterTraceStatus.Ok, status);
        AssertSameAsUnion(cycles, out var traced);
        Assert.True(traced);
    }

    private static List<(long X, long Y)[]> TrostrukiPresjek(bool racionalna)
    {
        // Brid kvadrata A i dijagonale trokuta B i C prolaze KROZ UNUTRAŠNJOST istom točkom; ispod nje je V-urez, pa je točka na vanjskom obrisu.
        var dy = racionalna ? 1L : 0L;
        (long X, long Y)[] a = [(0, 0), (10_000, dy), (10_000, 10_000 + dy), (0, 10_000)];
        (long X, long Y)[] b = [(3_000, -3_000), (7_000, 3_000 + dy), (3_000, 3_000 + dy)];
        (long X, long Y)[] c = [(7_000, -3_000), (7_000, 3_000 + dy), (3_000, 3_000 + dy)];
        return Cycles(a, b, c);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TrostrukiPresjekKrozUnutrasnjost_UspijevaIPodudaraSeSaClipperom(bool racionalna)
    {
        var cycles = TrostrukiPresjek(racionalna);

        var status = NfpOuterBoundary.TryTrace(cycles, out _);

        Assert.Equal(OuterTraceStatus.Ok, status);
        AssertSameAsUnion(cycles, out var traced);
        Assert.True(traced);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TrostrukiPresjekKrozUnutrasnjost_RazlicitRedoslijedLanaca_IstiObris(bool racionalna)
    {
        var cycles = TrostrukiPresjek(racionalna);
        var obrnuto = new List<(long X, long Y)[]>(cycles);
        obrnuto.Reverse();

        Assert.Equal(OuterTraceStatus.Ok, NfpOuterBoundary.TryTrace(cycles, out var ring1));
        Assert.Equal(OuterTraceStatus.Ok, NfpOuterBoundary.TryTrace(obrnuto, out var ring2));
        Assert.Equal(ring1.Count, ring2.Count);
        Assert.Equal(RingOf(ring1).OrderBy(p => p).ToArray(), RingOf(ring2).OrderBy(p => p).ToArray());
    }

    [Fact]
    public void TSpoj_ObrnutRedoslijedLanaca_IstiIshod()
    {
        (long X, long Y)[] t1 = [(5_000, 0), (9_000, 6_000), (2_000, 6_000)];
        (long X, long Y)[] t2 = [(3_000, -2_000), (7_000, 2_000), (3_000, 2_000)];
        var cycles = Cycles(t2, t1, Square(0, 0, 10_000, 10_000));

        var status = NfpOuterBoundary.TryTrace(cycles, out _);

        Assert.Equal(OuterTraceStatus.Ok, status);
        AssertSameAsUnion(cycles, out var traced);
        Assert.True(traced);
    }

    [Fact]
    public void TSpoj_TrokutVani_DodirUTocki_Odustaje()
    {
        // Trokut visi izvan kvadrata i dodiruje ga u jednoj točki: obris prolazi istom točkom dvaput.
        (long X, long Y)[] triangle = [(5_000, 0), (2_000, -5_000), (8_000, -5_000)];

        var status = NfpOuterBoundary.TryTrace(Cycles(Square(0, 0, 10_000, 10_000), triangle), out _);

        Assert.Equal(OuterTraceStatus.ZeroWinding, status);
    }

    [Fact]
    public void PreklapanjeUKutu_IstaOrijentacija_Uspijeva()
    {
        // Dva CCW kvadrata se preklapaju dijagonalno: namotaj u presjeku je 2, obris je stepenasti osmerokut.
        var status = NfpOuterBoundary.TryTrace(Cycles(Square(0, 0, 4_000, 4_000), Square(2_000, 2_000, 6_000, 6_000)), out var ring);

        Assert.Equal(OuterTraceStatus.Ok, status);
        (long, long)[] expected =
        [
            (0, 0), (4_000, 0), (4_000, 2_000), (6_000, 2_000), (6_000, 6_000), (2_000, 6_000), (2_000, 4_000), (0, 4_000),
        ];
        Assert.Equal(expected, RingOf(ring));
    }

    [Fact]
    public void PreklapanjeUKutu_SuprotnaOrijentacija_OdustajeJerPresjekImaNamotajNula()
    {
        // CCW i CW kvadrat: presjek ima namotaj 0 i dodiruje obris u dvije točke — Clipper bi dobio dva L-oblika i uzeo veći.
        (long X, long Y)[] cw = [.. Enumerable.Reverse(Square(2_000, 2_000, 6_000, 6_000))];

        var status = NfpOuterBoundary.TryTrace(Cycles(Square(0, 0, 4_000, 4_000), cw), out _);

        Assert.Equal(OuterTraceStatus.ZeroWinding, status);
    }

    private static readonly (long X, long Y)[][] ShapeSet =
    [
        Square(0, 0, 10_000, 10_000),
        [(0, 0), (8_000, 0), (3_000, 7_000)],
        [(0, 0), (20_000, 0), (20_000, 5_000), (5_000, 5_000), (5_000, 20_000), (0, 20_000)],
        [(0, 0), (30_000, 0), (30_000, 20_000), (22_000, 20_000), (22_000, 6_000), (8_000, 6_000), (8_000, 20_000), (0, 20_000)],
        [(5_000, 0), (10_000, 0), (10_000, 5_000), (15_000, 5_000), (15_000, 10_000), (10_000, 10_000), (10_000, 15_000), (5_000, 15_000), (5_000, 10_000), (0, 10_000), (0, 5_000), (5_000, 5_000)],
        [(0, 0), (40_000, 0), (40_000, 10_000), (35_000, 10_000), (35_000, 4_000), (30_000, 4_000), (30_000, 10_000), (25_000, 10_000), (25_000, 4_000), (20_000, 4_000), (20_000, 10_000), (15_000, 10_000), (15_000, 4_000), (10_000, 4_000), (10_000, 10_000), (5_000, 10_000), (5_000, 4_000), (0, 4_000)],
    ];

    public static TheoryData<int, int> ShapePairs()
    {
        var data = new TheoryData<int, int>();
        for (var i = 0; i < 6; i++)
        {
            for (var j = 0; j < 6; j++)
            {
                data.Add(i, j);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ShapePairs))]
    public void ParoviOblika_AkoJeOk_PodudaraSeSaClipperom(int moving, int stationary)
    {
        var a = ShapeSet[stationary];
        var b = ShapeSet[moving];
        var ax = a.Select(p => p.X).ToArray();
        var ay = a.Select(p => p.Y).ToArray();
        var bx = b.Select(p => -p.X).ToArray();
        var by = b.Select(p => -p.Y).ToArray();
        if (!NfpConvolution.TryNormalize(ax, ay, out var nax, out var nay) || !NfpConvolution.TryNormalize(bx, by, out var nbx, out var nby)
            || !NfpConvolution.TryCycles(nax, nay, nbx, nby, out var cycles, out _))
        {
            return;
        }

        AssertSameAsUnion(cycles, out _);
    }

    [Fact]
    public void PrazanUlaz_Odustaje()
    {
        Assert.Equal(OuterTraceStatus.Empty, NfpOuterBoundary.TryTrace([], out _));
    }

    [Fact]
    public void DvijeSeparatneKomponente_Odustaje()
    {
        // Dva odvojena kvadrata: obris jednog nije obris unije — drugi lanac je izvan njega.
        var cycles = Cycles(Square(0, 0, 10_000, 10_000), Square(50_000, 0, 60_000, 10_000));

        var status = NfpOuterBoundary.TryTrace(cycles, out _);

        Assert.Equal(OuterTraceStatus.OtherComponent, status);
    }

    private static (long X, long Y)[] Star(Random rng, int n, long cx, long cy, long radius)
    {
        var angles = Enumerable.Range(0, n).Select(_ => rng.NextDouble() * 2 * Math.PI).Order().ToArray();
        var pts = new List<(long X, long Y)>();
        foreach (var a in angles)
        {
            var r = radius * (0.45 + (0.55 * rng.NextDouble()));
            var p = ((long)Math.Round(cx + (r * Math.Cos(a))), (long)Math.Round(cy + (r * Math.Sin(a))));
            if (pts.Count == 0 || pts[^1] != p)
            {
                pts.Add(p);
            }
        }

        return [.. pts];
    }

    /// <summary>Cjelobrojni lanci konvolucije (A ⊕ −B) kao u produkciji, za dva slučajna zvjezdasta poligona; <c>null</c> ako ulaz nije valjan.</summary>
    private static List<(long X, long Y)[]>? ConvolutionCycles(int seed)
    {
        var rng = new Random(seed);
        var a = Star(rng, 18 + rng.Next(14), 0, 0, 40_000);
        var b = Star(rng, 14 + rng.Next(14), 0, 0, 30_000);
        var ax = a.Select(p => p.X).ToArray();
        var ay = a.Select(p => p.Y).ToArray();
        var bx = b.Select(p => -p.X).ToArray();
        var by = b.Select(p => -p.Y).ToArray();
        if (!NfpConvolution.TryNormalize(ax, ay, out var nax, out var nay) || !NfpConvolution.TryNormalize(bx, by, out var nbx, out var nby))
        {
            return null;
        }

        return NfpConvolution.TryCycles(nax, nay, nbx, nby, out var cycles, out _) ? cycles : null;
    }

    private static void AssertSameAsUnion(List<(long X, long Y)[]> cycles, out bool traced)
    {
        var tracedRing = ClipperAdapter.TraceOuter(cycles, out var status);
        traced = status == OuterTraceStatus.Ok;
        if (!traced)
        {
            Assert.Null(tracedRing);
            return;
        }

        var reference = ClipperAdapter.OuterByUnion(cycles);
        Assert.NotNull(reference);
        Assert.NotNull(tracedRing);
        var diff = ClipperAdapter.SymmetricDifferenceAreaMm2(tracedRing, reference);
        var limit = ClipperAdapter.RoundingLimitMm2(reference);
        Assert.True(diff < limit, FormattableString.Invariant($"praćenje se razlikuje od Clippera: razlika {diff:0.0000} mm², granica {limit:0.0000}"));
    }

    [Fact]
    public void KonveksniTrokuti_PodudaraSeSaClipperom()
    {
        (long X, long Y)[] a = [(0, 0), (40_000, 0), (15_000, 30_000)];
        (long X, long Y)[] b = [(0, 0), (30_000, 5_000), (8_000, 25_000)];
        var ax = a.Select(p => p.X).ToArray();
        var ay = a.Select(p => p.Y).ToArray();
        var bx = b.Select(p => -p.X).ToArray();
        var by = b.Select(p => -p.Y).ToArray();
        Assert.True(NfpConvolution.TryNormalize(ax, ay, out var nax, out var nay));
        Assert.True(NfpConvolution.TryNormalize(bx, by, out var nbx, out var nby));
        Assert.True(NfpConvolution.TryCycles(nax, nay, nbx, nby, out var cycles, out _));

        AssertSameAsUnion(cycles, out var traced);

        Assert.True(traced, "konveksni par mora uspjeti");
    }

    public static TheoryData<int> Seeds()
    {
        var data = new TheoryData<int>();
        for (var i = 1; i <= 20; i++)
        {
            data.Add(i);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void SlucajneZvijezde_AkoJeOk_PodudaraSeSaClipperom(int seed)
    {
        var cycles = ConvolutionCycles(seed);
        if (cycles is null)
        {
            return;   // nevaljan slučajni ulaz — konvolucija sama odustaje
        }

        AssertSameAsUnion(cycles, out _);
    }

    [Fact]
    public void SlucajneZvijezde_VecinomUspije()
    {
        var ok = 0;
        var valid = 0;
        for (var seed = 1; seed <= 20; seed++)
        {
            var cycles = ConvolutionCycles(seed);
            if (cycles is null)
            {
                continue;
            }

            valid++;
            AssertSameAsUnion(cycles, out var traced);
            if (traced)
            {
                ok++;
            }
        }

        Assert.True(valid >= 10, $"premalo valjanih slučajnih ulaza: {valid}");
        Assert.True(ok * 2 >= valid, $"praćenje je uspjelo samo za {ok} od {valid} valjanih parova");
    }
}
