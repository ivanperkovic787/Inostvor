namespace Inostvor.Cad;

/// <summary>Točka u ravnini crteža (mm, ako dokument ne kaže drukčije).</summary>
public readonly record struct CadPoint(double X, double Y);

/// <summary>
/// Vrh polilinije; <see cref="Bulge"/> je tan(kut/4) segmenta koji POČINJE u ovom vrhu (DXF konvencija). <see cref="StartWidth"/> i
/// <see cref="EndWidth"/> su pune širine tog istog segmenta na njegovu početku (ovaj vrh) i kraju (sljedeći vrh), u jedinicama crteža
/// (kao DXF LWPOLYLINE kodovi 40/41). Širina je GEOMETRIJA crteža i nije debljina linije za ispis (lineweight).
/// </summary>
public readonly record struct CadVertex(double X, double Y, double Bulge, double StartWidth = 0, double EndWidth = 0);

/// <summary>Pravokutni okvir oko geometrije.</summary>
public readonly record struct CadBounds(double MinX, double MinY, double MaxX, double MaxY)
{
    public double Width => MaxX - MinX;

    public double Height => MaxY - MinY;

    public CadBounds Union(CadBounds other)
        => new(Math.Min(MinX, other.MinX), Math.Min(MinY, other.MinY), Math.Max(MaxX, other.MaxX), Math.Max(MaxY, other.MaxY));

    public bool Intersects(CadBounds other)
        => MinX <= other.MaxX && MaxX >= other.MinX && MinY <= other.MaxY && MaxY >= other.MinY;

    public bool Contains(CadBounds other)
        => other.MinX >= MinX && other.MaxX <= MaxX && other.MinY >= MinY && other.MaxY <= MaxY;
}

/// <summary>Matematika lukova (CCW, radijani). Interno; entiteti je koriste za okvir i udaljenost točke.</summary>
internal static class CadArcMath
{
    private const double TwoPi = 2 * Math.PI;

    /// <summary>Kut točke oko središta, normaliziran u [0, 2π).</summary>
    public static double Angle(double cx, double cy, double x, double y)
    {
        var a = Math.Atan2(y - cy, x - cx);
        return a < 0 ? a + TwoPi : a;
    }

    /// <summary>Je li kut unutar CCW luka koji počinje u <paramref name="start"/> i traje <paramref name="sweep"/> (≥ 0).</summary>
    public static bool InSweep(double angle, double start, double sweep)
    {
        if (sweep >= TwoPi)
        {
            return true;
        }

        var d = angle - start;
        d -= Math.Floor(d / TwoPi) * TwoPi;
        // Mala tolerancija: sjecište točno na kraju luka (npr. susjedni, već skraćeni luk) ne smije "ispasti" zbog zaokruživanja.
        const double angleTolerance = 1e-9;
        return d <= sweep + angleTolerance || d >= TwoPi - angleTolerance;
    }

    public static CadBounds ArcBounds(double cx, double cy, double r, double start, double sweep)
    {
        var sx = cx + (r * Math.Cos(start));
        var sy = cy + (r * Math.Sin(start));
        var ex = cx + (r * Math.Cos(start + sweep));
        var ey = cy + (r * Math.Sin(start + sweep));
        var minX = Math.Min(sx, ex);
        var maxX = Math.Max(sx, ex);
        var minY = Math.Min(sy, ey);
        var maxY = Math.Max(sy, ey);
        if (InSweep(0, start, sweep))
        {
            maxX = Math.Max(maxX, cx + r);
        }

        if (InSweep(Math.PI / 2, start, sweep))
        {
            maxY = Math.Max(maxY, cy + r);
        }

        if (InSweep(Math.PI, start, sweep))
        {
            minX = Math.Min(minX, cx - r);
        }

        if (InSweep(3 * Math.PI / 2, start, sweep))
        {
            minY = Math.Min(minY, cy - r);
        }

        return new CadBounds(minX, minY, maxX, maxY);
    }

    public static double DistanceToArc(double cx, double cy, double r, double start, double sweep, CadPoint p)
    {
        var angle = Angle(cx, cy, p.X, p.Y);
        if (InSweep(angle, start, sweep))
        {
            return Math.Abs(Math.Sqrt(((p.X - cx) * (p.X - cx)) + ((p.Y - cy) * (p.Y - cy))) - r);
        }

        var d1 = Dist(cx + (r * Math.Cos(start)), cy + (r * Math.Sin(start)), p);
        var d2 = Dist(cx + (r * Math.Cos(start + sweep)), cy + (r * Math.Sin(start + sweep)), p);
        return Math.Min(d1, d2);
    }

    public static double DistanceToSegment(CadPoint a, CadPoint b, CadPoint p)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len2 = (dx * dx) + (dy * dy);
        if (len2 <= 0)
        {
            return Dist(a.X, a.Y, p);
        }

        var t = (((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / len2;
        t = Math.Clamp(t, 0, 1);
        return Dist(a.X + (t * dx), a.Y + (t * dy), p);
    }

    /// <summary>
    /// Luk iz bulgea: središte, polumjer i CCW luk (start, sweep ≥ 0). Negativan bulge je isti krug prolazan od
    /// p2 prema p1 u CCW smjeru. Vraća false za bulge ≈ 0 ili degeneriranu tetivu (segment je ravan).
    /// </summary>
    public static bool TryBulgeArc(CadPoint p1, CadPoint p2, double bulge, out double cx, out double cy, out double r, out double start, out double sweep)
    {
        cx = cy = r = start = sweep = 0;
        var dx = p2.X - p1.X;
        var dy = p2.Y - p1.Y;
        var chord = Math.Sqrt((dx * dx) + (dy * dy));
        if (chord <= 0 || Math.Abs(bulge) < 1e-12)
        {
            return false;
        }

        var theta = 4 * Math.Atan(Math.Abs(bulge));
        r = chord / (2 * Math.Sin(theta / 2));
        var offset = (chord / 2) / Math.Tan(theta / 2) * Math.Sign(bulge);
        var mx = (p1.X + p2.X) / 2;
        var my = (p1.Y + p2.Y) / 2;
        cx = mx + (-dy / chord * offset);
        cy = my + (dx / chord * offset);
        sweep = theta;
        start = bulge > 0 ? Angle(cx, cy, p1.X, p1.Y) : Angle(cx, cy, p2.X, p2.Y);
        return true;
    }

    private static double Dist(double x, double y, CadPoint p)
        => Math.Sqrt(((p.X - x) * (p.X - x)) + ((p.Y - y) * (p.Y - y)));
}
