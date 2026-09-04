using System.Linq;
using Inostvor.Cam.Rules;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Shouldly;
using Xunit;

namespace Inostvor.Cam.Tests;

/// <summary>
/// ADR-045 A-8.3.7 (L1): <see cref="PathRuleTag"/> nosi i SAMU definiciju pravila. Dosad je nosio samo izvedeni
/// legacy <c>Kind</c> + jedan prag (<c>TransitionalTag</c>), pa je pravilo s više uvjeta u legendi izgledalo kao
/// da ima samo jedan — prvi po prioritetu. Definicija je ADITIVNA: pozicijski konstruktor je netaknut, legacy
/// put (<see cref="PathRuleFactory.Resolve"/>) je ostavlja <c>null</c>.
///
/// Motor, zone, geometrija i G-kod NE čitaju tag → izlaz je nepromijenjen, PipelineVersion ostaje 9.
/// </summary>
public sealed class PathRuleTagDefinitionTests
{
    private static ConditionRuleDef Def() => new()
    {
        Kind = ContourKind.Hole,
        Shape = ContourShape.Circular,
        MaxSize = 20.0,
        FeedFactor = 0.4,
    };

    [Fact]
    public void ResolveConditions_PrenosiDefinicijuUTag()
    {
        var def = Def();

        var tag = PathRuleFactory.ResolveConditions([def], "Male rupe").ShouldHaveSingleItem().Tag;

        tag.Definition.ShouldBe(def);
        tag.RuleSetName.ShouldBe("Male rupe");
    }

    [Fact]
    public void LegacyPut_OstavljaDefinicijuNull()
    {
        var legacy = new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.4); // pozicijski record

        var tag = PathRuleFactory.Resolve([legacy], "Legacy").ShouldHaveSingleItem().Tag;

        tag.Definition.ShouldBeNull();
    }

    /// <summary>Legacy polja se i dalje popunjavaju — fallback formatiranje mora ostati moguće.</summary>
    [Fact]
    public void Definicija_NeZamjenjuje_LegacyPolja()
    {
        var tag = PathRuleFactory.ResolveConditions([Def()]).ShouldHaveSingleItem().Tag;

        tag.Kind.ShouldBe(PathRuleKind.SmallHole); // izvedeno iz Kind=Hole + MaxSize
        tag.Threshold.ShouldBe(20.0);
        tag.FeedFactor.ShouldBe(0.4);
    }

    /// <summary>
    /// Dva pravila koja legacy prikaz stapa (isti Kind+prag+faktor) sada su RAZLIČITI tagovi, jer se razlikuju
    /// u uvjetu koji legacy oznaka uopće ne vidi (ovdje: Shape). Dedup legende zato više ne gubi informaciju.
    /// </summary>
    [Fact]
    public void RazliciteDefinicije_IstiLegacyPotpis_DajuRazliciteTagove()
    {
        var kruzna = Def();
        var bezOblika = kruzna with { Shape = null };

        var tags = PathRuleFactory.ResolveConditions([kruzna, bezOblika]).Select(r => r.Tag).ToArray();

        tags[0].Kind.ShouldBe(tags[1].Kind);           // legacy potpis identičan…
        tags[0].Threshold.ShouldBe(tags[1].Threshold);
        tags[0].FeedFactor.ShouldBe(tags[1].FeedFactor);
        tags[0].ShouldNotBe(tags[1]);                  // …ali tagovi više nisu jednaki
    }

    [Fact]
    public void IstaDefinicija_DajeJednakeTagove_DedupOstajeMoguc()
    {
        var tags = PathRuleFactory.ResolveConditions([Def(), Def()]).Select(r => r.Tag).ToArray();

        tags[0].ShouldBe(tags[1]); // value-equality preko ConditionRuleDef recorda
    }
}
