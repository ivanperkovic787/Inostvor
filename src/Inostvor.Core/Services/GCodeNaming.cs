using System.Globalization;
using System.Text;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-032: auto-prijedlog naziva G-code datoteke: <c>JOB-POZICIJA-TEHNOLOGIJA-DATUM</c>. Editabilan; naziv ne
/// utječe na sadržaj (autoritet naziva = operater). Nedostajući dijelovi se preskaču; nedopušteni znakovi za
/// naziv datoteke se uklanjaju (razmaci → bez razmaka), da prijedlog uvijek bude valjan.
/// </summary>
public static class GCodeNaming
{
    public static string Suggest(string jobName, string partName, string technologyName, DateTime dateUtc)
    {
        var parts = new List<string>(4);
        AddIfPresent(parts, jobName);
        AddIfPresent(parts, partName);
        AddIfPresent(parts, technologyName);
        parts.Add(dateUtc.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        return string.Join('-', parts);
    }

    /// <summary>
    /// N4: prijedlog naziva za G-kod CIJELOG LIMA — <c>JOB-STROJ-MATERIJAL-DEBLJINA-LIMn-DATUM</c>.
    ///
    /// Lim nema vlastito ime i NEĆE ga dobiti samo zbog naziva datoteke: sve sastavnice su postojeći podaci
    /// (naziv projekta, snapshot stroja, zaliha), a <paramref name="ordinal"/> je IZVEDEN redni broj lima
    /// unutar istog stroja. Redni broj je prikazna vrijednost, ne trajni identitet — naziv je ionako uređiv
    /// (ADR-032: autoritet naziva je operater).
    /// </summary>
    public static string SuggestSheet(
        string jobName, string machineName, string material, double thicknessMm, int ordinal, DateTime dateUtc)
    {
        var parts = new List<string>(6);
        AddIfPresent(parts, jobName);
        AddIfPresent(parts, machineName);
        AddIfPresent(parts, material);
        AddIfPresent(parts, thicknessMm > 0.0 ? thicknessMm.ToString("0.#", CultureInfo.InvariantCulture) + "mm" : "");
        AddIfPresent(parts, "Lim" + ordinal.ToString(CultureInfo.InvariantCulture));
        parts.Add(dateUtc.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        return string.Join('-', parts);
    }

    private static void AddIfPresent(List<string> parts, string? value)
    {
        var clean = Clean(value);
        if (clean.Length > 0)
        {
            parts.Add(clean);
        }
    }

    private static string Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Trim())
        {
            if (char.IsWhiteSpace(ch) || ch is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*' or '-')
            {
                continue; // ukloni razmake, separator '-' i znakove nedopuštene u nazivu datoteke
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }
}
