using System;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040: zajednička detekcija OŠTROG KUTA na spoju dva <see cref="MoveKind.Cut"/> poteza. Dijele je
/// <see cref="SharpCornerRule"/> (whole-move) i <see cref="SharpCornerDistanceRule"/> (distance). Tangente se
/// računaju konačnom razlikom (isti obrazac kao LeadPlacer). Ne dira geometriju.
/// </summary>
internal static class CornerGeometry
{
    /// <summary>
    /// Spoj DVA Cut poteza: unutarnji kut između izlaznog smjera <paramref name="a"/> i ulaznog smjera
    /// <paramref name="b"/>. Leadovi ne definiraju kut dijela → samo Cut-Cut. Unutarnji kut = 180° − skretanje;
    /// &lt; <paramref name="angleThresholdDeg"/> ⇒ oštro.
    /// </summary>
    public static bool IsSharpJoin(CutMove? a, CutMove? b, double angleThresholdDeg)
    {
        if (a is not { Kind: MoveKind.Cut } || b is not { Kind: MoveKind.Cut })
        {
            return false;
        }

        var exit = ExitDir(a.Geometry);
        var entry = EntryDir(b.Geometry);
        if (exit.Length < Tolerance.Geometric || entry.Length < Tolerance.Geometric)
        {
            return false;
        }

        var dot = Math.Clamp(exit.Normalized().Dot(entry.Normalized()), -1.0, 1.0);
        var turnDeg = MathUtil.RadToDeg(Math.Acos(dot)); // 0° = ravno, 180° = potpuni obrat
        var interiorDeg = 180.0 - turnDeg;                // 180° = ravno, 0° = šiljak
        return interiorDeg < angleThresholdDeg;
    }

    private static Vector2 ExitDir(ISegment g) => g.PointAt(1.0) - g.PointAt(0.999);

    private static Vector2 EntryDir(ISegment g) => g.PointAt(0.001) - g.PointAt(0.0);
}
