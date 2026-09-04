using System.Globalization;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-040 A-6: presentacijska formatacija Path Rules legende (Croatian). Pretvara <see cref="PathRuleTag"/> u
/// čitljivu stavku ("Mali krug ≤ 5 mm · 60 %"), s prefiksom naziva ruleseta kad postoji. <see cref="Build"/>
/// izvodi cijelu legendu iz programa preko <see cref="PathRuleLegend.From"/> (dedup po vrijednosti taga).
/// </summary>
public static class PathRuleLegendText
{
    public static string Format(PathRuleTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);

        // A-8.3.7: kad tag nosi definiciju, opisujemo STVARNO pravilo — jedan dom teksta (ConditionRuleText),
        // isti koji vidi editor tehnologije. Legacy grana ispod ostaje SAMO za stare zapise i legacy Resolve put.
        if (tag.Definition is { } definition)
        {
            var described = ConditionRuleText.Describe(definition);
            return string.IsNullOrWhiteSpace(tag.RuleSetName) ? described : $"{tag.RuleSetName} · {described}";
        }

        var (concept, unit) = tag.Kind switch
        {
            PathRuleKind.SmallCircle => ("Mali krug", " mm"),
            PathRuleKind.SharpCorner => ("Oštar kut", "°"),
            PathRuleKind.SmallHole => ("Mali otvor", " mm"),
            _ => ("Pravilo", string.Empty),
        };

        var threshold = tag.Threshold.ToString("0.#", CultureInfo.InvariantCulture);
        var percent = Math.Round(tag.FeedFactor * 100.0).ToString("0", CultureInfo.InvariantCulture);
        var core = $"{concept} ≤ {threshold}{unit} · {percent} %";

        return string.IsNullOrWhiteSpace(tag.RuleSetName) ? core : $"{tag.RuleSetName} · {core}";
    }

    /// <summary>
    /// ADR-045 A-8.3.8: opis SVIH deklariranih pravila s brojem pogođenih kontura — uključujući ona koja nisu
    /// pogodila ništa. <see cref="Build"/> se izvodi iz POGOĐENIH poteza pa nulu po definiciji ne može prikazati;
    /// ovo je drugi izvor (tehnologija programa), pa odgovara na „što se dogodilo s mojim pravilima", ne samo
    /// „što je obojano". Redoslijed prati deklarirani redoslijed pravila.
    /// </summary>
    public static IReadOnlyList<RuleLegendItem> BuildUsage(ToolpathProgram? program)
    {
        if (program is null)
        {
            return [];
        }

        var usage = PathRuleUsage.From(program);
        if (usage.Count == 0)
        {
            return [];
        }

        var result = new List<RuleLegendItem>(usage.Count);
        foreach (var item in usage)
        {
            var description = ConditionRuleText.Describe(item.Rule);

            // Bez simbola upozorenja: nula pogodaka nije greška. Razliku nosi BOJA (zasivljeno), a razlog je
            // ispisan u samom tekstu — pa je jasno i zašto je stavka blijeda.
            result.Add(item.HasMatches
                ? new RuleLegendItem($"{description} · pogađa {item.ContourCount} {ContourWord(item.ContourCount)}", true)
                : new RuleLegendItem($"{description} · ne pogađa nijednu konturu", false));
        }

        return result;
    }

    /// <summary>Hrvatska sklonidba uz broj: 1 konturu · 2–4 konture · 5+ kontura (uz izuzetak 11–14).</summary>
    private static string ContourWord(int count)
    {
        var lastTwo = count % 100;
        if (lastTwo is >= 11 and <= 14)
        {
            return "kontura";
        }

        return (count % 10) switch
        {
            1 => "konturu",
            2 or 3 or 4 => "konture",
            _ => "kontura",
        };
    }

    public static IReadOnlyList<string> Build(ToolpathProgram? program)
    {
        if (program is null)
        {
            return [];
        }

        var tags = PathRuleLegend.From(program);
        if (tags.Count == 0)
        {
            return [];
        }

        var result = new List<string>(tags.Count);
        foreach (var tag in tags)
        {
            result.Add(Format(tag));
        }

        return result;
    }
}
