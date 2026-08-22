using System.Globalization;

namespace Inostvor.ViewModels;

/// <summary>
/// CAD mjerna traka (scale bar): iz skale kamere (piksela/mm) računa „lijepu" 1–2–5×10ⁿ mm vrijednost
/// blizu ciljne duljine i njezinu duljinu u pikselima. JEDAN izvor istine — dijele ga Job HUD
/// (<see cref="MainViewModel"/>) i Single Part HUD (SinglePartHost).
/// </summary>
public static class ScaleBar
{
    /// <summary>Ciljna duljina trake u pikselima (CAD/GIS konvencija ~90 px).</summary>
    private const double TargetPixels = 90.0;

    /// <summary>(oznaka npr. „50 mm"/„1 m", duljina u pikselima). Prazno/0 ako je skala nevaljana.</summary>
    public static (string Label, double Pixels) Compute(double pixelsPerMm)
    {
        if (pixelsPerMm <= 0)
        {
            return (string.Empty, 0.0);
        }

        var rawMm = TargetPixels / pixelsPerMm;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(rawMm)));
        var normalized = rawMm / magnitude; // 1..10
        var nice = normalized < 1.5 ? 1.0 : normalized < 3.5 ? 2.0 : normalized < 7.5 ? 5.0 : 10.0;
        var mm = nice * magnitude;

        var label = mm >= 1000.0
            ? FormattableString.Invariant($"{mm / 1000.0:0.###} m")
            : FormattableString.Invariant($"{mm:0.###} mm");
        return (label, mm * pixelsPerMm);
    }
}
