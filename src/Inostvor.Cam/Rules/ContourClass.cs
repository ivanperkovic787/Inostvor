using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040/ADR-044: LAKI adapter nad POSTOJEĆOM klasifikacijom konture (Kind/Bounds/Length/oblik) — ZAJEDNIČKI
/// geometrijski vokabular CAM strategija (Path Rules, ADR-043 leadovi, cut-order) BEZ re-implementacije klasifikacije.
/// Puni ga generator i predaje procesoru; strategije ga samo ČITAJU (FACT → CONDITION → ACTION). Rule engine ne
/// izračunava geometriju — samo uspoređuje ove činjenice s pragovima.
/// </summary>
/// <param name="Kind">Vrsta konture (Outer/Hole/Open).</param>
/// <param name="MinSize">Najmanja dimenzija = min(Width, Height) [mm].</param>
/// <param name="LengthMm">Opseg konture [mm].</param>
internal readonly record struct ContourClass(ContourKind Kind, double MinSize, double LengthMm)
{
    /// <summary>Najveća dimenzija = <c>max(Width, Height)</c> [mm].</summary>
    public double MaxSize { get; init; }

    /// <summary>Geometrijski oblik (Circular/Polygonal/Open) — A-7.2c.</summary>
    public ContourShape Shape { get; init; }

    /// <summary>Širina AABB-a [mm].</summary>
    public double WidthMm { get; init; }

    /// <summary>Visina AABB-a [mm].</summary>
    public double HeightMm { get; init; }

    /// <summary>Broj segmenata konture.</summary>
    public int SegmentCount { get; init; }

    /// <summary>Nepoznata kontura (potez bez klasifikacijskog konteksta) — nijedno konturno pravilo ne okida.</summary>
    public static ContourClass Unknown { get; } = new(ContourKind.Unclassified, 0.0, 0.0);

    /// <summary>Adapter: izvuci vokabular iz gotove <see cref="Contour"/> (bez ikakvog novog izračuna klase).</summary>
    public static ContourClass From(Contour contour)
    {
        ArgumentNullException.ThrowIfNull(contour);
        var bounds = contour.Bounds;
        return new ContourClass(contour.Kind, System.Math.Min(bounds.Width, bounds.Height), contour.Length)
        {
            MaxSize = System.Math.Max(bounds.Width, bounds.Height),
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
