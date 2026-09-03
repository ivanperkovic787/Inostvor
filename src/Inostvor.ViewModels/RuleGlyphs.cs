using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.ViewModels;

/// <summary>
/// ADR-045 A-8.3.6b: STABILAN ključ vizualnog vokabulara pravila. Enum, ne string — prevodilac hvata typo,
/// <c>switch</c> je iscrpan, a UI mapira ključ → geometriju bez da engine išta zna o prikazu.
/// </summary>
public enum RuleGlyph
{
    /// <summary>Nema geometrijske oznake (uvjet se ne primjenjuje ili nije geometrijski tip).</summary>
    None = 0,

    /// <summary>Rupa — zatvorena kontura unutar dijela.</summary>
    Hole = 1,

    /// <summary>Vanjski obris dijela.</summary>
    Outer = 2,

    /// <summary>Otvorena putanja (nije zatvorena kontura).</summary>
    OpenPath = 3,

    /// <summary>Kružni oblik.</summary>
    Circular = 4,

    /// <summary>Poligonalni oblik (ravne stranice).</summary>
    Polygonal = 5,

    /// <summary>Otvoreni oblik.</summary>
    OpenShape = 6,

    /// <summary>Oštar kut na konturi.</summary>
    Corner = 7,

    /// <summary>Najmanja dimenzija graničnog okvira.</summary>
    MinDimension = 8,

    /// <summary>Najveća dimenzija graničnog okvira.</summary>
    MaxDimension = 9,
}

/// <summary>
/// Izvođenje ikone IZ definicije pravila. Ikona se namjerno NE pohranjuje uz pravilo ni uz preset: time preseti i
/// ručno kreirana pravila dijele isti vokabular bez ijednog dodatnog mapiranja, a
/// <c>Inostvor.Core.Services.ConditionRulePresets</c> ostaje UI-agnostičan.
/// </summary>
public static class RuleGlyphs
{
    /// <summary>
    /// Prioritet: kut → oblik → vrsta → <see cref="RuleGlyph.None"/>. Kut je prvi jer je najspecifičniji uvjet
    /// (mijenja i doseg akcije), a same veličine ne daju ikonu — one opisuju PRAG, ne geometrijski tip.
    /// </summary>
    public static RuleGlyph For(ConditionRuleDef rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        if (rule.MaxCornerAngleDeg is not null)
        {
            return RuleGlyph.Corner;
        }

        if (rule.Shape is { } shape && FromShape(shape) is var byShape and not RuleGlyph.None)
        {
            return byShape;
        }

        return rule.Kind is { } kind ? FromKind(kind) : RuleGlyph.None;
    }

    /// <summary>Ikona za vrijednost uvjeta „Vrsta" (<c>null</c> = „Bilo koja" → bez oznake).</summary>
    public static RuleGlyph FromKind(ContourKind? kind) => kind switch
    {
        ContourKind.Hole => RuleGlyph.Hole,
        ContourKind.Outer => RuleGlyph.Outer,
        ContourKind.Open => RuleGlyph.OpenPath,
        _ => RuleGlyph.None, // Unclassified + null
    };

    /// <summary>Ikona za vrijednost uvjeta „Oblik" (<c>null</c> = „Bilo koji" → bez oznake).</summary>
    public static RuleGlyph FromShape(ContourShape? shape) => shape switch
    {
        ContourShape.Circular => RuleGlyph.Circular,
        ContourShape.Polygonal => RuleGlyph.Polygonal,
        ContourShape.Open => RuleGlyph.OpenShape,
        _ => RuleGlyph.None, // Unknown + null
    };
}
