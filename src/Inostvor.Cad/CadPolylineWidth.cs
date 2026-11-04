namespace Inostvor.Cad;

/// <summary>
/// Širina polilinije (PLINE W/H). Svaki segment ima punu početnu i završnu širinu (<see cref="CadVertex.StartWidth"/> /
/// <see cref="CadVertex.EndWidth"/> vrha na kojem segment počinje); širina se linearno mijenja duž segmenta (i duž luka, po kutu).
/// Širina je GEOMETRIJA crteža (kao u AutoCAD-u), a ne debljina linije za ispis i nije rezna putanja: središnja linija ostaje jedina
/// geometrija koju CAM vidi. Ovdje se samo računa popunjeni oblik za prikaz i ispis.
/// </summary>
public static class CadPolylineWidth
{
    private const double Eps = 1e-12;

    /// <summary>Ima li bar jedan segment širinu veću od nule.</summary>
    public static bool HasWidth(CadPolyline polyline)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        var count = SegmentCount(polyline);
        for (var i = 0; i < count; i++)
        {
            var v = polyline.Vertices[i];
            if (v.StartWidth > Eps || v.EndWidth > Eps)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Najveća širina na bilo kojem segmentu (0 ako širine nema).</summary>
    public static double MaxWidth(CadPolyline polyline)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        var max = 0.0;
        var count = SegmentCount(polyline);
        for (var i = 0; i < count; i++)
        {
            var v = polyline.Vertices[i];
            max = Math.Max(max, Math.Max(v.StartWidth, v.EndWidth));
        }

        return max;
    }

    /// <summary>Najmanja i najveća širina na krajevima segmenata; <c>false</c> kad polilinija nema segmenata.</summary>
    public static bool TryRange(CadPolyline polyline, out double min, out double max)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        min = double.PositiveInfinity;
        max = 0;
        var count = SegmentCount(polyline);
        for (var i = 0; i < count; i++)
        {
            var v = polyline.Vertices[i];
            min = Math.Min(min, Math.Max(0, Math.Min(v.StartWidth, v.EndWidth)));
            max = Math.Max(max, Math.Max(v.StartWidth, v.EndWidth));
        }

        if (count == 0)
        {
            min = 0;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Popunjeni oblik široke polilinije kao skup jednostavnih poligona (četverokuti za ravne segmente, trake za lukove, trokuti
    /// koji popunjavaju vanjski klin na spojevima). Prazno kad širine nema. Poligoni se smiju preklapati; svi se crtaju istom bojom.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<CadPoint>> Polygons(CadPolyline polyline, double arcStepRadians = 0.1)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        var result = new List<IReadOnlyList<CadPoint>>();
        if (!HasWidth(polyline))
        {
            return result;
        }

        var n = polyline.Vertices.Count;
        var count = SegmentCount(polyline);
        for (var i = 0; i < count; i++)
        {
            AddSegment(result, polyline, i, Math.Max(arcStepRadians, 0.01));
        }

        var first = polyline.Closed ? 0 : 1;
        var last = polyline.Closed ? n - 1 : n - 2;
        for (var i = first; i <= last; i++)
        {
            AddJoin(result, polyline, i);
        }

        return result;
    }

    private static int SegmentCount(CadPolyline p) => p.Vertices.Count < 2 ? 0 : (p.Closed ? p.Vertices.Count : p.Vertices.Count - 1);

    private static void AddSegment(List<IReadOnlyList<CadPoint>> result, CadPolyline p, int index, double arcStep)
    {
        var n = p.Vertices.Count;
        var v1 = p.Vertices[index];
        var v2 = p.Vertices[(index + 1) % n];
        var sw = Math.Max(v1.StartWidth, 0);
        var ew = Math.Max(v1.EndWidth, 0);
        if (sw <= Eps && ew <= Eps)
        {
            return;
        }

        var a = new CadPoint(v1.X, v1.Y);
        var b = new CadPoint(v2.X, v2.Y);
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var chord = Math.Sqrt((dx * dx) + (dy * dy));
        if (chord < Eps)
        {
            return;
        }

        if (Math.Abs(v1.Bulge) < Eps || !CadArcMath.TryBulgeArc(a, b, v1.Bulge, out var cx, out var cy, out var radius, out var start, out var sweep))
        {
            var nx = -dy / chord;
            var ny = dx / chord;
            result.Add(
            [
                new CadPoint(a.X + (nx * sw / 2), a.Y + (ny * sw / 2)),
                new CadPoint(b.X + (nx * ew / 2), b.Y + (ny * ew / 2)),
                new CadPoint(b.X - (nx * ew / 2), b.Y - (ny * ew / 2)),
                new CadPoint(a.X - (nx * sw / 2), a.Y - (ny * sw / 2)),
            ]);
            return;
        }

        var steps = Math.Max(2, (int)Math.Ceiling(Math.Abs(sweep) / arcStep));
        var outer = new List<CadPoint>(steps + 1);
        var inner = new List<CadPoint>(steps + 1);
        for (var j = 0; j <= steps; j++)
        {
            var t = (double)j / steps;
            var angle = start + (sweep * t);
            var ux = Math.Cos(angle);
            var uy = Math.Sin(angle);
            var half = (sw + ((ew - sw) * t)) / 2;
            outer.Add(new CadPoint(cx + (ux * (radius + half)), cy + (uy * (radius + half))));
            inner.Add(new CadPoint(cx + (ux * Math.Max(radius - half, 0)), cy + (uy * Math.Max(radius - half, 0))));
        }

        inner.Reverse();
        outer.AddRange(inner);
        result.Add(outer);
    }

    /// <summary>Trokuti koji popunjavaju klin na vrhu <paramref name="index"/> (jedan je u preklopu, drugi pokriva vanjsku stranu zavoja).</summary>
    private static void AddJoin(List<IReadOnlyList<CadPoint>> result, CadPolyline p, int index)
    {
        var n = p.Vertices.Count;
        var previous = p.Vertices[(index - 1 + n) % n];
        var vertex = p.Vertices[index];
        var hw1 = Math.Max(previous.EndWidth, 0) / 2;
        var hw2 = Math.Max(vertex.StartWidth, 0) / 2;
        if (hw1 <= Eps && hw2 <= Eps)
        {
            return;
        }

        if (!TryTangent(p, (index - 1 + n) % n, atEnd: true, out var t1) || !TryTangent(p, index, atEnd: false, out var t2))
        {
            return;
        }

        var v = new CadPoint(vertex.X, vertex.Y);
        var n1 = new CadPoint(-t1.Y, t1.X);
        var n2 = new CadPoint(-t2.Y, t2.X);
        result.Add([v, new CadPoint(v.X + (n1.X * hw1), v.Y + (n1.Y * hw1)), new CadPoint(v.X + (n2.X * hw2), v.Y + (n2.Y * hw2))]);
        result.Add([v, new CadPoint(v.X - (n1.X * hw1), v.Y - (n1.Y * hw1)), new CadPoint(v.X - (n2.X * hw2), v.Y - (n2.Y * hw2))]);
    }

    private static bool TryTangent(CadPolyline p, int segment, bool atEnd, out CadPoint tangent)
    {
        var n = p.Vertices.Count;
        var v1 = p.Vertices[segment];
        var v2 = p.Vertices[(segment + 1) % n];
        var a = new CadPoint(v1.X, v1.Y);
        var b = new CadPoint(v2.X, v2.Y);
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var chord = Math.Sqrt((dx * dx) + (dy * dy));
        tangent = default;
        if (chord < Eps)
        {
            return false;
        }

        if (Math.Abs(v1.Bulge) >= Eps && CadArcMath.TryBulgeArc(a, b, v1.Bulge, out _, out _, out _, out var start, out var sweep))
        {
            var angle = atEnd ? start + sweep : start;
            var sign = sweep >= 0 ? 1.0 : -1.0;
            tangent = new CadPoint(-Math.Sin(angle) * sign, Math.Cos(angle) * sign);
            return true;
        }

        tangent = new CadPoint(dx / chord, dy / chord);
        return true;
    }
}
