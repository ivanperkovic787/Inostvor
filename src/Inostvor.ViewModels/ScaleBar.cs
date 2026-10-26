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

        var mm = NiceValue(TargetPixels / pixelsPerMm);

        var label = mm >= 1000.0
            ? FormattableString.Invariant($"{mm / 1000.0:0.###} m")
            : FormattableString.Invariant($"{mm:0.###} mm");
        return (label, mm * pixelsPerMm);
    }

    /// <summary>
    /// Mjerna traka u JEDINICAMA CRTEŽA s vlastitom oznakom (E1a: CAD crtež u cm/in/… ne smije se nazvati milimetrima). Nema prelaska
    /// mm → m: vrijednost je uvijek 1–2–5×10ⁿ jedinica crteža uz zadanu oznaku. Prazno/0 ako je skala nevaljana.
    /// </summary>
    public static (string Label, double Pixels) Compute(double pixelsPerUnit, string unitLabel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unitLabel);
        if (pixelsPerUnit <= 0 || !double.IsFinite(pixelsPerUnit))
        {
            return (string.Empty, 0.0);
        }

        var value = NiceValue(TargetPixels / pixelsPerUnit);
        return (FormattableString.Invariant($"{value:0.###} {unitLabel}"), value * pixelsPerUnit);
    }

    /// <summary>„Lijepa" vrijednost 1–2–5×10ⁿ najbliža ciljnoj (zajednička za obje oznake).</summary>
    private static double NiceValue(double raw)
    {
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var normalized = raw / magnitude; // 1..10
        var nice = normalized < 1.5 ? 1.0 : normalized < 3.5 ? 2.0 : normalized < 7.5 ? 5.0 : 10.0;
        return nice * magnitude;
    }
}
