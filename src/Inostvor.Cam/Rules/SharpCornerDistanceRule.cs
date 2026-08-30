using System;
using System.Collections.Generic;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040 A-7.1: „oštri kut na udaljenosti" — usporava SAMO dionicu <paramref name="distanceBeforeMm"/> PRIJE i
/// <paramref name="distanceAfterMm"/> POSLIJE oštrog kuta (a ne cijeli potez). Doprinosi PARCIJALNE feed-zone:
/// - kut na KRAJU poteza (spoj Move→Next oštar) → zona [Length−dBefore, Length];
/// - kut na POČETKU poteza (spoj Prev→Move oštar) → zona [0, dAfter].
/// Zone se clampaju na [0, Length] (A-7.1: BEZ propagacije na sljedeći segment ako je udaljenost veća od poteza).
/// <see cref="PathRuleProcessor"/> ih pretvara u sub-segmente; geometrija ostaje nepromijenjena (path-preserving).
/// </summary>
internal sealed class SharpCornerDistanceRule(
    double angleThresholdDeg, double distanceBeforeMm, double distanceAfterMm, double feedFactor) : IPathRule
{
    public void Contribute(in PathRuleContext ctx, ICollection<FeedZone> zones)
    {
        var length = ctx.Move.Length;

        // Kut na POČETKU ovog poteza → uspori prvih dAfter mm.
        if (distanceAfterMm > 0.0 && CornerGeometry.IsSharpJoin(ctx.Prev, ctx.Move, angleThresholdDeg))
        {
            zones.Add(new FeedZone(0.0, Math.Min(distanceAfterMm, length), feedFactor));
        }

        // Kut na KRAJU ovog poteza → uspori zadnjih dBefore mm.
        if (distanceBeforeMm > 0.0 && CornerGeometry.IsSharpJoin(ctx.Move, ctx.Next, angleThresholdDeg))
        {
            zones.Add(new FeedZone(Math.Max(0.0, length - distanceBeforeMm), length, feedFactor));
        }
    }
}
