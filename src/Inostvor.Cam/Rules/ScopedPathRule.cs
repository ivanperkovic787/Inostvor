using System.Collections.Generic;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Cam.Rules;

/// <summary>
/// ADR-040 A-7.2b: DEKORATOR koji gejta doprinos <paramref name="inner"/> pravila po opsegu (<see cref="RuleScope"/>)
/// prema klasifikaciji konture (<see cref="PathRuleContext.Contour"/>, A-7.2a). Koristi se SAMO za scope ≠ All —
/// za <see cref="RuleScope.All"/> tvornica vraća izvorno pravilo bez omota (isti execution path kao prije). Ne dira
/// pravilo, tag, feed-profil ni MIN: samo odlučuje HOĆE li pravilo uopće doprinijeti zonu za dani potez.
/// </summary>
internal sealed class ScopedPathRule(IPathRule inner, RuleScope scope) : IPathRule
{
    public void Contribute(in PathRuleContext ctx, ICollection<FeedZone> zones)
    {
        if (Matches(scope, ctx.Contour.Kind))
        {
            inner.Contribute(ctx, zones);
        }
    }

    internal static bool Matches(RuleScope scope, ContourKind kind) => scope switch
    {
        RuleScope.All => true,
        RuleScope.Hole => kind == ContourKind.Hole,
        RuleScope.Outer => kind == ContourKind.Outer,
        RuleScope.Open => kind == ContourKind.Open,
        _ => true, // nepoznat scope (forward-compat) → ne ograničavaj
    };
}
