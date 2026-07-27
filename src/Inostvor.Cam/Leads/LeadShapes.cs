using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Leads;

/// <summary>
/// Ugrađene geometrije leadova (luk, linija) s EKSPLICITNOM kontrolom smjera —
/// generira varijante koje evaluator ocjenjuje. Jedno mjesto istine za oblik
/// leada; strategije (ILeadStrategy) ostaju kao plugin primjeri. Proširivo novim
/// oblikom bez posebnih slučajeva u pretraživaču.
/// </summary>
internal static class LeadShapes
{
    /// <summary>
    /// Četvrt-kružni lead-in, tangentan u točki prianjanja, centar na strani otpada.
    /// <paramref name="sweepSign"/> bira JEDNU od dvije četvrtine (±90°) — obje su
    /// kandidati; na uglu jedna izlazi kroz susjedni brid, druga ne.
    /// </summary>
    public static CutMove ArcIn(LeadPose pose, double radius, int sweepSign, double feed)
        => new(ArcTouchingAttach(pose, radius, sweepSign, leadIn: true), MoveKind.LeadIn, feed);

    public static CutMove ArcOut(LeadPose pose, double radius, int sweepSign, double feed)
        => new(ArcTouchingAttach(pose, radius, sweepSign, leadIn: false), MoveKind.LeadOut, feed);

    /// <summary>Ravni lead-in pod 45° prema otpadu (pierce dalje od dobre površine).</summary>
    public static CutMove LineIn(LeadPose pose, double length, double feed)
    {
        var dir = ((-pose.Tangent) + (-pose.InwardNormal)).Normalized();
        var pierce = pose.Attach + (dir * length);
        return new CutMove(new LineSeg(pierce, pose.Attach), MoveKind.LeadIn, feed);
    }

    public static CutMove LineOut(LeadPose pose, double length, double feed)
    {
        var dir = (pose.Tangent + (-pose.InwardNormal)).Normalized();
        var exit = pose.Attach + (dir * length);
        return new CutMove(new LineSeg(pose.Attach, exit), MoveKind.LeadOut, feed);
    }

    private static ArcSeg ArcTouchingAttach(LeadPose pose, double radius, int sweepSign, bool leadIn)
    {
        var scrapNormal = -pose.InwardNormal;              // prema otpadu
        var center = pose.Attach + (scrapNormal * radius);
        var radial = (pose.Attach - center).Normalized();  // = InwardNormal
        var touchAngle = radial.Angle;
        var sweep = sweepSign * (Math.PI / 2.0);

        // Lead-in ZAVRŠAVA u attachu (start = touchAngle − sweep); lead-out POČINJE u
        // attachu (start = touchAngle). Tako je prijelaz uvijek tangentan na rez.
        return leadIn
            ? new ArcSeg(center, radius, touchAngle - sweep, sweep)
            : new ArcSeg(center, radius, touchAngle, sweep);
    }
}
