namespace Inostvor.Cad;

/// <summary>
/// Standardna AutoCAD indeksirana paleta (ACI, 0–255) u RGB. Indeksi 1–9 su osnovne boje, 10–249 su 24 tona (po 15°) × 10 varijanti
/// (svjetline 100/80/60/50/30 % × puna ili 50 % zasićenost; AutoCAD odrezuje, ne zaokružuje), 250–255 su sive. Indeks 7 je „bijela"
/// (255,255,255): na tamnoj podlozi prikazuje se bijelo, a pri ispisu na bijeli papir crno (vidi PlotRenderer.ResolveColor).
/// Indeks 0 (ByBlock) i neispravni indeksi daju bijelu. Sama paleta je neovisna o True Color, BYLAYER i BYBLOCK: to su zasebne oznake modela.
/// </summary>
public static class CadAci
{
    /// <summary>Broj indeksa palete (0–255).</summary>
    public const int Count = 256;

    private static readonly uint[] Basic =
    [
        0xFFFFFF, // 0 (ByBlock) — prikaz kao bijela
        0xFF0000, 0xFFFF00, 0x00FF00, 0x00FFFF, 0x0000FF, 0xFF00FF, 0xFFFFFF, 0x808080, 0xC0C0C0,
    ];

    private static readonly uint[] Grays = [0x333333, 0x505050, 0x696969, 0x828282, 0xBEBEBE, 0xFFFFFF];

    private static readonly double[] Values = [1.0, 0.8, 0.6, 0.5, 0.3];

    private static readonly uint[] Table = BuildTable();

    /// <summary>RGB (0xRRGGBB) za ACI indeks; neispravan indeks daje bijelu.</summary>
    public static uint ToRgb(int index) => index is >= 0 and < Count ? Table[index] : 0xFFFFFF;

    private static uint[] BuildTable()
    {
        var table = new uint[Count];
        for (var i = 0; i < Count; i++)
        {
            table[i] = Compute(i);
        }

        return table;
    }

    private static uint Compute(int index)
    {
        if (index is >= 0 and <= 9)
        {
            return Basic[index];
        }

        if (index is >= 250 and <= 255)
        {
            return Grays[index - 250];
        }

        var n = index - 10;
        var hue = n / 10 * 15.0; // 24 tona po 15°
        var step = n % 10;
        var value = Values[step / 2];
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
        static uint B(double t) => (uint)Math.Floor((Math.Clamp(t, 0, 1) * 255) + 1e-6);
        return (B(r + m) << 16) | (B(g + m) << 8) | B(b + m);
    }
}
