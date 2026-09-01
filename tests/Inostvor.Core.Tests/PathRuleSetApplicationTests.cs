using System;
using System.Collections.Generic;
using Inostvor.Core.Model.Library;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-040 A-4: primjena Path Rules iz biblioteke = KOPIJA u tehnologijin snapshot (bez live linka).
/// Dokazuje duboku kopiju STVARNOM mutacijom izvora nakon primjene/dupliciranja. Fingerprint je automatski
/// (A-3), pa je part reproducibilan bez obzira na kasnije uređivanje biblioteke.
/// </summary>
public sealed class PathRuleSetApplicationTests
{
    private static PathRuleSetEntry RuleSet(List<ConditionRuleDef> rules) => new() { Name = "R", Rules = rules };

    private static ConditionRuleDef Arc(double diameter, double feed) => new() { MaxArcDiameter = diameter, FeedFactor = feed };

    private static ConditionRuleDef Corner(double angle, double feed) => new() { MaxCornerAngleDeg = angle, FeedFactor = feed };

    private static TechnologyEntry BaseTech() => new() { Name = "T", Settings = TechnologySettings.Default };

    [Fact]
    public void ApplyToTechnology_KopiraSnapshot_MutacijaIzvoraNeMijenjaSnapshot()
    {
        var source = new List<ConditionRuleDef> { Arc(30, 0.8) };
        var ruleSet = RuleSet(source);

        var applied = PathRuleSetApplication.ApplyToTechnology(BaseTech(), ruleSet);

        applied.Settings.PathRules.Rules.Count.ShouldBe(1);
        applied.Settings.PathRules.Id.ShouldBe(ruleSet.Id.ToString("D")); // provenance
        applied.Settings.PathRules.Name.ShouldBe("R");

        source.Add(Corner(90, 0.5)); // MUTACIJA izvora NAKON primjene

        applied.Settings.PathRules.Rules.Count.ShouldBe(1); // snapshot NEPROMIJENJEN → duboka kopija liste
    }

    [Fact]
    public void ApplyToTechnology_NeDiraOstaleSettingse()
    {
        var tech = new TechnologyEntry
        {
            Name = "T",
            Material = "Čelik",
            Settings = TechnologySettings.Default with { KerfWidth = 2.5, FeedRate = 1234 },
        };

        var applied = PathRuleSetApplication.ApplyToTechnology(tech, RuleSet([Arc(30, 0.8)]));

        applied.Name.ShouldBe("T");
        applied.Material.ShouldBe("Čelik");
        applied.Settings.KerfWidth.ShouldBe(2.5);
        applied.Settings.FeedRate.ShouldBe(1234);
    }

    [Fact]
    public void Duplicate_NoviId_NeovisnaLista()
    {
        var source = new List<ConditionRuleDef> { Arc(30, 0.8) };
        var entry = RuleSet(source);

        var dup = PathRuleSetApplication.Duplicate(entry, "R (kopija)");

        dup.Id.ShouldNotBe(entry.Id);
        dup.Name.ShouldBe("R (kopija)");
        dup.Rules.Count.ShouldBe(1);

        source.Add(Corner(90, 0.5)); // MUTACIJA izvora

        dup.Rules.Count.ShouldBe(1); // neovisna lista
    }

    [Fact]
    public void Part_Reproducibilan_UredivanjeBibliotekeNeMijenjaFingerprint()
    {
        var ruleSet = RuleSet([Arc(30, 0.8)]);
        var techWithRules = PathRuleSetApplication.ApplyToTechnology(BaseTech(), ruleSet);

        var basePart = new Part { Name = "P", Source = PartSource.FromShape("s", new Dictionary<string, double>()) };
        var part = TechnologyApplication.Apply(basePart, techWithRules, DateTime.UtcNow);

        var fp = new PartFingerprintService();
        var before = fp.Compute(part, []);

        _ = ruleSet with { Rules = [Arc(30, 0.5)] }; // „uredi biblioteku"

        fp.Compute(part, []).ShouldBe(before); // part je snapshot → nepromijenjen
    }
}
