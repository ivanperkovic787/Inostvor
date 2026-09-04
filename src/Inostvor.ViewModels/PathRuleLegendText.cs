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
