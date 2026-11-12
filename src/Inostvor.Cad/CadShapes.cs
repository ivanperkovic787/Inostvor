namespace Inostvor.Cad;

/// <summary>
/// Gradnja entiteta iz točaka za naredbe crtanja. Svaka funkcija vraća <c>null</c> za degeneriran unos (nulta veličina, tri točke
/// u pravcu). Entiteti imaju Id 0 — pravi Id dodjeljuje dokument pri dodavanju (<c>CadDocument.ApplyEdit</c>).
/// </summary>
public static class CadShapes
{
    private const double Eps = 1e-9;

    /// <summary>Pravokutnik iz dviju nasuprotnih kutova kao zatvorena polilinija (vrhovi: a, (b.x, a.y), b, (a.x, b.y)).</summary>
    public static CadPolyline? Rectangle(string layer, CadPoint a, CadPoint b)
    {
        if (Math.Abs(b.X - a.X) < Eps || Math.Abs(b.Y - a.Y) < Eps)
        {
            return null;
        }

        return new CadPolyline(
            0,
            layer,
            [new CadVertex(a.X, a.Y, 0), new CadVertex(b.X, a.Y, 0), new CadVertex(b.X, b.Y, 0), new CadVertex(a.X, b.Y, 0)],
            true);
    }

    /// <summary>
    /// Pravokutnik sa zaobljenim (<paramref name="fillet"/>, luk kao bulge) ili ukošenim (<paramref name="chamfer1"/> uz vodoravne,
    /// <paramref name="chamfer2"/> uz okomite stranice) kutovima; bez oba je običan pravokutnik. <c>null</c> kad je pravokutnik nulte
    /// veličine ili su kutovi preveliki za njegove stranice.
    /// </summary>
    public static CadPolyline? RectangleCorners(string layer, CadPoint a, CadPoint b, double chamfer1, double chamfer2, double fillet)
    {
        if (fillet <= Eps && chamfer1 <= Eps && chamfer2 <= Eps)
        {
            return Rectangle(layer, a, b);
        }

        var w = Math.Abs(b.X - a.X);
        var h = Math.Abs(b.Y - a.Y);
        if (w < Eps || h < Eps)
        {
            return null;
        }

        var rounded = fillet > Eps;
        var dxLen = rounded ? fillet : chamfer1;
        var dyLen = rounded ? fillet : chamfer2;
        if ((2 * dxLen) > w + Eps || (2 * dyLen) > h + Eps)
        {
            return null;
        }

        double sx = b.X >= a.X ? 1 : -1;
        double sy = b.Y >= a.Y ? 1 : -1;
        var bulge = Math.Tan(Math.PI / 8) * (sx * sy > 0 ? 1 : -1);
        var arc = rounded ? bulge : 0;
        CadPoint p0 = a;
        CadPoint p1 = new(b.X, a.Y);
        CadPoint p2 = b;
        CadPoint p3 = new(a.X, b.Y);
        CadVertex V(CadPoint p, double ox, double oy, double bu) => new(p.X + ox, p.Y + oy, bu);
        CadVertex[] all =
        [
            V(p0, sx * dxLen, 0, 0),
            V(p1, -sx * dxLen, 0, arc),
            V(p1, 0, sy * dyLen, 0),
            V(p2, 0, -sy * dyLen, arc),
            V(p2, -sx * dxLen, 0, 0),
            V(p3, sx * dxLen, 0, arc),
            V(p3, 0, -sy * dyLen, 0),
            V(p0, 0, sy * dyLen, arc),
        ];

        // Kad zaobljenje zauzme cijelu stranicu (npr. R25 na 50), ravni dio ima duljinu 0: izbaci dvostruke vrhove.
        var kept = new List<CadVertex>(all.Length);
        for (var i = 0; i < all.Length; i++)
        {
            var next = all[(i + 1) % all.Length];
            if (all[i].Bulge == 0 && Math.Abs(all[i].X - next.X) < Eps && Math.Abs(all[i].Y - next.Y) < Eps)
            {
                continue;
            }

            kept.Add(all[i]);
        }

        return new CadPolyline(0, layer, kept, true);
    }

    public static CadCircle? Circle(string layer, CadPoint center, double radius)
        => radius > Eps && double.IsFinite(radius) ? new CadCircle(0, layer, center, radius) : null;

    /// <summary>Kružnica kroz tri točke; <c>null</c> kad su točke u pravcu ili se poklapaju.</summary>
    public static CadCircle? CircleThroughPoints(string layer, CadPoint a, CadPoint b, CadPoint c)
    {
        var d = 2 * ((a.X * (b.Y - c.Y)) + (b.X * (c.Y - a.Y)) + (c.X * (a.Y - b.Y)));
        if (Math.Abs(d) < 1e-12)
        {
            return null;
        }

        var a2 = (a.X * a.X) + (a.Y * a.Y);
        var b2 = (b.X * b.X) + (b.Y * b.Y);
        var c2 = (c.X * c.X) + (c.Y * c.Y);
        var cx = ((a2 * (b.Y - c.Y)) + (b2 * (c.Y - a.Y)) + (c2 * (a.Y - b.Y))) / d;
        var cy = ((a2 * (c.X - b.X)) + (b2 * (a.X - c.X)) + (c2 * (b.X - a.X))) / d;
        var radius = Math.Sqrt(((a.X - cx) * (a.X - cx)) + ((a.Y - cy) * (a.Y - cy)));
        return Circle(layer, new CadPoint(cx, cy), radius);
    }

    /// <summary>
    /// Luk kroz tri točke: počinje u <paramref name="start"/>, prolazi kroz <paramref name="onArc"/> i završava u
    /// <paramref name="end"/>. Smjer (suprotno ili u smjeru kazaljke) određuje srednja točka; model uvijek čuva luk suprotno od
    /// kazaljke, pa se kutovi po potrebi zamijene. <c>null</c> kad su točke u pravcu ili se poklapaju.
    /// </summary>
    public static CadArc? ArcThroughPoints(string layer, CadPoint start, CadPoint onArc, CadPoint end)
    {
        var d = 2 * ((start.X * (onArc.Y - end.Y)) + (onArc.X * (end.Y - start.Y)) + (end.X * (start.Y - onArc.Y)));
        if (Math.Abs(d) < 1e-12)
        {
            return null;
        }

        var s2 = (start.X * start.X) + (start.Y * start.Y);
        var m2 = (onArc.X * onArc.X) + (onArc.Y * onArc.Y);
        var e2 = (end.X * end.X) + (end.Y * end.Y);
        var cx = ((s2 * (onArc.Y - end.Y)) + (m2 * (end.Y - start.Y)) + (e2 * (start.Y - onArc.Y))) / d;
        var cy = ((s2 * (end.X - onArc.X)) + (m2 * (start.X - end.X)) + (e2 * (onArc.X - start.X))) / d;
        var center = new CadPoint(cx, cy);
        var radius = Math.Sqrt(((start.X - cx) * (start.X - cx)) + ((start.Y - cy) * (start.Y - cy)));
        if (!(radius > Eps) || !double.IsFinite(radius))
        {
            return null;
        }

        var turn = ((onArc.X - start.X) * (end.Y - start.Y)) - ((onArc.Y - start.Y) * (end.X - start.X));
        var startDegrees = AngleDegrees(center, start);
        var endDegrees = AngleDegrees(center, end);
        return turn > 0
            ? new CadArc(0, layer, center, radius, startDegrees, endDegrees)
            : new CadArc(0, layer, center, radius, endDegrees, startDegrees);
    }

    /// <summary>Luk: središte, početna točka i točka koja određuje smjer završetka (suprotno od kazaljke, kao u AutoCAD-u).</summary>
    public static CadArc? ArcCenterStartEnd(string layer, CadPoint center, CadPoint start, CadPoint endDirection)
    {
        var radius = Dist(center, start);
        if (!(radius > Eps) || Dist(center, endDirection) < Eps)
        {
            return null;
        }

        var startDegrees = AngleDegrees(center, start);
        var endDegrees = AngleDegrees(center, endDirection);
        return Math.Abs(startDegrees - endDegrees) < 1e-9 ? null : new CadArc(0, layer, center, radius, startDegrees, endDegrees);
    }

    /// <summary>Luk: središte, početna točka i obuhvaćeni kut u stupnjevima (pozitivan = suprotno od kazaljke, negativan = u smjeru kazaljke).</summary>
    public static CadArc? ArcCenterStartAngle(string layer, CadPoint center, CadPoint start, double includedDegrees)
    {
        var radius = Dist(center, start);
        if (!(radius > Eps) || !double.IsFinite(includedDegrees) || Math.Abs(includedDegrees) < 1e-9 || Math.Abs(includedDegrees) >= 360)
        {
            return null;
        }

        var startDegrees = AngleDegrees(center, start);
        return includedDegrees > 0
            ? new CadArc(0, layer, center, radius, startDegrees, Wrap(startDegrees + includedDegrees))
            : new CadArc(0, layer, center, radius, Wrap(startDegrees + includedDegrees), startDegrees);
    }

    /// <summary>Luk: središte, početna točka i duljina tetive (manji luk, suprotno od kazaljke); tetiva ne smije biti veća od promjera.</summary>
    public static CadArc? ArcCenterStartChord(string layer, CadPoint center, CadPoint start, double chord)
    {
        var radius = Dist(center, start);
        if (!(radius > Eps) || !(chord > Eps) || chord > 2 * radius)
        {
            return null;
        }

        return ArcCenterStartAngle(layer, center, start, 2 * Math.Asin(chord / (2 * radius)) * 180.0 / Math.PI);
    }

    /// <summary>
    /// Luk: početna točka, završna točka i polumjer. Pozitivan polumjer daje manji luk (suprotno od kazaljke od početka do kraja),
    /// negativan veći luk; polumjer mora biti barem pola tetive.
    /// </summary>
    public static CadArc? ArcStartEndRadius(string layer, CadPoint start, CadPoint end, double radius)
    {
        var chord = Dist(start, end);
        var r = Math.Abs(radius);
        if (chord < Eps || !(r >= chord / 2 - 1e-12) || !double.IsFinite(r))
        {
            return null;
        }

        var h = Math.Sqrt(Math.Max((r * r) - (chord * chord / 4), 0));
        var mx = (start.X + end.X) / 2;
        var my = (start.Y + end.Y) / 2;
        var lx = -(end.Y - start.Y) / chord; // lijeva normala smjera početak → kraj
        var ly = (end.X - start.X) / chord;
        var sign = radius > 0 ? 1 : -1;
        var center = new CadPoint(mx + (sign * h * lx), my + (sign * h * ly));
        return new CadArc(0, layer, center, r, AngleDegrees(center, start), AngleDegrees(center, end));
    }

    /// <summary>Luk: početna točka, središte i završna točka (smjer od središta); radijus je udaljenost središte–početak.</summary>
    public static CadArc? ArcStartEndCenter(string layer, CadPoint start, CadPoint end, CadPoint center)
        => ArcCenterStartEnd(layer, center, start, end);

    private static double Wrap(double degrees)
    {
        var d = degrees % 360.0;
        return d < 0 ? d + 360.0 : d;
    }

    private static double Dist(CadPoint a, CadPoint b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    /// <summary>
    /// Elipsa: krajevi jedne osi (<paramref name="axisA"/>, <paramref name="axisB"/>) i udaljenost središta od
    /// <paramref name="other"/> kao polovica druge osi (kao u AutoCAD-u). Ako je druga os dulja, ona postaje velika os.
    /// </summary>
    public static CadEllipse? Ellipse(string layer, CadPoint axisA, CadPoint axisB, CadPoint other)
    {
        var center = new CadPoint((axisA.X + axisB.X) / 2, (axisA.Y + axisB.Y) / 2);
        var vx = axisB.X - center.X;
        var vy = axisB.Y - center.Y;
        var a = Math.Sqrt((vx * vx) + (vy * vy));
        var b = Math.Sqrt(((other.X - center.X) * (other.X - center.X)) + ((other.Y - center.Y) * (other.Y - center.Y)));
        if (a < Eps || b < Eps || !double.IsFinite(a) || !double.IsFinite(b))
        {
            return null;
        }

        if (b <= a)
        {
            return new CadEllipse(0, layer, center, new CadPoint(vx, vy), b / a, 0, 2 * Math.PI);
        }

        // Druga os je dulja: velika os je okomita na unesenu, duljine b.
        var major = new CadPoint(-vy / a * b, vx / a * b);
        return new CadEllipse(0, layer, center, major, a / b, 0, 2 * Math.PI);
    }

    /// <summary>Najmanji i najveći broj stranica pravilnog mnogokuta (kao POLYGON u AutoCAD-u).</summary>
    public const int MinPolygonSides = 3;

    public const int MaxPolygonSides = 1024;

    /// <summary>
    /// Pravilni mnogokut kao zatvorena polilinija. Upisan (<paramref name="circumscribed"/> = false): <paramref name="radius"/> je udaljenost
    /// do vrhova, a prvi vrh je u smjeru <paramref name="angleRadians"/>. Opisan: <paramref name="radius"/> je udaljenost do sredine stranica
    /// (polumjer upisane kružnice), a sredina jedne stranice je u smjeru <paramref name="angleRadians"/>. <c>null</c> za neispravan unos.
    /// </summary>
    public static CadPolyline? Polygon(string layer, int sides, CadPoint center, double radius, double angleRadians, bool circumscribed)
    {
        if (sides is < MinPolygonSides or > MaxPolygonSides || !(radius > Eps) || !double.IsFinite(radius) || !double.IsFinite(angleRadians))
        {
            return null;
        }

        var step = 2 * Math.PI / sides;
        var corner = circumscribed ? radius / Math.Cos(Math.PI / sides) : radius;
        var first = circumscribed ? angleRadians - (Math.PI / sides) : angleRadians;
        var vertices = new CadVertex[sides];
        for (var i = 0; i < sides; i++)
        {
            var a = first + (i * step);
            vertices[i] = new CadVertex(center.X + (corner * Math.Cos(a)), center.Y + (corner * Math.Sin(a)), 0);
        }

        return new CadPolyline(0, layer, vertices, true);
    }

    /// <summary>
    /// Pravilni mnogokut zadan jednom stranicom (opcija Edge): stranica ide od <paramref name="a"/> do <paramref name="b"/>, a mnogokut je
    /// s LIJEVE strane (suprotno od kazaljke, kao u AutoCAD-u). <c>null</c> za neispravan unos.
    /// </summary>
    public static CadPolyline? PolygonFromEdge(string layer, int sides, CadPoint a, CadPoint b)
    {
        var side = Dist(a, b);
        if (sides is < MinPolygonSides or > MaxPolygonSides || side < Eps)
        {
            return null;
        }

        var apothem = side / (2 * Math.Tan(Math.PI / sides));
        var mx = (a.X + b.X) / 2;
        var my = (a.Y + b.Y) / 2;
        var nx = -(b.Y - a.Y) / side; // lijeva normala
        var ny = (b.X - a.X) / side;
        var center = new CadPoint(mx + (nx * apothem), my + (ny * apothem));
        var circumRadius = side / (2 * Math.Sin(Math.PI / sides));
        var startAngle = Math.Atan2(a.Y - center.Y, a.X - center.X);
        return Polygon(layer, sides, center, circumRadius, startAngle, circumscribed: false);
    }

    private static double AngleDegrees(CadPoint center, CadPoint p)
    {
        var a = Math.Atan2(p.Y - center.Y, p.X - center.X) * 180.0 / Math.PI;
        return a < 0 ? a + 360.0 : a;
    }
}
