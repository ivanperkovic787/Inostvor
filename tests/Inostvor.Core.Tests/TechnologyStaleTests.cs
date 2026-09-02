using System;
using System.Collections.Generic;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-045 A-8.3.5b: <see cref="TechnologyApplication.IsStale"/> — lanac ima DVA zamrzavanja
/// (biblioteka → tehnologija → dio), pa promjena tehnologije NE stiže sama do dijela. Detekcija ide preko
/// <c>CanonicalTechnology</c> (isti izraz koji odlučuje mijenja li se G-kod), ne preko mrtvog <c>Version</c> polja.
/// </summary>
public sealed class TechnologyStaleTests
{
    private static Part BasePart() => new()
    {
        Name = "P",
        Source = PartSource.FromShape("x", new Dictionary<string, double>()),
        Material = "Aluminij",
        ThicknessMm = 2,
    };

    private static TechnologyEntry Profile(TechnologySettings settings)
        => new() { Name = "T", Material = "Aluminij", ThicknessMm = 2, Settings = settings };

    private static PathRuleSet Rules(params ConditionRuleDef[] rules)
        => new() { Name = "R", Rules = rules };

    [Fact]
    public void BezTehnologije_NijeZastarjelo()
        => TechnologyApplication.IsStale(BasePart(), Profile(TechnologySettings.Default)).ShouldBeFalse();

    [Fact]
    public void OdmahNakonPrimjene_NijeZastarjelo()
    {
        var profile = Profile(TechnologySettings.Default with { KerfWidth = 1.4, PathRules = Rules(new ConditionRuleDef { MaxArcDiameter = 20, FeedFactor = 0.6 }) });
        var part = TechnologyApplication.Apply(BasePart(), profile, DateTime.UtcNow);

        TechnologyApplication.IsStale(part, profile).ShouldBeFalse();
    }

    [Fact]
    public void PromjenaPathRulesUTehnologiji_CiniDioZastarjelim()
    {
        // Točno scenarij iz smokea: ruleset uređen u biblioteci pa primijenjen na tehnologiju NAKON dodjele dijelu.
        var before = Profile(TechnologySettings.Default with { PathRules = Rules(new ConditionRuleDef { MaxArcDiameter = 8, FeedFactor = 0.6 }) });
        var part = TechnologyApplication.Apply(BasePart(), before, DateTime.UtcNow);

        var after = before with
        {
            Settings = before.Settings with { PathRules = Rules(new ConditionRuleDef { MaxArcDiameter = 15, FeedFactor = 0.6 }) },
        };

        TechnologyApplication.IsStale(part, after).ShouldBeTrue();
    }

    [Fact]
    public void DodavanjePravila_CiniDioZastarjelim()
    {
        var before = Profile(TechnologySettings.Default);
        var part = TechnologyApplication.Apply(BasePart(), before, DateTime.UtcNow);

        var after = before with { Settings = before.Settings with { PathRules = Rules(new ConditionRuleDef { Kind = ContourKind.Hole, MinSize = 10, FeedFactor = 0.5 }) } };

        TechnologyApplication.IsStale(part, after).ShouldBeTrue();
    }

    [Fact]
    public void PromjenaReznogParametra_CiniDioZastarjelim()
    {
        var before = Profile(TechnologySettings.Default with { FeedRate = 1750 });
        var part = TechnologyApplication.Apply(BasePart(), before, DateTime.UtcNow);

        TechnologyApplication.IsStale(part, before with { Settings = before.Settings with { FeedRate = 1200 } })
            .ShouldBeTrue();
    }

    [Fact]
    public void PromjenaNazivaProfila_NeCiniZastarjelim()
    {
        // Naziv ne mijenja rez → nije razlog za ponovnu primjenu.
        var before = Profile(TechnologySettings.Default with { KerfWidth = 1.4 });
        var part = TechnologyApplication.Apply(BasePart(), before, DateTime.UtcNow);

        TechnologyApplication.IsStale(part, before with { Name = "Novo ime" }).ShouldBeFalse();
    }

    [Fact]
    public void PonovnaPrimjena_UkidaZastarjelost()
    {
        var before = Profile(TechnologySettings.Default with { PathRules = Rules(new ConditionRuleDef { MaxArcDiameter = 8, FeedFactor = 0.6 }) });
        var part = TechnologyApplication.Apply(BasePart(), before, DateTime.UtcNow);

        var after = before with
        {
            Settings = before.Settings with { PathRules = Rules(new ConditionRuleDef { MaxArcDiameter = 15, FeedFactor = 0.6 }) },
        };
        TechnologyApplication.IsStale(part, after).ShouldBeTrue();

        var reapplied = TechnologyApplication.Apply(part, after, DateTime.UtcNow);

        TechnologyApplication.IsStale(reapplied, after).ShouldBeFalse();
        reapplied.Technology.ShouldNotBeNull().PathRules.Rules[0].MaxArcDiameter.ShouldBe(15);
        reapplied.Material.ShouldBe("Aluminij"); // ADR-033: primjena NIKAD ne mijenja klasifikaciju
        reapplied.ThicknessMm.ShouldBe(2);
    }
}
