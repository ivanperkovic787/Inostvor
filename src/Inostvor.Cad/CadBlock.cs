namespace Inostvor.Cad;

/// <summary>Vrsta bloka nastalog razbijanjem kote (EXPLODE).</summary>
public enum CadBlockKind
{
    /// <summary>Tekst kote: skup poteza vektorskog fonta; drugi EXPLODE ga razbija u linije.</summary>
    Text,

    /// <summary>Strelica kote (obris i ispuna); ostaje blok i pri daljnjem EXPLODE-u.</summary>
    Arrow,

    /// <summary>Šrafura (HATCH): paralelne dužine unutar odabranih zatvorenih kontura; EXPLODE ih razbija u dužine.</summary>
    Hatch,
}

/// <summary>
/// Blok: skup poteza (otvorenih polilinija) koji se ponaša kao jedan objekt (odabir, pomak, brisanje). Nastaje razbijanjem kote:
/// tekst i strelice kote postaju blokove, a kotne i pomoćne linije obične dužine i lukovi. Tekst-blok se drugim EXPLODE-om razbija
/// u dužine; strelica ostaje blok sa svojom ispunom.
/// </summary>
public sealed record CadBlock(
    int Id, string Layer, CadBlockKind Kind, IReadOnlyList<IReadOnlyList<CadPoint>> Strokes, CadHatchDefinition? Hatch = null) : CadEntity(Id, Layer)
{
    public override string TypeName => "BLOCK";

    /// <summary>Tekst-blok se može dalje razbiti na dužine; strelica ne.</summary>
    public bool CanExplode => Kind is CadBlockKind.Text or CadBlockKind.Hatch;

    public override CadBounds Bounds
    {
        get
        {
            var any = false;
            double minX = 0, minY = 0, maxX = 0, maxY = 0;
            foreach (var stroke in Strokes)
            {
                foreach (var p in stroke)
                {
                    if (!any)
                    {
                        (minX, minY, maxX, maxY) = (p.X, p.Y, p.X, p.Y);
                        any = true;
                        continue;
                    }

                    minX = Math.Min(minX, p.X);
                    minY = Math.Min(minY, p.Y);
                    maxX = Math.Max(maxX, p.X);
                    maxY = Math.Max(maxY, p.Y);
                }
            }

            return new CadBounds(minX, minY, maxX, maxY);
        }
    }

    // Okviri poteza (minX, minY, maxX, maxY po potezu), izgradjeni jednom po instanci (blok je nepromjenjiv): udaljenost tocke do segmenta nikad nije
    // manja od udaljenosti do okvira poteza, pa se potez cija je okvirna udaljenost veca od trenutno najbolje preskace bez promjene rezultata.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CadBlock, double[]> StrokeBoxes = new();

    private static double[] BuildStrokeBoxes(CadBlock block)
    {
        var boxes = new double[block.Strokes.Count * 4];
        for (var s = 0; s < block.Strokes.Count; s++)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
            foreach (var p in block.Strokes[s])
            {
                minX = Math.Min(minX, p.X);
                minY = Math.Min(minY, p.Y);
                maxX = Math.Max(maxX, p.X);
                maxY = Math.Max(maxY, p.Y);
            }

            boxes[s * 4] = minX;
            boxes[(s * 4) + 1] = minY;
            boxes[(s * 4) + 2] = maxX;
            boxes[(s * 4) + 3] = maxY;
        }

        return boxes;
    }

    public override double DistanceTo(CadPoint point)
    {
        var boxes = StrokeBoxes.GetValue(this, static b => BuildStrokeBoxes(b));
        var best = double.PositiveInfinity;
        for (var s = 0; s < Strokes.Count; s++)
        {
            var o = s * 4;
            var dx = Math.Max(Math.Max(boxes[o] - point.X, point.X - boxes[o + 2]), 0.0);
            var dy = Math.Max(Math.Max(boxes[o + 1] - point.Y, point.Y - boxes[o + 3]), 0.0);
            if ((dx * dx) + (dy * dy) > best * best * (1.0 + 1e-9))
            {
                continue;
            }

            var stroke = Strokes[s];
            for (var i = 1; i < stroke.Count; i++)
            {
                best = Math.Min(best, CadArcMath.DistanceToSegment(stroke[i - 1], stroke[i], point));
            }
        }

        return best;
    }

    /// <summary>Kopija s preslikanim potezima (pomak, zakret, zrcaljenje).</summary>
    public CadBlock Map(Func<CadPoint, CadPoint> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        return this with
        {
            Strokes = [.. Strokes.Select(s => (IReadOnlyList<CadPoint>)[.. s.Select(transform)])],
            Hatch = Hatch?.Map(transform),
        };
    }

    /// <summary>
    /// Potezi kao polilinije (za razbijanje tekst-bloka): jedan potez = jedna polilinija, a potez kojem se početak i kraj podudaraju
    /// postaje ZATVORENA polilinija (slova ostaju zatvorene konture, ne hrpa dužina). Id je 0 (dodjeljuje ga dokument).
    /// </summary>
    public IReadOnlyList<CadEntity> ToLines(string layer)
    {
        var result = new List<CadEntity>();
        foreach (var stroke in Strokes)
        {
            var points = new List<CadPoint>(stroke.Count);
            foreach (var p in stroke)
            {
                if (points.Count == 0 || Math.Abs(p.X - points[^1].X) > 1e-12 || Math.Abs(p.Y - points[^1].Y) > 1e-12)
                {
                    points.Add(p);
                }
            }

            var closed = points.Count > 2
                && Math.Abs(points[0].X - points[^1].X) <= 1e-12
                && Math.Abs(points[0].Y - points[^1].Y) <= 1e-12;
            if (closed)
            {
                points.RemoveAt(points.Count - 1);
            }

            if (points.Count >= 2)
            {
                result.Add(new CadPolyline(0, layer, [.. points.Select(p => new CadVertex(p.X, p.Y, 0.0))], closed));
            }
        }

        return result;
    }
}

/// <summary>Razbijanje (EXPLODE): kota → dužine, lukovi i blokovi; tekst-blok → dužine. Rezultat ide na zadani (trenutni) sloj.</summary>
public static class CadExplode
{
    /// <summary>
    /// Entiteti nastali razbijanjem ili <c>null</c> kad se entitet ne može razbiti. Kota daje dužine i lukove (kotne i pomoćne
    /// linije, kotni luk), po jedan blok za svaku strelicu i jedan blok za tekst; tekst-blok daje dužine.
    /// </summary>
    public static IReadOnlyList<CadEntity>? Of(CadEntity entity, string layer)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentException.ThrowIfNullOrWhiteSpace(layer);
        switch (entity)
        {
            case CadDimension dim:
            {
                var picture = CadDimGeometry.Build(dim);
                var result = new List<CadEntity>();
                for (var i = 0; i < picture.BodyLineCount; i++)
                {
                    var poly = picture.Lines[i];
                    for (var k = 1; k < poly.Count; k++)
                    {
                        result.Add(new CadLine(0, layer, poly[k - 1], poly[k]));
                    }
                }

                foreach (var arc in picture.Arcs)
                {
                    result.Add(new CadArc(0, layer, arc.Center, arc.Radius, ToDegrees(arc.StartRadians), ToDegrees(arc.StartRadians + arc.SweepRadians)));
                }

                foreach (var arrow in picture.Arrows)
                {
                    result.Add(new CadBlock(0, layer, CadBlockKind.Arrow, arrow));
                }

                if (picture.TextStrokes.Count > 0)
                {
                    result.Add(new CadBlock(0, layer, CadBlockKind.Text, picture.TextStrokes));
                }

                return result;
            }

            case CadBlock { CanExplode: true } block:
                return block.ToLines(layer);

            case CadVectorTextObject vectorText:
            {
                var contours = vectorText.ToPolylines(layer);
                return contours.Count > 0 ? contours : null;
            }

            case CadText text:
            {
                var letters = text.ToPolylines(layer);
                return letters.Count > 0 ? letters : null;
            }

            case CadInsert insert:
            {
                // Kao u AutoCAD-u: entiteti bloka zadržavaju svoje slojeve (osim sloja 0 koji preuzima sloj umetanja).
                var parts = insert.Explode();
                if (parts.Count == 0)
                {
                    return null;
                }

                var placed = new List<CadEntity>(parts.Count);
                foreach (var part in parts)
                {
                    placed.Add(string.Equals(part.Layer, CadDocument.DefaultLayerName, StringComparison.Ordinal) ? part with { Layer = insert.Layer } : part);
                }

                return placed;
            }

            case CadPolyline poly:
                return ExplodePolyline(poly);

            default:
                return null;
        }
    }

    // Kao u AutoCAD-u: polilinija (i pravokutnik) postaje dužine i lukovi (zaobljeni segmenti), na ISTOM sloju.
    private static List<CadEntity>? ExplodePolyline(CadPolyline poly)
    {
        var v = poly.Vertices;
        var count = v.Count;
        var segments = count < 2 ? 0 : (poly.Closed ? count : count - 1);
        if (segments == 0)
        {
            return null;
        }

        var result = new List<CadEntity>();
        for (var i = 0; i < segments; i++)
        {
            var a = v[i];
            var b = v[(i + 1) % count];
            var p = new CadPoint(a.X, a.Y);
            var q = new CadPoint(b.X, b.Y);
            if (Math.Abs(a.Bulge) < 1e-12)
            {
                result.Add(new CadLine(0, poly.Layer, p, q));
                continue;
            }

            // Negativan bulge = luk u smjeru kazaljke: isti luk suprotno orijentiran (od q do p) je suprotno od kazaljke.
            var bulge = Math.Abs(a.Bulge);
            var from = a.Bulge > 0 ? p : q;
            var to = a.Bulge > 0 ? q : p;
            var dx = to.X - from.X;
            var dy = to.Y - from.Y;
            var chord = Math.Sqrt((dx * dx) + (dy * dy));
            if (chord < 1e-12)
            {
                continue;
            }

            var theta = 4.0 * Math.Atan(bulge);
            var radius = chord / (2.0 * Math.Sin(theta / 2.0));
            var offset = chord / 2.0 / Math.Tan(theta / 2.0);
            var center = new CadPoint(
                ((from.X + to.X) / 2.0) + (-dy / chord * offset),
                ((from.Y + to.Y) / 2.0) + (dx / chord * offset));
            result.Add(new CadArc(0, poly.Layer, center, Math.Abs(radius), ToDegrees(Math.Atan2(from.Y - center.Y, from.X - center.X)), ToDegrees(Math.Atan2(to.Y - center.Y, to.X - center.X))));
        }

        return result.Count > 0 ? result : null;
    }

    private static double ToDegrees(double radians)
    {
        var d = radians * 180.0 / Math.PI % 360.0;
        return d < 0 ? d + 360.0 : d;
    }
}
