using System.Globalization;

namespace Inostvor.Cad;

/// <summary>Granična odstupanja jednog tolerancijskog polja u mikrometrima (gornje i donje) uz oznaku (npr. H7, g6).</summary>
public sealed record CadTolerance(string Designation, double UpperMicrons, double LowerMicrons)
{
    /// <summary>Odstupanje u mm kao tekst s predznakom: „+0.021”, „-0.007”, „0”.</summary>
    public static string FormatMm(double microns)
    {
        if (Math.Abs(microns) < 1e-9)
        {
            return "0";
        }

        var text = (microns / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);
        return microns > 0 ? "+" + text : text;
    }

    /// <summary>„H7 (+0.021/0)”.</summary>
    public string Describe() => Designation + " (" + FormatMm(UpperMicrons) + "/" + FormatMm(LowerMicrons) + ")";
}

/// <summary>
/// ISO 286 (granična odstupanja i dosjedi) za nazivne mjere do 500 mm: stupnjevi IT5–IT11, rupe D E F G H JS, osovine d e f g h js k m n p.
/// Vrijednosti su iz standardnih tablica (µm), ne računaju se formulom, pa nema odstupanja zbog zaokruživanja.
/// </summary>
public static class CadIso286
{
    private static readonly double[] RangeUpper = [3, 6, 10, 18, 30, 50, 80, 120, 180, 250, 315, 400, 500];

    // Redovi: raspon nazivnih mjera; stupci: IT5, IT6, IT7, IT8, IT9, IT10, IT11.
    private static readonly int[][] It =
    [
        [4, 6, 10, 14, 25, 40, 60],
        [5, 8, 12, 18, 30, 48, 75],
        [6, 9, 15, 22, 36, 58, 90],
        [8, 11, 18, 27, 43, 70, 110],
        [9, 13, 21, 33, 52, 84, 130],
        [11, 16, 25, 39, 62, 100, 160],
        [13, 19, 30, 46, 74, 120, 190],
        [15, 22, 35, 54, 87, 140, 220],
        [18, 25, 40, 63, 100, 160, 250],
        [20, 29, 46, 72, 115, 185, 290],
        [23, 32, 52, 81, 130, 210, 320],
        [25, 36, 57, 89, 140, 230, 360],
        [27, 40, 63, 97, 155, 250, 400],
    ];

    // Gornje temeljno odstupanje osovina (es) za d, e, f, g; donje (ei) za k, m, n, p. Po rasponima.
    private static readonly int[] EsG = [-2, -4, -5, -6, -7, -9, -10, -12, -14, -15, -17, -18, -20];
    private static readonly int[] EsF = [-6, -10, -13, -16, -20, -25, -30, -36, -43, -50, -56, -62, -68];
    private static readonly int[] EsE = [-14, -20, -25, -32, -40, -50, -60, -72, -85, -100, -110, -125, -135];
    private static readonly int[] EsD = [-20, -30, -40, -50, -65, -80, -100, -120, -145, -170, -190, -210, -230];
    private static readonly int[] EiK = [0, 1, 1, 1, 2, 2, 2, 3, 3, 4, 4, 4, 5];
    private static readonly int[] EiM = [2, 4, 6, 7, 8, 9, 11, 13, 15, 17, 20, 21, 23];
    private static readonly int[] EiN = [4, 8, 10, 12, 15, 17, 20, 23, 27, 31, 34, 37, 40];
    private static readonly int[] EiP = [6, 12, 15, 18, 22, 26, 32, 37, 43, 50, 56, 62, 68];

    /// <summary>Odstupanja za oznaku polja (npr. „H7”, „g6”) i nazivnu mjeru u mm.</summary>
    public static bool TryTolerance(double nominalMm, string designation, out CadTolerance? tolerance, out string error)
    {
        tolerance = null;
        error = string.Empty;
        var text = (designation ?? string.Empty).Trim();
        if (!double.IsFinite(nominalMm) || nominalMm <= 0 || nominalMm > 500)
        {
            error = "Nazivna mjera mora biti veća od 0 i najviše 500 mm.";
            return false;
        }

        var split = 0;
        while (split < text.Length && char.IsLetter(text[split]))
        {
            split++;
        }

        if (split == 0 || split == text.Length || !int.TryParse(text.AsSpan(split), NumberStyles.None, CultureInfo.InvariantCulture, out var grade))
        {
            error = "Oznaka polja nije u obliku slovo+stupanj (npr. H7, g6).";
            return false;
        }

        if (grade is < 5 or > 11)
        {
            error = "Podržani su stupnjevi IT5 do IT11.";
            return false;
        }

        var row = 0;
        while (row < RangeUpper.Length - 1 && nominalMm > RangeUpper[row])
        {
            row++;
        }

        double it = It[row][grade - 5];
        var letters = text[..split];
        var hole = char.IsUpper(letters[0]);
        double upper;
        double lower;

        switch (letters.ToLowerInvariant())
        {
            case "h":
                if (hole)
                {
                    (upper, lower) = (it, 0);
                }
                else
                {
                    (upper, lower) = (0, -it);
                }

                break;
            case "js":
                (upper, lower) = (it / 2.0, -it / 2.0);
                break;
            case "g" or "f" or "e" or "d":
            {
                var es = letters.ToLowerInvariant() switch
                {
                    "g" => EsG[row],
                    "f" => EsF[row],
                    "e" => EsE[row],
                    _ => EsD[row],
                };
                if (hole)
                {
                    lower = -es; // rupa: EI = -es istoimene osovine
                    upper = lower + it;
                }
                else
                {
                    upper = es;
                    lower = es - it;
                }

                break;
            }

            case "k" or "m" or "n" or "p":
            {
                if (hole)
                {
                    error = "Rupe K, M, N, P nisu podržane (traže korekciju Δ); koristite H, G, F, E, D ili JS.";
                    return false;
                }

                var low = letters.ToLowerInvariant() switch
                {
                    "k" => EiK[row],
                    "m" => EiM[row],
                    "n" => EiN[row],
                    _ => EiP[row],
                };
                if (letters.Equals("k", StringComparison.OrdinalIgnoreCase) && grade > 7)
                {
                    error = "Osovina k podržana je za stupnjeve IT5 do IT7.";
                    return false;
                }

                lower = low;
                upper = low + it;
                break;
            }

            default:
                error = "Nepoznato temeljno odstupanje '" + letters + "'. Podržano: D E F G H JS (rupe), d e f g h js k m n p (osovine).";
                return false;
        }

        tolerance = new CadTolerance(text, upper, lower);
        return true;
    }

    /// <summary>
    /// Razlaže zapis „25 H7/g6” ili „25 h6” na nazivnu mjeru i jedno ili dva polja. Vraća tekst za crtež (npr. „Ø25 H7/g6”)
    /// i redak odstupanja (npr. „H7 (+0.021/0)  g6 (-0.007/-0.02)”).
    /// </summary>
    public static bool TryFormat(string input, out string title, out string deviations, out string error)
    {
        title = string.Empty;
        deviations = string.Empty;
        error = string.Empty;
        var parts = (input ?? string.Empty).Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var nominal))
        {
            error = "Očekivan oblik: mjera i polje, npr. 25 H7/g6 ili 25 h6.";
            return false;
        }

        var described = new List<string>();
        foreach (var designation in parts[1].Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryTolerance(nominal, designation, out var tolerance, out error) || tolerance is null)
            {
                return false;
            }

            described.Add(tolerance.Describe());
        }

        if (described.Count is 0 or > 2)
        {
            error = "Zadajte jedno polje (h6) ili dosjed (H7/g6).";
            return false;
        }

        title = "Ø" + nominal.ToString("0.###", CultureInfo.InvariantCulture) + " " + parts[1];
        deviations = string.Join("  ", described);
        return true;
    }
}
