using System.Collections.Generic;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040 A-1: „mali krugovi" — ako je potez LUK čiji je promjer (2·R) ≤ <paramref name="diameterThresholdMm"/>,
/// primijeni <paramref name="feedFactor"/> na CIJELI potez (whole-move zona). Linije i veći lukovi → bez zone.
/// Behavior-preserving kroz A-7.1 feed-profil (jedna zona [0, Length]). Ne dira geometriju.
/// </summary>
internal sealed class SmallCircleRule(double diameterThresholdMm, double feedFactor) : IPathRule
{
    public void Contribute(in PathRuleContext ctx, ICollection<FeedZone> zones)
    {
        if (ctx.Move.Geometry is ArcSeg arc && (2.0 * arc.Radius) <= diameterThresholdMm)
        {
            zones.Add(new FeedZone(0.0, ctx.Move.Length, feedFactor));
        }
    }
}
