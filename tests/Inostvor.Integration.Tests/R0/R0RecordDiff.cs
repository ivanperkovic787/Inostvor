using System.Globalization;
using System.Text;

namespace Inostvor.Integration.Tests.R0;

/// <summary>Jedno odstupanje: ključ zapisa, polje, očekivano, dobiveno (i Δ za brojeve).</summary>
internal sealed record R0Difference(string Kind, string Key, string Field, string? Expected, string? Actual, double? Delta)
{
    public override string ToString()
    {
        var text = string.Create(CultureInfo.InvariantCulture,
            $"{Key} {Field}: očekivano {Expected ?? "(nema)"}, dobiveno {Actual ?? "(nema)"}");
        return Delta is { } d ? text + string.Create(CultureInfo.InvariantCulture, $", Δ={d:R}") : text;
    }
}

/// <summary>Rezultat usporedbe dva kanonska zapisa.</summary>
internal sealed record R0DiffResult(IReadOnlyList<R0Difference> Differences, int Total, IReadOnlyDictionary<string, int> CountByKind)
{
    public bool IsIdentical => Total == 0;

    public string Report(int max = 200)
    {
        var sb = new StringBuilder();
        sb.Append(string.Create(CultureInfo.InvariantCulture, $"Razlika ukupno: {Total}\n"));
        foreach (var (kind, count) in CountByKind.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            sb.Append(string.Create(CultureInfo.InvariantCulture, $"  {kind}: {count}\n"));
        }

        sb.Append('\n');
        foreach (var d in Differences.Take(max))
        {
            sb.Append(d).Append('\n');
        }

        if (Total > max)
        {
            sb.Append(string.Create(CultureInfo.InvariantCulture, $"... (prikazano prvih {max})\n"));
        }

        return sb.ToString();
    }
}

/// <summary>
/// Strukturirana usporedba R0 zapisa (plan §4.3c): po KLJUČU zapisa i POLJU, ne tekstualni diff.
/// Ključ = vrsta + identifikacijska polja (npr. <c>seg 12 0</c>, <c>entity 12</c>, <c>contour 3</c>); ostala polja se
/// uspoređuju pojedinačno, s Δ za brojeve. Promjena skupa zapisa → „nedostaje"/„višak"; isti skup, drugi poredak → „poredak".
/// </summary>
internal static class R0RecordDiff
{
    // Broj identifikacijskih polja (nakon vrste) po vrsti zapisa; ostala polja su vrijednosti.
    private static readonly Dictionary<string, int> KeyFieldCount = new(StringComparer.Ordinal)
    {
        ["file"] = 0,
        ["status"] = 0,
        ["error"] = 0,
        ["units"] = 0,
        ["layer"] = 1,
        ["warning"] = 1,
        ["entity"] = 1,
        ["seg"] = 2,
        ["contour"] = 1,
        ["cseg"] = 2,
        ["join"] = 1,
        ["finding"] = 1,
    };

    private static readonly Dictionary<string, string[]> FieldNames = new(StringComparer.Ordinal)
    {
        ["units"] = ["jedinice", "mjerilo"],
        ["layer"] = ["ime"],
        ["warning"] = ["kod", "handle", "poruka"],
        ["entity"] = ["tip", "sloj", "handle", "segmenata"],
        ["contour"] = ["vrsta", "zatvorena", "zatvorenaTolerancijom", "sloj", "segmenata"],
        ["join"] = ["kontura", "x", "y", "procjep", "zatvarajuci"],
        ["finding"] = ["ozbiljnost", "kod", "kontura", "x", "y", "poruka"],
        ["file"] = ["putanja"],
        ["status"] = ["status"],
        ["error"] = ["poruka"],
    };

    private static readonly string[] LineFields = ["tip", "x1", "y1", "x2", "y2"];
    private static readonly string[] ArcFields = ["tip", "cx", "cy", "r", "start", "sweep"];

    public static R0DiffResult Compare(string expected, string actual)
    {
        var e = Parse(expected);
        var a = Parse(actual);
        var differences = new List<R0Difference>();

        var expectedByKey = e.ToDictionary(r => r.Key, StringComparer.Ordinal);
        var actualByKey = a.ToDictionary(r => r.Key, StringComparer.Ordinal);

        foreach (var rec in e)
        {
            if (!actualByKey.TryGetValue(rec.Key, out var other))
            {
                differences.Add(new R0Difference("nedostaje:" + rec.Type, rec.Key, "(zapis)", string.Join(' ', rec.Values), null, null));
                continue;
            }

            CompareValues(rec, other, differences);
        }

        foreach (var rec in a.Where(r => !expectedByKey.ContainsKey(r.Key)))
        {
            differences.Add(new R0Difference("visak:" + rec.Type, rec.Key, "(zapis)", null, string.Join(' ', rec.Values), null));
        }

        // Isti skup ključeva, ali drugi poredak (npr. entiteti zamijenili mjesta) — prvi indeks razilaženja.
        var commonE = e.Where(r => actualByKey.ContainsKey(r.Key)).Select(r => r.Key).ToList();
        var commonA = a.Where(r => expectedByKey.ContainsKey(r.Key)).Select(r => r.Key).ToList();
        for (var i = 0; i < commonE.Count; i++)
        {
            if (!string.Equals(commonE[i], commonA[i], StringComparison.Ordinal))
            {
                differences.Add(new R0Difference("poredak", commonE[i], "(pozicija " + i.ToString(CultureInfo.InvariantCulture) + ")",
                    commonE[i], commonA[i], null));
                break;
            }
        }

        var counts = differences.GroupBy(d => d.Kind, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return new R0DiffResult(differences, differences.Count, counts);
    }

    private static void CompareValues(Record expected, Record actual, List<R0Difference> differences)
    {
        var names = NamesFor(expected);
        var count = Math.Max(expected.Values.Count, actual.Values.Count);
        for (var i = 0; i < count; i++)
        {
            var ev = i < expected.Values.Count ? expected.Values[i] : null;
            var av = i < actual.Values.Count ? actual.Values[i] : null;
            if (string.Equals(ev, av, StringComparison.Ordinal))
            {
                continue;
            }

            var field = i < names.Length ? names[i] : "polje" + (i + 1).ToString(CultureInfo.InvariantCulture);
            double? delta = ev is not null && av is not null
                && double.TryParse(ev, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                && double.TryParse(av, NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
                    ? y - x
                    : null;
            differences.Add(new R0Difference(expected.Type + "." + field, expected.Key, field, ev, av, delta));
        }
    }

    private static string[] NamesFor(Record record)
    {
        if (record.Type is "seg" or "cseg")
        {
            return record.Values.Count > 0 && string.Equals(record.Values[0], "A", StringComparison.Ordinal) ? ArcFields : LineFields;
        }

        return FieldNames.TryGetValue(record.Type, out var names) ? names : [];
    }

    private sealed record Record(string Type, string Key, IReadOnlyList<string> Values);

    private static List<Record> Parse(string text)
    {
        var records = new List<Record>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            var fields = line.Split('\t');
            var type = line.StartsWith('#') ? "zaglavlje" : fields[0];
            var keyCount = KeyFieldCount.TryGetValue(type, out var n) ? Math.Min(n, fields.Length - 1) : 0;
            var key = string.Join(' ', fields.Take(1 + keyCount));
            if (line.StartsWith('#'))
            {
                key = "zaglavlje";
            }

            // Ključ mora biti jedinstven (npr. dva „error" retka) — ponavljanja dobivaju redni broj.
            if (seen.TryGetValue(key, out var times))
            {
                seen[key] = times + 1;
                key = key + " #" + (times + 1).ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                seen[key] = 1;
            }

            var values = line.StartsWith('#') ? (IReadOnlyList<string>)[line] : fields.Skip(1 + keyCount).ToList();
            records.Add(new Record(type, key, values));
        }

        return records;
    }
}
