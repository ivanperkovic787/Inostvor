using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Leads;

/// <summary>Razlog zašto je kandidat leada odbijen (ili prihvaćen).</summary>
internal enum LeadRejection
{
    Accepted = 0,

    /// <summary>Lead izlazi iz otpada (u materijal koji ostaje).</summary>
    OutsideWaste = 1,

    /// <summary>Lead presijeca konturu (rez) izvan točke prianjanja.</summary>
    SelfIntersection = 2,

    /// <summary>Lead prolazi preblizu zidu — vlastiti kerf bi zagrizao dio.</summary>
    Clearance = 3,

    /// <summary>Lead nema smisla (npr. degenerirana geometrija).</summary>
    Degenerate = 4,
}

/// <summary>
/// Rezultat evaluacije JEDNOG kandidata: razlog (Accepted ili zašto odbijen) i
/// numerički score (viši = bolji; usporediv samo među prihvaćenima).
/// </summary>
internal readonly record struct LeadEvaluation(LeadRejection Reason, double Score, double MinClearance)
{
    public bool Accepted => Reason == LeadRejection.Accepted;

    public static LeadEvaluation Reject(LeadRejection reason) => new(reason, double.NegativeInfinity, 0.0);
}

/// <summary>Poza prianjanja: točka na konturi, tangenta reza i normala prema materijalu koji OSTAJE.</summary>
internal readonly record struct LeadPose(Point2 Attach, Vector2 Tangent, Vector2 InwardNormal);

/// <summary>Jedan kandidat lead-ina: geometrija + poza + parametri (za score i DEBUG).</summary>
internal sealed record LeadCandidate(
    LeadStyle Style,
    double Length,
    int SweepSign,
    LeadPose Pose,
    int AnchorEdge,
    IReadOnlyList<CutMove> Moves);

/// <summary>Odabrano rješenje za jednu konturu: re-usidreni prsten reza + lead-in/out + pierce.</summary>
internal sealed record LeadPlacement(
    IReadOnlyList<Point2> AnchoredRing,
    IReadOnlyList<CutMove> LeadIn,
    IReadOnlyList<CutMove> LeadOut,
    Point2 PiercePoint,
    LeadPlacementReport Report);

/// <summary>
/// DEBUG izvještaj po konturi: koliko je kandidata isprobano, koliko odbijeno po
/// kojem razlogu, je li lead prihvaćen i s kojim scoreom. Alat za razvoj i
/// regresijske testove (ne ovisi o rendereru).
/// </summary>
internal sealed record LeadPlacementReport(
    int ContourId,
    LeadStyle Style,
    double RequestedLength,
    int CandidatesTested,
    int RejectedOutsideWaste,
    int RejectedSelfIntersection,
    int RejectedClearance,
    int RejectedDegenerate,
    bool Accepted,
    double AcceptedScore,
    double AcceptedLength)
{
    public string ToDebugString() => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"""
         Contour #{ContourId}
           Lead style: {Style}
           Lead length: {RequestedLength:0.##} mm
           Candidates tested: {CandidatesTested}
           Rejected:
             - outside waste:     {RejectedOutsideWaste}
             - self intersection: {RejectedSelfIntersection}
             - clearance:         {RejectedClearance}
             - degenerate:        {RejectedDegenerate}
           Accepted: {(Accepted ? $"YES (length {AcceptedLength:0.##} mm, score {AcceptedScore:0.###})" : "NO — LEAD_OMITTED")}
         """);
}
