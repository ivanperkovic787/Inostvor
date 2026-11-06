namespace Inostvor.Cad;

/// <summary>Točka na krivulji i smjer tangente (radijani) u njoj.</summary>
public readonly record struct CadPathSample(CadPoint Point, double TangentRadians);

/// <summary>
/// Krivulja parametrizirana duljinom luka za DIVIDE, MEASURE i ARRAY (path). Točni segmenti: dužina, luk, kružnica, polilinija (bulge).
/// ELIPSA i SPLINE se mjere po gusto uzorkovanoj lomljenoj liniji (elipsa: 1440 uzoraka, spline: uzorci modela), pa je duljina približna
/// (odstupanje reda 1e-5 relativno), a ne analitička.
/// </summary>
public sealed class CadCurvePath
{
    private readonly List<Piece> _pieces = [];
    private readonly List<double> _cumulative = [0];

    private CadCurvePath(bool closed) => Closed = closed;

    /// <summary>Zatvorena krivulja (kružnica, puna elipsa, zatvorena polilinija/spline): zadnja točka se poklapa s prvom.</summary>
    public bool Closed { get; }

    public double Length => _cumulative[^1];

    /// <summary><c>false</c> za nepodržane tipove (točka, kota, ...).</summary>
    public static bool TryCreate(CadEntity entity, out CadCurvePath? path)
    {
        ArgumentNullException.ThrowIfNull(entity);
        path = null;
        CadCurvePath? built = entity switch
        {
            CadLine l => FromLine(l),
            CadArc a => FromArc(a),
            CadCircle c => FromCircle(c),
            CadPolyline p when p.Vertices.Count >= 2 => FromPolyline(p),
            CadEllipse e => FromEllipse(e),
            CadSpline s when CadNurbs.TryValidate(s, out _) => FromSpline(s),
            _ => null,
        };
        if (built is null || !(built.Length > 1e-12))
        {
            return false;
        }

        path = built;
        return true;
    }

    /// <summary>Točka i tangenta na udaljenosti <paramref name="distance"/> od početka (ograničeno na [0, Length]).</summary>
    public CadPathSample At(double distance)
    {
        var d = Math.Clamp(distance, 0, Length);
        var lo = 0;
        var hi = _pieces.Count - 1;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (_cumulative[mid + 1] < d)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        var piece = _pieces[lo];
        return piece.At(d - _cumulative[lo]);
    }

    /// <summary>DIVIDE: <paramref name="segments"/> jednakih dijelova → točke na granicama (otvoreno n−1, zatvoreno n počevši od početka).</summary>
    public IReadOnlyList<CadPathSample> Divide(int segments)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(segments, 2);

        var count = Closed ? segments : segments - 1;
        var first = Closed ? 0 : 1;
        var list = new List<CadPathSample>(count);
        for (var i = 0; i < count; i++)
        {
            list.Add(At(Length * (first + i) / segments));
        }

        return list;
    }

    /// <summary>MEASURE: točke na d, 2d, 3d, ... dok ne prijeđu duljinu (točka na samom kraju se ne postavlja); <paramref name="fromEnd"/> mjeri od kraja (otvorene krivulje; AutoCAD počinje od kraja bližeg kliku).</summary>
    public IReadOnlyList<CadPathSample> Measure(double segmentLength, bool fromEnd = false)
    {
        if (!(segmentLength > 0) || !double.IsFinite(segmentLength))
        {
            throw new ArgumentOutOfRangeException(nameof(segmentLength));
        }

        var list = new List<CadPathSample>();
        for (var i = 1; i * segmentLength < Length - (1e-9 * Math.Max(1, Length)); i++)
        {
            list.Add(At(fromEnd && !Closed ? Length - (i * segmentLength) : i * segmentLength));
        }

        return list;
    }

    private static CadCurvePath FromLine(CadLine l)
    {
        var p = new CadCurvePath(false);
        p.AddLine(l.Start, l.End);
        return p;
    }

    private static CadCurvePath FromArc(CadArc a)
    {
        var p = new CadCurvePath(false);
        p.AddArc(a.Center, a.Radius, a.StartAngle * Math.PI / 180.0, a.SweepRadians);
        return p;
    }

    private static CadCurvePath FromCircle(CadCircle c)
    {
        var p = new CadCurvePath(true);
        p.AddArc(c.Center, c.Radius, 0, 2 * Math.PI);
        return p;
    }

    private static CadCurvePath FromPolyline(CadPolyline poly)
    {
        var p = new CadCurvePath(poly.Closed);
        var segments = poly.Closed ? poly.Vertices.Count : poly.Vertices.Count - 1;
        for (var i = 0; i < segments; i++)
        {
            var v1 = poly.Vertices[i];
            var v2 = poly.Vertices[(i + 1) % poly.Vertices.Count];
            var a = new CadPoint(v1.X, v1.Y);
            var b = new CadPoint(v2.X, v2.Y);
            var bulge = v1.Bulge;
            if (CadArcMath.TryBulgeArc(a, b, bulge, out var cx, out var cy, out var r, out var start, out var sweep))
            {
                // Pozitivan bulge: CCW od a prema b; negativan: CW od a prema b (isti krug, obrnut smjer prolaza).
                if (bulge > 0)
                {
                    p.AddArc(new CadPoint(cx, cy), r, start, sweep);
                }
                else
                {
                    p.AddArc(new CadPoint(cx, cy), r, start + sweep, -sweep);
                }
            }
            else
            {
                p.AddLine(a, b);
            }
        }

        return p;
    }

    private static CadCurvePath FromEllipse(CadEllipse e)
    {
        var p = new CadCurvePath(e.IsFull);
        const int N = 1440;
        var prev = e.PointAt(e.StartParameter);
        for (var i = 1; i <= N; i++)
        {
            var next = e.PointAt(e.StartParameter + (e.SweepRadians * i / N));
            p.AddLine(prev, next);
            prev = next;
        }

        return p;
    }

    private static CadCurvePath FromSpline(CadSpline s)
    {
        var samples = CadSplineOps.SampleWithParams(s);
        var p = new CadCurvePath(s.Closed);
        for (var i = 1; i < samples.Count; i++)
        {
            if (Dist(samples[i - 1].P, samples[i].P) > 1e-12)
            {
                p.AddLine(samples[i - 1].P, samples[i].P);
            }
        }

        return p;
    }

    private void AddLine(CadPoint a, CadPoint b)
    {
        var len = Dist(a, b);
        if (len <= 1e-12)
        {
            return;
        }

        Add(new Piece(len, t => new CadPathSample(new CadPoint(a.X + ((b.X - a.X) * t / len), a.Y + ((b.Y - a.Y) * t / len)), Math.Atan2(b.Y - a.Y, b.X - a.X))));
    }

    /// <summary>Luk: početni kut i raspon u radijanima; negativan raspon = prolaz u smjeru kazaljke na satu od <paramref name="start"/>.</summary>
    private void AddArc(CadPoint c, double r, double start, double sweep)
    {
        var len = r * Math.Abs(sweep);
        if (len <= 1e-12)
        {
            return;
        }

        var sign = Math.Sign(sweep);
        Add(new Piece(len, t =>
        {
            var ang = start + (sign * t / r);
            return new CadPathSample(new CadPoint(c.X + (r * Math.Cos(ang)), c.Y + (r * Math.Sin(ang))), ang + (sign * Math.PI / 2));
        }));
    }

    private void Add(Piece piece)
    {
        _pieces.Add(piece);
        _cumulative.Add(_cumulative[^1] + piece.Length);
    }

    private static double Dist(CadPoint a, CadPoint b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    private sealed record Piece(double Length, Func<double, CadPathSample> AtLocal)
    {
        public CadPathSample At(double t) => AtLocal(Math.Clamp(t, 0, Length));
    }
}
