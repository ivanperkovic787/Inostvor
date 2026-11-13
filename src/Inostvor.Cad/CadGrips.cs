namespace Inostvor.Cad;

/// <summary>
/// Gripovi (kao u AutoCAD-u): točke odabranog entiteta koje se povlačenjem rastežu. Redoslijed gripova za isti tip entiteta je stalan,
/// pa indeks opisuje značajku. LINE: početak, kraj, sredina (pomak) · CIRCLE: središte (pomak), 4 kvadranta (polumjer) ·
/// ARC: središte (pomak), početak, kraj (kut), sredina (polumjer) · LWPOLYLINE: vrhovi, pa sredine segmenata (pomak segmenta) ·
/// ELLIPSE: središte (pomak) · SPLINE: kontrolne točke (pomak točke) · DIMENSION: tekst (položaj teksta), točka kotne linije, ishodišta P1/P2 (kod linearne i poravnate),
/// kod polumjera i početak kotne linije.
/// </summary>
public static class CadGrips
{
    /// <summary>Položaji gripova entiteta; prazno kad ih entitet nema.</summary>
    public static IReadOnlyList<CadPoint> Of(CadEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return [.. Build(entity).Select(g => g.Position)];
    }

    /// <summary>
    /// Entitet nakon povlačenja grypa <paramref name="index"/> na <paramref name="target"/>; <c>null</c> kad grip ne postoji ili je rezultat
    /// neispravan (npr. polumjer nula). Id i sloj ostaju isti.
    /// </summary>
    public static CadEntity? Stretch(CadEntity entity, int index, CadPoint target)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var grips = Build(entity);
        if (index < 0 || index >= grips.Count || !double.IsFinite(target.X) || !double.IsFinite(target.Y))
        {
            return null;
        }

        return grips[index].Apply(target);
    }

    /// <summary>Položaj grypa <paramref name="index"/> ili <c>null</c> kad grip ne postoji.</summary>
    public static CadPoint? GripPosition(CadEntity entity, int index)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var grips = Build(entity);
        return index >= 0 && index < grips.Count ? grips[index].Position : null;
    }

    /// <summary>
    /// Točno postavljanje upisanom točkom (X,Y · @dX,dY): Vector Text se cijeli pomiče tako da odabrani grip padne točno na zadanu točku
    /// (umjesto mjerila/rastezanja). Za ostale entitete <c>null</c> (vrijedi običan <see cref="Stretch"/>).
    /// </summary>
    public static CadEntity? PlaceByGrip(CadEntity entity, int index, CadPoint target)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (entity is not CadVectorTextObject text || GripPosition(entity, index) is not { } grip
            || !double.IsFinite(target.X) || !double.IsFinite(target.Y))
        {
            return null;
        }

        var dx = target.X - grip.X;
        var dy = target.Y - grip.Y;
        return text.Map(p => new CadPoint(p.X + dx, p.Y + dy));
    }

    private sealed record Grip(CadPoint Position, Func<CadPoint, CadEntity?> Apply);

    private static List<Grip> Build(CadEntity entity) => entity switch
    {
        CadLine line => BuildLine(line),
        CadCircle circle => BuildCircle(circle),
        CadPointMark mark => [new Grip(mark.Position, p => mark with { Position = p })],
        CadConstructionLine guide => [new Grip(guide.Origin, p => guide with { Origin = p })],
        CadText text => [new Grip(text.Insertion, p => text with { Insertion = p })],
        CadInsert insert => [new Grip(insert.Insertion, p => insert with { Insertion = p })],
        CadArc arc => BuildArc(arc),
        CadPolyline poly => BuildPolyline(poly),
        CadEllipse ellipse => [new Grip(ellipse.Center, p => Shift(ellipse, ellipse.Center, p))],
        CadSpline { Periodic: false } spline => BuildSpline(spline),
        CadDimension dim => BuildDimension(dim),
        CadVectorTextObject text => BuildVectorText(text),
        _ => [],
    };

    /// <summary>
    /// VTEXT: 9 gripova na okviru teksta (u njegovu lokalnom okviru, pa okvir slijedi zakret). Indeksi: 0–3 kutovi (donji lijevi, donji desni,
    /// gornji desni, gornji lijevi) — proporcionalno mjerilo oko nasuprotnog kuta; 4–7 sredine stranica (dolje, desno, gore, lijevo) — rastezanje
    /// po jednoj osi oko nasuprotne stranice; 8 sredina — pomak cijelog teksta. Tekst ostaje ponovno izgradiv jer se mijenja samo okvir.
    /// </summary>
    private static List<Grip> BuildVectorText(CadVectorTextObject text)
    {
        var det = (text.AxisX.X * text.AxisY.Y) - (text.AxisX.Y * text.AxisY.X);
        if (!double.IsFinite(det) || Math.Abs(det) < 1e-12)
        {
            return [];
        }

        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        foreach (var contour in text.Contours)
        {
            foreach (var p in contour)
            {
                var dx = p.X - text.Origin.X;
                var dy = p.Y - text.Origin.Y;
                var lx = ((dx * text.AxisY.Y) - (dy * text.AxisY.X)) / det;
                var ly = ((dy * text.AxisX.X) - (dx * text.AxisX.Y)) / det;
                minX = Math.Min(minX, lx);
                minY = Math.Min(minY, ly);
                maxX = Math.Max(maxX, lx);
                maxY = Math.Max(maxY, ly);
            }
        }

        if (!double.IsFinite(minX) || !double.IsFinite(maxX))
        {
            return [];
        }

        var mx = (minX + maxX) / 2;
        var my = (minY + maxY) / 2;
        CadPoint[] corners = [text.ToWorld(new(minX, minY)), text.ToWorld(new(maxX, minY)), text.ToWorld(new(maxX, maxY)), text.ToWorld(new(minX, maxY))];
        CadPoint[] sides = [text.ToWorld(new(mx, minY)), text.ToWorld(new(maxX, my)), text.ToWorld(new(mx, maxY)), text.ToWorld(new(minX, my))];
        var grips = new List<Grip>();
        for (var i = 0; i < 4; i++)
        {
            var grip = corners[i];
            var opposite = corners[(i + 2) % 4];
            grips.Add(new Grip(grip, p => ScaleVectorText(text, opposite, grip, p, alongAxis: false)));
        }

        for (var i = 0; i < 4; i++)
        {
            var grip = sides[i];
            var opposite = sides[(i + 2) % 4];
            grips.Add(new Grip(grip, p => ScaleVectorText(text, opposite, grip, p, alongAxis: true)));
        }

        var center = text.ToWorld(new CadPoint(mx, my));
        grips.Add(new Grip(center, p => Shift(text, center, p)));
        return grips;
    }

    private static CadVectorTextObject? ScaleVectorText(CadVectorTextObject text, CadPoint opposite, CadPoint grip, CadPoint target, bool alongAxis)
    {
        var gx = grip.X - opposite.X;
        var gy = grip.Y - opposite.Y;
        var length2 = (gx * gx) + (gy * gy);
        if (length2 < 1e-18)
        {
            return null;
        }

        var factor = (((target.X - opposite.X) * gx) + ((target.Y - opposite.Y) * gy)) / length2;
        if (!double.IsFinite(factor) || factor < 1e-6)
        {
            return null;
        }

        if (!alongAxis)
        {
            return text.Map(p => new CadPoint(opposite.X + ((p.X - opposite.X) * factor), opposite.Y + ((p.Y - opposite.Y) * factor)));
        }

        var length = Math.Sqrt(length2);
        var ux = gx / length;
        var uy = gy / length;
        return text.Map(p =>
        {
            var along = ((p.X - opposite.X) * ux) + ((p.Y - opposite.Y) * uy);
            var extra = (factor - 1.0) * along;
            return new CadPoint(p.X + (extra * ux), p.Y + (extra * uy));
        });
    }

    /// <summary>Kutovi crtkanog okvira (Bounding Box) Vector Texta u svijetu, redom; prazno za ostale entitete.</summary>
    public static IReadOnlyList<CadPoint> BoundingFrame(CadEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return entity is CadVectorTextObject text ? [.. BuildVectorText(text).Take(4).Select(g => g.Position)] : [];
    }

    /// <summary>
    /// SPLINE: grip na svakoj kontrolnoj točki (vrhu kontrolnog poligona); povlačenje je pomiče, a krivulja se preračunava. Kod zatvorenog
    /// splinea čiji se prva i zadnja kontrolna točka poklapaju, pomiču se obje zajedno da zatvorenost ostane.
    /// </summary>
    private static List<Grip> BuildSpline(CadSpline spline)
    {
        const int maxGrips = 500;
        var grips = new List<Grip>();
        var points = spline.ControlPoints;
        var count = points.Count;
        if (count < 2 || count > maxGrips)
        {
            return grips;
        }

        var ring = spline.Closed && Distance(points[0], points[count - 1]) < 1e-9;
        for (var i = 0; i < count; i++)
        {
            var index = i;
            grips.Add(new Grip(points[i], p =>
            {
                var moved = points.ToArray();
                moved[index] = p;
                if (ring && (index == 0 || index == count - 1))
                {
                    moved[0] = p;
                    moved[count - 1] = p;
                }

                return CadNurbs.WithControl(spline, moved);
            }));
        }

        return grips;
    }

    private static CadEntity? Shift(CadEntity entity, CadPoint from, CadPoint to)
        => CadTransforms.Move(entity, to.X - from.X, to.Y - from.Y);

    private static List<Grip> BuildLine(CadLine line)
    {
        var mid = new CadPoint((line.Start.X + line.End.X) / 2, (line.Start.Y + line.End.Y) / 2);
        return
        [
            new Grip(line.Start, p => line with { Start = p }),
            new Grip(line.End, p => line with { End = p }),
            new Grip(mid, p => Shift(line, mid, p)),
        ];
    }

    private static List<Grip> BuildCircle(CadCircle circle)
    {
        var grips = new List<Grip> { new(circle.Center, p => Shift(circle, circle.Center, p)) };
        foreach (var point in CadKeyPoints.Of(circle).Skip(1))
        {
            grips.Add(new Grip(point, p => Distance(circle.Center, p) is var r && r > 0 ? circle with { Radius = r } : null));
        }

        return grips;
    }

    private static List<Grip> BuildArc(CadArc arc)
    {
        var keys = CadKeyPoints.Of(arc);
        return
        [
            new Grip(keys[0], p => Shift(arc, arc.Center, p)),
            new Grip(keys[1], p => arc with { StartAngle = AngleDegrees(arc.Center, p) }),
            new Grip(keys[2], p => arc with { EndAngle = AngleDegrees(arc.Center, p) }),
            new Grip(keys[3], p => Distance(arc.Center, p) is var r && r > 0 ? arc with { Radius = r } : null),
        ];
    }

    private static List<Grip> BuildPolyline(CadPolyline poly)
    {
        var grips = new List<Grip>();
        var count = poly.Vertices.Count;
        for (var i = 0; i < count; i++)
        {
            var index = i;
            grips.Add(new Grip(new CadPoint(poly.Vertices[i].X, poly.Vertices[i].Y), p => WithVertices(poly, [index], p.X - poly.Vertices[index].X, p.Y - poly.Vertices[index].Y)));
        }

        var segments = count < 2 ? 0 : (poly.Closed ? count : count - 1);
        for (var i = 0; i < segments; i++)
        {
            var a = i;
            var b = (i + 1) % count;
            var mid = new CadPoint((poly.Vertices[a].X + poly.Vertices[b].X) / 2, (poly.Vertices[a].Y + poly.Vertices[b].Y) / 2);
            grips.Add(new Grip(mid, p => WithVertices(poly, [a, b], p.X - mid.X, p.Y - mid.Y)));
        }

        return grips;
    }

    private static CadPolyline WithVertices(CadPolyline poly, int[] indices, double dx, double dy)
    {
        var vertices = poly.Vertices.ToArray();
        foreach (var i in indices)
        {
            vertices[i] = vertices[i] with { X = vertices[i].X + dx, Y = vertices[i].Y + dy };
        }

        return CadEntityStyle.CopyFrom(new CadPolyline(poly.Id, poly.Layer, vertices, poly.Closed), poly);
    }

    private static List<Grip> BuildDimension(CadDimension dim)
    {
        var picture = CadDimGeometry.Build(dim);
        var grips = new List<Grip> { new(picture.TextCenter, p => dim with { TextPosition = p }) };
        switch (dim.Kind)
        {
            case CadDimKind.Linear:
            case CadDimKind.Aligned:
            {
                // Grip kotne linije stoji na njenom početku (okomita projekcija P1), a ne na P3: P3 je proizvoljna točka linije pa bi grip
                // "lutao" kad se pomakne druga točka kote.
                var angle = dim.Kind == CadDimKind.Linear
                    ? dim.Rotation * Math.PI / 180.0
                    : Math.Atan2(dim.P2.Y - dim.P1.Y, dim.P2.X - dim.P1.X);
                var nx = -Math.Sin(angle);
                var ny = Math.Cos(angle);
                var shift = ((dim.P3.X - dim.P1.X) * nx) + ((dim.P3.Y - dim.P1.Y) * ny);
                grips.Add(new Grip(new CadPoint(dim.P1.X + (nx * shift), dim.P1.Y + (ny * shift)), p => dim with { P3 = p }));
                grips.Add(new Grip(dim.P1, p => (dim with { P1 = p }).WithLink(1, null)));
                grips.Add(new Grip(dim.P2, p => (dim with { P2 = p }).WithLink(2, null)));
                break;
            }

            case CadDimKind.Radius:
            {
                var length = Distance(dim.P1, dim.P2);
                if (length > 0)
                {
                    var ex = (dim.P2.X - dim.P1.X) / length;
                    var ey = (dim.P2.Y - dim.P1.Y) / length;
                    grips.Add(new Grip(
                        new CadPoint(dim.P1.X + (ex * dim.LineStart), dim.P1.Y + (ey * dim.LineStart)),
                        p => dim with { LineStart = Math.Clamp(((p.X - dim.P1.X) * ex) + ((p.Y - dim.P1.Y) * ey), 0.0, length) }));
                }

                break;
            }

            case CadDimKind.Diameter:
                break;
            case CadDimKind.Angular:
            case CadDimKind.Arc:
                grips.Add(new Grip(dim.P4, p => dim with { P4 = p }));
                break;
            case CadDimKind.Ordinate:
                grips.Add(new Grip(dim.P2, p => dim with { P2 = p }));
                break;
        }

        return grips;
    }

    private static double Distance(CadPoint a, CadPoint b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static double AngleDegrees(CadPoint center, CadPoint p)
    {
        var degrees = Math.Atan2(p.Y - center.Y, p.X - center.X) * 180.0 / Math.PI;
        return degrees < 0 ? degrees + 360.0 : degrees;
    }
}
