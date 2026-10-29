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

    public static CadCircle? Circle(string layer, CadPoint center, double radius)
        => radius > Eps && double.IsFinite(radius) ? new CadCircle(0, layer, center, radius) : null;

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

    private static double AngleDegrees(CadPoint center, CadPoint p)
    {
        var a = Math.Atan2(p.Y - center.Y, p.X - center.X) * 180.0 / Math.PI;
        return a < 0 ? a + 360.0 : a;
    }
}
