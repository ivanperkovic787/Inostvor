namespace Inostvor.Cad;

/// <summary>
/// Geometrijske izmjene entiteta za naredbe MOVE, COPY, ROTATE i MIRROR. Čiste funkcije: vraćaju NOVI entitet (isti Id i sloj) ili
/// <c>null</c> kad tip nije podržan. Kutovi lukova su u stupnjevima, kao u modelu.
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
            CadPointMark pm => pm with { Position = Shift(pm.Position, dx, dy) },
            CadArc a => a with { Center = Shift(a.Center, dx, dy) },
            CadEllipse el => el with { Center = Shift(el.Center, dx, dy) },
            CadSpline sp => MapSpline(sp, p => Shift(p, dx, dy), 1),
            CadPolyline p => WithVertices(p, p.Vertices.Select(v => v with { X = v.X + dx, Y = v.Y + dy })),
            CadDimension dim => dim with
            {
                P1 = Shift(dim.P1, dx, dy),
                P2 = Shift(dim.P2, dx, dy),
                P3 = Shift(dim.P3, dx, dy),
                P4 = Shift(dim.P4, dx, dy),
                TextPosition = dim.TextPosition is { } t ? Shift(t, dx, dy) : null,
            },
            CadBlock block => block.Map(p => Shift(p, dx, dy)),
            CadVectorTextObject vt => vt.Map(p => Shift(p, dx, dy)),
            CadConstructionLine guide => guide with { Origin = Shift(guide.Origin, dx, dy) },
            CadInsert insert => insert with { Insertion = Shift(insert.Insertion, dx, dy) },
            CadText text => text with { Insertion = Shift(text.Insertion, dx, dy) },
            _ => null,
        };
    }

    /// <summary>
    /// Jednoliko mjerilo oko <paramref name="basePoint"/> s faktorom <paramref name="factor"/> (veći od nule). Kota se skalira geometrijski,
    /// a izmjereni iznos prati novu geometriju (osim ako je tekst ručno zadan).
    /// </summary>
    public static CadEntity? Scale(CadEntity entity, CadPoint basePoint, double factor)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (!(factor > 0) || !double.IsFinite(factor))
        {
            return null;
        }

        CadPoint S(CadPoint p) => new(basePoint.X + ((p.X - basePoint.X) * factor), basePoint.Y + ((p.Y - basePoint.Y) * factor));
        return entity switch
        {
            CadLine l => l with { Start = S(l.Start), End = S(l.End) },
            CadCircle c => c with { Center = S(c.Center), Radius = c.Radius * factor },
            CadPointMark pm => pm with { Position = S(pm.Position) },
            CadArc a => a with { Center = S(a.Center), Radius = a.Radius * factor },
            CadEllipse el => el with
            {
                Center = S(el.Center),
                MajorAxisEnd = new CadPoint(el.MajorAxisEnd.X * factor, el.MajorAxisEnd.Y * factor),
            },
            CadSpline sp => MapSpline(sp, S, factor),
            CadPolyline p => WithVertices(p, p.Vertices.Select(v =>
            {
                var q = S(new CadPoint(v.X, v.Y));
                return v with { X = q.X, Y = q.Y, StartWidth = v.StartWidth * factor, EndWidth = v.EndWidth * factor };
            })),
            CadDimension dim => dim with
            {
                P1 = S(dim.P1),
                P2 = S(dim.P2),
                P3 = S(dim.P3),
                P4 = S(dim.P4),
                LineStart = dim.LineStart * factor,
                TextPosition = dim.TextPosition is { } t ? S(t) : null,
            },
            CadBlock block => block.Map(S),
            CadVectorTextObject vt => vt.Map(S),
            CadConstructionLine guide => guide with { Origin = S(guide.Origin) },
            CadInsert insert => insert with { Insertion = S(insert.Insertion), Scale = insert.Scale * factor },
            CadText text => text with { Insertion = S(text.Insertion), Height = text.Height * factor, BoxWidth = text.BoxWidth * factor },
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
            CadPointMark pm => pm with { Position = RotatePoint(pm.Position, pivot, radians) },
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
            CadSpline sp => MapSpline(sp, p => RotatePoint(p, pivot, radians), 1),
            CadPolyline p => WithVertices(p, p.Vertices.Select(v =>
            {
                var q = RotatePoint(new CadPoint(v.X, v.Y), pivot, radians);
                return v with { X = q.X, Y = q.Y };
            })),
            CadDimension { Kind: CadDimKind.Ordinate } => null, // ordinatna kota mjeri u osima crteža: zakretanjem gubi značenje
            CadDimension dim => dim with
            {
                P1 = RotatePoint(dim.P1, pivot, radians),
                P2 = RotatePoint(dim.P2, pivot, radians),
                P3 = RotatePoint(dim.P3, pivot, radians),
                P4 = RotatePoint(dim.P4, pivot, radians),
                Rotation = NormalizeDegrees(dim.Rotation + degrees),
                TextPosition = dim.TextPosition is { } t ? RotatePoint(t, pivot, radians) : null,
            },
            CadBlock block => block.Map(p => RotatePoint(p, pivot, radians)),
            CadVectorTextObject vt => vt.Map(p => RotatePoint(p, pivot, radians)),
            CadConstructionLine guide => guide with { Origin = RotatePoint(guide.Origin, pivot, radians), Direction = RotateVector(guide.Unit, radians) },
            CadInsert insert => insert with { Insertion = RotatePoint(insert.Insertion, pivot, radians), RotationDegrees = NormalizeDegrees(insert.RotationDegrees + degrees) },
            CadText text => text with { Insertion = RotatePoint(text.Insertion, pivot, radians), RotationDegrees = NormalizeDegrees(text.RotationDegrees + degrees) },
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
            CadPointMark pm => pm with { Position = MirrorPoint(pm.Position, a, phi) },
            CadArc arc => arc with
            {
                Center = MirrorPoint(arc.Center, a, phi),
                StartAngle = NormalizeDegrees((2 * phiDegrees) - arc.EndAngle),
                EndAngle = NormalizeDegrees((2 * phiDegrees) - arc.StartAngle),
            },
            CadEllipse el => MirrorEllipse(el, a, phi),
            CadSpline sp => MapSpline(sp, p => MirrorPoint(p, a, phi), 1),
            CadPolyline p => WithVertices(p, p.Vertices.Select(v =>
            {
                var q = MirrorPoint(new CadPoint(v.X, v.Y), a, phi);
                return v with { X = q.X, Y = q.Y, Bulge = -v.Bulge };
            })),
            CadDimension { Kind: CadDimKind.Ordinate } => null,
            CadDimension dim => dim with
            {
                P1 = MirrorPoint(dim.P1, a, phi),
                P2 = MirrorPoint(dim.P2, a, phi),
                P3 = MirrorPoint(dim.P3, a, phi),
                P4 = MirrorPoint(dim.P4, a, phi),
                Rotation = NormalizeDegrees((2 * phiDegrees) - dim.Rotation),
                TextPosition = dim.TextPosition is { } t ? MirrorPoint(t, a, phi) : null,
            },
            CadBlock block => block.Map(p => MirrorPoint(p, a, phi)),
            CadVectorTextObject vt => vt.Map(p => MirrorPoint(p, a, phi)),
            CadText text => text with { Insertion = MirrorPoint(text.Insertion, a, phi) }, // kao MIRRTEXT=0: tekst ostaje čitljiv
            CadInsert insert => insert.MirrorAbout(a, phi),
            CadConstructionLine guide => guide with
            {
                Origin = MirrorPoint(guide.Origin, a, phi),
                Direction = new CadPoint((Math.Cos(2 * phi) * guide.Unit.X) + (Math.Sin(2 * phi) * guide.Unit.Y), (Math.Sin(2 * phi) * guide.Unit.X) - (Math.Cos(2 * phi) * guide.Unit.Y)),
            },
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

    /// <summary>Slični preslikaj (pomak, mjerilo, rotacija, zrcaljenje): kontrolne točke i aproksimacija se preslikaju, čvorovi i težine ostaju.</summary>
    private static CadSpline MapSpline(CadSpline source, Func<CadPoint, CadPoint> map, double scale)
        => CadEntityStyle.CopyFrom(
            new CadSpline(
                source.Id,
                source.Layer,
                source.Degree,
                source.Knots,
                [.. source.ControlPoints.Select(map)],
                source.Weights,
                source.Closed,
                [.. source.Approximation.Select(map)],
                source.Tolerance * scale,
                source.Periodic),
            source);

    private static CadPolyline WithVertices(CadPolyline source, IEnumerable<CadVertex> vertices)
        => CadEntityStyle.CopyFrom(new CadPolyline(source.Id, source.Layer, vertices.ToArray(), source.Closed), source);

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
