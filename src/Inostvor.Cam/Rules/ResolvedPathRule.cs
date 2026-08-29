using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040 A-6: izvršno pravilo (<see cref="IPathRule"/>) SPAROVANO s aditivnim <see cref="PathRuleTag"/>-om
/// koji ga identificira (Kind + Threshold + Factor + naziv ruleseta). Tag se gradi u CAM-u (PathRuleFactory),
/// iz DEKLARATIVNOG defa — pa kad pravilo pobijedi MIN, procesor ožigosa potez BEZ ikakve rekalkulacije nizvodno.
/// </summary>
internal readonly record struct ResolvedPathRule(IPathRule Rule, PathRuleTag Tag);
