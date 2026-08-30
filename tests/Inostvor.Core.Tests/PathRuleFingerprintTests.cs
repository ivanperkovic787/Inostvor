using System.Collections.Generic;
using System.Text.Json;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-040 A-3: Path Rules kao proizvodni input kroz <see cref="TechnologySettings.PathRules"/>. Prazan ruleset ne
/// mijenja <see cref="CacheKey.CanonicalTechnology"/> (backward-compat); ne-prazan ulazi deterministički. Promjena
/// parametra/ruleseta → drugi fingerprint → cache MISS (dokazano kroz stvarni cache, ne samo usporedbom hashova).
/// </summary>
public sealed class PathRuleFingerprintTests
{
    private readonly PartFingerprintService _service = new();
    private static readonly ProjectDxfSource[] NoSources = [];

    private static TechnologySettings TechRules(params PathRuleDef[] defs)
        => TechnologySettings.Default with { PathRules = new PathRuleSet { Rules = defs } };

    private static Part ShapePart(TechnologySettings tech) => new()
    {
        Name = "P",
        Source = PartSource.FromShape("inostvor.shape.ring", new Dictionary<string, double> { ["outer"] = 100 }),
        ThicknessMm = 3.0,
        Technology = tech,
    };

    // ---- Kanonizacija ----

    [Fact]
    public void PrazanRuleset_NemaPathRulesBlok_Kompatibilnost()
    {
        CacheKey.CanonicalTechnology(TechnologySettings.Default).ShouldNotContain("pathRules");
        CacheKey.CanonicalTechnology(TechRules()).ShouldBe(CacheKey.CanonicalTechnology(TechnologySettings.Default));
    }

    [Fact]
    public void AktivniRuleset_UlaziUCanonical()
    {
        var active = CacheKey.CanonicalTechnology(TechRules(new PathRuleDef(PathRuleKind.SmallCircle, 30, 0.8)));
        active.ShouldContain("pathRules");
        active.ShouldNotBe(CacheKey.CanonicalTechnology(TechnologySettings.Default));
    }

    [Fact]
    public void PromjenaParametra_MijenjaCanonical()
    {
        var a = CacheKey.CanonicalTechnology(TechRules(new PathRuleDef(PathRuleKind.SmallCircle, 30, 0.8)));
        CacheKey.CanonicalTechnology(TechRules(new PathRuleDef(PathRuleKind.SmallCircle, 30, 0.5))).ShouldNotBe(a); // faktor
        CacheKey.CanonicalTechnology(TechRules(new PathRuleDef(PathRuleKind.SmallCircle, 40, 0.8))).ShouldNotBe(a); // prag
    }

    [Fact]
    public void Distance_UlaziUCanonical_BezDistanceKaoPrije()
    {
        // A-7.1: distance parametri mijenjaju fingerprint; def bez distance daje IDENTIČAN token kao A-3 (backward-compat).
        var whole = CacheKey.CanonicalTechnology(TechRules(new PathRuleDef(PathRuleKind.SharpCorner, 90, 0.6)));
        whole.ShouldNotContain(",d"); // nema distance tokena za whole-move

        var dist = CacheKey.CanonicalTechnology(TechRules(
            new PathRuleDef(PathRuleKind.SharpCorner, 90, 0.6) { DistanceBeforeMm = 10, DistanceAfterMm = 10 }));
        dist.ShouldContain(",d");
        dist.ShouldNotBe(whole);

        // Različite distance → različit fingerprint.
        CacheKey.CanonicalTechnology(TechRules(
            new PathRuleDef(PathRuleKind.SharpCorner, 90, 0.6) { DistanceBeforeMm = 20, DistanceAfterMm = 10 }))
            .ShouldNotBe(dist);
    }

    [Fact]
    public void Scope_UlaziUCanonical_AllKaoPrije()
    {
        // A-7.2b: scope ulazi u fingerprint; All (i postojeći defovi) daju IDENTIČAN token (backward-compat).
        var all = CacheKey.CanonicalTechnology(TechRules(new PathRuleDef(PathRuleKind.SmallCircle, 20, 0.6)));
        all.ShouldNotContain(",s"); // All ne dodaje scope token

        var hole = CacheKey.CanonicalTechnology(TechRules(
            new PathRuleDef(PathRuleKind.SmallCircle, 20, 0.6) { AppliesTo = RuleScope.Hole }));
        hole.ShouldContain(",s");
        hole.ShouldNotBe(all);

        CacheKey.CanonicalTechnology(TechRules(
            new PathRuleDef(PathRuleKind.SmallCircle, 20, 0.6) { AppliesTo = RuleScope.Outer }))
            .ShouldNotBe(hole); // različit scope → različit fingerprint
    }

    [Fact]
    public void StariDef_BezAppliesTo_DobivaAll()
    {
        // Backward-compat: „stari" PathRuleDef JSON bez AppliesTo → default All (bez migracije).
        var def = JsonSerializer.Deserialize<PathRuleDef>("{\"Kind\":0,\"Threshold\":20,\"FeedFactor\":0.6}");
        def.ShouldNotBeNull();
        def!.AppliesTo.ShouldBe(RuleScope.All);
    }

    [Fact]
    public void DrugiRuleset_MijenjaCanonical()
    {
        var a = CacheKey.CanonicalTechnology(TechRules(new PathRuleDef(PathRuleKind.SmallCircle, 30, 0.8)));
        CacheKey.CanonicalTechnology(TechRules(new PathRuleDef(PathRuleKind.SharpCorner, 30, 0.8))).ShouldNotBe(a);
    }

    [Fact]
    public void IstiRuleset_IstiCanonical_Deterministicki()
    {
        var a = CacheKey.CanonicalTechnology(TechRules(
            new PathRuleDef(PathRuleKind.SmallCircle, 30, 0.8), new PathRuleDef(PathRuleKind.SharpCorner, 90, 0.6)));
        var b = CacheKey.CanonicalTechnology(TechRules(
            new PathRuleDef(PathRuleKind.SmallCircle, 30, 0.8), new PathRuleDef(PathRuleKind.SharpCorner, 90, 0.6)));
        a.ShouldBe(b);
    }

    // ---- PartProcessingFingerprint ----

    [Fact]
    public void PrazanRuleset_Fingerprint_IstiKaoBezPathRules()
        => _service.Compute(ShapePart(TechnologySettings.Default), NoSources)
            .ShouldBe(_service.Compute(ShapePart(TechRules()), NoSources));

    [Fact]
    public void PromjenaRuleseta_MijenjaFingerprint()
        => _service.Compute(ShapePart(TechRules(new PathRuleDef(PathRuleKind.SmallCircle, 30, 0.8))), NoSources)
            .ShouldNotBe(_service.Compute(ShapePart(TechRules(new PathRuleDef(PathRuleKind.SmallCircle, 30, 0.5))), NoSources));

    // ---- Cache: ruleset A → entry A; ruleset B → fingerprint B → MISS ----

    [Fact]
    public void CacheInvalidacija_RulesetB_NeVracaProgramRulesetaA()
    {
        var keyA = _service.Compute(ShapePart(TechRules(new PathRuleDef(PathRuleKind.SmallCircle, 30, 0.8))), NoSources);
        var keyB = _service.Compute(ShapePart(TechRules(new PathRuleDef(PathRuleKind.SmallCircle, 30, 0.5))), NoSources);
        keyA.ShouldNotBe(keyB);

        var cache = new InMemoryBaseToolpathCache();
        cache.Store(keyA, ToolpathProgram.Empty);

        cache.TryGet(keyA, out _).ShouldBeTrue();   // ruleset A → entry A
        cache.TryGet(keyB, out _).ShouldBeFalse();  // ruleset B → MISS → NE može vratiti program rulesetA
    }

    // ---- Postojeći .ino bez Path Rules → default prazan ----

    [Fact]
    public void PostojeciProjekt_TehnologijaBezPathRules_DefaultPrazan()
    {
        var tech = JsonSerializer.Deserialize<TechnologySettings>("{\"KerfWidth\":2.0,\"FeedRate\":1000}");
        tech.ShouldNotBeNull();
        tech!.PathRules.IsEmpty.ShouldBeTrue();
        CacheKey.CanonicalTechnology(tech).ShouldNotContain("pathRules"); // isti canonical kao prije A-3
    }
}
