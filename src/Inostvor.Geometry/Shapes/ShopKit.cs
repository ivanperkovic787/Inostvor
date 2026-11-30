using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Geometry.Shapes;

/// <summary>
/// Oblik novog (radioničkog) kataloga: parametri s Lantek oznakama (b, h, d1, r, ds…), geometrija iz lambde
/// i SHEMA s kotama (<see cref="IShapeDimensioned"/>) u istim koordinatama kao generirani oblik (isti pomak u ishodište).
/// </summary>
internal sealed class ShopShape : ShapeTemplateBase, IShapeDimensioned, IShapeParameterVisibility
{
    private readonly string _id;
    private readonly string _name;
    private readonly ShapeCategory _category;
    private readonly ShapeParameterDefinition[] _parameters;
    private readonly Func<Pv, IReadOnlyList<ImportedEntity>> _build;
    private readonly Func<Pv, string?>? _check;
    private readonly Func<Pv, IReadOnlyList<ShapeDimension>>? _dims;
    private readonly IReadOnlyDictionary<string, Func<Pv, bool>>? _visible;

    public ShopShape(
        string id,
        string name,
        ShapeCategory category,
        ShapeParameterDefinition[] parameters,
        Func<Pv, IReadOnlyList<ImportedEntity>> build,
        Func<Pv, string?>? check,
        Func<Pv, IReadOnlyList<ShapeDimension>>? dims,
        IReadOnlyDictionary<string, Func<Pv, bool>>? visible = null)
    {
        _id = id;
        _visible = visible;
        _name = name;
        _category = category;
        _parameters = parameters;
        _build = build;
        _check = check;
        _dims = dims;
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

    /// <summary>
    /// Je li polje potrebno uz trenutne vrijednosti (npr. „k" samo kod rupa na kružnici). Kutovi ploče imaju ugrađeno pravilo:
    /// skupni T/r/ds bez „pc", pojedinačni T1..T4/k1..k4 s „pc"; r samo za zaobljen/udubljen, ds samo za skošen/izrez.
    /// </summary>
    public bool IsParameterVisible(string key, ShapeParameterSet values)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(values);
        var pv = new Pv(k => Val(values, k));
        if (_parameters.Any(q => q.Key == "pc"))
        {
            var each = pv["pc"] > 0.5;
            var t = pv.N("T");
            switch (key)
            {
                case "T":
                    return !each;
                case "r":
                    return !each && t is 1 or 3;
                case "ds":
                    return !each && t is 2 or 4;
                case "T1" or "T2" or "T3" or "T4":
                    return each;
                case "k1" or "k2" or "k3" or "k4":
                    return each && pv.N("T" + key[1..]) != 0;
            }
        }

        return _visible is null || !_visible.TryGetValue(key, out var rule) || rule(pv);
    }

    public IReadOnlyList<ShapeDimension> Dimensions(ShapeParameterSet values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (_dims is null)
        {
            return [];
        }

        var pv = new Pv(k => Val(values, k));
        var (dx, dy) = Kit.MinCorner(_build(pv));
        return _dims(pv).Select(d => new ShapeDimension
        {
            Kind = d.Kind,
            X1 = d.X1 - dx,
            Y1 = d.Y1 - dy,
            X2 = d.X2 - dx,
            Y2 = d.Y2 - dy,
            Offset = d.Offset,
            Label = d.Label,
        }).ToList();
    }
}

/// <summary>Kratice za kote sheme.</summary>
internal static class Dm
{
    public static ShapeDimension Lin(double x1, double y1, double x2, double y2, double offset, string label)
        => new() { Kind = ShapeDimensionKind.Linear, X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Offset = offset, Label = label };

    public static ShapeDimension Dia(double cx, double cy, double diameter, string label, double angleDeg = 45.0)
        => new()
        {
            Kind = ShapeDimensionKind.Diameter,
            X1 = cx,
            Y1 = cy,
            X2 = cx + (diameter / 2.0 * Math.Cos(Kit.Rad(angleDeg))),
            Y2 = cy + (diameter / 2.0 * Math.Sin(Kit.Rad(angleDeg))),
            Label = label,
        };

    public static ShapeDimension Rad(double cx, double cy, double radius, string label, double angleDeg = 45.0)
        => new()
        {
            Kind = ShapeDimensionKind.Radius,
            X1 = cx,
            Y1 = cy,
            X2 = cx + (radius * Math.Cos(Kit.Rad(angleDeg))),
            Y2 = cy + (radius * Math.Sin(Kit.Rad(angleDeg))),
            Label = label,
        };

    public static ShapeDimension Note(double x, double y, string label)
        => new() { Kind = ShapeDimensionKind.Note, X1 = x, Y1 = y, X2 = x, Y2 = y, Label = label };
}

/// <summary>Graditelji radioničkih oblika: parametri s oznakama, kutovi ploča, ovojnica kružnica.</summary>
internal static class Shop
{
    public const string GGeo = "Geometrija";
    public const string GHoles = "Rupe";
    public const string GCorners = "Kutovi";

    /// <summary>Grupa parametara koja je vidljiva samo kad je „pc" (pojedinačni kutovi) uključen.</summary>
    public const string GCornersEach = "Pojedinačni kutovi";

    public static readonly string[] CornerChoices = ["Oštar", "Zaobljen (r)", "Skošen (ds)", "Udubljen (r)", "Pravokutni izrez (ds)"];

    public static ShapeParameterDefinition Len(string key, string name, double def, double min = 1.0, double max = 10000.0, string group = GGeo)
        => new() { Key = key, DisplayName = name, Unit = "mm", Default = def, Min = min, Max = max, Group = group, Decimals = 2 };

    public static ShapeParameterDefinition Opt(string key, string name, double def, double max = 10000.0, string group = GGeo)
        => new() { Key = key, DisplayName = name, Unit = "mm", Default = def, Min = 0.0, Max = max, Group = group, Decimals = 2, Description = "0 = bez" };

    public static ShapeParameterDefinition Off(string key, string name, double def, string group = GGeo)
        => new() { Key = key, DisplayName = name, Unit = "mm", Default = def, Min = -10000.0, Max = 10000.0, Group = group, Decimals = 2 };

    public static ShapeParameterDefinition Cnt(string key, string name, double def, double min, double max, string group = GHoles)
        => new() { Key = key, DisplayName = name, Type = ParameterType.Count, Default = def, Min = min, Max = max, Step = 1.0, Decimals = 0, Group = group };

    public static ShapeParameterDefinition Ang(string key, string name, double def, double min = 1.0, double max = 359.0, string group = GGeo)
        => new() { Key = key, DisplayName = name, Type = ParameterType.Angle, Unit = "°", Default = def, Min = min, Max = max, Group = group, Decimals = 2 };

    public static ShapeParameterDefinition Choice(string key, string name, string[] choices, double def = 0.0, string group = GGeo)
        => new() { Key = key, DisplayName = name, Type = ParameterType.Enum, Default = def, Min = 0.0, Max = choices.Length - 1, Choices = choices, Group = group };

    public static ShapeParameterDefinition Flag(string key, string name, bool def, string group = GGeo)
        => new() { Key = key, DisplayName = name, Type = ParameterType.Bool, Default = def ? 1.0 : 0.0, Min = 0.0, Max = 1.0, Group = group };

    public static ShopShape S(
        string id,
        string name,
        ShapeCategory category,
        ShapeParameterDefinition[] pars,
        Func<Pv, IReadOnlyList<ImportedEntity>> build,
        Func<Pv, string?>? check,
        Func<Pv, IReadOnlyList<ShapeDimension>>? dims,
        IReadOnlyDictionary<string, Func<Pv, bool>>? visible = null)
        => new("shop." + id, name, category, pars, build, check, dims, visible);

    public static ShapeParameterDefinition[] Concat(params ShapeParameterDefinition[][] parts)
        => parts.SelectMany(p => p).ToArray();

    // ---------------- kutovi pravokutne ploče ----------------

    /// <summary>Parametri vrste kuta: T (svi), r, ds, pc (pojedinačno) i T1..T4 / k1..k4 (DL, DD, GD, GL).</summary>
    public static ShapeParameterDefinition[] CornerPars(double defType = 0.0)
    {
        var list = new List<ShapeParameterDefinition>
        {
            Choice("T", "Vrsta kuta (svi kutovi)", CornerChoices, defType, GCorners),
            Opt("r", "Radijus kuta (zaobljen / udubljen)", 10.0, 5000.0, GCorners),
            Opt("ds", "Skošenje / izrez kuta", 10.0, 5000.0, GCorners),
            Flag("pc", "Svaki kut posebno", false, GCorners),
        };
        string[] names = ["dolje lijevo", "dolje desno", "gore desno", "gore lijevo"];
        for (var i = 0; i < 4; i++)
        {
            var n = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            list.Add(Choice("T" + n, "Vrsta kuta " + n + " (" + names[i] + ")", CornerChoices, 0.0, GCornersEach));
            list.Add(Opt("k" + n, "Veličina kuta " + n + " (r ili ds)", 10.0, 5000.0, GCornersEach));
        }

        return [.. list];
    }

    /// <summary>Vrste i veličine 4 kuta (redom DL, DD, GD, GL) iz parametara.</summary>
    public static (int[] Types, double[] Sizes) Corners(Pv p)
    {
        var types = new int[4];
        var sizes = new double[4];
        var each = p["pc"] > 0.5;
        for (var i = 0; i < 4; i++)
        {
            var n = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var t = each ? p.N("T" + n) : p.N("T");
            types[i] = t;
            sizes[i] = t == 0 ? 0.0 : each ? p["k" + n] : (t is 1 or 3 ? p["r"] : p["ds"]);
        }

        return (types, sizes);
    }

    /// <summary>Provjera da kutovi stanu na stranice b×h (susjedni kutovi se ne smiju preklapati).</summary>
    public static string? CheckCorners(Pv p, double w, double h)
    {
        var (_, s) = Corners(p);
        if (s[0] + s[1] > w + Tolerance.Geometric || s[3] + s[2] > w + Tolerance.Geometric)
        {
            return "Kutovi su preveliki za širinu b.";
        }

        if (s[0] + s[3] > h + Tolerance.Geometric || s[1] + s[2] > h + Tolerance.Geometric)
        {
            return "Kutovi su preveliki za visinu h.";
        }

        return null;
    }

    /// <summary>
    /// Pravokutnik w×h (donji-lijevi kut u (0,0), CCW) s vrstom kuta po kutu. <paramref name="top"/> dodaje
    /// izrez na gornjem bridu (put ide s desna na lijevo, y = h) prije kuta 4.
    /// </summary>
    public static ImportedEntity CornerRect(double w, double h, int[] t, double[] s, Action<PathB>? top = null, Action<PathB>? bottom = null)
    {
        var p = new[] { (0.0, 0.0), (w, 0.0), (w, h), (0.0, h) };
        var inn = new[] { (0.0, -1.0), (1.0, 0.0), (0.0, 1.0), (-1.0, 0.0) };
        var outd = new[] { (1.0, 0.0), (0.0, 1.0), (-1.0, 0.0), (0.0, -1.0) };
        var sz = new double[4];
        for (var i = 0; i < 4; i++)
        {
            sz[i] = t[i] == 0 ? 0.0 : Math.Min(s[i], Math.Min(w, h) / 2.0);
        }

        var b = new PathB(p[0].Item1 + (outd[0].Item1 * sz[0]), p[0].Item2 + (outd[0].Item2 * sz[0]));
        bottom?.Invoke(b);
        foreach (var i in new[] { 1, 2, 3, 0 })
        {
            Corner(b, p[i], inn[i], outd[i], t[i], sz[i]);
            if (i == 2)
            {
                top?.Invoke(b);
            }
        }

        return b.Close("SHAPE/PLATE");
    }

    private static void Corner(PathB b, (double X, double Y) pt, (double X, double Y) inn, (double X, double Y) outd, int t, double s)
    {
        if (t == 0 || s < Tolerance.Geometric)
        {
            b.Line(pt.X, pt.Y);
            return;
        }

        double ax = pt.X - (inn.X * s), ay = pt.Y - (inn.Y * s);
        double bx = pt.X + (outd.X * s), by = pt.Y + (outd.Y * s);
        b.Line(ax, ay);
        switch (t)
        {
            case 1:
                b.Arc(ax + (outd.X * s), ay + (outd.Y * s), bx, by);
                break;
            case 3:
                b.Arc(pt.X, pt.Y, bx, by, ccw: false);
                break;
            case 4:
                b.Line(ax + (outd.X * s), ay + (outd.Y * s));
                b.Line(bx, by);
                break;
            default:
                b.Line(bx, by);
                break;
        }
    }

    /// <summary>Ploča b×h s kutovima iz parametara (bez izreza).</summary>
    public static ImportedEntity Plate(Pv p, double w, double h)
    {
        var (t, s) = Corners(p);
        return CornerRect(w, h, t, s);
    }

    /// <summary>Kote b i h pravokutne ploče (ispod i lijevo).</summary>
    public static List<ShapeDimension> PlateDims(double w, double h)
    {
        var k = Math.Max(w, h) * 0.08;
        return
        [
            Dm.Lin(0, 0, w, 0, -k, "b"),
            Dm.Lin(0, h, 0, 0, -k, "h"),
        ];
    }

    // ---------------- ovojnica kružnica (spojnice, poluge, rombaste prirubnice) ----------------

    /// <summary>Vanjska tangenta s DESNE strane smjera c1→c2 (za obilazak CCW): točke na obje kružnice.</summary>
    public static (Point2 A, Point2 B)? Tangent((double X, double Y, double R) c1, (double X, double Y, double R) c2)
    {
        double dx = c2.X - c1.X, dy = c2.Y - c1.Y;
        var l = Math.Sqrt((dx * dx) + (dy * dy));
        if (l < Tolerance.Geometric || Math.Abs(c1.R - c2.R) >= l)
        {
            return null;
        }

        double ux = dx / l, uy = dy / l;
        double nx = uy, ny = -ux; // desna normala
        var alpha = (c1.R - c2.R) / l;
        var beta = Math.Sqrt(1.0 - (alpha * alpha));
        double mx = (alpha * ux) + (beta * nx), my = (alpha * uy) + (beta * ny);
        return (new Point2(c1.X + (c1.R * mx), c1.Y + (c1.R * my)), new Point2(c2.X + (c2.R * mx), c2.Y + (c2.R * my)));
    }

    /// <summary>Je li lanac kružnica (redom CCW) ispravna konveksna ovojnica (sve tangente postoje, samo lijevi zaokreti).</summary>
    public static bool ChainValid(IReadOnlyList<(double X, double Y, double R)> cs)
    {
        var m = cs.Count;
        var tan = new (Point2 A, Point2 B)[m];
        for (var k = 0; k < m; k++)
        {
            var t = Tangent(cs[k], cs[(k + 1) % m]);
            if (t is null)
            {
                return false;
            }

            tan[k] = t.Value;
        }

        if (m < 3)
        {
            return true;
        }

        for (var k = 0; k < m; k++)
        {
            var d1 = tan[k].B - tan[k].A;
            var d2 = tan[(k + 1) % m].B - tan[(k + 1) % m].A;
            var cross = (d1.X * d2.Y) - (d1.Y * d2.X);
            if (cross < -1e-9 * d1.Length * d2.Length)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Kontura ovojnice lanca kružnica (redom CCW). Pretpostavlja <see cref="ChainValid"/>.</summary>
    public static ImportedEntity Chain(IReadOnlyList<(double X, double Y, double R)> cs)
    {
        var m = cs.Count;
        var tan = new (Point2 A, Point2 B)[m];
        for (var k = 0; k < m; k++)
        {
            tan[k] = Tangent(cs[k], cs[(k + 1) % m]) ?? (new Point2(cs[k].X, cs[k].Y), new Point2(cs[(k + 1) % m].X, cs[(k + 1) % m].Y));
        }

        var b = new PathB(tan[0].A.X, tan[0].A.Y);
        for (var k = 0; k < m; k++)
        {
            var next = (k + 1) % m;
            b.Line(tan[k].B.X, tan[k].B.Y);
            b.Arc(cs[next].X, cs[next].Y, tan[next].A.X, tan[next].A.Y);
        }

        return b.Close("SHAPE/HULL");
    }

    public static ImportedEntity Hole(double cx, double cy, double d) => Kit.Circ(cx, cy, d);

    /// <summary>Dodaje rupu samo ako je promjer &gt; 0.</summary>
    public static void HoleIf(List<ImportedEntity> into, double cx, double cy, double d)
    {
        if (d > Tolerance.Geometric)
        {
            into.Add(Kit.Circ(cx, cy, d));
        }
    }

    public static string F(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
}
