namespace Inostvor.Cad;

/// <summary>Obrada kutova RECT+: bez obrade, zaobljenje (polumjer) ili ukošenje (A, kut, B).</summary>
public enum CadRectCornerMode
{
    None,
    Fillet,
    Chamfer,
}

/// <summary>Hvatište pravokutnika koje se postavlja na točku umetanja (3×3 matrica kao u dijalogu).</summary>
public enum CadRectAnchor
{
    TopLeft,
    Top,
    TopRight,
    Left,
    Center,
    Right,
    BottomLeft,
    Bottom,
    BottomRight,
}

/// <summary>
/// Postavke RECT+ (pravokutnik s ukošenjima/zaobljenjima, osima i rotacijom). Ukošenje: <see cref="ChamferA"/> je duljina uz vodoravnu
/// stranicu (širinu), <see cref="ChamferB"/> uz okomitu (visinu); kut ukošenja je atan(B / A).
/// </summary>
public sealed record CadRectPlusSettings(
    double Width,
    double Height,
    CadRectCornerMode CornerMode = CadRectCornerMode.None,
    double Fillet = 0,
    double ChamferA = 0,
    double ChamferB = 0,
    bool HorizontalAxis = false,
    bool VerticalAxis = false,
    double Overshoot = 0,
    double RotationDegrees = 0,
    CadRectAnchor Anchor = CadRectAnchor.Center,
    bool OvershootIsPercent = false)
{
    /// <summary>Produžetak osi u jedinicama crteža: zadana vrijednost ili postotak kraće dimenzije pravokutnika.</summary>
    public double OvershootUnits => OvershootIsPercent ? Overshoot / 100.0 * Math.Min(Width, Height) : Overshoot;
}

/// <summary>Rezultat RECT+: kontura (zatvorena polilinija) i do dvije linije osi.</summary>
public sealed record CadRectPlusResult(CadPolyline Contour, IReadOnlyList<CadLine> Axes);

/// <summary>
/// RECT+: gradnja pravokutnika zadanih dimenzija s obradom kutova, osima kroz središte i rotacijom oko točke umetanja. Kontura i osi imaju
/// Id 0 (pravi Id dodjeljuje dokument); osi idu na zadani sloj osi.
/// </summary>
public static class CadRectPlus
{
    private const double Eps = 1e-9;

    /// <summary>Gradi pravokutnik; <c>null</c> kad su dimenzije nevaljane ili je obrada kutova prevelika za stranice.</summary>
    public static CadRectPlusResult? Build(string layer, string axisLayer, CadPoint insertion, CadRectPlusSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (!double.IsFinite(insertion.X) || !double.IsFinite(insertion.Y)
            || !double.IsFinite(s.Width) || !double.IsFinite(s.Height) || !(s.Width > Eps) || !(s.Height > Eps)
            || !double.IsFinite(s.RotationDegrees) || !double.IsFinite(s.Overshoot) || s.Overshoot < 0)
        {
            return null;
        }

        double fillet = 0;
        double chamferA = 0;
        double chamferB = 0;
        switch (s.CornerMode)
        {
            case CadRectCornerMode.Fillet:
                if (!(s.Fillet > Eps) || !double.IsFinite(s.Fillet))
                {
                    return null;
                }

                fillet = s.Fillet;
                break;
            case CadRectCornerMode.Chamfer:
                if (!(s.ChamferA > Eps) || !(s.ChamferB > Eps) || !double.IsFinite(s.ChamferA) || !double.IsFinite(s.ChamferB))
                {
                    return null;
                }

                chamferA = s.ChamferA;
                chamferB = s.ChamferB;
                break;
        }

        var hw = s.Width / 2;
        var hh = s.Height / 2;
        var local = CadShapes.RectangleCorners(layer, new CadPoint(-hw, -hh), new CadPoint(hw, hh), chamferA, chamferB, fillet);
        if (local is null)
        {
            return null;
        }

        // Hvatište u lokalnom okviru (središte u ishodištu): točka umetanja = hvatište.
        var (ax, ay) = AnchorOffset(s.Anchor, hw, hh);
        var rad = s.RotationDegrees * Math.PI / 180.0;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);

        // Svjetsko središte: točka umetanja − R·(hvatište).
        var cx = insertion.X - ((ax * cos) - (ay * sin));
        var cy = insertion.Y - ((ax * sin) + (ay * cos));

        CadPoint World(double x, double y) => new(cx + (x * cos) - (y * sin), cy + (x * sin) + (y * cos));

        var vertices = new CadVertex[local.Vertices.Count];
        for (var i = 0; i < vertices.Length; i++)
        {
            var v = local.Vertices[i];
            var p = World(v.X, v.Y);
            vertices[i] = new CadVertex(p.X, p.Y, v.Bulge);
        }

        var contour = new CadPolyline(0, layer, vertices, true);

        var over = s.OvershootUnits;
        List<CadLine> axes = [];
        if (s.HorizontalAxis)
        {
            // Svaka os su dva kraka koja kreću iz težišta: crtkana crta tako počinje dugom crtom s obje strane i u težištu je uvijek jednak križić.
            axes.Add(new CadLine(0, axisLayer, World(0, 0), World(hw + over, 0)));
            axes.Add(new CadLine(0, axisLayer, World(0, 0), World(-hw - over, 0)));
        }

        if (s.VerticalAxis)
        {
            axes.Add(new CadLine(0, axisLayer, World(0, 0), World(0, hh + over)));
            axes.Add(new CadLine(0, axisLayer, World(0, 0), World(0, -hh - over)));
        }

        return new CadRectPlusResult(contour, axes);
    }

    /// <summary>Kut ukošenja (stupnjevi) iz duljina A i B: atan(B / A); 0 kad A nije veći od nule.</summary>
    public static double ChamferAngleDegrees(double a, double b)
        => a > Eps && double.IsFinite(a) && double.IsFinite(b) ? Math.Atan2(b, a) * 180.0 / Math.PI : 0;

    /// <summary>Duljina B za zadani A i kut ukošenja (stupnjevi, 0 &lt; kut &lt; 90): B = A · tan(kut); <c>null</c> za nevaljan kut.</summary>
    public static double? ChamferBFromAngle(double a, double angleDegrees)
        => a > Eps && double.IsFinite(angleDegrees) && angleDegrees > Eps && angleDegrees < 90 - Eps
            ? a * Math.Tan(angleDegrees * Math.PI / 180.0)
            : null;

    private static (double X, double Y) AnchorOffset(CadRectAnchor anchor, double hw, double hh)
        => anchor switch
        {
            CadRectAnchor.TopLeft => (-hw, hh),
            CadRectAnchor.Top => (0, hh),
            CadRectAnchor.TopRight => (hw, hh),
            CadRectAnchor.Left => (-hw, 0),
            CadRectAnchor.Right => (hw, 0),
            CadRectAnchor.BottomLeft => (-hw, -hh),
            CadRectAnchor.Bottom => (0, -hh),
            CadRectAnchor.BottomRight => (hw, -hh),
            _ => (0, 0),
        };
}
