using Inostvor.Kernel.Primitives;

namespace Inostvor.Core.Services;

/// <summary>
/// N6.1 (§3.3): „stane li dio SAM na prazan lim" — orijentirani gabarit pod barem jednim dopuštenim kutom stane u
/// korisnu plohu. Isti izraz kao korak 1 Row raspoređivača (<c>StaneSam</c>) i NFP IFP-provjera (prazan IFP ⇔ gabarit
/// veći od plohe). Strategije se zbog ovoga ne mijenjaju — ova funkcija služi orkestraciji (razlog preostalog).
/// </summary>
public static class SheetFit
{
    private const double Eps = 1e-9;

    public static bool FitsAlone(Aabb usable, IEnumerable<Aabb> orientedBounds)
    {
        ArgumentNullException.ThrowIfNull(orientedBounds);
        if (usable.Width <= 0.0 || usable.Height <= 0.0)
        {
            return false;
        }

        return orientedBounds.Any(b => b.Width <= usable.Width + Eps && b.Height <= usable.Height + Eps);
    }
}
