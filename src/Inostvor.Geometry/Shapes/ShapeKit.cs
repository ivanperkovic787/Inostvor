using System.Globalization;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Geometry.Shapes;

/// <summary>Čitač vrijednosti parametara za lambde oblika (već clampirane na [Min, Max]).</summary>
internal sealed class Pv
{
    private readonly Func<string, double> _get;

    public Pv(Func<string, double> get) => _get = get;

    public double this[string key] => _get(key);

    /// <summary>Cjelobrojna vrijednost (broj rupa/zubaca/krakova).</summary>
    public int N(string key) => (int)Math.Round(_get(key));

    /// <summary>Kutni parametar u radijanima.</summary>
    public double Rad(string key) => _get(key) * Math.PI / 180.0;
}

/// <summary>
/// Graditelj zatvorene konture od ravnih dijelova i lukova. Degenerirani (nul-duljina) dijelovi
/// se preskaču, pa lambde oblika ne moraju paziti na rubne slučajeve (npr. slot kad je r = w/2).
/// </summary>
internal sealed class PathB
{
    private readonly List<ISegment> _segments = [];
    private readonly Point2 _start;
    private Point2 _current;

    public PathB(double x, double y)
    {
        _start = new Point2(x, y);
        _current = _start;
    }

    public PathB Line(double x, double y)
    {
        var end = new Point2(x, y);
        if (_current.DistanceTo(end) >= Tolerance.Geometric)
        {
            _segments.Add(new LineSeg(_current, end));
            _current = end;
        }

        return this;
    }

    /// <summary>Luk od trenutne točke do (x, y) oko središta (cx, cy); ccw = suprotno od kazaljke.</summary>
    public PathB Arc(double cx, double cy, double x, double y, bool ccw = true)
    {
        var end = new Point2(x, y);
        var center = new Point2(cx, cy);
        if (_current.DistanceTo(end) >= Tolerance.Geometric)
        {
            var radius = _current.DistanceTo(center);
            var a0 = Math.Atan2(_current.Y - cy, _current.X - cx);
            var a1 = Math.Atan2(y - cy, x - cx);
            var sweep = ccw ? MathUtil.NormalizeAngle(a1 - a0) : -MathUtil.NormalizeAngle(a0 - a1);
            _segments.Add(new ArcSeg(center, radius, a0, sweep));
            _current = end;
        }

        return this;
    }

    public ImportedEntity Close(string type = "SHAPE/PATH")
    {
        Line(_start.X, _start.Y);
        return new ImportedEntity(_segments, "0", type, null);
    }
}

/// <summary>Zajednički graditelji geometrije i pomoćne definicije parametara za biblioteku oblika.</summary>
internal static class Kit
{
    public static double Rad(double deg) => deg * Math.PI / 180.0;

    // ---- definicije parametara ----
    public static ShapeParameterDefinition L(string key, string name, double def, double min = 1.0, double max = 5000.0, string? group = null)
        => new() { Key = key, DisplayName = name, Unit = "mm", Default = def, Min = min, Max = max, Group = group };

    public static ShapeParameterDefinition Ct(string key, string name, double def, double min, double max, string? group = null)
        => new() { Key = key, DisplayName = name, Type = ParameterType.Count, Default = def, Min = min, Max = max, Step = 1.0, Decimals = 0, Group = group };

    public static ShapeParameterDefinition An(string key, string name, double def, double min = 1.0, double max = 359.0, string? group = null)
        => new() { Key = key, DisplayName = name, Type = ParameterType.Angle, Unit = "°", Default = def, Min = min, Max = max, Group = group };

    public static DataShape S(
        string id,
        string name,
        ShapeCategory category,
        ShapeParameterDefinition[] pars,
        Func<Pv, IReadOnlyList<ImportedEntity>> build,
        Func<Pv, string?>? check = null)
        => new(id, name, category, pars, build, check);

    public static string Id(string group, string name, int n)
        => FormattableString.Invariant($"lib.{group}.{name}{n}");

    // ---- elementarni entiteti ----
    public static ImportedEntity Poly(params Point2[] pts)
    {
        var b = new PathB(pts[0].X, pts[0].Y);
        for (var i = 1; i < pts.Length; i++)
        {
            b.Line(pts[i].X, pts[i].Y);
        }

        return b.Close("SHAPE/POLY");
    }

    public static ImportedEntity Circ(double cx, double cy, double diameter)
        => new([new ArcSeg(new Point2(cx, cy), diameter / 2.0, 0.0, Math.Tau)], "0", "SHAPE/CIRCLE", null);

    public static Point2 P(double x, double y) => new(x, y);

    public static Point2[] Ngon(int n, double cx, double cy, double radius, double rot)
    {
        var pts = new Point2[n];
        for (var i = 0; i < n; i++)
        {
            var a = rot + (i * Math.Tau / n);
            pts[i] = new Point2(cx + (radius * Math.Cos(a)), cy + (radius * Math.Sin(a)));
        }

        return pts;
    }

    public static Point2[] StarPts(int n, double cx, double cy, double outer, double inner, double rot)
    {
        var pts = new Point2[2 * n];
        for (var i = 0; i < 2 * n; i++)
        {
            var a = rot + (i * Math.PI / n);
            var r = (i % 2 == 0) ? outer : inner;
            pts[i] = new Point2(cx + (r * Math.Cos(a)), cy + (r * Math.Sin(a)));
        }

        return pts;
    }

    /// <summary>Pravokutnik sa zaobljenim kutovima (r ≤ 0 → oštri), donji-lijevi kut u (x, y).</summary>
    public static ImportedEntity RRect(double x, double y, double w, double h, double r)
    {
        r = Math.Min(r, Math.Min(w, h) / 2.0);
        if (r < Tolerance.Geometric)
        {
            return Poly(P(x, y), P(x + w, y), P(x + w, y + h), P(x, y + h));
        }

        return new PathB(x + r, y)
            .Line(x + w - r, y).Arc(x + w - r, y + r, x + w, y + r)
            .Line(x + w, y + h - r).Arc(x + w - r, y + h - r, x + w - r, y + h)
            .Line(x + r, y + h).Arc(x + r, y + h - r, x, y + h - r)
            .Line(x, y + r).Arc(x + r, y + r, x + r, y)
            .Close("SHAPE/RRECT");
    }

    /// <summary>Slot („stadion") duljine len i širine wid, središte (cx, cy), nagnut za angle (rad).</summary>
    public static ImportedEntity Slot(double cx, double cy, double len, double wid, double angle)
    {
        var r = wid / 2.0;
        var half = Math.Max(0.0, (len - wid) / 2.0);
        double ux = Math.Cos(angle), uy = Math.Sin(angle);
        double vx = -uy, vy = ux;
        double c1x = cx - (ux * half), c1y = cy - (uy * half);
        double c2x = cx + (ux * half), c2y = cy + (uy * half);
        return new PathB(c1x - (vx * r), c1y - (vy * r))
            .Line(c2x - (vx * r), c2y - (vy * r))
            .Arc(c2x, c2y, c2x + (vx * r), c2y + (vy * r))
            .Line(c1x + (vx * r), c1y + (vy * r))
            .Arc(c1x, c1y, c1x - (vx * r), c1y - (vy * r))
            .Close("SHAPE/SLOT");
    }

    /// <summary>Rupe na kružnici (bolt circle): n rupa promjera d na promjeru pcd, prva pod kutom a0 (rad).</summary>
    public static void BoltHoles(List<ImportedEntity> into, int n, double cx, double cy, double pcd, double d, double a0)
    {
        for (var i = 0; i < n; i++)
        {
            var a = a0 + (i * Math.Tau / n);
            into.Add(Circ(cx + (pcd / 2.0 * Math.Cos(a)), cy + (pcd / 2.0 * Math.Sin(a)), d));
        }
    }

    /// <summary>Skup entiteta (vanjska kontura + rupe) kao polje — kratica za lambde oblika.</summary>
    public static ImportedEntity[] E(params ImportedEntity[] entities) => entities;

    /// <summary>Prstenasti isječak oko (cx, cy) od polumjera ri do ro i kutova a0 → a1 (rad, CCW).</summary>
    public static ImportedEntity AnnSec(double cx, double cy, double ri, double ro, double a0, double a1)
        => new PathB(cx + (ri * Math.Cos(a0)), cy + (ri * Math.Sin(a0)))
            .Line(cx + (ro * Math.Cos(a0)), cy + (ro * Math.Sin(a0)))
            .Arc(cx, cy, cx + (ro * Math.Cos(a1)), cy + (ro * Math.Sin(a1)))
            .Line(cx + (ri * Math.Cos(a1)), cy + (ri * Math.Sin(a1)))
            .Arc(cx, cy, cx + (ri * Math.Cos(a0)), cy + (ri * Math.Sin(a0)), false)
            .Close("SHAPE/ANNSECTOR");

    /// <summary>Provrt promjera d sa utorom za klin (širina kw, dubina kd iznad kružnice), središte (cx, cy).</summary>
    public static ImportedEntity KeyBore(double cx, double cy, double d, double kw, double kd)
    {
        var r = d / 2.0;
        var h = Math.Min(kw / 2.0, r * 0.95);
        var y0 = Math.Sqrt((r * r) - (h * h));
        return new PathB(cx + h, cy + y0)
            .Line(cx + h, cy + r + kd)
            .Line(cx - h, cy + r + kd)
            .Line(cx - h, cy + y0)
            .Arc(cx, cy, cx + h, cy + y0)
            .Close("SHAPE/KEYBORE");
    }

    /// <summary>Provrt promjera d s jednom ravninom (D-provrt), ravnina na x = cx + flat.</summary>
    public static ImportedEntity DBore(double cx, double cy, double d, double flat)
    {
        var r = d / 2.0;
        var f = Math.Min(flat, r * 0.95);
        var hy = Math.Sqrt((r * r) - (f * f));
        return new PathB(cx + f, cy + hy).Arc(cx, cy, cx + f, cy - hy).Close("SHAPE/DBORE");
    }

    /// <summary>Elipsa kao poligon (n točaka) — dovoljno gusto za rezanje.</summary>
    public static ImportedEntity Ellipse(double cx, double cy, double a, double b, int n = 120)
    {
        var pts = new Point2[n];
        for (var i = 0; i < n; i++)
        {
            var t = i * Math.Tau / n;
            pts[i] = new Point2(cx + (a * Math.Cos(t)), cy + (b * Math.Sin(t)));
        }

        return Poly(pts);
    }

    /// <summary>Zupčanik: n trapeznih zubaca, tip-radijus ro, korijen-radijus rr, središte (cx, cy).</summary>
    public static ImportedEntity Gear(int n, double cx, double cy, double ro, double rr)
    {
        var pitch = Math.Tau / n;
        var pts = new List<Point2>(n * 4);
        for (var i = 0; i < n; i++)
        {
            var a = i * pitch;
            pts.Add(new Point2(cx + (rr * Math.Cos(a - (pitch * 0.30))), cy + (rr * Math.Sin(a - (pitch * 0.30)))));
            pts.Add(new Point2(cx + (ro * Math.Cos(a - (pitch * 0.14))), cy + (ro * Math.Sin(a - (pitch * 0.14)))));
            pts.Add(new Point2(cx + (ro * Math.Cos(a + (pitch * 0.14))), cy + (ro * Math.Sin(a + (pitch * 0.14)))));
            pts.Add(new Point2(cx + (rr * Math.Cos(a + (pitch * 0.30))), cy + (rr * Math.Sin(a + (pitch * 0.30)))));
        }

        return Poly([.. pts]);
    }

    /// <summary>Pomiče sve entitete tako da donji-lijevi kut omotnice bude u (0, 0).</summary>
    public static IReadOnlyList<ImportedEntity> Normalize(IReadOnlyList<ImportedEntity> entities)
    {
        var (dx, dy) = MinCorner(entities);
        return Shift(entities, dx, dy);
    }

    /// <summary>Donji-lijevi kut omotnice svih segmenata ((0, 0) ako nema segmenata).</summary>
    public static (double X, double Y) MinCorner(IReadOnlyList<ImportedEntity> entities)
    {
        Aabb? box = null;
        foreach (var e in entities)
        {
            foreach (var s in e.Segments)
            {
                box = box is null ? s.Bounds : box.Value.Union(s.Bounds);
            }
        }

        return box is null ? (0.0, 0.0) : (box.Value.MinX, box.Value.MinY);
    }

    /// <summary>Pomiče entitete za (−dx, −dy).</summary>
    public static IReadOnlyList<ImportedEntity> Shift(IReadOnlyList<ImportedEntity> entities, double dx, double dy)
    {
        if (Math.Abs(dx) < Tolerance.Geometric && Math.Abs(dy) < Tolerance.Geometric)
        {
            return entities;
        }

        var result = new List<ImportedEntity>(entities.Count);
        foreach (var e in entities)
        {
            var moved = new List<ISegment>(e.Segments.Count);
            foreach (var s in e.Segments)
            {
                moved.Add(s switch
                {
                    LineSeg l => new LineSeg(
                        new Point2(l.StartPoint.X - dx, l.StartPoint.Y - dy),
                        new Point2(l.EndPoint.X - dx, l.EndPoint.Y - dy)),
                    ArcSeg a => new ArcSeg(new Point2(a.Center.X - dx, a.Center.Y - dy), a.Radius, a.StartAngle, a.SweepAngle),
                    _ => s,
                });
            }

            result.Add(new ImportedEntity(moved, e.Layer, e.SourceType, e.Handle));
        }

        return result;
    }

    public static string N(int n) => n.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Podatkovno definiran oblik: parametri + lambda koja gradi entitete (ADR-017 kontrakt).</summary>
internal sealed class DataShape : ShapeTemplateBase
{
    private readonly string _id;
    private readonly string _name;
    private readonly ShapeCategory _category;
    private readonly ShapeParameterDefinition[] _parameters;
    private readonly Func<Pv, IReadOnlyList<ImportedEntity>> _build;
    private readonly Func<Pv, string?>? _check;

    public DataShape(
        string id,
        string name,
        ShapeCategory category,
        ShapeParameterDefinition[] parameters,
        Func<Pv, IReadOnlyList<ImportedEntity>> build,
        Func<Pv, string?>? check)
    {
        _id = id;
        _name = name;
        _category = category;
        _parameters = parameters;
        _build = build;
        _check = check;
    }

    public override string Id => _id;

    public override string DisplayName => _name;

    public override ShapeCategory Category => _category;

    public override IReadOnlyList<ShapeParameterDefinition> Parameters => _parameters;

    public override IReadOnlyList<string> Validate(ShapeParameterSet values)
    {
        var msg = _check?.Invoke(new Pv(k => Val(values, k)));
        return msg is null ? [] : [msg];
    }

    public override IReadOnlyList<ImportedEntity> Generate(ShapeParameterSet values)
        => Kit.Normalize(_build(new Pv(k => Val(values, k))));
}
