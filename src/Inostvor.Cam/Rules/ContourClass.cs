using Inostvor.Core.Model.Geometry;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040 A-7.2: LAKI adapter nad POSTOJEĆOM klasifikacijom konture (<see cref="Contour.Kind"/>/<see cref="Contour.Bounds"/>/
/// <see cref="Contour.Length"/>) — da Path Rules mogu konzumirati „je li rupa / kolika je" BEZ re-implementacije
/// <c>ContourClassifier</c>-a. Puni ga generator i predaje procesoru; pravila ga samo čitaju.
/// </summary>
internal readonly record struct ContourClass(ContourKind Kind, double MinBoundMm, double LengthMm)
{
    /// <summary>Nepoznata kontura (potez bez klasifikacijskog konteksta) — nijedno konturno pravilo ne okida.</summary>
    public static ContourClass Unknown { get; } = new(ContourKind.Unclassified, 0.0, 0.0);

    /// <summary>Adapter: izvuci klasifikaciju iz gotove <see cref="Contour"/> (bez ikakvog novog izračuna klase).</summary>
    public static ContourClass From(Contour contour)
    {
        ArgumentNullException.ThrowIfNull(contour);
        var bounds = contour.Bounds;
        return new ContourClass(contour.Kind, System.Math.Min(bounds.Width, bounds.Height), contour.Length);
    }
}
