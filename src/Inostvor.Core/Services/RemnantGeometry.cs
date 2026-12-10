using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>Pravila za koristan ostatak lima (iz dijaloga Ostatak).</summary>
public sealed class RemnantOptions
{
    /// <summary>Razmak linije reza od gabarita komada. [mm]</summary>
    public double OffsetMm { get; init; } = 10.0;

    /// <summary>Najmanja širina korisnog ostatka (uža traka se ne računa kao ostatak). [mm]</summary>
    public double MinWidthMm { get; init; } = 100.0;

    /// <summary>Najmanja širina okomite trake ostatka (u X). [mm]</summary>
    public double MinStripXMm { get; init; } = 100.0;

    /// <summary>Najmanja visina vodoravne trake ostatka (u Y). [mm]</summary>
    public double MinStripYMm { get; init; } = 100.0;

    /// <summary>Radijus zaobljenja oštrog kuta dviju linija reza (0 = bez zaobljenja). [mm]</summary>
    public double CornerRadiusMm { get; init; }

    /// <summary>Prostoručna polilinija (točke redom, koordinate lima). Samo za <see cref="RemnantMode.Manual"/>.</summary>
    public IReadOnlyList<Point2>? ManualPath { get; init; }

    /// <summary>Ulazi li rez ostatka u G-code.</summary>
    public bool IncludeCutInGCode { get; init; } = true;
}

/// <summary>Izračunani ostatak: površina i linije zadnjih rezova (lomljene crte od ruba do ruba, koordinate lima).</summary>
public sealed class RemnantPlan
{
    public static RemnantPlan Empty { get; } = new();

    /// <summary>Ukupna površina korisnog ostatka. [mm²]</summary>
    public double AreaMm2 { get; init; }

    /// <summary>Linije reza (1 ili 2). Prazno = nema ostatka.</summary>
    public IReadOnlyList<IReadOnlyList<Point2>> CutLines { get; init; } = [];

    /// <summary>
    /// Najmanji pravokutnik koji obuhvaća cijeli ostatak (max širina × max visina), bez obzira je li rez stepenast ili kosi.
    /// Koordinate lima. <c>null</c> kad nema ostatka. Služi za DXF ostatka koji se dalje koristi kao pravokutni lim.
    /// </summary>
    public Aabb? Bounds { get; init; }
}

/// <summary>
/// Koristan ostatak lima: dio lima IZA zadnjeg reza (rez ide od ruba do ruba). Crta se od gabarita komada pomaknutog za
/// odmak. Koordinate lima: (0,0) je donji lijevi kut, lim je W × H. Preuske trake (ispod minimuma) se ne računaju i ne režu.
/// </summary>
public static class RemnantGeometry
{
    /// <summary>
    /// Prostoručna polilinija (više dužina za redom, krivudavi rez). Prva i zadnja dužina produžuju se preko ruba lima, cijela
    /// crta se odreže na pravokutnik lima (automatski trim), a ostatak je strana DALJE od ishodišta (donji lijevi kut lima);
    /// ako crta prolazi kroz ishodište, strana s gornjim desnim kutom. Crta koja izlazi iz lima i ponovno ulazi daje više
    /// odvojenih rezova, svaki s vlastitim ostatkom. Površina samosijecajuće crte je približna.
    /// </summary>
    private static RemnantPlan ManualPlan(double width, double height, RemnantOptions options)
    {
        if (options.ManualPath is not { Count: >= 2 } raw)
        {
            return RemnantPlan.Empty;
        }

        // Uklanjanje uzastopnih duplikata.
        var pts = new List<Point2> { raw[0] };
        for (var i = 1; i < raw.Count; i++)
        {
            if (raw[i].DistanceTo(pts[^1]) > 1e-6)
            {
                pts.Add(raw[i]);
            }
        }

        if (pts.Count < 2)
        {
            return RemnantPlan.Empty;
        }

        // Produženje krajeva daleko izvan lima (trim ih vraća na rub).
        var far = 4.0 * (width + height);
        Point2 Extend(Point2 tip, Point2 towards)
        {
            var d = tip.DistanceTo(towards);
            return new Point2(tip.X + ((tip.X - towards.X) / d * far), tip.Y + ((tip.Y - towards.Y) / d * far));
        }

        var path = new List<Point2>(pts.Count + 2) { Extend(pts[0], pts[1]) };
        path.AddRange(pts);
        path.Add(Extend(pts[^1], pts[^2]));

        // Liang–Barsky po dužini: dio dužine unutar lima kao [t0, t1] ⊂ [0, 1].
        static bool ClipSegment(Point2 a, Point2 b, double w, double h, out double t0, out double t1)
        {
            double lo = 0.0, hi = 1.0;
            double dx = b.X - a.X, dy = b.Y - a.Y;
            bool Clip(double p, double q, ref double l, ref double u)
            {
                if (Math.Abs(p) < 1e-12)
                {
                    return q >= 0.0;
                }

                var t = q / p;
                if (p < 0.0)
                {
                    if (t > u)
                    {
                        return false;
                    }

                    l = Math.Max(l, t);
                }
                else
                {
                    if (t < l)
                    {
                        return false;
                    }

                    u = Math.Min(u, t);
                }

                return true;
            }

            var ok = Clip(-dx, a.X, ref lo, ref hi) && Clip(dx, w - a.X, ref lo, ref hi)
                && Clip(-dy, a.Y, ref lo, ref hi) && Clip(dy, h - a.Y, ref lo, ref hi);
            t0 = lo;
            t1 = hi;
            return ok && hi - lo > 1e-12;
        }

        var runs = new List<List<Point2>>();
        List<Point2>? current = null;
        var previousEndsInside = false;
        for (var i = 0; i + 1 < path.Count; i++)
        {
            var a = path[i];
            var b = path[i + 1];
            if (!ClipSegment(a, b, width, height, out var t0, out var t1))
            {
                current = null;
                previousEndsInside = false;
                continue;
            }

            var c0 = new Point2(a.X + (t0 * (b.X - a.X)), a.Y + (t0 * (b.Y - a.Y)));
            var c1 = new Point2(a.X + (t1 * (b.X - a.X)), a.Y + (t1 * (b.Y - a.Y)));
            if (current is null || !previousEndsInside || t0 > 1e-9)
            {
                current = [c0];
                runs.Add(current);
            }

            current.Add(c1);
            previousEndsInside = t1 >= 1.0 - 1e-9;
        }

        var perimeter = 2.0 * (width + height);
        double S(Point2 p)
        {
            const double Eps = 1e-6;
            if (Math.Abs(p.Y) < Eps)
            {
                return p.X;
            }

            if (Math.Abs(p.X - width) < Eps)
            {
                return width + p.Y;
            }

            if (Math.Abs(p.Y - height) < Eps)
            {
                return width + height + (width - p.X);
            }

            return (2.0 * width) + height + (height - p.Y);
        }

        bool OnEdge(Point2 p)
            => Math.Abs(p.X) < 1e-6 || Math.Abs(p.X - width) < 1e-6 || Math.Abs(p.Y) < 1e-6 || Math.Abs(p.Y - height) < 1e-6;

        double Mod(double v)
        {
            var r = v % perimeter;
            return r < 0.0 ? r + perimeter : r;
        }

        var corners = new (double S, Point2 P)[]
        {
            (width, new Point2(width, 0)),
            (width + height, new Point2(width, height)),
            ((2.0 * width) + height, new Point2(0, height)),
            (perimeter, new Point2(0, 0)),   // s = 0 ≡ opseg
        };

        var area = 0.0;
        Aabb? bounds = null;
        var lines = new List<IReadOnlyList<Point2>>();
        foreach (var run in runs)
        {
            if (run.Count < 2 || run[0].DistanceTo(run[^1]) < 1e-6)
            {
                continue;
            }

            var start = run[0];
            var end = run[^1];
            lines.Add(run);
            if (!OnEdge(start) || !OnEdge(end))
            {
                continue;
            }

            double sStart = Mod(S(start)), sEnd = Mod(S(end));
            bool Ccw(double s) => Mod(s - sEnd) <= Mod(sStart - sEnd) + 1e-9;   // s leži na luku end → start (CCW)

            // Ishodište (s = 0) je na liniji ako joj je jedan kraj u kutu: tada ostatak ima gornji desni kut.
            var originOnLine = sStart < 1e-6 || sEnd < 1e-6 || sStart > perimeter - 1e-6 || sEnd > perimeter - 1e-6;
            var remnantIsCcw = originOnLine ? Ccw(width + height) : !Ccw(0.0);

            var polygon = new List<Point2>(run);
            if (remnantIsCcw)
            {
                foreach (var (cs, cp) in corners.OrderBy(c => Mod(c.S - sEnd)))
                {
                    if (Mod(cs - sEnd) > 1e-9 && Mod(cs - sEnd) < Mod(sStart - sEnd) - 1e-9)
                    {
                        polygon.Add(cp);
                    }
                }
            }
            else
            {
                // CW: od kraja ka početku u smjeru padajućeg s.
                foreach (var (cs, cp) in corners.OrderBy(c => Mod(sEnd - c.S)))
                {
                    if (Mod(sEnd - cs) > 1e-9 && Mod(sEnd - cs) < Mod(sEnd - sStart) - 1e-9)
                    {
                        polygon.Add(cp);
                    }
                }
            }

            var twice = 0.0;
            for (var i = 0; i < polygon.Count; i++)
            {
                var c = polygon[i];
                var n = polygon[(i + 1) % polygon.Count];
                twice += (c.X * n.Y) - (n.X * c.Y);
            }

            area += Math.Abs(twice) / 2.0;
            var polygonBox = Aabb.FromPoints(polygon);
            bounds = bounds is { } known ? known.Union(polygonBox) : polygonBox;
        }

        return lines.Count > 0 && area > 0.0
            ? new RemnantPlan { AreaMm2 = area, CutLines = lines, Bounds = bounds }
            : RemnantPlan.Empty;
    }

    public static RemnantPlan Plan(
        RemnantMode mode, double width, double height, IReadOnlyList<Aabb> boxes, RemnantOptions options)
    {
        ArgumentNullException.ThrowIfNull(boxes);
        ArgumentNullException.ThrowIfNull(options);
        if (mode == RemnantMode.None || width <= 0.0 || height <= 0.0)
        {
            return RemnantPlan.Empty;
        }

        if (mode == RemnantMode.Manual)
        {
            return ManualPlan(width, height, options);
        }

        if (boxes.Count == 0)
        {
            return RemnantPlan.Empty;
        }

        var offset = Math.Max(0.0, options.OffsetMm);
        var cutX = Math.Clamp(boxes.Max(b => b.MaxX) + offset, 0.0, width);
        var cutY = Math.Clamp(boxes.Max(b => b.MaxY) + offset, 0.0, height);
        var sx = width - cutX;    // širina desne trake
        var sy = height - cutY;   // visina gornje trake
        var rightOk = sx > 0.0 && sx >= Math.Max(options.MinStripXMm, options.MinWidthMm);
        var topOk = sy > 0.0 && sy >= Math.Max(options.MinStripYMm, options.MinWidthMm);
        var r = Math.Max(0.0, options.CornerRadiusMm);

        var area = 0.0;
        var lines = new List<IReadOnlyList<Point2>>();

        void Right(double fromY, double toY)
        {
            area += sx * (toY - fromY);
            lines.Add([new Point2(cutX, fromY), new Point2(cutX, toY)]);
        }

        void Top(double fromX, double toX)
        {
            area += (toX - fromX) * sy;
            lines.Add([new Point2(fromX, cutY), new Point2(toX, cutY)]);
        }

        switch (mode)
        {
            case RemnantMode.Vertical when rightOk:
                Right(0.0, height);
                break;
            case RemnantMode.Horizontal when topOk:
                Top(0.0, width);
                break;
            case RemnantMode.LShape:
                if (rightOk && topOk)
                {
                    area = (width * height) - (cutX * cutY);
                    lines.Add(Fillet([new Point2(0.0, cutY), new Point2(cutX, cutY), new Point2(cutX, 0.0)], r));
                }
                else if (rightOk)
                {
                    Right(0.0, height);
                }
                else if (topOk)
                {
                    Top(0.0, width);
                }

                break;
            case RemnantMode.TwoTopFull:
                if (topOk)
                {
                    Top(0.0, width);
                }

                if (rightOk)
                {
                    Right(0.0, cutY);
                }

                break;
            case RemnantMode.TwoRightFull:
                if (rightOk)
                {
                    Right(0.0, height);
                }

                if (topOk)
                {
                    Top(0.0, cutX);
                }

                break;
            case RemnantMode.Stepped:
                var edges = SteppedEdges(width, height, boxes, offset, options);
                var stepped = SteppedLines(width, height, edges);
                if (stepped.Count > 0)
                {
                    area = SteppedArea(width, height, edges);
                    foreach (var run in stepped)
                    {
                        lines.Add(Fillet(run, r));
                    }
                }

                break;
            default:
                break;
        }

        return area > 0.0
            ? new RemnantPlan { AreaMm2 = area, CutLines = lines, Bounds = BoundsOfRemnant(lines, width, height) }
            : RemnantPlan.Empty;
    }

    /// <summary>
    /// Obuhvatni pravokutnik ostatka za načine s ravnim rezovima: ostatak je uvijek strana s gornjim desnim kutom lima,
    /// pa mu je gornji desni kut kut lima, a donji lijevi najmanje X i Y svih točaka linija reza.
    /// </summary>
    private static Aabb BoundsOfRemnant(IReadOnlyList<IReadOnlyList<Point2>> lines, double width, double height)
    {
        var points = lines.SelectMany(l => l).ToList();
        var minX = Math.Clamp(points.Min(p => p.X), 0.0, width);
        var minY = Math.Clamp(points.Min(p => p.Y), 0.0, height);
        return new Aabb(minX, minY, width, height);
    }

    /// <summary>Zaobljenje svih unutarnjih (pravokutnih) kutova lomljene crte lukom radijusa <paramref name="radius"/>.</summary>
    public static IReadOnlyList<Point2> Fillet(IReadOnlyList<Point2> line, double radius)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (radius <= 0.0 || line.Count < 3)
        {
            return line;
        }

        var result = new List<Point2> { line[0] };
        for (var i = 1; i < line.Count - 1; i++)
        {
            var a = line[i - 1];
            var b = line[i];
            var c = line[i + 1];
            var lab = Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
            var lbc = Math.Sqrt(((c.X - b.X) * (c.X - b.X)) + ((c.Y - b.Y) * (c.Y - b.Y)));
            var rr = Math.Min(radius, Math.Min(lab, lbc) / 2.0);
            if (rr <= 1e-9)
            {
                result.Add(b);
                continue;
            }

            var p1 = new Point2(b.X + ((a.X - b.X) / lab * rr), b.Y + ((a.Y - b.Y) / lab * rr));
            var p2 = new Point2(b.X + ((c.X - b.X) / lbc * rr), b.Y + ((c.Y - b.Y) / lbc * rr));
            var centre = new Point2(p1.X + (p2.X - b.X), p1.Y + (p2.Y - b.Y));   // pravokutni kut: središte = p1 + (p2 − b)
            var v1 = (X: p1.X - centre.X, Y: p1.Y - centre.Y);
            var v2 = (X: p2.X - centre.X, Y: p2.Y - centre.Y);
            var phi = Math.Atan2((v1.X * v2.Y) - (v1.Y * v2.X), (v1.X * v2.X) + (v1.Y * v2.Y));
            const int Segments = 12;
            for (var s = 0; s <= Segments; s++)
            {
                var ang = phi * s / Segments;
                var cos = Math.Cos(ang);
                var sin = Math.Sin(ang);
                result.Add(new Point2(
                    centre.X + ((v1.X * cos) - (v1.Y * sin)),
                    centre.Y + ((v1.X * sin) + (v1.Y * cos))));
            }
        }

        result.Add(line[^1]);
        return result;
    }

    /// <summary>
    /// Desni i gornji rub svakog komada + odmak, ograničeni na lim. Ako bi traka iza ruba bila uža od minimuma
    /// (<see cref="RemnantOptions.MinStripXMm"/> / <see cref="RemnantOptions.MinStripYMm"/> / <see cref="RemnantOptions.MinWidthMm"/>),
    /// rub se postavlja na rub lima: tamo nema korisnog ostatka pa se ni ne reže.
    /// </summary>
    private static List<(double Right, double Top)> SteppedEdges(
        double width, double height, IReadOnlyList<Aabb> boxes, double offset, RemnantOptions options)
    {
        var minX = Math.Max(options.MinStripXMm, options.MinWidthMm);
        var minY = Math.Max(options.MinStripYMm, options.MinWidthMm);
        return boxes
            .Select(b =>
            {
                var right = Math.Clamp(b.MaxX + offset, 0.0, width);
                var top = Math.Clamp(b.MaxY + offset, 0.0, height);
                return (Right: width - right < minX ? width : right, Top: height - top < minY ? height : top);
            })
            .OrderBy(e => e.Right)
            .ToList();
    }

    /// <summary>
    /// Stepenasta crta kao jedna ili više lomljenih crta. Dijelovi koji leže na rubu lima (gornji vodoravni, desni okomiti)
    /// se izbacuju: rez uz sam rub ne odvaja ništa. Zbog toga crta može biti razdijeljena na više dijelova.
    /// </summary>
    private static List<List<Point2>> SteppedLines(double width, double height, List<(double Right, double Top)> edges)
    {
        var full = SteppedLine(edges);
        const double Eps = 1e-9;
        var runs = new List<List<Point2>>();
        List<Point2>? current = null;
        for (var i = 0; i + 1 < full.Count; i++)
        {
            var a = full[i];
            var b = full[i + 1];
            var onTop = Math.Abs(a.Y - height) < Eps && Math.Abs(b.Y - height) < Eps;
            var onRight = Math.Abs(a.X - width) < Eps && Math.Abs(b.X - width) < Eps;
            if (onTop || onRight)
            {
                current = null;
                continue;
            }

            if (current is null)
            {
                current = [a];
                runs.Add(current);
            }

            current.Add(b);
        }

        return runs;
    }

    private static List<Point2> SteppedLine(List<(double Right, double Top)> edges)
    {
        var line = new List<Point2>();
        var x = 0.0;
        var lastTop = double.NaN;
        for (var i = 0; i < edges.Count; i++)
        {
            var right = edges[i].Right;
            if (right <= x)
            {
                continue;
            }

            var top = 0.0;
            for (var j = i; j < edges.Count; j++)
            {
                top = Math.Max(top, edges[j].Top);
            }

            if (double.IsNaN(lastTop))
            {
                line.Add(new Point2(0.0, top));
            }
            else if (top != lastTop)
            {
                line.Add(new Point2(x, top));
            }

            line.Add(new Point2(right, top));
            lastTop = top;
            x = right;
        }

        if (line.Count > 0)
        {
            line.Add(new Point2(x, 0.0));
        }

        return line;
    }

    private static double SteppedArea(double width, double height, List<(double Right, double Top)> edges)
    {
        var area = 0.0;
        var x = 0.0;
        for (var i = 0; i < edges.Count; i++)
        {
            var right = edges[i].Right;
            if (right <= x)
            {
                continue;
            }

            var top = 0.0;
            for (var j = i; j < edges.Count; j++)
            {
                top = Math.Max(top, edges[j].Top);
            }

            area += (right - x) * (height - top);
            x = right;
        }

        return area + ((width - x) * height);
    }
}
