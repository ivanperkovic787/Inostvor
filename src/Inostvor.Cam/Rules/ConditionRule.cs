using System;
using System.Collections.Generic;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-045 A-8.1: GENERIČKI evaluator „WHEN → THEN" pravila (<see cref="ConditionRuleDef"/>). Zamjenjuje pojedinačne
/// rule-klase (SmallCircle/SharpCorner/SmallHole/Scoped) JEDNIM čitanjem uvjeta nad ČINJENICAMA konteksta
/// (<see cref="ContourClass"/> + geometrija poteza). Emitira iste <see cref="FeedZone"/> koje motor
/// (<see cref="PathRuleProcessor"/>) i dalje slaže (feed-profil + MIN + split) — motor se NE dira.
/// </summary>
internal sealed class ConditionRule(ConditionRuleDef def) : IPathRule
{
    public void Contribute(in PathRuleContext ctx, ICollection<FeedZone> zones)
    {
        // --- Konturne činjenice (gate na cijelu konturu) ---
        if (def.Kind is { } kind && ctx.Contour.Kind != kind)
        {
            return;
        }

        if (def.Shape is { } shape && ctx.Contour.Shape != shape)
        {
            return;
        }

        if (def.MinSize is { } minSize && ctx.Contour.MinSize > minSize)
        {
            return;
        }

        if (def.MaxSize is { } maxSize && ctx.Contour.MaxSize > maxSize)
        {
            return;
        }

        // --- Činjenica poteza: luk zadanog promjera ---
        if (def.MaxArcDiameter is { } maxDia
            && !(ctx.Move.Geometry is ArcSeg arc && 2.0 * arc.Radius <= maxDia))
        {
            return;
        }

        var length = ctx.Move.Length;

        // --- Kut: uvjet i doseg (whole-move ili distance oko kuta) ---
        if (def.MaxCornerAngleDeg is { } maxAngle)
        {
            var sharpAtStart = CornerGeometry.IsSharpJoin(ctx.Prev, ctx.Move, maxAngle);
            var sharpAtEnd = CornerGeometry.IsSharpJoin(ctx.Move, ctx.Next, maxAngle);
            if (!sharpAtStart && !sharpAtEnd)
            {
                return; // nema oštrog kuta uz ovaj potez → nema doprinosa
            }

            if (def.DistanceBeforeMm > 0.0 || def.DistanceAfterMm > 0.0)
            {
                // Parcijalne zone oko kuta (kao stari SharpCornerDistanceRule).
                if (def.DistanceAfterMm > 0.0 && sharpAtStart)
                {
                    zones.Add(new FeedZone(0.0, Math.Min(def.DistanceAfterMm, length), def.FeedFactor));
                }

                if (def.DistanceBeforeMm > 0.0 && sharpAtEnd)
                {
                    zones.Add(new FeedZone(Math.Max(0.0, length - def.DistanceBeforeMm), length, def.FeedFactor));
                }

                return;
            }

            zones.Add(new FeedZone(0.0, length, def.FeedFactor)); // whole-move (kao stari SharpCornerRule)
            return;
        }

        // --- Nema kut-uvjeta: svi ostali uvjeti prošli → whole-move (kao SmallCircle/SmallHole/scope) ---
        zones.Add(new FeedZone(0.0, length, def.FeedFactor));
    }
}
