namespace Inostvor.Cad;

/// <summary>
/// Modelirani entitet crteža (ADR-048 §4). Nepromjenjiv; <see cref="Id"/> je stabilan interni identitet
/// (NE DXF handle). Dokument dodjeljuje Id pri dodavanju.
/// </summary>
public abstract record CadEntity(int Id, string Layer)
{
    /// <summary>Boja po sloju (zadano): entitet se crta bojom svog sloja.</summary>
    public const int ByLayerColor = 256;

    /// <summary>Tip linije po sloju (zadano).</summary>
    public const string ByLayerLinetype = "ByLayer";

    /// <summary>Debljina po sloju (zadano; DXF kod 370 = -1).</summary>
    public const int ByLayerLineweight = -1;

    /// <summary>ACI boja entiteta (1–255) ili <see cref="ByLayerColor"/> (256, zadano).</summary>
    public int Color { get; init; } = ByLayerColor;

    /// <summary>Tip linije entiteta (Continuous, Dashed, Center, DashDot, Dot) ili <see cref="ByLayerLinetype"/> (zadano).</summary>
    public string Linetype { get; init; } = ByLayerLinetype;

    /// <summary>Mjerilo tipa linije (LTSCALE entiteta); 1 = zadano.</summary>
    public double LinetypeScale { get; init; } = 1.0;

    /// <summary>Debljina linije u stotinkama milimetra ili <see cref="ByLayerLineweight"/> (-1, zadano).</summary>
    public int Lineweight { get; init; } = ByLayerLineweight;

    /// <summary>Naziv tipa kako ga piše DXF (LINE, ARC, CIRCLE, LWPOLYLINE).</summary>
    public abstract string TypeName { get; }

    public abstract CadBounds Bounds { get; }

    /// <summary>Najkraća udaljenost točke od geometrije (linija, ne ispuna).</summary>
    public abstract double DistanceTo(CadPoint point);
}

/// <summary>Dužina.</summary>
public sealed record CadLine(int Id, string Layer, CadPoint Start, CadPoint End) : CadEntity(Id, Layer)
{
    public override string TypeName => "LINE";

    public override CadBounds Bounds
        => new(Math.Min(Start.X, End.X), Math.Min(Start.Y, End.Y), Math.Max(Start.X, End.X), Math.Max(Start.Y, End.Y));

    public override double DistanceTo(CadPoint point) => CadArcMath.DistanceToSegment(Start, End, point);
}

/// <summary>Luk: kutovi u STUPNJEVIMA, suprotno od kazaljke na satu od <see cref="StartAngle"/> do <see cref="EndAngle"/> (DXF).</summary>
public sealed record CadArc(int Id, string Layer, CadPoint Center, double Radius, double StartAngle, double EndAngle) : CadEntity(Id, Layer)
{
    public override string TypeName => "ARC";

    /// <summary>CCW raspon u radijanima, (0, 2π]. Jednaki kutovi daju puni krug (kao u AutoCAD-u).</summary>
    public double SweepRadians
    {
        get
        {
            var d = (EndAngle - StartAngle) % 360.0;
            if (d < 0)
            {
                d += 360.0;
            }

            return (d == 0 ? 360.0 : d) * Math.PI / 180.0;
        }
    }

    private double StartRadians => StartAngle * Math.PI / 180.0;

    public override CadBounds Bounds => CadArcMath.ArcBounds(Center.X, Center.Y, Radius, StartRadians, SweepRadians);

    public override double DistanceTo(CadPoint point)
        => CadArcMath.DistanceToArc(Center.X, Center.Y, Radius, StartRadians, SweepRadians, point);
}

/// <summary>Točka (POINT). Prikaz određuje <see cref="CadPointStyle"/> iz korisničkih postavki; zadano na sloju <see cref="PointLayerName"/>.</summary>
public sealed record CadPointMark(int Id, string Layer, CadPoint Position) : CadEntity(Id, Layer)
{
    /// <summary>Naziv sloja na koji idu nove točke (stvara se pri prvoj naredbi POINT).</summary>
    public const string PointLayerName = "POINTS";

    /// <summary>Boja sloja točaka: narančasta (AutoCAD indeks 30).</summary>
    public const int PointLayerColor = 30;

    /// <summary>Sloj točaka: narančast, zadana debljina linije, vrsta linije Continuous.</summary>
    public static CadLayer PointLayer => new(PointLayerName, PointLayerColor);

    public override string TypeName => "POINT";

    /// <summary>Polovica veličine oznake točke prema trenutnom stilu (uz stil Dot samo mali polumjer).</summary>
    private static double Half(CadPointStyle style) => Math.Max(style.Size, 1e-3) / 2.0;

    /// <summary>Obuhvat oznake točke prema trenutnom stilu (za okvir odabira i zumiranje); bez oznake je to sama točka.</summary>
    public override CadBounds Bounds
    {
        get
        {
            var style = CadPointStyle.Current;
            var h = Half(style);
            var extent = style.Circle || style.Square ? h : style.Shape switch
            {
                CadPointShape.Plus or CadPointShape.Cross => h,
                CadPointShape.Tick => h,
                CadPointShape.Dot => Math.Max(h * 0.15, 1e-3),
                _ => 0.0,
            };
            return new CadBounds(Position.X - extent, Position.Y - extent, Position.X + extent, Position.Y + extent);
        }
    }

    /// <summary>Udaljenost do najbližeg dijela oznake (križ, kružnica, kvadrat...) ili do same točke: klik na bilo koji dio oznake hvata točku.</summary>
    public override double DistanceTo(CadPoint point)
    {
        var style = CadPointStyle.Current;
        var h = Half(style);
        var c = Position;
        var best = Dist(point, c);

        void Seg(CadPoint a, CadPoint b) => best = Math.Min(best, CadArcMath.DistanceToSegment(a, b, point));

        switch (style.Shape)
        {
            case CadPointShape.Plus:
                Seg(new CadPoint(c.X - h, c.Y), new CadPoint(c.X + h, c.Y));
                Seg(new CadPoint(c.X, c.Y - h), new CadPoint(c.X, c.Y + h));
                break;
            case CadPointShape.Cross:
                Seg(new CadPoint(c.X - h, c.Y - h), new CadPoint(c.X + h, c.Y + h));
                Seg(new CadPoint(c.X - h, c.Y + h), new CadPoint(c.X + h, c.Y - h));
                break;
            case CadPointShape.Tick:
                Seg(c, new CadPoint(c.X, c.Y + h));
                break;
            case CadPointShape.Dot:
                best = Math.Max(0.0, best - Math.Max(h * 0.15, 1e-3));
                break;
            default:
                break;
        }

        if (style.Circle)
        {
            best = Math.Min(best, Math.Abs(Dist(point, c) - h));
        }

        if (style.Square)
        {
            var p1 = new CadPoint(c.X - h, c.Y - h);
            var p2 = new CadPoint(c.X + h, c.Y - h);
            var p3 = new CadPoint(c.X + h, c.Y + h);
            var p4 = new CadPoint(c.X - h, c.Y + h);
            Seg(p1, p2);
            Seg(p2, p3);
            Seg(p3, p4);
            Seg(p4, p1);
        }

        return best;
    }

    private static double Dist(CadPoint a, CadPoint b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }
}

/// <summary>Kružnica.</summary>
public sealed record CadCircle(int Id, string Layer, CadPoint Center, double Radius) : CadEntity(Id, Layer)
{
    public override string TypeName => "CIRCLE";

    public override CadBounds Bounds => new(Center.X - Radius, Center.Y - Radius, Center.X + Radius, Center.Y + Radius);

    public override double DistanceTo(CadPoint point)
    {
        var dx = point.X - Center.X;
        var dy = point.Y - Center.Y;
        return Math.Abs(Math.Sqrt((dx * dx) + (dy * dy)) - Radius);
    }
}

/// <summary>Lagana polilinija (2D) sa zaobljenjima (bulge); zatvorena ili otvorena.</summary>
public sealed record CadPolyline(int Id, string Layer, IReadOnlyList<CadVertex> Vertices, bool Closed) : CadEntity(Id, Layer)
{
    /// <summary>Vrhovi. Kopija ulaza, samo za čitanje: izmjena izvorne liste nakon izgradnje ne mijenja entitet.</summary>
    public IReadOnlyList<CadVertex> Vertices { get; } = Array.AsReadOnly(Vertices.ToArray());

    public override string TypeName => "LWPOLYLINE";

    private int SegmentCount => Vertices.Count < 2 ? 0 : (Closed ? Vertices.Count : Vertices.Count - 1);

    private (CadPoint A, CadPoint B, double Bulge) Segment(int i)
    {
        var v1 = Vertices[i];
        var v2 = Vertices[(i + 1) % Vertices.Count];
        return (new CadPoint(v1.X, v1.Y), new CadPoint(v2.X, v2.Y), v1.Bulge);
    }

    public override CadBounds Bounds
    {
        get
        {
            if (Vertices.Count == 0)
            {
                return new CadBounds(0, 0, 0, 0);
            }

            var box = new CadBounds(Vertices[0].X, Vertices[0].Y, Vertices[0].X, Vertices[0].Y);
            foreach (var v in Vertices)
            {
                box = box.Union(new CadBounds(v.X, v.Y, v.X, v.Y));
            }

            for (var i = 0; i < SegmentCount; i++)
            {
                var (a, b, bulge) = Segment(i);
                if (CadArcMath.TryBulgeArc(a, b, bulge, out var cx, out var cy, out var r, out var start, out var sweep))
                {
                    box = box.Union(CadArcMath.ArcBounds(cx, cy, r, start, sweep));
                }
            }

            var half = CadPolylineWidth.MaxWidth(this) / 2;
            return half > 0 ? new CadBounds(box.MinX - half, box.MinY - half, box.MaxX + half, box.MaxY + half) : box;
        }
    }

    public override double DistanceTo(CadPoint point)
    {
        if (Vertices.Count == 0)
        {
            return double.PositiveInfinity;
        }

        if (SegmentCount == 0)
        {
            return Math.Sqrt(((point.X - Vertices[0].X) * (point.X - Vertices[0].X)) + ((point.Y - Vertices[0].Y) * (point.Y - Vertices[0].Y)));
        }

        var best = double.PositiveInfinity;
        var count = SegmentCount;
        if (count < ChunkMinSegments)
        {
            for (var i = 0; i < count; i++)
            {
                best = Math.Min(best, SegmentDistance(i, point));
            }

            return best;
        }

        // Duge polilinije: okviri skupina od ChunkSize segmenata (izgradjeni jednom po instanci; zapis je nepromjenjiv). Skupina cija je okvirna
        // udaljenost veca od trenutno najbolje se preskace; udaljenost do segmenta nikad nije manja od udaljenosti do okvira, pa je rezultat isti.
        var boxes = ChunkBoxes.GetValue(this, static p => p.BuildChunkBoxes());
        var chunks = (count + ChunkSize - 1) / ChunkSize;
        for (var c = 0; c < chunks; c++)
        {
            var o = c * 4;
            var dx = Math.Max(Math.Max(boxes[o] - point.X, point.X - boxes[o + 2]), 0.0);
            var dy = Math.Max(Math.Max(boxes[o + 1] - point.Y, point.Y - boxes[o + 3]), 0.0);
            if ((dx * dx) + (dy * dy) > best * best * (1.0 + 1e-9))
            {
                continue;
            }

            var end = Math.Min(count, (c + 1) * ChunkSize);
            for (var i = c * ChunkSize; i < end; i++)
            {
                best = Math.Min(best, SegmentDistance(i, point));
            }
        }

        return best;
    }

    private const int ChunkSize = 16;
    private const int ChunkMinSegments = 64;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CadPolyline, double[]> ChunkBoxes = new();

    private double SegmentDistance(int i, CadPoint point)
    {
        var (a, b, bulge) = Segment(i);
        return CadArcMath.TryBulgeArc(a, b, bulge, out var cx, out var cy, out var r, out var start, out var sweep)
            ? CadArcMath.DistanceToArc(cx, cy, r, start, sweep, point)
            : CadArcMath.DistanceToSegment(a, b, point);
    }

    private double[] BuildChunkBoxes()
    {
        var count = SegmentCount;
        var chunks = (count + ChunkSize - 1) / ChunkSize;
        var boxes = new double[chunks * 4];
        for (var c = 0; c < chunks; c++)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
            var end = Math.Min(count, (c + 1) * ChunkSize);
            for (var i = c * ChunkSize; i < end; i++)
            {
                var (a, b, bulge) = Segment(i);
                minX = Math.Min(minX, Math.Min(a.X, b.X));
                minY = Math.Min(minY, Math.Min(a.Y, b.Y));
                maxX = Math.Max(maxX, Math.Max(a.X, b.X));
                maxY = Math.Max(maxY, Math.Max(a.Y, b.Y));
                if (CadArcMath.TryBulgeArc(a, b, bulge, out var cx, out var cy, out var r, out var start, out var sweep))
                {
                    var ab = CadArcMath.ArcBounds(cx, cy, r, start, sweep);
                    minX = Math.Min(minX, ab.MinX);
                    minY = Math.Min(minY, ab.MinY);
                    maxX = Math.Max(maxX, ab.MaxX);
                    maxY = Math.Max(maxY, ab.MaxY);
                }
            }

            (boxes[c * 4], boxes[(c * 4) + 1], boxes[(c * 4) + 2], boxes[(c * 4) + 3]) = (minX, minY, maxX, maxY);
        }

        return boxes;
    }
}
