using System.Collections.Generic;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040 A-1: „oštri kutovi" (whole-move) — ako je UNUTARNJI kut na spoju sa susjednim <see cref="MoveKind.Cut"/>
/// potezom manji od <paramref name="angleThresholdDeg"/>, primijeni <paramref name="feedFactor"/> na CIJELI potez.
/// Granularnost = cijeli potez (distance-varijanta je <see cref="SharpCornerDistanceRule"/>, A-7.1). Ne dira geometriju.
/// </summary>
internal sealed class SharpCornerRule(double angleThresholdDeg, double feedFactor) : IPathRule
{
    public void Contribute(in PathRuleContext ctx, ICollection<FeedZone> zones)
    {
        if (CornerGeometry.IsSharpJoin(ctx.Prev, ctx.Move, angleThresholdDeg)
            || CornerGeometry.IsSharpJoin(ctx.Move, ctx.Next, angleThresholdDeg))
        {
            zones.Add(new FeedZone(0.0, ctx.Move.Length, feedFactor));
        }
    }
}
