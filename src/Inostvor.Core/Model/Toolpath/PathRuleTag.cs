namespace Inostvor.Core.Model.Toolpath;

/// <summary>
/// ADR-040 A-6: aditivni metapodatak na <see cref="CutMove"/> — koje je Path Rule EFEKTIVNO (MIN-pobjednik)
/// primijenjeno na taj potez. Identitet definicije = <see cref="Kind"/> + <see cref="Threshold"/> (bez GUID-a);
/// <see cref="FeedFactor"/> = efektivni faktor; <see cref="RuleSetName"/> = provenance (za legendu). Renderer i
/// legenda ga SAMO čitaju (jedan izvor istine) — nikad ne rekalkuliraju pravilo; postprocesor ga ignorira.
/// </summary>
public sealed record PathRuleTag(PathRuleKind Kind, double Threshold, double FeedFactor, string? RuleSetName);
