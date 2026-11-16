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
        IReadOnlyList<Point2> pattern, IReadOnlyList<Point2> path, out int segments)
    {
        segments = 0;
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

        if (!NfpConvolution.TryCycles(ax, ay, bx, by, out var cycles, out segments))
        {
            return null;
        }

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

    /// <summary>Površina prstena [mm²] (apsolutna).</summary>
    internal static double RingAreaMm2(IReadOnlyList<Point2> ring)
        => Math.Abs(Clipper.Area(ToPath(ring))) / (Scale * Scale);
}
