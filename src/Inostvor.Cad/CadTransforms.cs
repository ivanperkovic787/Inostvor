namespace Inostvor.Cad;

/// <summary>
/// Geometrijske izmjene entiteta za naredbe MOVE, COPY, ROTATE i MIRROR. Čiste funkcije: vraćaju NOVI entitet (isti Id i sloj) ili
/// <c>null</c> kad tip nije podržan (SPLINE — izvorni NURBS podaci se ne transformiraju). Kutovi lukova su u stupnjevima, kao u modelu.
/// </summary>
public static class CadTransforms
{
    /// <summary>Pomak za (<paramref name="dx"/>, <paramref name="dy"/>).</summary>
    public static CadEntity? Move(CadEntity entity, double dx, double dy)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return entity switch
        {
            CadLine l => l with { Start = Shift(l.Start, dx, dy), End = Shift(l.End, dx, dy) },
            CadCircle c => c with { Center = Shift(c.Center, dx, dy) },
            CadArc a => a with { Center = Shift(a.Center, dx, dy) },
            CadEllipse el => el with { Center = Shift(el.Center, dx, dy) },
            CadPolyline p => WithVertices(p, p.Vertices.Select(v => v with { X = v.X + dx, Y = v.Y + dy })),
            _ => null,
        };
    }

    /// <summary>Rotacija oko <paramref name="pivot"/> za <paramref name="radians"/> (suprotno od kazaljke na satu).</summary>
    public static CadEntity? Rotate(CadEntity entity, CadPoint pivot, double radians)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var degrees = radians * 180.0 / Math.PI;
        return entity switch
        {
            CadLine l => l with { Start = RotatePoint(l.Start, pivot, radians), End = RotatePoint(l.End, pivot, radians) },
            CadCircle c => c with { Center = RotatePoint(c.Center, pivot, radians) },
            CadArc a => a with
            {
                Center = RotatePoint(a.Center, pivot, radians),
                StartAngle = NormalizeDegrees(a.StartAngle + degrees),
                EndAngle = NormalizeDegrees(a.EndAngle + degrees),
            },
            CadEllipse el => el with
            {
                Center = RotatePoint(el.Center, pivot, radians),
                MajorAxisEnd = RotateVector(el.MajorAxisEnd, radians),
            },
            CadPolyline p => WithVertices(p, p.Vertices.Select(v =>
            {
                var q = RotatePoint(new CadPoint(v.X, v.Y), pivot, radians);
                return v with { X = q.X, Y = q.Y };
            })),
            _ => null,
        };
    }

    /// <summary>
    /// Zrcaljenje preko pravca kroz <paramref name="a"/> i <paramref name="b"/>. Zrcaljenje mijenja orijentaciju: luk zadržava
    /// smjer suprotno od kazaljke (kutovi se zamijene), bulge polilinije mijenja predznak, a parametri eliptičnog luka se preslikaju.
    /// <c>null</c> za nepodržane tipove ili ako su <paramref name="a"/> i <paramref name="b"/> ista točka.
    /// </summary>
    public static CadEntity? Mirror(CadEntity entity, CadPoint a, CadPoint b)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var ax = b.X - a.X;
        var ay = b.Y - a.Y;
        if (Math.Sqrt((ax * ax) + (ay * ay)) < 1e-12)
        {
            return null;
        }

        var phi = Math.Atan2(ay, ax);
        var phiDegrees = phi * 180.0 / Math.PI;
        return entity switch
        {
            CadLine l => l with { Start = MirrorPoint(l.Start, a, phi), End = MirrorPoint(l.End, a, phi) },
            CadCircle c => c with { Center = MirrorPoint(c.Center, a, phi) },
            CadArc arc => arc with
            {
                Center = MirrorPoint(arc.Center, a, phi),
                StartAngle = NormalizeDegrees((2 * phiDegrees) - arc.EndAngle),
                EndAngle = NormalizeDegrees((2 * phiDegrees) - arc.StartAngle),
            },
            CadEllipse el => MirrorEllipse(el, a, phi),
            CadPolyline p => WithVertices(p, p.Vertices.Select(v =>
            {
                var q = MirrorPoint(new CadPoint(v.X, v.Y), a, phi);
                return new CadVertex(q.X, q.Y, -v.Bulge);
            })),
            _ => null,
        };
    }

    private static CadEllipse MirrorEllipse(CadEllipse el, CadPoint axisPoint, double phi)
    {
        var cos2 = Math.Cos(2 * phi);
        var sin2 = Math.Sin(2 * phi);
        var major = new CadPoint(
            (cos2 * el.MajorAxisEnd.X) + (sin2 * el.MajorAxisEnd.Y),
            (sin2 * el.MajorAxisEnd.X) - (cos2 * el.MajorAxisEnd.Y));
        var mirrored = el with { Center = MirrorPoint(el.Center, axisPoint, phi), MajorAxisEnd = major };
        if (el.IsFull)
        {
            return mirrored;
        }

        // Zrcaljenje obrće orijentaciju (b' = -omjer·rot90(a')): parametar t postaje -t, pa luk [t0, t0+s] postaje [-(t0+s), -t0].
        var start = el.StartParameter;
        var end = start + el.SweepRadians;
        return mirrored with { StartParameter = -end, EndParameter = -start };
    }

    private static CadPolyline WithVertices(CadPolyline source, IEnumerable<CadVertex> vertices)
        => new CadPolyline(source.Id, source.Layer, vertices.ToArray(), source.Closed);

    private static CadPoint Shift(CadPoint p, double dx, double dy) => new(p.X + dx, p.Y + dy);

    private static CadPoint RotatePoint(CadPoint p, CadPoint pivot, double radians)
    {
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        var x = p.X - pivot.X;
        var y = p.Y - pivot.Y;
        return new CadPoint(pivot.X + (x * cos) - (y * sin), pivot.Y + (x * sin) + (y * cos));
    }

    private static CadPoint RotateVector(CadPoint v, double radians)
    {
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        return new CadPoint((v.X * cos) - (v.Y * sin), (v.X * sin) + (v.Y * cos));
    }

    private static CadPoint MirrorPoint(CadPoint p, CadPoint axisPoint, double phi)
    {
        var cos2 = Math.Cos(2 * phi);
        var sin2 = Math.Sin(2 * phi);
        var x = p.X - axisPoint.X;
        var y = p.Y - axisPoint.Y;
        return new CadPoint(axisPoint.X + (cos2 * x) + (sin2 * y), axisPoint.Y + (sin2 * x) - (cos2 * y));
    }

    private static double NormalizeDegrees(double degrees)
    {
        var d = degrees % 360.0;
        return d < 0 ? d + 360.0 : d;
    }
}
