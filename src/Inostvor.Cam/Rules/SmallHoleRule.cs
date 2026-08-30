using System.Collections.Generic;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040 A-7.2: „mali otvor" — ako potez pripada ZATVORENOJ RUPI (<see cref="ContourKind.Hole"/>) čija je
/// najmanja dimenzija ≤ <paramref name="minSizeThresholdMm"/>, uspori CIJELI potez (whole-move zona). Reuse
/// postojeće <see cref="Contour"/> klasifikacije kroz <see cref="ContourClass"/> (BEZ vlastite geometrije).
/// Komplementaran <see cref="SmallCircleRule"/>-u: hvata i ne-kružne male otvore (kvadrat, prorez).
/// </summary>
internal sealed class SmallHoleRule(double minSizeThresholdMm, double feedFactor) : IPathRule
{
    public void Contribute(in PathRuleContext ctx, ICollection<FeedZone> zones)
    {
        if (ctx.Contour.Kind == ContourKind.Hole && ctx.Contour.MinBoundMm <= minSizeThresholdMm)
        {
            zones.Add(new FeedZone(0.0, ctx.Move.Length, feedFactor));
        }
    }
}
