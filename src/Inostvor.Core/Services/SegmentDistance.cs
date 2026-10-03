using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// S1: TOČNA udaljenost dvaju segmenata (pravac–pravac, pravac–luk, luk–luk) — bez tesselacije. Prenesena 1:1 iz
/// mjerne sonde <c>NestingSpacingS1Tests</c> (odluka <c>docs/design/S1-ODLUKA-OZNAKA-RAZMAKA.md</c>).
///
/// <para><b>Preduvjet:</b> segmenti se NE sijeku. Za dva komada to znači da nisu u koliziji (H3 <c>Overlaps</c> =
/// false); pozivatelj mjeri samo takve parove. Za segmente koji se sijeku rezultat nije definiran kao 0.</para>
///
/// <para>Kandidati za minimum: krajevi jednog prema najbližoj točki drugog i unutarnje kritične točke (pravac–luk:
/// točka luka u smjeru normale pravca; luk–luk: točke na spojnici središta, koncentrično radijalni smjerovi).</para>
/// </summary>
internal static class SegmentDistance
{
    private const double KutEps = 1e-12;

    private static readonly double[] Znakovi = [1.0, -1.0];

    /// <summary>Najmanja udaljenost dvaju segmenata koji se ne sijeku.</summary>
    public static double Between(ISegment a, ISegment b)
        => (a, b) switch
        {
            (ArcSeg la, ArcSeg lb) => LukLuk(la, lb),
            (ArcSeg la, _) => PravacLuk(Pravac(b), la),
            (_, ArcSeg lb) => PravacLuk(Pravac(a), lb),
            _ => LinijaLinija(Pravac(a), Pravac(b)),
        };

    /// <summary>Udaljenost dvaju okvira (0 kad se sijeku).</summary>
    public static double Razmak(Aabb a, Aabb b)
    {
        var dx = Math.Max(0.0, Math.Max(b.MinX - a.MaxX, a.MinX - b.MaxX));
        var dy = Math.Max(0.0, Math.Max(b.MinY - a.MaxY, a.MinY - b.MaxY));
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static (Point2 A, Point2 B) Pravac(ISegment s) => (s.StartPoint, s.EndPoint);

    private static double LinijaLinija((Point2 A, Point2 B) a, (Point2 A, Point2 B) b)
    {
        var naj = double.PositiveInfinity;
        Kand(ref naj, a.A, NaPravcu(b, a.A));
        Kand(ref naj, a.B, NaPravcu(b, a.B));
        Kand(ref naj, NaPravcu(a, b.A), b.A);
        Kand(ref naj, NaPravcu(a, b.B), b.B);
        return naj;
    }

    private static double PravacLuk((Point2 A, Point2 B) l, ArcSeg luk)
    {
        var naj = double.PositiveInfinity;
        Kand(ref naj, l.A, NaLuku(luk, l.A));
        Kand(ref naj, l.B, NaLuku(luk, l.B));
        Kand(ref naj, NaPravcu(l, luk.StartPoint), luk.StartPoint);
        Kand(ref naj, NaPravcu(l, luk.EndPoint), luk.EndPoint);

        var smjer = l.B - l.A;
        if (smjer.Length > 1e-12)
        {
            var n = new Vector2(-smjer.Y, smjer.X) / smjer.Length;
            foreach (var s in Znakovi)
            {
                var q = luk.Center + (n * (s * luk.Radius));
                if (UnutarLuka(luk, (q - luk.Center).Angle))
                {
                    Kand(ref naj, NaPravcu(l, q), q);
                }
            }
        }

        return naj;
    }

    private static double LukLuk(ArcSeg a, ArcSeg b)
    {
        var naj = double.PositiveInfinity;
        Kand(ref naj, a.StartPoint, NaLuku(b, a.StartPoint));
        Kand(ref naj, a.EndPoint, NaLuku(b, a.EndPoint));
        Kand(ref naj, NaLuku(a, b.StartPoint), b.StartPoint);
        Kand(ref naj, NaLuku(a, b.EndPoint), b.EndPoint);

        var spojnica = b.Center - a.Center;
        if (spojnica.Length > 1e-12)
        {
            var u = spojnica / spojnica.Length;
            foreach (var sa in Znakovi)
            {
                foreach (var sb in Znakovi)
                {
                    var p = a.Center + (u * (sa * a.Radius));
                    var q = b.Center + (u * (sb * b.Radius));
                    if (UnutarLuka(a, (p - a.Center).Angle) && UnutarLuka(b, (q - b.Center).Angle))
                    {
                        Kand(ref naj, p, q);
                    }
                }
            }
        }
        else
        {
            // Koncentrično: svaki radijalni smjer je kritičan — ako se kutni rasponi preklapaju, d = |R1 − R2|.
            Koncentricno(ref naj, a, b, a.StartAngle);
            Koncentricno(ref naj, a, b, b.StartAngle);
            Koncentricno(ref naj, a, b, a.StartAngle + (a.SweepAngle / 2.0));
            Koncentricno(ref naj, a, b, b.StartAngle + (b.SweepAngle / 2.0));
        }

        return naj;
    }

    private static void Koncentricno(ref double naj, ArcSeg a, ArcSeg b, double kut)
    {
        if (UnutarLuka(a, kut) && UnutarLuka(b, kut))
        {
            Kand(ref naj, a.PointAtAngle(kut), b.PointAtAngle(kut));
        }
    }

    private static void Kand(ref double naj, Point2 p, Point2 q)
    {
        var d = p.DistanceTo(q);
        if (d < naj)
        {
            naj = d;
        }
    }

    private static Point2 NaPravcu((Point2 A, Point2 B) l, Point2 t)
    {
        var ab = l.B - l.A;
        var dd = ab.LengthSquared;
        if (dd < 1e-24)
        {
            return l.A;
        }

        var s = Math.Clamp((((t.X - l.A.X) * ab.X) + ((t.Y - l.A.Y) * ab.Y)) / dd, 0.0, 1.0);
        return new Point2(l.A.X + (s * ab.X), l.A.Y + (s * ab.Y));
    }

    /// <summary>Najbliža točka luka (strogi kutni raspon, bez kutne tolerancije).</summary>
    private static Point2 NaLuku(ArcSeg luk, Point2 t)
    {
        var v = t - luk.Center;
        if (v.Length < 1e-12)
        {
            return luk.StartPoint;
        }

        if (UnutarLuka(luk, v.Angle))
        {
            return luk.Center + (v * (luk.Radius / v.Length));
        }

        return t.DistanceSquaredTo(luk.StartPoint) <= t.DistanceSquaredTo(luk.EndPoint) ? luk.StartPoint : luk.EndPoint;
    }

    private static bool UnutarLuka(ArcSeg luk, double kut)
    {
        if (luk.IsFullCircle)
        {
            return true;
        }

        var prijedeno = luk.SweepAngle > 0.0
            ? MathUtil.NormalizeAngle(kut - luk.StartAngle)
            : MathUtil.NormalizeAngle(luk.StartAngle - kut);
        return prijedeno <= Math.Abs(luk.SweepAngle) + KutEps || prijedeno >= Math.Tau - KutEps;
    }
}
