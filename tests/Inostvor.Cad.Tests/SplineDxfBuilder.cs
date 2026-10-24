using System.Globalization;
using System.Text;

namespace Inostvor.Cad.Tests;

/// <summary>Sinteticki DXF sa SPLINE-ovima (izrez 6a): potpuno kontroliran sadrzaj, bez ovisnosti o netDxf pisacu.</summary>
internal static class SplineDxfBuilder
{
    /// <summary>
    /// Potpun valjan DXF (HEADER/TABLES/BLOCKS iz stvarne ezdxf datoteke spline_wave.dxf) kojem je sekcija ENTITIES
    /// zamijenjena zadanim zapisima. Minimalni DXF netDxf ne ucitava.
    /// </summary>
    public static string Document(params string[] entities)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
        {
            dir = dir.Parent;
        }

        var template = File.ReadAllLines(Path.Combine(dir!.FullName, "tests", "TestData", "Decorative", "spline_wave.dxf"));
        var start = -1;
        for (var i = 1; i < template.Length; i++)
        {
            if (template[i].Trim() == "ENTITIES" && template[i - 1].Trim() == "2")
            {
                start = i;
                break;
            }
        }

        var end = -1;
        for (var i = start + 1; i < template.Length; i++)
        {
            if (template[i].Trim() == "ENDSEC" && template[i - 1].Trim() == "0")
            {
                end = i - 1;
                break;
            }
        }

        var sb = new StringBuilder();
        for (var i = 0; i <= start; i++)
        {
            sb.Append(template[i]).Append('\n');
        }

        foreach (var e in entities)
        {
            sb.Append(e);
        }

        for (var i = end; i < template.Length; i++)
        {
            sb.Append(template[i]).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>SPLINE zapis: oznake (kod 70), stupanj, cvorovi, kontrolne tocke (x,y,z) i opcionalne tezine.</summary>
    public static string Spline(
        string handle,
        int flags,
        int degree,
        double[] knots,
        (double X, double Y, double Z)[] points,
        double[]? weights = null,
        string layer = "0")
    {
        var sb = new StringBuilder();
        Pair(sb, 0, "SPLINE");
        Pair(sb, 5, "7F" + handle); // visoki prefiks: bez sudara s rucicama iz predlozka
        Pair(sb, 100, "AcDbEntity");
        Pair(sb, 8, layer);
        Pair(sb, 100, "AcDbSpline");
        Pair(sb, 210, "0.0");
        Pair(sb, 220, "0.0");
        Pair(sb, 230, "1.0");
        Pair(sb, 70, flags.ToString(CultureInfo.InvariantCulture));
        Pair(sb, 71, degree.ToString(CultureInfo.InvariantCulture));
        Pair(sb, 72, knots.Length.ToString(CultureInfo.InvariantCulture));
        Pair(sb, 73, points.Length.ToString(CultureInfo.InvariantCulture));
        Pair(sb, 74, "0");
        foreach (var k in knots)
        {
            Pair(sb, 40, Num(k));
        }

        if (weights is not null)
        {
            foreach (var w in weights)
            {
                Pair(sb, 41, Num(w));
            }
        }

        foreach (var (x, y, z) in points)
        {
            Pair(sb, 10, Num(x));
            Pair(sb, 20, Num(y));
            Pair(sb, 30, Num(z));
        }

        return sb.ToString();
    }

    private static string Num(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static void Pair(StringBuilder sb, int code, string value)
        => sb.Append(code.ToString(CultureInfo.InvariantCulture).PadLeft(3)).Append('\n').Append(value).Append('\n');
}
