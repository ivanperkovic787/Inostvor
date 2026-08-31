using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040 A-7.2a/A-7.2c: LAKI adapter nad POSTOJEĆOM klasifikacijom konture (<see cref="Contour.Kind"/>/
/// <see cref="Contour.Bounds"/>/<see cref="Contour.Length"/>/oblik) — zajednički jezik CAM strategija BEZ
/// re-implementacije <c>ContourClassifier</c>-a. Puni ga generator i predaje procesoru; strategije ga samo čitaju.
/// A-7.2c dodaje <see cref="Shape"/>/<see cref="WidthMm"/>/<see cref="HeightMm"/>/<see cref="SegmentCount"/>
/// (aditivno — nijedno pravilo ih još ne čita; priprema konteksta za ADR-045/043).
/// </summary>
internal readonly record struct ContourClass(ContourKind Kind, double MinBoundMm, double LengthMm)
{
    /// <summary>A-7.2c: geometrijski oblik (Circular/Polygonal/Open).</summary>
    public ContourShape Shape { get; init; }

    /// <summary>A-7.2c: širina AABB-a [mm].</summary>
    public double WidthMm { get; init; }

    /// <summary>A-7.2c: visina AABB-a [mm].</summary>
    public double HeightMm { get; init; }

    /// <summary>A-7.2c: broj segmenata konture.</summary>
    public int SegmentCount { get; init; }

    /// <summary>Nepoznata kontura (potez bez klasifikacijskog konteksta) — nijedno konturno pravilo ne okida.</summary>
    public static ContourClass Unknown { get; } = new(ContourKind.Unclassified, 0.0, 0.0);

    /// <summary>Adapter: izvuci klasifikaciju iz gotove <see cref="Contour"/> (bez ikakvog novog izračuna klase).</summary>
    public static ContourClass From(Contour contour)
    {
        ArgumentNullException.ThrowIfNull(contour);
        var bounds = contour.Bounds;
        return new ContourClass(contour.Kind, System.Math.Min(bounds.Width, bounds.Height), contour.Length)
        {
            Shape = DetectShape(contour),
            WidthMm = bounds.Width,
            HeightMm = bounds.Height,
            SegmentCount = contour.SegmentCount,
        };
    }

    // Oblik iz POSTOJEĆE geometrije: otvorena → Open; zatvorena i svi segmenti lukovi istog centra/polumjera → Circular;
    // inače → Polygonal. Ne mijenja Kind (Outer/Hole/Open ostaje izvor istine).
    private static ContourShape DetectShape(Contour contour)
    {
        if (contour.Kind == ContourKind.Open || !contour.IsClosed)
        {
            return ContourShape.Open;
        }

        var polyline = contour.Polyline;
        if (polyline.Count == 0 || polyline[0] is not ArcSeg first)
        {
            return ContourShape.Polygonal;
        }

        foreach (var segment in polyline)
        {
            if (segment is not ArcSeg arc
                || !arc.Center.AlmostEquals(first.Center, Tolerance.Geometric)
                || System.Math.Abs(arc.Radius - first.Radius) > Tolerance.Geometric)
            {
                return ContourShape.Polygonal;
            }
        }

        return ContourShape.Circular;
    }
}
