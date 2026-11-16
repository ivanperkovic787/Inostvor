using Clipper2Lib;
using Inostvor.Cam.Nesting;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Offset;

/// <summary>
/// NFP konvolucijom (eksperimentalno, iza <c>INOSTVOR_NFP_CONV=1</c>) + mjerila geometrijske jednakosti. Clipper ostaje izoliran u ovoj klasi.
/// </summary>
internal static partial class ClipperAdapter
{
    private static bool TryScaled(IReadOnlyList<Point2> ring, out long[] x, out long[] y)
    {
        var rx = new long[ring.Count];
        var ry = new long[ring.Count];
        for (var i = 0; i < ring.Count; i++)
        {
            rx[i] = (long)Math.Round(ring[i].X * Scale);
            ry[i] = (long)Math.Round(ring[i].Y * Scale);
        }

        return NfpConvolution.TryNormalize(rx, ry, out x, out y);
    }

    /// <summary>Vanjski prsten (najveća apsolutna površina) iz rješenja unije; <c>null</c> kad je prazno.</summary>
    private static List<Point2>? OuterOf(Paths64 solution)
    {
        Path64? best = null;
        var bestArea = -1.0;
        foreach (var path in solution)
        {
            var area = Math.Abs(Clipper.Area(path));
            if (area > bestArea)
            {
                bestArea = area;
                best = path;
            }
        }

        if (best is null)
        {
            return null;
        }

        var ring = new List<Point2>(best.Count);
        foreach (var p in best)
        {
            ring.Add(new Point2(p.X / Scale, p.Y / Scale));
        }

        return ring;
    }

    /// <summary>
    /// Isti NFP kao <see cref="MinkowskiDiffBlocks"/> (uzorak = pomični, staza = nepomični: staza ⊕ (−uzorak)), ali metodom KONVOLUCIJE. Vraća
    /// vanjski prsten; <c>null</c> kad ulaz ne zadovoljava preduvjete (degeneriran poligon, špic, neispunjena invarijanta lanca) — pozivatelj
    /// tada koristi Clipperov put.
    /// </summary>
    internal static List<Point2>? MinkowskiDiffConvolutionOuter(
        IReadOnlyList<Point2> pattern, IReadOnlyList<Point2> path, out int segments, bool allowTrace = true)
    {
        segments = 0;
        var prof = NfpShadow.Profile;   // INOSTVOR_NFP_PROFILE: samo mjerenje faza, ne mijenja rezultat
        var t0 = prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
        if (!TryScaled(path, out var ax, out var ay) || !TryScaled(pattern, out var px, out var py))
        {
            return null;
        }

        var bx = new long[px.Length];
        var by = new long[py.Length];
        for (var i = 0; i < px.Length; i++)
        {
            bx[i] = -px[i];
            by[i] = -py[i];   // točkasta refleksija čuva CCW
        }

        var t1 = prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
        if (!NfpConvolution.TryCycles(ax, ay, bx, by, out var cycles, out segments))
        {
            return null;
        }

        var t2 = prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
        List<Point2>? outer;
        long unionTicks = 0;
        if (NfpShadow.Verify)
        {
            // Provjera (INOSTVOR_NFP_VERIFY=1): praćenje se računa i usporedi s Clipperom, a KORISTI SE Clipperov rezultat.
            var traced = TraceOuter(cycles, out var verifyStatus);
            outer = OuterByUnion(cycles);
            Inostvor.Core.Services.NfpArrangeStats.AddTrace((int)verifyStatus, 0);
            if (traced is not null && outer is not null)
            {
                Inostvor.Core.Services.NfpArrangeStats.AddTraceVerify(
                    SymmetricDifferenceAreaMm2(traced, outer), RingAreaMm2(outer), RingPerimeterMm(outer), traced.Count, outer.Count);
            }
        }
        else
        {
            var tt0 = prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
            List<Point2>? traced = null;
            var status = OuterTraceStatus.Ok;
            if (allowTrace)
            {
                traced = TraceOuter(cycles, out status);
            }

            if (prof && allowTrace)
            {
                Inostvor.Core.Services.NfpArrangeStats.AddTrace((int)status, System.Diagnostics.Stopwatch.GetTimestamp() - tt0);
            }

            if (traced is not null)
            {
                outer = traced;
            }
            else
            {
                // Povrat na Clipper.Union (referentni algoritam).
                var u0 = prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
                outer = OuterByUnion(cycles);
                unionTicks = prof ? System.Diagnostics.Stopwatch.GetTimestamp() - u0 : 0L;
            }
        }

        if (prof)
        {
            Inostvor.Core.Services.NfpArrangeStats.AddConvPhases(
                t1 - t0, t2 - t1, 0, unionTicks, 0, ax.Length + px.Length, segments, outer?.Count ?? 0);
        }

        return outer;
    }

    /// <summary>Referentni put: <c>Clipper.Union</c> (NonZero) svih lanaca konvolucije + prsten najveće površine.</summary>
    internal static List<Point2>? OuterByUnion(List<(long X, long Y)[]> cycles)
    {
        var paths = new Paths64(cycles.Count);
        foreach (var cycle in cycles)
        {
            var c = new Path64(cycle.Length);
            foreach (var (cx, cy) in cycle)
            {
                c.Add(new Point64(cx, cy));
            }

            paths.Add(c);
        }

        return OuterOf(Clipper.Union(paths, FillRule.NonZero));
    }

    /// <summary>Vlastito praćenje vanjskog obrisa (bez Clippera); <c>null</c> kad odustane — status kaže zašto.</summary>
    internal static List<Point2>? TraceOuter(List<(long X, long Y)[]> cycles, out OuterTraceStatus status)
    {
        status = NfpOuterBoundary.TryTrace(cycles, out var ring);
        if (status != OuterTraceStatus.Ok)
        {
            return null;
        }

        var result = new List<Point2>(ring.Count);
        foreach (var (x, y) in ring)
        {
            result.Add(new Point2(x / Scale, y / Scale));
        }

        return result;
    }

    /// <summary>Površina simetrične razlike dvaju prstenova [mm²] — mjera GEOMETRIJSKE jednakosti (0 = isti oblik).</summary>
    internal static double SymmetricDifferenceAreaMm2(IReadOnlyList<Point2> a, IReadOnlyList<Point2> b)
    {
        var xor = Clipper.Xor([ToPath(a)], [ToPath(b)], FillRule.NonZero);
        var area = 0.0;
        foreach (var path in xor)
        {
            area += Math.Abs(Clipper.Area(path));
        }

        return area / (Scale * Scale);
    }

    /// <summary>Dijagnostika: najveći dijelovi simetrične razlike dvaju prstenova (površina i okvir u mm).</summary>
    internal static string DescribeDifference(IReadOnlyList<Point2> a, IReadOnlyList<Point2> b)
    {
        var xor = Clipper.Xor([ToPath(a)], [ToPath(b)], FillRule.NonZero);
        var parts = xor
            .Select(p => (Area: Math.Abs(Clipper.Area(p)) / (Scale * Scale), Box: Clipper.GetBounds(p)))
            .OrderByDescending(x => x.Area)
            .Take(5)
            .Select(x => FormattableString.Invariant(
                $"A={x.Area:0.0000} mm² okvir ({x.Box.left / Scale:0.000}; {x.Box.top / Scale:0.000})–({x.Box.right / Scale:0.000}; {x.Box.bottom / Scale:0.000}) = {(x.Box.right - x.Box.left) / Scale:0.000}×{(x.Box.bottom - x.Box.top) / Scale:0.000} mm"));
        return FormattableString.Invariant($"{xor.Count} dijelova: ") + string.Join(" | ", parts);
    }

    /// <summary>Opseg prstena [mm].</summary>
    internal static double RingPerimeterMm(IReadOnlyList<Point2> ring)
    {
        var sum = 0.0;
        for (var i = 0; i < ring.Count; i++)
        {
            var p = ring[i];
            var q = ring[(i + 1) % ring.Count];
            sum += Math.Sqrt(((q.X - p.X) * (q.X - p.X)) + ((q.Y - p.Y) * (q.Y - p.Y)));
        }

        return sum;
    }

    /// <summary>
    /// Granica „geometrijski jednako" za dva prstena istog NFP-a na rešetki od 1 µm: svaki vrh se zaokružuje na µm, pa razlika po bridu raste s
    /// duljinom ruba — zato je granica TRAKA širine 0,25 µm uz cijeli opseg (opažena razlika Clippera i praćenja ≈ 0,16 najgoreg slučaja od 1 µm),
    /// ne samo udio površine. Podnožje 0,01 mm² i 1e-5 površine kao dosad.
    /// </summary>
    internal static double RoundingLimitMm2(IReadOnlyList<Point2> ring)
        => Math.Max(0.01, Math.Max(1e-5 * RingAreaMm2(ring), 2.5e-4 * RingPerimeterMm(ring)));

    /// <summary>Površina prstena [mm²] (apsolutna).</summary>
    internal static double RingAreaMm2(IReadOnlyList<Point2> ring)
        => Math.Abs(Clipper.Area(ToPath(ring))) / (Scale * Scale);
}
