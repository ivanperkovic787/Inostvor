using System.Globalization;
using System.Text;

namespace Inostvor.Cad;

/// <summary>Rezultat uvoza .lin datoteke: prihvaćeni tipovi linije i upozorenja za preskočene definicije.</summary>
public sealed record CadLinetypeImportResult(IReadOnlyList<CadLinetypeDef> Types, IReadOnlyList<string> Warnings);

/// <summary>
/// Čitanje i pisanje AutoCAD-ovih .lin datoteka (jednostavni tipovi linije). Definicija je <c>*NAZIV,opis</c> + redak <c>A,d1,-d2,...</c>:
/// pozitivan broj je crta, negativan razmak, 0 točka. Složeni tipovi (s oblicima ili tekstom u uglatim zagradama) se preskaču s upozorenjem.
/// Uzorak se pretvara u model CAD-a: naizmjenično crta i razmak, počevši crtom (točka = 0,5), u jedinicama crteža pri LTSCALE 1.
/// </summary>
public static class CadLinetypeFile
{
    private const double DotLength = 0.5;
    private const int MaxNameLength = 255;
    private static readonly System.Buffers.SearchValues<char> IllegalNameChars = System.Buffers.SearchValues.Create("<>/\\\":;?*|,=`");

    /// <summary>Valjan naziv tipa linije: neprazan, najviše 255 znakova, bez znakova <c>&lt; &gt; / \ " : ; ? * | , = `</c> i razmaka na krajevima.</summary>
    public static bool IsValidName(string? name)
        => !string.IsNullOrWhiteSpace(name)
            && name.Length <= MaxNameLength
            && name == name.Trim()
            && name.AsSpan().IndexOfAny(IllegalNameChars) < 0;

    /// <summary>Čita tekst .lin datoteke. Nikad ne baca zbog sadržaja: neispravne definicije završe u upozorenjima.</summary>
    public static CadLinetypeImportResult Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var types = new List<CadLinetypeDef>();
        var warnings = new List<string>();
        string? name = null;
        var description = string.Empty;
        var lineNumber = 0;
        var started = 0;

        void Close(string[]? patternFields, int atLine)
        {
            if (name is null)
            {
                return;
            }

            var current = name;
            name = null;
            if (patternFields is null)
            {
                warnings.Add(string.Create(CultureInfo.InvariantCulture, $"Redak {atLine}: tip '{current}' nema redak uzorka (A,...), preskočen."));
                return;
            }

            if (!TryBuildPattern(patternFields, out var pattern, out var reason))
            {
                warnings.Add($"Tip '{current}': {reason}, preskočen.");
                return;
            }

            if (!IsValidName(current))
            {
                warnings.Add($"Tip '{current}': neispravan naziv, preskočen.");
                return;
            }

            if (CadLinetypeLibrary.IsBuiltIn(current))
            {
                warnings.Add($"Tip '{current}' već postoji kao ugrađeni, preskočen.");
                return;
            }

            if (types.Any(t => string.Equals(t.Name, current, StringComparison.OrdinalIgnoreCase)))
            {
                warnings.Add($"Tip '{current}' je u datoteci više puta; zadržana je prva definicija.");
                return;
            }

            types.Add(new CadLinetypeDef(current, description.Length == 0 ? current : description, pattern));
        }

        foreach (var rawLine in text.Split('\n'))
        {
            lineNumber++;
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == ';')
            {
                continue;
            }

            if (line[0] == '*')
            {
                Close(null, lineNumber);
                var comma = line.IndexOf(',', StringComparison.Ordinal);
                name = (comma < 0 ? line[1..] : line[1..comma]).Trim();
                description = comma < 0 ? string.Empty : line[(comma + 1)..].Trim();
                started = lineNumber;
                continue;
            }

            if (name is null)
            {
                warnings.Add(string.Create(CultureInfo.InvariantCulture, $"Redak {lineNumber}: uzorak bez naziva tipa, preskočen."));
                continue;
            }

            var fields = line.Split(',', StringSplitOptions.TrimEntries);
            Close(fields, started);
        }

        Close(null, started);
        return new CadLinetypeImportResult(types, warnings);
    }

    /// <summary>Zapisuje tipove linije kao .lin tekst (npr. za pohranu korisničke biblioteke); točka se zapisuje kao 0.</summary>
    public static string ToLin(IEnumerable<CadLinetypeDef> types)
    {
        ArgumentNullException.ThrowIfNull(types);
        var sb = new StringBuilder();
        sb.Append(";; Inostvor — korisnički tipovi linije (AutoCAD .lin format)\n");
        foreach (var type in types)
        {
            if (type.Pattern.Count == 0)
            {
                continue;
            }

            sb.Append('*').Append(type.Name).Append(',').Append(type.Description).Append('\n');
            sb.Append('A');
            for (var i = 0; i < type.Pattern.Count; i++)
            {
                var length = type.Pattern[i];
                var value = i % 2 == 0 ? (length <= DotLength ? 0.0 : length) : -length;
                sb.Append(',').Append(value.ToString("0.######", CultureInfo.InvariantCulture));
            }

            sb.Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>Pretvara polja retka uzorka (<c>A,12,-6,0,-6</c>) u uzorak modela (crta, razmak, ...).</summary>
    private static bool TryBuildPattern(string[] fields, out IReadOnlyList<double> pattern, out string reason)
    {
        pattern = [];
        reason = string.Empty;
        if (fields.Length < 3 || !string.Equals(fields[0], "A", StringComparison.OrdinalIgnoreCase))
        {
            reason = "redak uzorka mora počinjati s „A,” i imati barem crtu i razmak";
            return false;
        }

        // Segmenti (crta?, duljina); složeni elementi u zagradama nisu podržani.
        var segments = new List<(bool Dash, double Length)>();
        for (var i = 1; i < fields.Length; i++)
        {
            var field = fields[i];
            if (field.Contains('[', StringComparison.Ordinal) || field.Contains(']', StringComparison.Ordinal) || field.Contains('"', StringComparison.Ordinal))
            {
                reason = "složeni tip (oblik ili tekst) nije podržan";
                return false;
            }

            if (!double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
            {
                reason = $"neispravan broj „{field}”";
                return false;
            }

            if (value < 0)
            {
                segments.Add((false, -value));
            }
            else
            {
                segments.Add((true, value <= DotLength ? DotLength : value));
            }
        }

        // Susjedni istovrsni segmenti se spajaju (crta+crta, razmak+razmak).
        var merged = new List<(bool Dash, double Length)>();
        foreach (var segment in segments)
        {
            if (segment.Length <= 0)
            {
                continue;
            }

            if (merged.Count > 0 && merged[^1].Dash == segment.Dash)
            {
                merged[^1] = (segment.Dash, merged[^1].Length + segment.Length);
            }
            else
            {
                merged.Add(segment);
            }
        }

        // Uzorak mora počinjati crtom: početni razmak se kružno premješta na kraj; završna crta spaja se s početnom.
        if (merged.Count > 0 && !merged[0].Dash)
        {
            var first = merged[0];
            merged.RemoveAt(0);
            if (merged.Count > 0 && !merged[^1].Dash)
            {
                merged[^1] = (false, merged[^1].Length + first.Length);
            }
            else
            {
                merged.Add(first);
            }
        }

        if (merged.Count > 1 && merged[0].Dash && merged[^1].Dash)
        {
            merged[0] = (true, merged[0].Length + merged[^1].Length);
            merged.RemoveAt(merged.Count - 1);
        }

        if (merged.Count < 2 || merged.Count % 2 != 0)
        {
            reason = "uzorak mora imati barem jednu crtu i jedan razmak";
            return false;
        }

        pattern = [.. merged.Select(s => s.Length)];
        return true;
    }
}
