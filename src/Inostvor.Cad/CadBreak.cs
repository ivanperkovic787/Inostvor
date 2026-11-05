namespace Inostvor.Cad;

/// <summary>
/// Ishod BREAK-a: <see cref="Pieces"/> su preostali dijelovi objekta (Id 0, sloj izvornika) u redoslijedu duž objekta; prazno znači da
/// je cijeli objekt uklonjen. <see cref="Failure"/> je razlog neuspjeha (crtež se ne mijenja).
/// </summary>
public sealed record CadBreakResult(bool Success, string? Failure, IReadOnlyList<CadEntity> Pieces)
{
    public static CadBreakResult Fail(string reason) => new(false, reason, []);
}

/// <summary>
/// BREAK: uklanja dio dužine, luka, kružnice ili polilinije između dvije točke (točke se projiciraju na objekt) ili objekt razdvaja u
/// jednoj točki (obje točke jednake). Dužina i luk: dio između točaka se briše, a točke izvan objekta ograničavaju se na krajeve.
/// Kružnica: briše se luk suprotno od kazaljke na satu od prve do druge točke (ostaje luk). Polilinija: širine (W/H) se interpoliraju
/// na mjestu prekida, lukovi (bulge) ostaju lukovi; zatvorena polilinija se prekidom otvara. U jednoj točki kružnicu nije moguće
/// prekinuti, a prekid u krajnjoj točki otvorenog objekta ne mijenja ništa (odbija se).
/// </summary>
public static class CadBreak
{
    private const double Eps = 1e-9;
    private const double TwoPi = 2 * Math.PI;

    public static CadBreakResult Break(CadEntity entity, CadPoint first, CadPoint second)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return entity switch
        {
            CadLine l => BreakLine(l, first, second),
            CadArc a => BreakArc(a, first, second),
            CadCircle c => BreakCircle(c, first, second),
            CadPolyline p => CadTrim.BreakPolyline(p, first, second),
            _ => CadBreakResult.Fail("BREAK podržava dužine, lukove, kružnice i polilinije."),
        };
    }

    internal static bool SamePoint(CadPoint a, CadPoint b) => Math.Abs(a.X - b.X) < 1e-9 && Math.Abs(a.Y - b.Y) < 1e-9;

    private static CadBreakResult BreakLine(CadLine line, CadPoint first, CadPoint second)
    {
        var dx = line.End.X - line.Start.X;
        var dy = line.End.Y - line.Start.Y;
        var len2 = (dx * dx) + (dy * dy);
        if (len2 < Eps)
        {
            return CadBreakResult.Fail("Dužina nulte duljine.");
        }

        double Param(CadPoint q) => Math.Clamp((((q.X - line.Start.X) * dx) + ((q.Y - line.Start.Y) * dy)) / len2, 0, 1);
        CadPoint At(double t) => new(line.Start.X + (t * dx), line.Start.Y + (t * dy));

        var t1 = Param(first);
        var t2 = Param(second);
        var lo = Math.Min(t1, t2);
        var hi = Math.Max(t1, t2);
        var single = SamePoint(first, second) || hi - lo < Eps;
        var pieces = new List<CadEntity>();
        if (single)
        {
            if (lo <= Eps || lo >= 1 - Eps)
            {
                return CadBreakResult.Fail("Točka prekida je na kraju dužine: ništa se ne mijenja.");
            }

            pieces.Add(CadEntityStyle.CopyFrom(new CadLine(0, line.Layer, line.Start, At(lo)), line));
            pieces.Add(CadEntityStyle.CopyFrom(new CadLine(0, line.Layer, At(lo), line.End), line));
            return new CadBreakResult(true, null, pieces);
        }

        if (lo > Eps)
        {
            pieces.Add(CadEntityStyle.CopyFrom(new CadLine(0, line.Layer, line.Start, At(lo)), line));
        }

        if (hi < 1 - Eps)
        {
            pieces.Add(CadEntityStyle.CopyFrom(new CadLine(0, line.Layer, At(hi), line.End), line));
        }

        return new CadBreakResult(true, null, pieces);
    }

    private static double Wrap360(double degrees)
    {
        var d = degrees % 360.0;
        return d < 0 ? d + 360.0 : d;
    }

    private static double AngleOf(CadPoint center, CadPoint p) => Math.Atan2(p.Y - center.Y, p.X - center.X);

    private static double Normalize(double radians)
    {
        var d = radians % TwoPi;
        return d < 0 ? d + TwoPi : d;
    }

    private static CadBreakResult BreakArc(CadArc arc, CadPoint first, CadPoint second)
    {
        var sweep = arc.SweepRadians;
        var start = arc.StartAngle * Math.PI / 180.0;
        if (!(sweep > Eps))
        {
            return CadBreakResult.Fail("Luk nulte duljine.");
        }

        double Param(CadPoint q)
        {
            var d = Normalize(AngleOf(arc.Center, q) - start);
            if (d > sweep)
            {
                d = d - sweep < TwoPi - d ? sweep : 0; // izvan luka: bliži kraj
            }

            return d;
        }

        CadArc Piece(double from, double to)
            => CadEntityStyle.CopyFrom(
                new CadArc(0, arc.Layer, arc.Center, arc.Radius, Wrap360((start + from) * 180.0 / Math.PI), Wrap360((start + to) * 180.0 / Math.PI)),
                arc);

        var u1 = Param(first);
        var u2 = Param(second);
        var lo = Math.Min(u1, u2);
        var hi = Math.Max(u1, u2);
        var single = SamePoint(first, second) || (hi - lo) * arc.Radius < Eps;
        var pieces = new List<CadEntity>();
        if (single)
        {
            if (lo * arc.Radius <= Eps || (sweep - lo) * arc.Radius <= Eps)
            {
                return CadBreakResult.Fail("Točka prekida je na kraju luka: ništa se ne mijenja.");
            }

            pieces.Add(Piece(0, lo));
            pieces.Add(Piece(lo, sweep));
            return new CadBreakResult(true, null, pieces);
        }

        if (lo * arc.Radius > Eps)
        {
            pieces.Add(Piece(0, lo));
        }

        if ((sweep - hi) * arc.Radius > Eps)
        {
            pieces.Add(Piece(hi, sweep));
        }

        return new CadBreakResult(true, null, pieces);
    }

    private static CadBreakResult BreakCircle(CadCircle circle, CadPoint first, CadPoint second)
    {
        var a1 = AngleOf(circle.Center, first);
        var a2 = AngleOf(circle.Center, second);
        if (SamePoint(first, second) || Normalize(a2 - a1) * circle.Radius < Eps || Normalize(a1 - a2) * circle.Radius < Eps)
        {
            return CadBreakResult.Fail("Kružnicu nije moguće prekinuti u jednoj točki: odredite dvije različite točke (briše se luk suprotno od kazaljke na satu od prve do druge).");
        }

        // Ostaje luk od druge točke do prve (suprotno od kazaljke na satu).
        var arc = new CadArc(0, circle.Layer, circle.Center, circle.Radius, Wrap360(a2 * 180.0 / Math.PI), Wrap360(a1 * 180.0 / Math.PI));
        return new CadBreakResult(true, null, [CadEntityStyle.CopyFrom(arc, circle)]);
    }
}
