using System.Collections.Generic;
using System.Linq;
using Inostvor.Cam.Rules;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Post;
using Inostvor.Post.Plugins;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// ADR-045 A-8.2a: GOLDEN regresija — STARI engine (PathRuleFactory.Resolve nad PathRuleDef) vs NOVI engine
/// (ResolveConditions nad ConditionRuleDef.FromLegacy(...)) moraju dati BYTE-IDENTIČAN G-kod na stvarnom dijelu.
/// Očekivani/golden output se NE prilagođava — razlika = STOP + analiza (bez auto-bumpa PipelineVersion).
/// </summary>
public sealed class PathRuleConverterGoldenTests
{
    private const string Dxf = "100x100_20xHF.dxf";

    // Bazni program (bez pravila) + klasifikacija kontura — generira se jednom.
    private static readonly ToolpathProgram Base;
    private static readonly Dictionary<int, ContourClass> Classes;

    static PathRuleConverterGoldenTests()
    {
        var chain = IntegrationChain.RunFull(IntegrationChain.ByVendor(Dxf), TechnologySettings.Default);
        Base = chain.Program;
        Classes = chain.Contours.ToDictionary(c => c.Id, ContourClass.From);
    }

    private static string GCode(ToolpathProgram program)
    {
        var plugin = new Mach3PostPlugin();
        return plugin.Create(plugin.DefaultDialect, BuiltInMachineProfiles.Uc300EthPlasma).Generate(program).GCode;
    }

    // Primijeni STARI put (Resolve nad PathRuleDef, oracle) i NOVI put (FromLegacy → ResolveConditions) na isti bazni
    // program → usporedi G-kod. A-8.2b.3: PathRuleSet više ne nosi PathRuleDef, pa oracle uzima eksplicitnu listu.
    private static void AssertByteIdenticalGCode(params PathRuleDef[] rules)
    {
        var oldProgram = PathRuleProcessor.Apply(Base, PathRuleFactory.Resolve(rules, "R"), Classes);
        var newProgram = PathRuleProcessor.Apply(
            Base,
            PathRuleFactory.ResolveConditions([.. rules.Select(ConditionRuleDef.FromLegacy)], "R"),
            Classes);

        GCode(newProgram).ShouldBe(GCode(oldProgram)); // byte-identično
    }

    [Fact] public void SmallCircle() => AssertByteIdenticalGCode(new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.6));

    [Fact] public void SharpCorner_WholeMove() => AssertByteIdenticalGCode(new PathRuleDef(PathRuleKind.SharpCorner, 45.0, 0.6));

    [Fact]
    public void SharpCorner_Distance()
        => AssertByteIdenticalGCode(new PathRuleDef(PathRuleKind.SharpCorner, 45.0, 0.6) { DistanceBeforeMm = 10.0, DistanceAfterMm = 10.0 });

    [Fact] public void SmallHole() => AssertByteIdenticalGCode(new PathRuleDef(PathRuleKind.SmallHole, 20.0, 0.6));

    [Fact]
    public void Scope_Hole()
        => AssertByteIdenticalGCode(new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.6) { AppliesTo = RuleScope.Hole });

    [Fact]
    public void Scope_Outer()
        => AssertByteIdenticalGCode(new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.6) { AppliesTo = RuleScope.Outer });

    [Fact]
    public void Min_DvaPravila()
        => AssertByteIdenticalGCode(new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.9), new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.6));

    [Fact]
    public void Kombinacija_Vise_Vrsta()
        => AssertByteIdenticalGCode(
            new PathRuleDef(PathRuleKind.SmallHole, 20.0, 0.6),
            new PathRuleDef(PathRuleKind.SharpCorner, 45.0, 0.7),
            new PathRuleDef(PathRuleKind.SmallCircle, 15.0, 0.8));
}
