namespace Inostvor.Core.Model.Toolpath;

/// <summary>
/// ADR-040 A-6: aditivni metapodatak na <see cref="CutMove"/> — koje je Path Rule EFEKTIVNO (MIN-pobjednik)
/// primijenjeno na taj potez. Identitet definicije = <see cref="Kind"/> + <see cref="Threshold"/> (bez GUID-a);
/// <see cref="FeedFactor"/> = efektivni faktor; <see cref="RuleSetName"/> = provenance (za legendu). Renderer i
/// legenda ga SAMO čitaju (jedan izvor istine) — nikad ne rekalkuliraju pravilo; postprocesor ga ignorira.
/// </summary>
public sealed record PathRuleTag(PathRuleKind Kind, double Threshold, double FeedFactor, string? RuleSetName)
{
    /// <summary>
    /// ADR-045 A-8.3.7: SAMA definicija pravila („KADA → TADA"), kad je potez ožigosan kroz WHEN→THEN put.
    /// Dodano ADITIVNO (izvan pozicijskog konstruktora), pa legacy <c>PathRuleFactory.Resolve</c> i stari
    /// serijalizirani programi ostaju valjani s <c>null</c>.
    ///
    /// Razlog: <see cref="Kind"/> + <see cref="Threshold"/> su IZVEDENI legacy potpis — pravilo s više uvjeta
    /// sažmu na prvi po prioritetu (kut pobjeđuje veličinu), pa je legenda pokazivala drukčije pravilo nego
    /// editor. Uz definiciju legenda opisuje stvarno pravilo, a dedup radi po PUNOJ vrijednosti taga.
    ///
    /// Motor, zone, geometrija i G-kod tag NE čitaju → izlaz nepromijenjen, <c>PipelineVersion</c> ostaje 9.
    /// </summary>
    public ConditionRuleDef? Definition { get; init; }
}
