using Inostvor.Kernel.Primitives;

namespace Inostvor.Import.Common.Acis;

/// <summary>
/// RG (docs/design/RG-REGION-PLAN.md §5): zatvoren popis razloga odbijanja REGION-a. Token ide u poruku upozorenja
/// i stabilan je (testovi ga provjeravaju doslovno).
/// </summary>
internal static class AcisRejectReason
{
    public const string SatVersion = "SAT_VERZIJA";
    public const string SabBinary = "SAB_BINARNO";
    public const string MultipleLoops = "VISE_PETLJI";
    public const string MultipleFaces = "VISE_PLOHA";
    public const string SurfaceUnsupported = "PLOHA_NEPODRZANA";
    public const string PlaneNotXy = "RAVNINA_NIJE_XY";
    public const string CurveUnsupported = "KRIVULJA_NEPODRZANA";
    public const string EllipseNotCircle = "ELIPSA_NIJE_KRUZNICA";
    public const string CircleOnEdge = "KRUG_NA_RUBU";
    public const string VertexNotOnCurve = "VRH_NIJE_NA_KRIVULJI";
    public const string LoopNotClosed = "PETLJA_NIJE_ZATVORENA";
    public const string SatInvalid = "SAT_NEISPRAVAN";

    /// <summary>Dodjeljuje pretvorba (REGION u bloku), ne čitač SAT-a.</summary>
    public const string InBlock = "U_BLOKU";
}

/// <summary>Jedan rub petlje, već orijentiran smjerom obilaska; <see cref="Start"/>/<see cref="End"/> su točke vrhova.</summary>
internal abstract record AcisCurve(CadPoint3 Start, CadPoint3 End);

/// <summary><c>straight-curve</c>: dužina od vrha do vrha.</summary>
internal sealed record AcisLine(CadPoint3 Start, CadPoint3 End) : AcisCurve(Start, End);

/// <summary>
/// <c>ellipse-curve</c> s omjerom 1: kružni luk u ravnini XY u smjeru obilaska. <see cref="StartAngle"/> u radijanima,
/// <see cref="Sweep"/> s predznakom (pozitivno = suprotno kazaljci), |<see cref="Sweep"/>| ∈ (0, 2π).
/// </summary>
internal sealed record AcisArc(CadPoint3 Start, CadPoint3 End, CadPoint3 Center, double Radius, double StartAngle, double Sweep)
    : AcisCurve(Start, End);

/// <summary>
/// <c>intcurve-curve</c> (<c>exactcur nubs open</c>): neracionalni B-spline. <see cref="Reversed"/> = obilazak ide od kraja
/// domene prema početku.
/// </summary>
internal sealed record AcisSpline(CadPoint3 Start, CadPoint3 End, AcisBSpline Curve, bool Reversed) : AcisCurve(Start, End)
{
    /// <summary>n točaka jednoliko po parametru, u smjeru obilaska (isti ugovor kao <see cref="CadSpline.SamplePolygon"/>).</summary>
    public List<Point2> SamplePolygon(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 2);
        var points = new List<Point2>(count);
        for (var i = 0; i < count; i++)
        {
            var t = i / (double)(count - 1);
            var u = Reversed ? Curve.End + ((Curve.Start - Curve.End) * t) : Curve.Start + ((Curve.End - Curve.Start) * t);
            var p = Curve.Evaluate(u);
            points.Add(new Point2(p.X, p.Y));
        }

        return points;
    }
}

/// <summary>
/// Neracionalni B-spline SAT intcurve-a. R2 (R2-D2): tanki omotač zajedničkog <see cref="NurbsCurve"/> — jedan matematički
/// kod za sve izvore; neracionalna grana je doslovno dosadašnji de Boor (izlaz REGION-a bit-identičan).
/// </summary>
internal sealed class AcisBSpline
{
    private readonly NurbsCurve _curve;

    public AcisBSpline(int degree, IReadOnlyList<double> knots, IReadOnlyList<CadPoint3> controlPoints)
    {
        ArgumentNullException.ThrowIfNull(knots);
        ArgumentNullException.ThrowIfNull(controlPoints);
        _curve = NurbsCurve.Create(degree, knots, controlPoints);
    }

    public int Degree => _curve.Degree;

    public double Start => _curve.Start;

    public double End => _curve.End;

    public CadPoint3 Evaluate(double u) => _curve.Evaluate(u);
}

/// <summary>Zatvorena, ulančana petlja: kraj svakog ruba = početak sljedećeg, kraj zadnjeg = početak prvog.</summary>
internal sealed record AcisLoop(IReadOnlyList<AcisCurve> Curves);

/// <summary>
/// Ishod čitanja jednog REGION-a: ILI petlje (prihvaćen) ILI razlog odbijanja — nikad oboje (sve ili ništa, RG-D2).
/// </summary>
internal sealed class AcisRegionResult
{
    private AcisRegionResult(IReadOnlyList<AcisLoop> loops, string? rejectReason, string? rejectDetail)
    {
        Loops = loops;
        RejectReason = rejectReason;
        RejectDetail = rejectDetail;
    }

    public IReadOnlyList<AcisLoop> Loops { get; }

    public string? RejectReason { get; }

    public string? RejectDetail { get; }

    public bool IsAccepted => RejectReason is null;

    public static AcisRegionResult Accepted(IReadOnlyList<AcisLoop> loops) => new(loops, null, null);

    public static AcisRegionResult Rejected(string reason, string detail) => new([], reason, detail);
}
