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
