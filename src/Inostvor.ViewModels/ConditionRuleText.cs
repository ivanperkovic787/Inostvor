using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-045 A-8.3.5: prezentacijski opis JEDNOG „WHEN → THEN" pravila (hrvatski), npr.
/// <c>„KADA rupa, min ≤ 20 mm → TADA 60 %"</c>. JEDINI dom takvog teksta — koriste ga editor tehnologije
/// (prikaz snapshota) i, kasnije, sažeti prikaz u biblioteci. Paralela postojećem <see cref="PathRuleLegendText"/>
/// koji formatira <c>PathRuleTag</c> (preview na crtežu); ovaj formatira DEFINICIJU pravila.
/// </summary>
public static class ConditionRuleText
{
    public static string Describe(ConditionRuleDef rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        var when = new List<string>();
        if (rule.Kind is { } kind)
        {
            when.Add(KindText(kind));
        }

        if (rule.Shape is { } shape)
        {
            when.Add(ShapeText(shape));
        }

        if (rule.MinSize is { } min)
        {
            when.Add(FormattableString.Invariant($"min ≤ {min:0.##} mm"));
        }

        if (rule.MaxSize is { } max)
        {
            when.Add(FormattableString.Invariant($"maks ≤ {max:0.##} mm"));
        }

        if (rule.MaxArcDiameter is { } arc)
        {
            when.Add(FormattableString.Invariant($"promjer ≤ {arc:0.##} mm"));
        }

        if (rule.MaxCornerAngleDeg is { } angle)
        {
            when.Add(FormattableString.Invariant($"kut ≤ {angle:0.##}°"));
        }

        var kada = when.Count == 0 ? "svi potezi" : string.Join(", ", when);
        var tada = FormattableString.Invariant($"{rule.FeedFactor * 100.0:0.#} %");
        if (rule.DistanceBeforeMm > 0.0 || rule.DistanceAfterMm > 0.0)
        {
            tada += FormattableString.Invariant($" (zona {rule.DistanceBeforeMm:0.##}/{rule.DistanceAfterMm:0.##} mm oko kuta)");
        }

        var name = string.IsNullOrWhiteSpace(rule.Name) ? "" : rule.Name + ": ";
        return $"{name}KADA {kada} → TADA {tada}";
    }

    private static string KindText(ContourKind kind) => kind switch
    {
        ContourKind.Hole => "rupa",
        ContourKind.Outer => "vanjska kontura",
        ContourKind.Open => "otvorena putanja",
        _ => kind.ToString(),
    };

    private static string ShapeText(ContourShape shape) => shape switch
    {
        ContourShape.Circular => "kružni oblik",
        ContourShape.Polygonal => "poligonalni oblik",
        ContourShape.Open => "otvoreni oblik",
        _ => shape.ToString(),
    };
}
