using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-045 A-8.3.5c: imenovano SJEME za editor pravila. Rješava to što „Dodaj pravilo" daje prazno pravilo iz kojeg
/// korisnik mora sam pogoditi kombinaciju od šest uvjeta. Preset NIJE tip pravila i ne pamti se nigdje — doda se
/// običan <see cref="ConditionRuleDef"/> koji se zatim slobodno uređuje.
/// </summary>
public sealed record ConditionRulePreset(string Label, ConditionRuleDef Def);

/// <summary>
/// Zaključani katalog preseta (A-8.3.5c). Vrijednosti su TVRDE (15 mm, 30°, 60 %) i namjerno NISU izvedene iz kerfa,
/// debljine ni tehnologije — preset mora biti predvidljiv i objašnjiv bez konteksta.
///
/// Namjerno BEZ <see cref="ConditionRuleDef.MaxArcDiameter"/>: taj je uvjet POTEZNI (traži <c>ArcSeg</c> promjera ≤ X),
/// pa tiho ne okida kad arc-fitting nije proizveo lukove. „Mali kružni otvor" se izražava KONTURNO — Shape = Kružni
/// + MaxSize — što je robusnije i semantički jasnije.
///
/// Preseti NE mijenjaju evaluator ni izlaz: <c>CacheKey.PipelineVersion</c> se zbog njih NE bumpa.
/// </summary>
public static class ConditionRulePresets
{
    private const double SmallHoleSizeMm = 15.0;   // LOCK A-8.3.5c
    private const double SharpCornerDeg = 30.0;    // LOCK A-8.3.5c
    private const double ReducedFeed = 0.6;        // LOCK A-8.3.5c (60 %)

    /// <summary>Deterministički redoslijed — isti u izborniku i u testovima.</summary>
    public static IReadOnlyList<ConditionRulePreset> All { get; } =
    [
        new("Male kružne rupe", new ConditionRuleDef
        {
            Kind = ContourKind.Hole,
            Shape = ContourShape.Circular,
            MaxSize = SmallHoleSizeMm,
            FeedFactor = ReducedFeed,
        }),

        new("Male rupe (bilo koji oblik)", new ConditionRuleDef
        {
            Kind = ContourKind.Hole,
            MinSize = SmallHoleSizeMm,
            FeedFactor = ReducedFeed,
        }),

        // Distance 0/0 → ConditionRule ide u whole-move granu: cijeli potez uz oštar kut ide sporije.
        // Preciznije zone (npr. 3 mm prije/poslije) su svjesno odgođene kao mogući zaseban preset.
        new("Oštri kutovi", new ConditionRuleDef
        {
            MaxCornerAngleDeg = SharpCornerDeg,
            FeedFactor = ReducedFeed,
        }),

        // Fallback: potpuno generičko pravilo (isto što daje AddRule).
        new("Prazno pravilo", new ConditionRuleDef { FeedFactor = 1.0 }),
    ];
}
