using System.Collections.Generic;
using System.Text.Json;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// ADR-045 A-8.2b.3: Path Rules (sada <see cref="ConditionRuleDef"/>) kroz <see cref="CacheKey.CanonicalTechnology"/>.
/// Prazan ruleset ne mijenja canonical (backward-compat za tehnologije BEZ pravila). Ne-prazan ulazi deterministički:
/// promjena bilo kojeg WHEN ili THEN parametra (ili redoslijeda) → drugi fingerprint → cache MISS. Napomena: za
/// rulesete S PRAVILIMA je fingerprint NAMJERNO drugačiji nego u v1 (nova reprezentacija; jednokratni cache miss).
/// </summary>
public sealed class PathRuleFingerprintTests
{
    private readonly PartFingerprintService _service = TestFingerprints.Create();
    private static readonly ProjectDxfSource[] NoSources = [];

    private static TechnologySettings TechRules(params ConditionRuleDef[] defs)
        => TechnologySettings.Default with { PathRules = new PathRuleSet { Rules = defs } };

    // Pomoćni konstruktori (eksplicitni WHEN→THEN, bez legacy modela).
    private static ConditionRuleDef Arc(double diameter, double feed) => new() { MaxArcDiameter = diameter, FeedFactor = feed };

    private static ConditionRuleDef Corner(double angle, double feed, double before = 0, double after = 0)
        => new() { MaxCornerAngleDeg = angle, FeedFactor = feed, DistanceBeforeMm = before, DistanceAfterMm = after };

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
        var active = CacheKey.CanonicalTechnology(TechRules(Arc(30, 0.8)));
        active.ShouldContain("pathRules");
        active.ShouldNotBe(CacheKey.CanonicalTechnology(TechnologySettings.Default));
    }

    [Fact]
    public void PromjenaWhenParametra_MijenjaCanonical()
    {
        var a = CacheKey.CanonicalTechnology(TechRules(Arc(30, 0.8)));
        CacheKey.CanonicalTechnology(TechRules(Arc(40, 0.8))).ShouldNotBe(a); // promjer (WHEN)
    }

    [Fact]
    public void PromjenaThenFaktora_MijenjaCanonical()
    {
        var a = CacheKey.CanonicalTechnology(TechRules(Arc(30, 0.8)));
        CacheKey.CanonicalTechnology(TechRules(Arc(30, 0.5))).ShouldNotBe(a); // FeedFactor (THEN)
    }

    [Fact]
    public void PromjenaThenDistance_MijenjaCanonical()
    {
        var whole = CacheKey.CanonicalTechnology(TechRules(Corner(90, 0.6)));
        var dist = CacheKey.CanonicalTechnology(TechRules(Corner(90, 0.6, before: 10, after: 10)));
        dist.ShouldNotBe(whole);

        CacheKey.CanonicalTechnology(TechRules(Corner(90, 0.6, before: 20, after: 10))).ShouldNotBe(dist);
    }

    [Fact]
    public void PromjenaKindUvjeta_MijenjaCanonical()
    {
        var bezKind = CacheKey.CanonicalTechnology(TechRules(Arc(20, 0.6)));
        var naRupi = CacheKey.CanonicalTechnology(TechRules(Arc(20, 0.6) with { Kind = ContourKind.Hole }));
        naRupi.ShouldNotBe(bezKind);

        CacheKey.CanonicalTechnology(TechRules(Arc(20, 0.6) with { Kind = ContourKind.Outer })).ShouldNotBe(naRupi);
    }

    [Fact]
    public void RazlicitiTipUvjeta_MijenjaCanonical()
    {
        var arc = CacheKey.CanonicalTechnology(TechRules(Arc(30, 0.8)));
        CacheKey.CanonicalTechnology(TechRules(Corner(30, 0.8))).ShouldNotBe(arc); // promjer vs kut
    }

    [Fact]
    public void Redoslijed_JeDioCanonicala_Deterministicki()
    {
        var ab = CacheKey.CanonicalTechnology(TechRules(Arc(30, 0.8), Corner(90, 0.6)));
        var ba = CacheKey.CanonicalTechnology(TechRules(Corner(90, 0.6), Arc(30, 0.8)));
        ab.ShouldNotBe(ba); // redoslijed ima definiranu (deklariranu) semantiku u ključu
    }

    [Fact]
    public void IstiRuleset_IstiCanonical_Deterministicki()
    {
        var a = CacheKey.CanonicalTechnology(TechRules(Arc(30, 0.8), Corner(90, 0.6)));
        var b = CacheKey.CanonicalTechnology(TechRules(Arc(30, 0.8), Corner(90, 0.6)));
        a.ShouldBe(b);
    }

    // ---- PartProcessingFingerprint ----

    [Fact]
    public void PrazanRuleset_Fingerprint_IstiKaoBezPathRules()
        => _service.Compute(ShapePart(TechnologySettings.Default), NoSources)
            .ShouldBe(_service.Compute(ShapePart(TechRules()), NoSources));

    [Fact]
    public void PromjenaRuleseta_MijenjaFingerprint()
        => _service.Compute(ShapePart(TechRules(Arc(30, 0.8))), NoSources)
            .ShouldNotBe(_service.Compute(ShapePart(TechRules(Arc(30, 0.5))), NoSources));

    // ---- Cache: ruleset A → entry A; ruleset B → fingerprint B → MISS ----

    [Fact]
    public void CacheInvalidacija_RulesetB_NeVracaProgramRulesetaA()
    {
        var keyA = _service.Compute(ShapePart(TechRules(Arc(30, 0.8))), NoSources);
        var keyB = _service.Compute(ShapePart(TechRules(Arc(30, 0.5))), NoSources);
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
