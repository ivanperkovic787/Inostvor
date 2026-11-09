using System.Globalization;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Properties panel CAD-a: redci GEOMETRIJE jednog entiteta po tipu (kao AutoCAD Properties). Čista funkcija nad modelom — sve se izračunava
/// iz postojećih podataka (bez promjene modela), u jedinicama crteža; kutovi u stupnjevima. Novi tip entiteta dobiva vlastitu granu.
/// </summary>
internal static class CadPropertyRows
{
    internal static IReadOnlyList<CadPropertyRow> Geometry(CadEntity entity, string unit)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return entity switch
        {
            CadLine l => ForLine(l, unit),
            CadCircle c => ForCircle(c, unit),
            CadArc a => ForArc(a, unit),
            CadPolyline p => ForPolyline(p, unit),
            CadEllipse e => ForEllipse(e, unit),
            CadSpline s => ForSpline(s, unit),
            CadDimension d => ForDimension(d, unit),
            CadText t => ForText(t, unit),
            CadConstructionLine g => [Plain("Ishodište X", g.Origin.X), Plain("Ishodište Y", g.Origin.Y), Ang("Kut", g.AngleDegrees)],
            CadInsert ins => [Text("Blok", ins.BlockName), Plain("Umetanje X", ins.Insertion.X), Plain("Umetanje Y", ins.Insertion.Y), Plain("Mjerilo", ins.Scale), Ang("Kut", ins.RotationDegrees)],
            _ => [],
        };
    }

    /// <summary>TEXT/MTEXT: sadržaj, font, visina, zakret, faktor širine, nagib, umetanje i poravnanje (MTEXT još širina okvira i razmak redaka).</summary>
    private static List<CadPropertyRow> ForText(CadText t, string unit)
    {
        var rows = new List<CadPropertyRow>
        {
            Text("Sadržaj", t.Content.ReplaceLineEndings(" / ")),
            Text("Font", t.Family.Length == 0 ? "(ugrađeni)" : t.Family),
            Len("Visina", t.Height, unit),
            Ang("Zakret", t.RotationDegrees),
            Plain("Faktor širine", t.WidthFactor),
            Ang("Nagib", t.ObliqueDegrees),
            Plain("Umetanje X", t.Insertion.X),
            Plain("Umetanje Y", t.Insertion.Y),
            Text("Poravnanje", t.Horizontal + " / " + t.Vertical),
        };
        if (t.IsMulti)
        {
            rows.Add(Len("Širina okvira", t.BoxWidth, unit));
            rows.Add(Plain("Razmak redaka", t.LineSpacing));
        }

        return rows;
    }

    private static string DimKindName(CadDimKind kind) => kind switch
    {
        CadDimKind.Linear => "Linearna",
        CadDimKind.Aligned => "Poravnata",
        CadDimKind.Radius => "Polumjer",
        CadDimKind.Diameter => "Promjer",
        CadDimKind.Angular => "Kutna",
        CadDimKind.Ordinate => "Ordinatna",
        CadDimKind.Arc => "Duljina luka",
        _ => kind.ToString(),
    };

    /// <summary>Kota: vrsta, izmjera, prikazani/zamjenski tekst, stil, definicijske točke, asocijativnost i prekidi.</summary>
    private static List<CadPropertyRow> ForDimension(CadDimension d, string unit)
    {
        var rows = new List<CadPropertyRow> { Text("Vrsta kote", DimKindName(d.Kind)) };
        switch (d.Kind)
        {
            case CadDimKind.Angular:
                rows.Add(Ang("Izmjera", d.Measurement));
                break;
            case CadDimKind.Ordinate:
                rows.Add(Len(d.OrdinateX ? "Izmjera (X)" : "Izmjera (Y)", d.Measurement, unit));
                break;
            default:
                rows.Add(Len("Izmjera", d.Measurement, unit));
                break;
        }

        rows.Add(Text("Tekst kote", d.DisplayText.Length == 0 ? "(bez teksta)" : d.DisplayText));
        rows.Add(Text("Zamjenski tekst", string.IsNullOrEmpty(d.TextOverride) ? "—" : d.TextOverride));
        rows.Add(Text("Stil kote", d.StyleName));
        if (d.Kind == CadDimKind.Linear)
        {
            rows.Add(Ang("Kut kotne linije", d.Rotation));
        }

        rows.Add(Plain("Točka 1 X", d.P1.X));
        rows.Add(Plain("Točka 1 Y", d.P1.Y));
        rows.Add(Plain("Točka 2 X", d.P2.X));
        rows.Add(Plain("Točka 2 Y", d.P2.Y));

        if (d.Kind is CadDimKind.Linear or CadDimKind.Aligned or CadDimKind.Angular or CadDimKind.Ordinate or CadDimKind.Arc)
        {
            rows.Add(Plain("Točka 3 X", d.P3.X));
            rows.Add(Plain("Točka 3 Y", d.P3.Y));
        }

        if (d.Kind is CadDimKind.Angular or CadDimKind.Arc)
        {
            rows.Add(Plain("Točka luka X", d.P4.X));
            rows.Add(Plain("Točka luka Y", d.P4.Y));
        }

        var links = d.Links().Count();
        rows.Add(Text("Asocijativna", links == 0 ? "Ne" : string.Create(CultureInfo.InvariantCulture, $"Da ({links} veza)")));
        if (d.BreakIds.Count > 0)
        {
            rows.Add(Text("Prekida", d.BreakIds.Count.ToString(CultureInfo.InvariantCulture)));
        }

        return rows;
    }

    /// <summary>Redci MASSPROP-a za lik: površina, opseg, težište, momenti tromosti oko ishodišta i težišta, polumjeri tromosti, glavni momenti.</summary>
    internal static IReadOnlyList<CadPropertyRow> Mass(MassProps m, string unit)
    {
        string Q(double v) => string.Create(CultureInfo.InvariantCulture, $"{CadEntityDescription.Num(v)} {unit}⁴");
        string C(double v) => string.Create(CultureInfo.InvariantCulture, $"{CadEntityDescription.Num(v)} {unit}³");
        var rows = new List<CadPropertyRow>
        {
            Area("Površina", m.Area, unit),
            Len("Opseg", m.Perimeter, unit),
            Plain("Težište X", m.Cx), Plain("Težište Y", m.Cy),
        };

        // Momenti otpora presjeka (savijanje) odmah ispod težišta: to je ono što se najčešće traži.
        if (double.IsFinite(m.Wx) && double.IsFinite(m.Wy))
        {
            rows.Add(new("Moment otpora Wx = Ix/cy", C(m.Wx)));
            rows.Add(new("Moment otpora Wy = Iy/cx", C(m.Wy)));
            rows.Add(Len("Najdalje vlakno cy", m.ExtentY, unit));
            rows.Add(Len("Najdalje vlakno cx", m.ExtentX, unit));
        }

        rows.Add(new("Ix (težište)", Q(m.IxxC)));
        rows.Add(new("Iy (težište)", Q(m.IyyC)));
        rows.Add(new("Ixy (težište)", Q(m.IxyC)));
        rows.Add(new("Ix (ishodište)", Q(m.IxxO)));
        rows.Add(new("Iy (ishodište)", Q(m.IyyO)));
        rows.Add(new("Ixy (ishodište)", Q(m.IxyO)));
        rows.Add(Len("Polumjer tromosti X", m.RxC, unit));
        rows.Add(Len("Polumjer tromosti Y", m.RyC, unit));
        rows.Add(new("Glavni moment I1", Q(m.I1)));
        rows.Add(new("Glavni moment I2", Q(m.I2)));
        rows.Add(Ang("Os najmanjeg momenta", m.AxisDegrees));
        return rows;
    }

    private static CadPropertyRow Len(string name, double v, string unit)
        => new(name, string.Create(CultureInfo.InvariantCulture, $"{CadEntityDescription.Num(v)} {unit}"));

    private static CadPropertyRow Plain(string name, double v) => new(name, CadEntityDescription.Num(v));

    private static CadPropertyRow Ang(string name, double degrees)
        => new(name, string.Create(CultureInfo.InvariantCulture, $"{CadEntityDescription.Num(degrees)}°"));

    private static CadPropertyRow Area(string name, double v, string unit)
        => new(name, string.Create(CultureInfo.InvariantCulture, $"{CadEntityDescription.Num(v)} {unit}²"));

    private static CadPropertyRow Text(string name, string v) => new(name, v);

    private static string YesNo(bool b) => b ? "Da" : "Ne";

    private static double Dist(double x1, double y1, double x2, double y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static double Deg(double radians) => radians * 180.0 / Math.PI;

    private static List<CadPropertyRow> ForLine(CadLine l, string unit)
    {
        var dx = l.End.X - l.Start.X;
        var dy = l.End.Y - l.Start.Y;
        var angle = Deg(Math.Atan2(dy, dx));
        if (angle < 0)
        {
            angle += 360.0;
        }

        return
        [
            Plain("Početak X", l.Start.X), Plain("Početak Y", l.Start.Y),
            Plain("Kraj X", l.End.X), Plain("Kraj Y", l.End.Y),
            Plain("Delta X", dx), Plain("Delta Y", dy),
            Len("Duljina", Math.Sqrt((dx * dx) + (dy * dy)), unit),
            Ang("Kut", angle),
        ];
    }

    private static List<CadPropertyRow> ForCircle(CadCircle c, string unit)
        =>
        [
            Plain("Središte X", c.Center.X), Plain("Središte Y", c.Center.Y),
            Len("Polumjer", c.Radius, unit), Len("Promjer", 2.0 * c.Radius, unit),
            Len("Opseg", 2.0 * Math.PI * c.Radius, unit),
            Area("Površina", Math.PI * c.Radius * c.Radius, unit),
        ];

    private static List<CadPropertyRow> ForArc(CadArc a, string unit)
    {
        var a0 = a.StartAngle * Math.PI / 180.0;
        var a1 = a.EndAngle * Math.PI / 180.0;
        return
        [
            Plain("Središte X", a.Center.X), Plain("Središte Y", a.Center.Y),
            Len("Polumjer", a.Radius, unit),
            Ang("Početni kut", a.StartAngle), Ang("Završni kut", a.EndAngle),
            Ang("Ukupni kut", Deg(a.SweepRadians)),
            Len("Duljina luka", a.Radius * a.SweepRadians, unit),
            Plain("Početak X", a.Center.X + (a.Radius * Math.Cos(a0))), Plain("Početak Y", a.Center.Y + (a.Radius * Math.Sin(a0))),
            Plain("Kraj X", a.Center.X + (a.Radius * Math.Cos(a1))), Plain("Kraj Y", a.Center.Y + (a.Radius * Math.Sin(a1))),
        ];
    }

    /// <summary>Duljina polilinije uključujući lukove (bulge): luk = polumjer · |središnji kut|.</summary>
    internal static double PolylineLength(CadPolyline p)
    {
        var v = p.Vertices;
        var count = p.Closed ? v.Count : v.Count - 1;
        var total = 0.0;
        for (var i = 0; i < count; i++)
        {
            var a = v[i];
            var b = v[(i + 1) % v.Count];
            var chord = Dist(a.X, a.Y, b.X, b.Y);
            var theta = Math.Abs(4.0 * Math.Atan(a.Bulge));
            var sinHalf = Math.Sin(theta / 2.0);
            total += a.Bulge != 0.0 && sinHalf > 0.0 ? chord / (2.0 * sinHalf) * theta : chord;
        }

        return total;
    }

    private static List<CadPropertyRow> ForPolyline(CadPolyline p, string unit)
    {
        var rows = new List<CadPropertyRow>
        {
            Text("Vrhova", p.Vertices.Count.ToString(CultureInfo.InvariantCulture)),
            Text("Zatvorena", YesNo(p.Closed)),
            Text("Zaobljenih segmenata", p.Vertices.Count(v => v.Bulge != 0.0).ToString(CultureInfo.InvariantCulture)),
            Len("Duljina", PolylineLength(p), unit),
        };
        if (CadPolylineWidth.HasWidth(p) && CadPolylineWidth.TryRange(p, out var widthMin, out var widthMax))
        {
            // Širina je geometrija crteža (PLINE W/H), a ne debljina linije za ispis.
            rows.Add(Len("Širina segmenata (najmanja)", widthMin, unit));
            rows.Add(Len("Širina segmenata (najveća)", widthMax, unit));
            rows.Add(Text("Konstantna širina", YesNo(widthMax - widthMin < 1e-9 && p.Vertices.Take(p.Closed ? p.Vertices.Count : p.Vertices.Count - 1).All(v => Math.Abs(v.StartWidth - v.EndWidth) < 1e-9))));
        }
        else
        {
            rows.Add(Text("Širina segmenata", "0 (obična linija)"));
        }

        if (CadInquiry.TryArea(p, out var area, out _))
        {
            rows.Add(Area("Površina", area, unit));
        }

        if (p.Vertices.Count > 0)
        {
            rows.Add(Len("Širina (vrhovi)", p.Vertices.Max(v => v.X) - p.Vertices.Min(v => v.X), unit));
            rows.Add(Len("Visina (vrhovi)", p.Vertices.Max(v => v.Y) - p.Vertices.Min(v => v.Y), unit));
        }

        return rows;
    }

    private static List<CadPropertyRow> ForEllipse(CadEllipse e, string unit)
    {
        // Duljina nema zatvorenog oblika: zbroj 360 tetiva po luku (relativna greška ispod 1e-4).
        const int n = 360;
        var length = 0.0;
        var prev = e.PointAt(e.StartParameter);
        for (var i = 1; i <= n; i++)
        {
            var q = e.PointAt(e.StartParameter + (e.SweepRadians * i / n));
            length += Dist(prev.X, prev.Y, q.X, q.Y);
            prev = q;
        }

        var rows = new List<CadPropertyRow>
        {
            Plain("Središte X", e.Center.X), Plain("Središte Y", e.Center.Y),
            Len("Velika poluos", e.MajorRadius, unit), Len("Mala poluos", e.MinorRadius, unit),
            Plain("Omjer osi", e.Ratio),
            Ang("Kut velike osi", e.RotationDegrees),
            Text("Puna elipsa", YesNo(e.IsFull)),
        };
        if (!e.IsFull)
        {
            rows.Add(Ang("Početni parametar", Deg(e.StartParameter)));
            rows.Add(Ang("Završni parametar", Deg(e.EndParameter)));
        }

        rows.Add(Len("Duljina", length, unit));
        if (e.IsFull)
        {
            rows.Add(Area("Površina", Math.PI * e.MajorRadius * e.MinorRadius, unit));
        }

        return rows;
    }

    private static List<CadPropertyRow> ForSpline(CadSpline s, string unit)
    {
        var length = 0.0;
        for (var i = 1; i < s.Approximation.Count; i++)
        {
            length += Dist(s.Approximation[i - 1].X, s.Approximation[i - 1].Y, s.Approximation[i].X, s.Approximation[i].Y);
        }

        return
        [
            Text("Stupanj", s.Degree.ToString(CultureInfo.InvariantCulture)),
            Text("Kontrolnih točaka", s.ControlPoints.Count.ToString(CultureInfo.InvariantCulture)),
            Text("Čvorova", s.Knots.Count.ToString(CultureInfo.InvariantCulture)),
            Text("Racionalna", YesNo(s.IsRational)),
            Text("Zatvorena", YesNo(s.Closed)),
            Len("Duljina (približno)", length, unit),
        ];
    }
}
