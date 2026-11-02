using System.Globalization;

namespace Inostvor.Cad;

/// <summary>Kružni luk kote (kotni luk kuta).</summary>
public sealed record CadDimArc(CadPoint Center, double Radius, double StartRadians, double SweepRadians);

/// <summary>
/// Izvedena slika kote: otvorene polilinije (kotne i pomoćne linije, strelice), kružni lukovi i potezi teksta. Nastaje iz podataka kote
/// (<see cref="CadDimGeometry.Build"/>) i nikad se ne sprema; spremaju se samo podaci.
/// </summary>
public sealed class CadDimGraphic
{
    internal CadDimGraphic(
        IReadOnlyList<IReadOnlyList<CadPoint>> lines,
        IReadOnlyList<CadDimArc> arcs,
        IReadOnlyList<IReadOnlyList<CadPoint>> textStrokes,
        string text,
        CadPoint textCenter,
        double textAngleRadians,
        CadPoint anchor,
        IReadOnlyList<IReadOnlyList<CadPoint>> plainLines,
        int bodyLineCount,
        IReadOnlyList<IReadOnlyList<IReadOnlyList<CadPoint>>> arrows)
    {
        BodyLineCount = bodyLineCount;
        Arrows = arrows;
        PlainLines = plainLines;
        Lines = lines;
        Arcs = arcs;
        TextStrokes = textStrokes;
        Text = text;
        TextCenter = textCenter;
        TextAngleRadians = textAngleRadians;
        Bounds = ComputeBounds(lines, arcs, textStrokes, anchor);
    }

    /// <summary>Kotne i pomoćne linije te strelice (otvorene polilinije).</summary>
    public IReadOnlyList<IReadOnlyList<CadPoint>> Lines { get; }

    /// <summary>Broj prvih poteza u <see cref="Lines"/> koji su kotne i pomoćne linije (iza njih su potezi strelica).</summary>
    public int BodyLineCount { get; }

    /// <summary>Strelice: svaka je skup poteza (obris i ispuna) jedne strelice.</summary>
    public IReadOnlyList<IReadOnlyList<IReadOnlyList<CadPoint>>> Arrows { get; }

    /// <summary>Samo kotne i pomoćne linije (dvije točke) — dio <see cref="Lines"/> koji se može prekinuti (DIMBREAK); bez strelica.</summary>
    public IReadOnlyList<IReadOnlyList<CadPoint>> PlainLines { get; }

    /// <summary>Kružni lukovi (kut).</summary>
    public IReadOnlyList<CadDimArc> Arcs { get; }

    /// <summary>Potezi teksta kote (vektorski font).</summary>
    public IReadOnlyList<IReadOnlyList<CadPoint>> TextStrokes { get; }

    /// <summary>Tekst kote.</summary>
    public string Text { get; }

    /// <summary>Središte teksta.</summary>
    public CadPoint TextCenter { get; }

    /// <summary>Kut teksta u radijanima.</summary>
    public double TextAngleRadians { get; }

    /// <summary>Okvir cijele kote (linije, lukovi i tekst).</summary>
    public CadBounds Bounds { get; }

    /// <summary>Najkraća udaljenost točke od bilo kojeg dijela kote (uključujući tekst).</summary>
    public double DistanceTo(CadPoint point)
    {
        var best = double.PositiveInfinity;
        foreach (var poly in Lines.Concat(TextStrokes))
        {
            for (var i = 1; i < poly.Count; i++)
            {
                best = Math.Min(best, CadArcMath.DistanceToSegment(poly[i - 1], poly[i], point));
            }
        }

        foreach (var arc in Arcs)
        {
            best = Math.Min(best, CadArcMath.DistanceToArc(arc.Center.X, arc.Center.Y, arc.Radius, arc.StartRadians, arc.SweepRadians, point));
        }

        return best;
    }

    private static CadBounds ComputeBounds(
        IReadOnlyList<IReadOnlyList<CadPoint>> lines,
        IReadOnlyList<CadDimArc> arcs,
        IReadOnlyList<IReadOnlyList<CadPoint>> textStrokes,
        CadPoint anchor)
    {
        var box = new CadBounds(anchor.X, anchor.Y, anchor.X, anchor.Y);
        foreach (var poly in lines.Concat(textStrokes))
        {
            foreach (var p in poly)
            {
                box = box.Union(new CadBounds(p.X, p.Y, p.X, p.Y));
            }
        }

        foreach (var arc in arcs)
        {
            box = box.Union(CadArcMath.ArcBounds(arc.Center.X, arc.Center.Y, arc.Radius, arc.StartRadians, arc.SweepRadians));
        }

        return box;
    }
}

/// <summary>
/// Izračun slike kote iz njezinih podataka (točke + stil): linearna/poravnata, polumjer, promjer, kut i ordinata. Čista funkcija:
/// isti ulaz uvijek daje istu sliku, pa je ponovno računanje (DIMREGEN, promjena stila, pomak geometrije) jednostavno.
/// </summary>
public static class CadDimGeometry
{
    private const double Eps = 1e-9;

    /// <summary>Izmjerena vrijednost kote (vidi <see cref="CadDimension.Measurement"/>).</summary>
    public static double Measure(CadDimension dim)
    {
        ArgumentNullException.ThrowIfNull(dim);
        switch (dim.Kind)
        {
            case CadDimKind.Linear:
            {
                var theta = dim.Rotation * Math.PI / 180.0;
                return Math.Abs(((dim.P2.X - dim.P1.X) * Math.Cos(theta)) + ((dim.P2.Y - dim.P1.Y) * Math.Sin(theta)));
            }

            case CadDimKind.Aligned:
                return Dist(dim.P1, dim.P2);
            case CadDimKind.Radius:
                return Dist(dim.P1, dim.P2);
            case CadDimKind.Diameter:
                return 2.0 * Dist(dim.P1, dim.P2);
            case CadDimKind.Angular:
                return AngularArc(dim, out _, out var sweep) ? sweep * 180.0 / Math.PI : 0.0;
            case CadDimKind.Ordinate:
                return dim.OrdinateX ? dim.P1.X - dim.P3.X : dim.P1.Y - dim.P3.Y;
            case CadDimKind.Arc:
                return AngularArc(dim, out _, out var arcSweep) ? Dist(dim.P1, dim.P2) * arcSweep : 0.0;
            default:
                return 0.0;
        }
    }

    /// <summary>Tekst kote: izmjera s prefiksom/sufiksom stila ili zamjenski tekst (<see cref="CadDimension.TextOverride"/>).</summary>
    public static string TextOf(CadDimension dim)
    {
        ArgumentNullException.ThrowIfNull(dim);
        var measured = MeasuredText(dim);
        var over = dim.TextOverride;
        if (string.IsNullOrEmpty(over))
        {
            return measured;
        }

        if (over == " ")
        {
            return string.Empty;
        }

        return over.Replace("<>", measured, StringComparison.Ordinal);
    }

    /// <summary>Broj kao u stilu: decimale, mjerilo, decimalni znak i uklanjanje završnih nula (bez prefiksa i sufiksa).</summary>
    public static string FormatNumber(double value, CadDimStyle style, bool angular)
    {
        ArgumentNullException.ThrowIfNull(style);
        var decimals = angular ? style.AngularDecimals : style.Decimals;
        var scaled = angular ? value : value * style.LinearScale;
        if (Math.Abs(scaled) < 0.5 * Math.Pow(10, -decimals))
        {
            scaled = 0.0;
        }

        var text = scaled.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        if (style.SuppressTrailingZeros && text.Contains('.', StringComparison.Ordinal))
        {
            text = text.TrimEnd('0').TrimEnd('.');
            if (text.Length == 0 || text == "-")
            {
                text = "0";
            }
        }

        return style.DecimalSeparator == '.' ? text : text.Replace('.', style.DecimalSeparator);
    }

    /// <summary>Slika kote. Neispravna (nekonačna) ulazna točka daje praznu sliku.</summary>
    public static CadDimGraphic Build(CadDimension dim) => Build(dim, null);

    /// <summary>
    /// Slika kote s prekidima (DIMBREAK): <paramref name="find"/> daje objekte iz <see cref="CadDimension.BreakIds"/>
    /// (<c>null</c> = bez prekida). Prekidaju se samo kotne i pomoćne linije, ne strelice ni tekst.
    /// </summary>
    public static CadDimGraphic Build(CadDimension dim, Func<int, CadEntity?>? find)
    {
        ArgumentNullException.ThrowIfNull(dim);
        var c = new Ctx(dim, find);
        if (!AllFinite(dim))
        {
            return c.Finish(dim.P1);
        }

        switch (dim.Kind)
        {
            case CadDimKind.Linear:
            case CadDimKind.Aligned:
                BuildLinear(c, dim);
                break;
            case CadDimKind.Radius:
                BuildRadius(c, dim);
                break;
            case CadDimKind.Diameter:
                BuildDiameter(c, dim);
                break;
            case CadDimKind.Angular:
            case CadDimKind.Arc:
                BuildAngular(c, dim);
                break;
            case CadDimKind.Ordinate:
                BuildOrdinate(c, dim);
                break;
            default:
                break;
        }

        return c.Finish(dim.P1);
    }

    /// <summary>
    /// Id-evi objekata koji sijeku kotnu ili pomoćnu liniju kote (za automatski DIMBREAK). Kote se međusobno ne prekidaju.
    /// </summary>
    public static IReadOnlyList<int> CrossingIds(CadDimension dim, IEnumerable<CadEntity> entities)
    {
        ArgumentNullException.ThrowIfNull(dim);
        ArgumentNullException.ThrowIfNull(entities);
        var plain = Build(dim with { BreakIds = [] }).PlainLines;
        var result = new List<int>();
        var hits = new List<CadPoint>();
        foreach (var entity in entities)
        {
            if (entity is CadDimension)
            {
                continue;
            }

            var prims = CadSnap.PrimsOf(entity);
            var crosses = false;
            foreach (var line in plain)
            {
                var segment = CadSnap.Prim.Seg(line[0], line[1]);
                foreach (var prim in prims)
                {
                    hits.Clear();
                    CadSnap.Intersect(segment, prim, hits);
                    if (hits.Count > 0)
                    {
                        crosses = true;
                        break;
                    }
                }

                if (crosses)
                {
                    break;
                }
            }

            if (crosses)
            {
                result.Add(entity.Id);
            }
        }

        return result;
    }

    /// <summary>Kut teksta koji se čita odozdo: [-90°, 90°] (obrnuti se okreće za 180°).</summary>
    public static double ReadableAngle(double radians)
    {
        var a = radians % (2 * Math.PI);
        if (a > Math.PI)
        {
            a -= 2 * Math.PI;
        }
        else if (a <= -Math.PI)
        {
            a += 2 * Math.PI;
        }

        if (a > (Math.PI / 2) + 1e-9)
        {
            a -= Math.PI;
        }
        else if (a <= -(Math.PI / 2) + 1e-9)
        {
            a += Math.PI;
        }

        return a;
    }

    /// <summary>Kutni luk kote: početni kut i raspon (radijani) po pravilu „luk prolazi kroz P4". <c>false</c> za degeneriran kut.</summary>
    internal static bool AngularArc(CadDimension dim, out double start, out double sweep)
    {
        start = 0;
        sweep = 0;
        var v = dim.P1;
        if (Dist(v, dim.P2) < Eps || Dist(v, dim.P3) < Eps)
        {
            return false;
        }

        var aA = Math.Atan2(dim.P2.Y - v.Y, dim.P2.X - v.X);
        var aB = Math.Atan2(dim.P3.Y - v.Y, dim.P3.X - v.X);
        var s1 = Normalize(aB - aA);
        if (s1 < 1e-12 || s1 > (2 * Math.PI) - 1e-12)
        {
            return false;
        }

        if (dim.Kind == CadDimKind.Arc)
        {
            // Kota luka mjeri točno luk od P2 do P3 suprotno od kazaljke (P4 samo određuje polumjer kotnog luka).
            start = Normalize(aA);
            sweep = s1;
            return true;
        }

        var through = Dist(v, dim.P4) < Eps ? aA + (s1 / 2) : Math.Atan2(dim.P4.Y - v.Y, dim.P4.X - v.X);
        if (CadArcMath.InSweep(Normalize(through), Normalize(aA), s1))
        {
            start = Normalize(aA);
            sweep = s1;
        }
        else
        {
            start = Normalize(aB);
            sweep = Normalize(aA - aB);
        }

        return sweep > 1e-12;
    }

    private static string MeasuredText(CadDimension dim)
    {
        var s = dim.Style;
        switch (dim.Kind)
        {
            case CadDimKind.Angular:
                return FormatNumber(Measure(dim), s, angular: true) + "°";
            case CadDimKind.Radius:
                return "R" + s.Prefix + FormatNumber(Measure(dim), s, angular: false) + s.Suffix;
            case CadDimKind.Diameter:
                return "Ø" + s.Prefix + FormatNumber(Measure(dim), s, angular: false) + s.Suffix;
            case CadDimKind.Ordinate:
                return FormatNumber(Measure(dim), s, angular: false);
            case CadDimKind.Arc:
                return "⌒" + s.Prefix + FormatNumber(Measure(dim), s, angular: false) + s.Suffix;
            default:
                return s.Prefix + FormatNumber(Measure(dim), s, angular: false) + s.Suffix;
        }
    }

    private static bool AllFinite(CadDimension d)
        => IsFinite(d.P1) && IsFinite(d.P2) && IsFinite(d.P3) && IsFinite(d.P4) && double.IsFinite(d.Rotation)
           && (d.TextPosition is not { } t || IsFinite(t));

    private static bool IsFinite(CadPoint p) => double.IsFinite(p.X) && double.IsFinite(p.Y);

    // ------------------------------------------------------------------------------------------------ linearna / poravnata

    private static void BuildLinear(Ctx c, CadDimension d)
    {
        var theta = d.Kind == CadDimKind.Linear ? d.Rotation * Math.PI / 180.0 : Math.Atan2(d.P2.Y - d.P1.Y, d.P2.X - d.P1.X);
        if (d.Kind == CadDimKind.Aligned && Dist(d.P1, d.P2) < Eps)
        {
            return;
        }

        var u = new CadPoint(Math.Cos(theta), Math.Sin(theta));
        var n = new CadPoint(-u.Y, u.X);
        var d1 = Add(d.P1, Mul(n, Dot(Sub(d.P3, d.P1), n)));
        var d2 = Add(d.P2, Mul(n, Dot(Sub(d.P3, d.P2), n)));

        if (!c.Style.SuppressExtension1)
        {
            ExtensionLine(c, d.P1, d1, n);
        }

        if (!c.Style.SuppressExtension2)
        {
            ExtensionLine(c, d.P2, d2, n);
        }

        DimLine(c, d1, d2, c.Text);
    }

    private static void ExtensionLine(Ctx c, CadPoint origin, CadPoint onDimLine, CadPoint fallbackNormal)
    {
        var v = Sub(onDimLine, origin);
        var dist = Len(v);
        var dir = dist > Eps ? Mul(v, 1.0 / dist) : fallbackNormal;
        if (dist <= c.ExtensionOffset + Eps)
        {
            return; // pomoćna linija bi bila nevidljiva (kotna linija je unutar razmaka od ishodišta)
        }

        c.Line(Add(origin, Mul(dir, c.ExtensionOffset)), Add(onDimLine, Mul(dir, c.ExtensionExtend)));
    }

    /// <summary>Kotna linija od <paramref name="d1"/> do <paramref name="d2"/> sa strelicama i tekstom (strelice i tekst unutra ili vani, već prema prostoru).</summary>
    private static void DimLine(Ctx c, CadPoint d1, CadPoint d2, string text)
    {
        var s = c.Style;
        var vec = Sub(d2, d1);
        var len = Len(vec);
        var uw = len > Eps ? Mul(vec, 1.0 / len) : new CadPoint(1, 0);
        var lineAngle = Math.Atan2(uw.Y, uw.X);
        var ta = s.TextAligned ? ReadableAngle(lineAngle) : 0.0;
        var w = c.TextWidth(text);
        var h = c.TextHeight;
        var g = c.Gap;
        var a = c.Arrow;
        var hasText = w > 0;
        var mid = Lerp(d1, d2, 0.5);
        var arrowsInside = len >= (2 * a) - Eps;
        var sideText = hasText && !s.TextAligned && Math.Abs(Math.Sin(lineAngle - ta)) > 0.5;

        bool textInside;
        if (!hasText || sideText)
        {
            textInside = true;
        }
        else
        {
            textInside = s.TextAbove ? w + (2 * g) <= len : (2 * a) + w + (2 * g) <= len;
        }

        var center = mid;
        var breakAtText = false;
        if (c.ManualText is { } manual)
        {
            center = manual;
        }
        else if (hasText && textInside)
        {
            if (sideText)
            {
                var side = SideVector(uw);
                center = Add(mid, Mul(side, g + HalfExtent(ta, side, w, h)));
            }
            else if (s.TextAbove)
            {
                center = Add(mid, Mul(new CadPoint(-Math.Sin(ta), Math.Cos(ta)), g + (h / 2)));
            }
            else
            {
                breakAtText = true;
            }
        }
        else if (hasText)
        {
            var beyond = arrowsInside ? a + g + (w / 2) : (2 * a) + g + (w / 2);
            center = Add(d2, Mul(uw, beyond));
            if (s.TextAbove && !sideText)
            {
                center = Add(center, Mul(new CadPoint(-Math.Sin(ta), Math.Cos(ta)), g + (h / 2)));
            }
        }

        var box = breakAtText && c.ManualText is null ? new TextBox(center, ta, w + (2 * g), h + (2 * g)) : (TextBox?)null;

        // Kod strelica koje nemaju tijelo (kosa crtica, bez strelice) kotna linija može strčati iza pomoćnih linija (DIMDLE).
        var extend = s.Arrow is CadDimArrow.Oblique or CadDimArrow.None ? c.Scaled(s.DimLineExtend) : 0.0;
        var p1 = Sub(d1, Mul(uw, extend));
        var p2 = Add(d2, Mul(uw, extend));

        if (arrowsInside)
        {
            c.Arrowhead(d1, uw);
            c.Arrowhead(d2, Mul(uw, -1));
            DrawMainLine(c, p1, p2, box);
        }
        else
        {
            c.Arrowhead(d1, Mul(uw, -1));
            c.Arrowhead(d2, uw);
            DrawMainLine(c, p1, p2, box);
            if (s.Arrow != CadDimArrow.None)
            {
                c.Line(Sub(d1, Mul(uw, 2 * a)), d1);
                c.Line(d2, Add(d2, Mul(uw, 2 * a)));
            }
        }

        c.SetText(text, center, ta);
    }

    private static void DrawMainLine(Ctx c, CadPoint p1, CadPoint p2, TextBox? box)
    {
        var s = c.Style;
        if (s.SuppressDimLine1 && s.SuppressDimLine2)
        {
            return;
        }

        if (!s.SuppressDimLine1 && !s.SuppressDimLine2)
        {
            ClippedLine(c, p1, p2, box);
            return;
        }

        var mid = Lerp(p1, p2, 0.5);
        if (!s.SuppressDimLine1)
        {
            ClippedLine(c, p1, mid, box);
        }

        if (!s.SuppressDimLine2)
        {
            ClippedLine(c, mid, p2, box);
        }
    }

    private static void ClippedLine(Ctx c, CadPoint p, CadPoint q, TextBox? box)
    {
        if (box is not { } b)
        {
            c.Line(p, q);
            return;
        }

        var cos = Math.Cos(-b.Angle);
        var sin = Math.Sin(-b.Angle);
        CadPoint Local(CadPoint pt)
        {
            var x = pt.X - b.Center.X;
            var y = pt.Y - b.Center.Y;
            return new CadPoint((x * cos) - (y * sin), (x * sin) + (y * cos));
        }

        var lp = Local(p);
        var lq = Local(q);
        var dx = lq.X - lp.X;
        var dy = lq.Y - lp.Y;
        var hw = b.Width / 2;
        var hh = b.Height / 2;
        var t0 = 0.0;
        var t1 = 1.0;
        if (!ClipStep(-dx, lp.X + hw, ref t0, ref t1) || !ClipStep(dx, hw - lp.X, ref t0, ref t1)
            || !ClipStep(-dy, lp.Y + hh, ref t0, ref t1) || !ClipStep(dy, hh - lp.Y, ref t0, ref t1))
        {
            c.Line(p, q);
            return;
        }

        if (t0 > 1e-9)
        {
            c.Line(p, Lerp(p, q, t0));
        }

        if (t1 < 1 - 1e-9)
        {
            c.Line(Lerp(p, q, t1), q);
        }
    }

    private static bool ClipStep(double p, double q, ref double t0, ref double t1)
    {
        if (Math.Abs(p) < 1e-12)
        {
            return q >= 0;
        }

        var r = q / p;
        if (p < 0)
        {
            if (r > t1)
            {
                return false;
            }

            if (r > t0)
            {
                t0 = r;
            }
        }
        else
        {
            if (r < t0)
            {
                return false;
            }

            if (r < t1)
            {
                t1 = r;
            }
        }

        return true;
    }

    // ------------------------------------------------------------------------------------------------ polumjer / promjer

    private static void BuildRadius(Ctx c, CadDimension d)
    {
        var center = d.P1;
        var q = d.P2;
        var r = Dist(center, q);
        if (r < Eps)
        {
            return;
        }

        var e = Mul(Sub(q, center), 1.0 / r);

        // Kotna linija zadano ide do središta; korisnik je može skratiti pa počinje na udaljenosti LineStart od središta.
        var from = d.LineStart > Eps && d.LineStart < r - Eps ? Add(center, Mul(e, d.LineStart)) : center;
        var s = c.Style;
        var text = c.Text;
        var w = c.TextWidth(text);
        var h = c.TextHeight;
        var g = c.Gap;
        var a = c.Arrow;
        var ea = Math.Atan2(e.Y, e.X);
        var ta = s.TextAligned ? ReadableAngle(ea) : 0.0;
        var tn = new CadPoint(-Math.Sin(ta), Math.Cos(ta));

        if (c.ManualText is { } manual)
        {
            c.Arrowhead(q, Mul(e, -1));
            var toText = Sub(manual, q);
            var dist = Len(toText);
            var end = dist > Eps ? Sub(manual, Mul(toText, Math.Min(dist, (w / 2) + g) / dist)) : q;
            c.Line(from, q);
            c.Line(q, end);
            c.SetText(text, manual, ta);
            return;
        }

        var inside = w <= 0 || r >= a + w + (2 * g);
        if (inside)
        {
            c.Arrowhead(q, Mul(e, -1));
            var mid = Lerp(from, q, 0.5);
            var tc = mid;
            TextBox? box = null;
            if (w > 0)
            {
                if (s.TextAbove)
                {
                    tc = Add(mid, Mul(tn, g + HalfExtent(ta, tn, w, h)));
                }
                else
                {
                    box = new TextBox(mid, ta, w + (2 * g), h + (2 * g));
                }
            }

            ClippedLine(c, from, q, box);
            c.SetText(text, tc, ta);
            return;
        }

        c.Arrowhead(q, e);
        var tail = Add(q, Mul(e, w + (2 * g) + a));
        c.Line(q, tail);
        var anchor = Add(q, Mul(e, a + g + (w / 2)));
        var textCenter = s.TextAligned
            ? Add(anchor, Mul(tn, g + (h / 2)))
            : Add(anchor, Mul(new CadPoint(0, 1), g + (h / 2)));
        c.SetText(text, textCenter, ta);
    }

    private static void BuildDiameter(Ctx c, CadDimension d)
    {
        var center = d.P1;
        var q = d.P2;
        if (Dist(center, q) < Eps)
        {
            return;
        }

        var opposite = new CadPoint((2 * center.X) - q.X, (2 * center.Y) - q.Y);
        DimLine(c, opposite, q, c.Text);
    }

    // ------------------------------------------------------------------------------------------------ kut

    private static void BuildAngular(Ctx c, CadDimension d)
    {
        if (!AngularArc(d, out var start, out var sweep))
        {
            return;
        }

        var v = d.P1;
        var radius = Dist(v, d.P4);
        if (radius < Eps)
        {
            radius = Math.Max(Dist(v, d.P2), Dist(v, d.P3));
        }

        var s = c.Style;
        AngularExtension(c, v, d.P2, radius, s.SuppressExtension1);
        AngularExtension(c, v, d.P3, radius, s.SuppressExtension2);

        var a = c.Arrow;
        var text = c.Text;
        var w = c.TextWidth(text);
        var h = c.TextHeight;
        var g = c.Gap;
        var end = start + sweep;
        var shift = a > 0 ? Math.Min(a / radius, sweep / 2) : 0.0;

        // Strelice su tangencijalne na luk; tijelo luka počinje na njihovoj osnovici.
        var tip1 = PointOnCircle(v, radius, start);
        var tip2 = PointOnCircle(v, radius, end);
        c.Arrowhead(tip1, new CadPoint(-Math.Sin(start), Math.Cos(start)));
        c.Arrowhead(tip2, new CadPoint(Math.Sin(end), -Math.Cos(end)));

        var am = start + (sweep / 2);
        var ta = s.TextAligned ? ReadableAngle(am + (Math.PI / 2)) : 0.0;
        var mid = PointOnCircle(v, radius, am);
        var center = mid;
        var arcStart = start + shift;
        var arcEnd = end - shift;
        var splitHalf = 0.0;
        if (c.ManualText is { } manual)
        {
            center = manual;
        }
        else if (w > 0)
        {
            if (s.TextAbove)
            {
                // „Iznad” = na strani u koju gleda vrh slova (gore u smjeru čitanja), a ne radijalno van: kad je luk ispod vrha kuta,
                // tekst je ipak iznad luka.
                var up = new CadPoint(-Math.Sin(ta), Math.Cos(ta));
                center = Add(mid, Mul(up, g + HalfExtent(ta, up, w, h)));
            }
            else
            {
                splitHalf = ((w / 2) + g) / radius;
            }
        }

        if (splitHalf > 0 && splitHalf < (arcEnd - arcStart) / 2)
        {
            c.Arc(v, radius, arcStart, (am - splitHalf) - arcStart);
            c.Arc(v, radius, am + splitHalf, arcEnd - (am + splitHalf));
        }
        else if (splitHalf <= 0 && arcEnd > arcStart)
        {
            c.Arc(v, radius, arcStart, arcEnd - arcStart);
        }

        c.SetText(text, center, ta);
    }

    private static void AngularExtension(Ctx c, CadPoint vertex, CadPoint through, double radius, bool suppressed)
    {
        if (suppressed)
        {
            return;
        }

        var d = Dist(vertex, through);
        if (d < Eps)
        {
            return;
        }

        var dir = Mul(Sub(through, vertex), 1.0 / d);
        // Kao u AutoCAD-u: pomoćna linija se crta tek kad kotni luk izlazi izvan definicijske točke (od nje, s odmakom DIMEXO, do luka
        // + DIMEXE). Dok luk leži unutar dužine, dužina je sama pomoćna linija pa se ništa ne crta.
        if (radius >= d)
        {
            c.Line(Add(vertex, Mul(dir, d + c.ExtensionOffset)), Add(vertex, Mul(dir, radius + c.ExtensionExtend)));
        }
    }

    // ------------------------------------------------------------------------------------------------ ordinata

    private static void BuildOrdinate(Ctx c, CadDimension d)
    {
        var feature = d.P1;
        var end = d.OrdinateX ? new CadPoint(feature.X, d.P2.Y) : new CadPoint(d.P2.X, feature.Y);
        var v = Sub(end, feature);
        var len = Len(v);
        if (len < Eps)
        {
            return;
        }

        var dir = Mul(v, 1.0 / len);
        var start = len > c.ExtensionOffset ? Add(feature, Mul(dir, c.ExtensionOffset)) : feature;
        c.Line(start, end);

        var text = c.Text;
        var w = c.TextWidth(text);
        var h = c.TextHeight;
        var g = c.Gap;
        var half = d.OrdinateX ? h / 2 : w / 2;
        var center = c.ManualText ?? Add(end, Mul(dir, g + half));
        c.SetText(text, center, 0.0);
    }

    // ------------------------------------------------------------------------------------------------ pomoćno

    private static CadPoint PointOnCircle(CadPoint center, double radius, double angle)
        => new(center.X + (radius * Math.Cos(angle)), center.Y + (radius * Math.Sin(angle)));

    /// <summary>Polovica proširenja okvira teksta (širina <paramref name="w"/>, visina <paramref name="h"/>, zakrenut za <paramref name="textAngle"/>) duž smjera.</summary>
    private static double HalfExtent(double textAngle, CadPoint direction, double w, double h)
    {
        var dirAngle = Math.Atan2(direction.Y, direction.X);
        return 0.5 * ((w * Math.Abs(Math.Cos(dirAngle - textAngle))) + (h * Math.Abs(Math.Sin(dirAngle - textAngle))));
    }

    /// <summary>Okomica na smjer koja pokazuje udesno/gore: strana na koju se stavlja vodoravan tekst uz kosu ili okomitu liniju.</summary>
    private static CadPoint SideVector(CadPoint lineDirection)
    {
        var n = new CadPoint(-lineDirection.Y, lineDirection.X);
        return n.X > 1e-9 || (Math.Abs(n.X) <= 1e-9 && n.Y > 0) ? n : new CadPoint(-n.X, -n.Y);
    }

    private static double Normalize(double radians)
    {
        var a = radians % (2 * Math.PI);
        return a < 0 ? a + (2 * Math.PI) : a;
    }

    private static CadPoint Add(CadPoint a, CadPoint b) => new(a.X + b.X, a.Y + b.Y);

    private static CadPoint Sub(CadPoint a, CadPoint b) => new(a.X - b.X, a.Y - b.Y);

    private static CadPoint Mul(CadPoint a, double k) => new(a.X * k, a.Y * k);

    private static double Dot(CadPoint a, CadPoint b) => (a.X * b.X) + (a.Y * b.Y);

    private static double Len(CadPoint a) => Math.Sqrt((a.X * a.X) + (a.Y * a.Y));

    private static double Dist(CadPoint a, CadPoint b) => Len(Sub(a, b));

    private static CadPoint Lerp(CadPoint a, CadPoint b, double t) => new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t));

    private readonly record struct TextBox(CadPoint Center, double Angle, double Width, double Height);

    /// <summary>Spremnik slike kote koji se puni tijekom izračuna.</summary>
    private sealed class Ctx
    {
        private readonly List<IReadOnlyList<CadPoint>> _lines = [];
        private readonly List<CadDimArc> _arcs = [];
        private IReadOnlyList<IReadOnlyList<CadPoint>> _textStrokes = [];
        private string _text = string.Empty;
        private CadPoint _textCenter;
        private double _textAngle;

        private readonly List<CadSnap.Prim> _breakers = [];
        private readonly List<IReadOnlyList<CadPoint>> _plain = [];

        public Ctx(CadDimension dim, Func<int, CadEntity?>? find = null)
        {
            if (find is not null && dim.BreakIds.Count > 0)
            {
                foreach (var id in dim.BreakIds)
                {
                    if (find(id) is { } other and not CadDimension)
                    {
                        _breakers.AddRange(CadSnap.PrimsOf(other));
                    }
                }
            }

            Dim = dim;
            Style = dim.Style;
            var k = Style.OverallScale;
            TextHeight = Style.TextHeight * k;
            Arrow = Style.ArrowSize * k;
            Gap = Style.TextGap * k;
            ExtensionOffset = Style.ExtensionOffset * k;
            ExtensionExtend = Style.ExtensionExtend * k;
            Text = TextOf(dim);
            ManualText = dim.TextPosition;
            _textCenter = dim.P1;
        }

        public CadDimension Dim { get; }

        public CadDimStyle Style { get; }

        public double TextHeight { get; }

        public double Arrow { get; }

        public double Gap { get; }

        public double ExtensionOffset { get; }

        public double ExtensionExtend { get; }

        public string Text { get; }

        public CadPoint? ManualText { get; }

        public double Scaled(double value) => value * Style.OverallScale;

        public double TextWidth(string text) => text.Length == 0 ? 0.0 : CadStrokeFont.Width(text, TextHeight, Style.Font, Style.FontFamily);

        public void Line(CadPoint a, CadPoint b)
        {
            var length = Dist(a, b);
            if (length <= Eps)
            {
                return;
            }

            _plain.Add([a, b]);
            var half = Scaled(Style.BreakSize) / 2;
            if (_breakers.Count == 0 || half <= Eps)
            {
                _lines.Add([a, b]);
                return;
            }

            var hits = new List<CadPoint>();
            var segment = CadSnap.Prim.Seg(a, b);
            foreach (var prim in _breakers)
            {
                CadSnap.Intersect(segment, prim, hits);
            }

            if (hits.Count == 0)
            {
                _lines.Add([a, b]);
                return;
            }

            var ux = (b.X - a.X) / length;
            var uy = (b.Y - a.Y) / length;
            var cuts = hits
                .Select(p => ((p.X - a.X) * ux) + ((p.Y - a.Y) * uy))
                .Order()
                .ToList();
            var cursor = 0.0;
            foreach (var t in cuts)
            {
                var from = Math.Max(t - half, 0.0);
                if (from > cursor + Eps)
                {
                    _lines.Add([Lerp(a, b, cursor / length), Lerp(a, b, from / length)]);
                }

                cursor = Math.Max(cursor, t + half);
            }

            if (cursor < length - Eps)
            {
                _lines.Add([Lerp(a, b, cursor / length), b]);
            }
        }

        public void Arc(CadPoint center, double radius, double start, double sweep)
        {
            if (radius > Eps && sweep > 1e-9)
            {
                _arcs.Add(new CadDimArc(center, radius, start, sweep));
            }
        }

        public void SetText(string text, CadPoint center, double angle)
        {
            _text = text;
            _textCenter = center;
            _textAngle = angle;
            _textStrokes = text.Length == 0 ? [] : CadStrokeFont.Layout(text, TextHeight, center, angle, Style.Font, Style.FontFamily);
        }

        /// <summary>Strelica s vrhom u <paramref name="tip"/>; <paramref name="back"/> je jedinični smjer kojim se tijelo strelice proteže od vrha.</summary>
        public void Arrowhead(CadPoint tip, CadPoint back)
        {
            var size = Arrow;
            if (!(size > Eps) || Style.Arrow == CadDimArrow.None)
            {
                return;
            }

            var perp = new CadPoint(-back.Y, back.X);
            var shape = new List<IReadOnlyList<CadPoint>>();
            switch (Style.Arrow)
            {
                case CadDimArrow.ClosedFilled:
                case CadDimArrow.ClosedBlank:
                {
                    var baseCenter = Add(tip, Mul(back, size));
                    var half = size / 6.0;
                    var b1 = Add(baseCenter, Mul(perp, half));
                    var b2 = Sub(baseCenter, Mul(perp, half));
                    shape.Add([tip, b1, b2, tip]);
                    if (Style.Arrow == CadDimArrow.ClosedFilled)
                    {
                        // Renderer ne ispunjava; ispuna se oponaša gustim crtama od vrha prema osnovici.
                        foreach (var k in FillFractions)
                        {
                            shape.Add([tip, Add(baseCenter, Mul(perp, half * k))]);
                        }
                    }

                    break;
                }

                case CadDimArrow.Open:
                {
                    var baseCenter = Add(tip, Mul(back, size));
                    var half = size * 0.2679;
                    shape.Add([Add(baseCenter, Mul(perp, half)), tip, Sub(baseCenter, Mul(perp, half))]);
                    break;
                }

                case CadDimArrow.Oblique:
                {
                    var t = Mul(Add(back, perp), 1.0 / Math.Sqrt(2));
                    shape.Add([Sub(tip, Mul(t, size / 2)), Add(tip, Mul(t, size / 2))]);
                    break;
                }

                case CadDimArrow.Dot:
                case CadDimArrow.DotBlank:
                {
                    // Krug promjera DIMASZ sa središtem u vrhu; ispuna kao koncentrični krugovi (renderer ne ispunjava).
                    var r = size / 2.0;
                    shape.Add(CirclePoints(tip, r));
                    if (Style.Arrow == CadDimArrow.Dot)
                    {
                        foreach (var k in DotFillFractions)
                        {
                            shape.Add(CirclePoints(tip, r * k));
                        }
                    }

                    break;
                }

                case CadDimArrow.Box:
                case CadDimArrow.BoxFilled:
                {
                    var h = size / 2.0;
                    var p1 = Add(Add(tip, Mul(back, h)), Mul(perp, h));
                    var p2 = Add(Sub(tip, Mul(back, h)), Mul(perp, h));
                    var p3 = Sub(Sub(tip, Mul(back, h)), Mul(perp, h));
                    var p4 = Sub(Add(tip, Mul(back, h)), Mul(perp, h));
                    shape.Add([p1, p2, p3, p4, p1]);
                    if (Style.Arrow == CadDimArrow.BoxFilled)
                    {
                        foreach (var k in BoxFillFractions)
                        {
                            var off = Mul(perp, h * k);
                            shape.Add([Add(Add(tip, Mul(back, h)), off), Add(Sub(tip, Mul(back, h)), off)]);
                        }
                    }

                    break;
                }

                default:
                    break;
            }

            if (shape.Count > 0)
            {
                _arrows.Add(shape);
            }
        }

        private static IReadOnlyList<CadPoint> CirclePoints(CadPoint center, double radius)
        {
            const int n = 24;
            var points = new CadPoint[n + 1];
            for (var i = 0; i <= n; i++)
            {
                var a = 2.0 * Math.PI * (i % n) / n;
                points[i] = new CadPoint(center.X + (radius * Math.Cos(a)), center.Y + (radius * Math.Sin(a)));
            }

            return points;
        }

        private static readonly double[] DotFillFractions = [0.8, 0.6, 0.4, 0.2];

        private static readonly double[] BoxFillFractions = [-0.75, -0.5, -0.25, 0.0, 0.25, 0.5, 0.75];

        public CadDimGraphic Finish(CadPoint anchor)
            => new(
                [.. _lines, .. _arrows.SelectMany(a => a)],
                _arcs.AsReadOnly(),
                _textStrokes,
                _text,
                _textCenter,
                _textAngle,
                anchor,
                _plain.AsReadOnly(),
                _lines.Count,
                _arrows.Select(a => (IReadOnlyList<IReadOnlyList<CadPoint>>)a.AsReadOnly()).ToList().AsReadOnly());

        private readonly List<List<IReadOnlyList<CadPoint>>> _arrows = [];

        private static readonly double[] FillFractions = [-0.67, -0.33, 0.0, 0.33, 0.67];
    }
}
