// =====================================================================================
// JEDINA datoteka u solutionu koja dodiruje Clipper2 API (analogno netDxf izolaciji).
// ADR-001: Clipper radi u Int64 MIKROMETRIMA (skala 1000 od mm) — eliminira
// probleme plutajućeg zareza u boolean/offset operacijama.
//
// Pretpostavljena API površina (Clipper2 1.5.x, provjeriti na prvom Windows buildu):
//   Clipper2Lib.Point64(long x, long y), Path64 : List<Point64>, Paths64 : List<Path64>
//   Clipper.InflatePaths(Paths64, double delta, JoinType, EndType) → Paths64
//   Clipper.Area(Path64) → double (CCW pozitivna)
//   JoinType.Round, EndType.Polygon
// =====================================================================================
using Clipper2Lib;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Offset;

internal static partial class ClipperAdapter
{
    /// <summary>µm po mm (ADR-001).</summary>
    public const double Scale = 1000.0;

    /// <summary>
    /// Offset zatvorenog prstena za signed deltu (mm; + širi, − skuplja CCW prsten).
    /// Ulaz mora biti CCW. Izlaz: mm točke, SVAKI prsten CCW, nenormaliziran.
    ///
    /// <para><paramref name="arcToleranceMm"/> = 0 znači Clipperovu zadanu vrijednost i ide STARIM
    /// putem (<c>Clipper.InflatePaths</c>), pa se ponašanje svih dosadašnjih pozivatelja ne mijenja.
    /// Vrijednost &gt; 0 postavlja odstupanje zaobljenog spoja eksplicitno — `JoinType.Round` inače
    /// generira mnogo točaka, što je za nesting (offset = razmak/2) mjerljiv trošak.</para>
    /// </summary>
    public static List<List<Point2>> InflateClosed(
        IReadOnlyList<Point2> ccwRing,
        double deltaMm,
        double arcToleranceMm = 0.0)
    {
        var path = new Path64(ccwRing.Count);
        foreach (var p in ccwRing)
        {
            path.Add(new Point64((long)Math.Round(p.X * Scale), (long)Math.Round(p.Y * Scale)));
        }

        Paths64 solution;
        if (arcToleranceMm > 0.0)
        {
            // ArcTolerance je u koordinatnim jedinicama, dakle µm (ADR-001).
            var offset = new ClipperOffset { ArcTolerance = arcToleranceMm * Scale };
            offset.AddPath(path, JoinType.Round, EndType.Polygon);
            solution = [];
            offset.Execute(deltaMm * Scale, solution);
        }
        else
        {
            solution = Clipper.InflatePaths([path], deltaMm * Scale, JoinType.Round, EndType.Polygon);
        }

        var result = new List<List<Point2>>(solution.Count);
        foreach (var solved in solution)
        {
            var ring = new List<Point2>(solved.Count);
            foreach (var p in solved)
            {
                ring.Add(new Point2(p.X / Scale, p.Y / Scale));
            }

            // Clipper vanjske prstenove vraća CCW (pozitivna površina); rupe u rješenju CW.
            if (Clipper.Area(solved) < 0)
            {
                ring.Reverse();
            }

            result.Add(ring);
        }

        return result;
    }

    // =================================================================================================
    // N2 SPIKE. Ispod je isključivo za eksperiment „može li MinkowskiDiff biti temelj NFP-a".
    //
    // Namjerno NIJE dio nijednog proizvodnog puta i nitko ga ne poziva osim spike testova. Stoji ovdje,
    // a ne u testnom projektu, jer je ovo jedina datoteka koja smije vidjeti Clipper (zaglavlje gore).
    // Ako spike završi ishodom B (Minkowski nije dovoljan), ovo se briše bez posljedica.
    // =================================================================================================

    /// <summary>
    /// SPIKE: sirovi <c>Clipper.MinkowskiDiff</c>, bez ikakve interpretacije.
    ///
    /// <para>Redoslijed argumenata se NE tumači ovdje — koji poredak daje upotrebljiv NFP predmet je
    /// mjerenja, ne pretpostavke. Zato metoda samo prosljeđuje i vraća sve prstenove kakve Clipper dade,
    /// uključujući orijentaciju.</para>
    /// </summary>
    public static List<List<Point2>> MinkowskiDiff(IReadOnlyList<Point2> pattern, IReadOnlyList<Point2> path)
    {
        var solution = Clipper.MinkowskiDiff(ToPath(pattern), ToPath(path), true);
        return FromPaths(solution);
    }

    // =================================================================================================
    // N5.5 — C1: ISTA Minkowski-difference unija, drukčiji REDOSLIJED unije (docs/design/N5-5-ODLUKA-C1.md).
    //
    // Četverokuti su prijepis Clipper2 1.5.x `Minkowski.MinkowskiInternal(pattern, path, isSum: false,
    // isClosed: true)`. Jedna globalna unija n·m jako preklapajućih četverokuta je bila usko grlo
    // (0103 × 0103: 1228 s); unija po retku pa stablo parnih unija daje isti vanjski prsten unutar
    // rešetke (≤ 0,0024 mm na 20 parova), 0 opasnih neslaganja prema stvarnom presjeku, ~319× brže.
    // Mikro-listići i otoci koje blok-unija proizvodi su artefakti (ref ih nema), ≤ 0,001 mm izvan
    // vanjskog prstena — ugovor ionako čita samo vanjski prsten.
    //
    // Pri NADOGRADNJI Clippera prijepis se može razići od originala: čuva ga guard test
    // `NfpMinkowskiBlocksGuardTests` (ekvivalencija četverokuta s `Clipper.MinkowskiDiff`).
    // =================================================================================================

    /// <summary>
    /// N5.5 C1: Minkowski difference (pattern = pomični, path = nepomični) — isti četverokuti kao
    /// <see cref="MinkowskiDiff"/>, unija po retku (svi četverokuti jednog vrha nepomičnog), zatim stablo
    /// parnih unija. Vraća sve prstenove, kao <see cref="MinkowskiDiff"/>.
    /// </summary>
    /// <remarks>
    /// C (<c>docs/design/C-PREKID-NFP-PARA.md</c>): token se provjerava po retku pri generiranju četverokuta, PRIJE
    /// svake unije retka i PRIJE svakog spajanja u stablu — nikad unutar samog <c>Clipper.Union</c>. Prekid baca
    /// <see cref="OperationCanceledException"/> prije povrata, pa djelomičnog rezultata nema. Algoritam je isti.
    /// </remarks>
    public static List<List<Point2>> MinkowskiDiffBlocks(
        IReadOnlyList<Point2> pattern, IReadOnlyList<Point2> path, CancellationToken cancellationToken = default)
    {
        var retci = MinkowskiDiffQuadRows(ToPath(pattern), ToPath(path), cancellationToken);

        var dijelovi = new List<Paths64>(retci.Count);
        foreach (var redak in retci)
        {
            cancellationToken.ThrowIfCancellationRequested();
            dijelovi.Add(Clipper.Union(redak, FillRule.NonZero));
        }

        while (dijelovi.Count > 1)
        {
            var sljedeci = new List<Paths64>((dijelovi.Count + 1) / 2);
            for (var i = 0; i < dijelovi.Count; i += 2)
            {
                if (i + 1 < dijelovi.Count)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                sljedeci.Add(i + 1 < dijelovi.Count
                    ? Clipper.Union(dijelovi[i], dijelovi[i + 1], FillRule.NonZero)
                    : dijelovi[i]);
            }

            dijelovi = sljedeci;
        }

        return dijelovi.Count == 0 ? [] : FromPaths(dijelovi[0]);
    }

    /// <summary>
    /// KONTROLA za guard test: ISTI četverokuti kao <see cref="MinkowskiDiffBlocks"/>, ali JEDNA unija — mora
    /// biti identično <see cref="MinkowskiDiff"/>. Nije produkcijski put.
    /// </summary>
    public static List<List<Point2>> MinkowskiDiffQuadsSingleUnion(IReadOnlyList<Point2> pattern, IReadOnlyList<Point2> path)
    {
        var sve = new Paths64();
        foreach (var redak in MinkowskiDiffQuadRows(ToPath(pattern), ToPath(path)))
        {
            sve.AddRange(redak);
        }

        return FromPaths(Clipper.Union(sve, FillRule.NonZero));
    }

    /// <summary>Četverokuti Clipper2 <c>Minkowski.MinkowskiInternal</c> (razlika, zatvoreno), grupirani po vrhu path-a.</summary>
    private static List<Paths64> MinkowskiDiffQuadRows(Path64 pattern, Path64 path, CancellationToken cancellationToken = default)
    {
        var patLen = pattern.Count;
        var pathLen = path.Count;

        var tmp = new List<Path64>(pathLen);
        foreach (var pathPt in path)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var translated = new Path64(patLen);
            foreach (var basePt in pattern)
            {
                translated.Add(new Point64(pathPt.X - basePt.X, pathPt.Y - basePt.Y));
            }

            tmp.Add(translated);
        }

        var retci = new List<Paths64>(pathLen);
        var g = pathLen - 1;
        var h = patLen - 1;
        for (var i = 0; i < pathLen; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var redak = new Paths64(patLen);
            for (var j = 0; j < patLen; j++)
            {
                var quad = new Path64(4) { tmp[g][h], tmp[i][h], tmp[i][j], tmp[g][j] };
                redak.Add(Clipper.IsPositive(quad) ? quad : Clipper.ReversePath(quad));
                h = j;
            }

            retci.Add(redak);
            g = i;
        }

        return retci;
    }

    /// <summary>
    /// SPIKE: presjecaju li se dva zatvorena prstena — NEOVISNA istina za usporedbu s NFP-om.
    ///
    /// <para>Mjeri se površina presjeka, a ne dodir: dva poligona koja dijele samo rub imaju presjek
    /// površine 0. Time dodir ostaje zaseban slučaj, kako spike i traži.</para>
    /// </summary>
    public static double IntersectionArea(IReadOnlyList<Point2> a, IReadOnlyList<Point2> b)
    {
        var solution = Clipper.Intersect([ToPath(a)], [ToPath(b)], FillRule.NonZero);

        var area = 0.0;
        foreach (var path in solution)
        {
            area += Math.Abs(Clipper.Area(path));
        }

        return area / (Scale * Scale);
    }

    /// <summary>SPIKE: je li točka unutar prstena. Vraća Clipperov trojni ishod kao znak.</summary>
    public static int PointInPolygon(IReadOnlyList<Point2> ring, Point2 point)
    {
        var p = new Point64((long)Math.Round(point.X * Scale), (long)Math.Round(point.Y * Scale));
        return Clipper.PointInPolygon(p, ToPath(ring)) switch
        {
            PointInPolygonResult.IsInside => 1,
            PointInPolygonResult.IsOn => 0,
            _ => -1,
        };
    }

    private static Path64 ToPath(IReadOnlyList<Point2> ring)
    {
        var path = new Path64(ring.Count);
        foreach (var p in ring)
        {
            path.Add(new Point64((long)Math.Round(p.X * Scale), (long)Math.Round(p.Y * Scale)));
        }

        return path;
    }

    private static List<List<Point2>> FromPaths(Paths64 paths)
    {
        var result = new List<List<Point2>>(paths.Count);
        foreach (var path in paths)
        {
            var ring = new List<Point2>(path.Count);
            foreach (var p in path)
            {
                ring.Add(new Point2(p.X / Scale, p.Y / Scale));
            }

            result.Add(ring);
        }

        return result;
    }
}
