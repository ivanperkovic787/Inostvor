namespace Inostvor.Cad;

/// <summary>
/// Indeksirana boja crteža (ACI, 1–255) u RGB za prikaz. Vlastita izvedba: devet osnovnih boja, sive nijanse na kraju te
/// ostatak računat iz tona i svjetline po pravilnom rasporedu (10 tonova × 5 svjetlina × 2 zasićenosti). Indeks 7 je
/// „bijela" i prikazuje se bijelo na tamnoj podlozi.
/// </summary>
public static class CadAci
{
    private static readonly uint[] Basic =
    [
        0xFFFFFF, // 0 (ByBlock) — prikaz kao bijela
        0xFF0000, 0xFFFF00, 0x00FF00, 0x00FFFF, 0x0000FF, 0xFF00FF, 0xFFFFFF, 0x808080, 0xC0C0C0,
    ];

    private static readonly uint[] Grays = [0x333333, 0x505050, 0x696969, 0x828282, 0xBEBEBE, 0xFFFFFF];

    /// <summary>RGB (0xRRGGBB) za ACI indeks; neispravan indeks daje bijelu.</summary>
    public static uint ToRgb(int index)
    {
        if (index is >= 0 and <= 9)
        {
            return Basic[index];
        }

        if (index is >= 250 and <= 255)
        {
            return Grays[index - 250];
        }

        if (index is < 10 or > 249)
        {
            return 0xFFFFFF;
        }

        var n = index - 10;
        var hue = n / 10 * 15.0; // 24 tona po 15°
        var step = n % 10;
        var value = (step / 2) switch { 0 => 1.0, 1 => 0.65, 2 => 0.5, 3 => 0.3, _ => 0.15 };
        var saturation = step % 2 == 0 ? 1.0 : 0.5;
        return FromHsv(hue, saturation, value);
    }

    private static uint FromHsv(double hue, double s, double v)
    {
        var c = v * s;
        var x = c * (1 - Math.Abs(((hue / 60.0) % 2) - 1));
        var m = v - c;
        var (r, g, b) = (int)(hue / 60.0) switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        static uint B(double t) => (uint)Math.Round(Math.Clamp(t, 0, 1) * 255);
        return (B(r + m) << 16) | (B(g + m) << 8) | B(b + m);
    }
}
