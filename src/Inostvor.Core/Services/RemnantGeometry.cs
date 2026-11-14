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

    /// <summary>Prostoručna linija: prva točka (koordinate lima). Samo za <see cref="RemnantMode.Manual"/>.</summary>
    public Point2? ManualA { get; init; }

    /// <summary>Prostoručna linija: druga točka.</summary>
    public Point2? ManualB { get; init; }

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
}

/// <summary>
/// Koristan ostatak lima: dio lima IZA zadnjeg reza (rez ide od ruba do ruba). Crta se od gabarita komada pomaknutog za
/// odmak. Koordinate lima: (0,0) je donji lijevi kut, lim je W × H. Preuske trake (ispod minimuma) se ne računaju i ne režu.
/// </summary>
public static class RemnantGeometry
{
    /// <summary>
    /// Prostoručna linija kroz dvije točke, rezana na rubovima lima (automatski trim). Ostatak je strana linije koja je
    /// DALJE od ishodišta (donji lijevi kut lima); ako linija prolazi kroz ishodište, strana s gornjim desnim kutom.
    /// </summary>
    private static RemnantPlan ManualPlan(double width, double height, RemnantOptions options)
    {
        if (options.ManualA is not { } a || options.ManualB is not { } b)
        {
            return RemnantPlan.Empty;
        }

        double dx = b.X - a.X, dy = b.Y - a.Y;
        if (Math.Sqrt((dx * dx) + (dy * dy)) < 1e-6)
        {
            return RemnantPlan.Empty;
        }

        // Liang–Barsky nad BESKONAČNIM pravcem: t ∈ (−∞, ∞) ∩ lim.
        var t0 = double.NegativeInfinity;
        var t1 = double.PositiveInfinity;
        bool Clip(double p, double q)
        {
            if (Math.Abs(p) < 1e-12)
            {
                return q >= 0.0;
            }

            var t = q / p;
            if (p < 0.0)
            {
                t0 = Math.Max(t0, t);
            }
            else
            {
                t1 = Math.Min(t1, t);
            }

            return true;
        }

        if (!Clip(-dx, a.X) || !Clip(dx, width - a.X) || !Clip(-dy, a.Y) || !Clip(dy, height - a.Y) || t0 >= t1)
        {
            return RemnantPlan.Empty;
        }

        var p0 = new Point2(a.X + (t0 * dx), a.Y + (t0 * dy));
        var p1 = new Point2(a.X + (t1 * dx), a.Y + (t1 * dy));
        if (p0.DistanceTo(p1) < 1e-6)
        {
            return RemnantPlan.Empty;
        }

        // Strana: predznak vektorskog produkta d × (P − A). Ishodište daje „stranu lima s komadima".
        double Side(double x, double y) => (dx * (y - a.Y)) - (dy * (x - a.X));
        var origin = Side(0.0, 0.0);
        var sign = Math.Abs(origin) > 1e-9 ? -Math.Sign(origin) : Math.Sign(Side(width, height));
        if (sign == 0)
        {
            return RemnantPlan.Empty;
        }

        // Sutherland–Hodgman: pravokutnik lima presječen poluravninom ostatka.
        var poly = new List<Point2> { new(0, 0), new(width, 0), new(width, height), new(0, height) };
        var clipped = new List<Point2>();
        for (var i = 0; i < poly.Count; i++)
        {
            var cur = poly[i];
            var nxt = poly[(i + 1) % poly.Count];
            var fc = sign * Side(cur.X, cur.Y);
            var fn = sign * Side(nxt.X, nxt.Y);
            if (fc >= 0.0)
            {
                clipped.Add(cur);
            }

            if ((fc >= 0.0) != (fn >= 0.0))
            {
                var k = fc / (fc - fn);
                clipped.Add(new Point2(cur.X + (k * (nxt.X - cur.X)), cur.Y + (k * (nxt.Y - cur.Y))));
            }
        }

        var area = 0.0;
        for (var i = 0; i < clipped.Count; i++)
        {
            var c = clipped[i];
            var n = clipped[(i + 1) % clipped.Count];
            area += (c.X * n.Y) - (n.X * c.Y);
        }

        area = Math.Abs(area) / 2.0;
        return area > 0.0
            ? new RemnantPlan { AreaMm2 = area, CutLines = [[p0, p1]] }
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
                var stepped = SteppedLine(width, height, boxes, offset);
                if (stepped.Count >= 2)
                {
                    area = SteppedArea(width, height, boxes, offset);
                    lines.Add(Fillet(stepped, r));
                }

                break;
            default:
                break;
        }

        return area > 0.0 ? new RemnantPlan { AreaMm2 = area, CutLines = lines } : RemnantPlan.Empty;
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

    private static List<Point2> SteppedLine(double width, double height, IReadOnlyList<Aabb> boxes, double offset)
    {
        var edges = boxes
            .Select(b => (Right: Math.Clamp(b.MaxX + offset, 0.0, width), Top: Math.Clamp(b.MaxY + offset, 0.0, height)))
            .OrderBy(e => e.Right)
            .ToList();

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

    private static double SteppedArea(double width, double height, IReadOnlyList<Aabb> boxes, double offset)
    {
        var edges = boxes
            .Select(b => (Right: Math.Clamp(b.MaxX + offset, 0.0, width), Top: Math.Clamp(b.MaxY + offset, 0.0, height)))
            .OrderBy(e => e.Right)
            .ToList();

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
