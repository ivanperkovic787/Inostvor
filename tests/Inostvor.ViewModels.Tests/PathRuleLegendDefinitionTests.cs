using System.Linq;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// ADR-045 A-8.3.7 (L1): legenda opisuje STVARNO pravilo preko <see cref="ConditionRuleText.Describe"/>, a ne
/// legacy oznaku iz <c>TransitionalTag</c>. Do sada je pravilo s više uvjeta prikazivalo samo prvi po prioritetu
/// (kut je pobjeđivao veličinu), pa je korisnik na crtežu vidio pravilo drukčije nego u editoru.
///
/// Legacy put (<see cref="PathRuleTag.Definition"/> == null) mora ostati netaknut — stari serijalizirani
/// programi i <c>PathRuleFactory.Resolve</c> oracle i dalje daju stari tekst.
/// </summary>
public sealed class PathRuleLegendDefinitionTests
{
    private static CutMove Cut(double x2, PathRuleTag? tag = null)
        => new(new LineSeg(new Point2(0, 0), new Point2(x2, 0)), MoveKind.Cut, 1000.0) { Rule = tag };

    private static ToolpathProgram Program(params CutMove[] moves)
        => new([new CutSequence(1, new Point2(0, 0), moves)], [],
            TechnologySettings.Default, new ToolpathStatistics(0, 0, 0, 0, 0, 0));

    private static PathRuleTag Tag(ConditionRuleDef? def, string? ruleSet = null)
        => new(PathRuleKind.SmallHole, 20.0, 0.4, ruleSet) { Definition = def };

    // ---- Primarni put: opis iz definicije ----

    [Fact]
    public void SDefinicijom_KoristiDescribe()
    {
        var def = new ConditionRuleDef
        {
            Kind = ContourKind.Hole,
            Shape = ContourShape.Circular,
            MaxSize = 20.0,
            FeedFactor = 0.4,
        };

        var text = PathRuleLegendText.Format(Tag(def));

        text.ShouldBe(ConditionRuleText.Describe(def));
    }

    /// <summary>Jezgra popravka: SVI uvjeti moraju biti vidljivi, ne samo prvi po legacy prioritetu.</summary>
    [Fact]
    public void ViseUvjeta_PrikazujeSve_NeSamoKut()
    {
        var def = new ConditionRuleDef
        {
            Kind = ContourKind.Hole,
            MinSize = 10.0,
            MaxCornerAngleDeg = 30.0,
            FeedFactor = 0.45,
        };

        var text = PathRuleLegendText.Format(Tag(def));

        text.ShouldContain("rupa");
        text.ShouldContain("min ≤ 10 mm");
        text.ShouldContain("kut ≤ 30°");
        text.ShouldNotStartWith("Oštar kut"); // legacy oznaka je progutala ostale uvjete
    }

    [Fact]
    public void NazivRuleseta_OstajePrefiks()
    {
        var def = new ConditionRuleDef { Kind = ContourKind.Hole, MaxSize = 20.0, FeedFactor = 0.4 };

        PathRuleLegendText.Format(Tag(def, "Male rupe")).ShouldStartWith("Male rupe · ");
    }

    // ---- Legacy fallback ----

    [Fact]
    public void BezDefinicije_ZadrzavaLegacyTekst()
        => PathRuleLegendText.Format(new PathRuleTag(PathRuleKind.SmallCircle, 5.0, 0.6, null))
            .ShouldBe("Mali krug ≤ 5 mm · 60 %");

    [Fact]
    public void BezDefinicije_SNazivom_ZadrzavaLegacyPrefiks()
        => PathRuleLegendText.Format(new PathRuleTag(PathRuleKind.SharpCorner, 30.0, 0.8, "Fini"))
            .ShouldBe("Fini · Oštar kut ≤ 30° · 80 %");

    // ---- Dedup po PUNOJ vrijednosti taga ----

    [Fact]
    public void SemantickiRazlicitaPravila_ViseSeNeStapaju()
    {
        var kruzna = new ConditionRuleDef
        {
            Kind = ContourKind.Hole, Shape = ContourShape.Circular, MaxSize = 20.0, FeedFactor = 0.4,
        };
        var bezOblika = kruzna with { Shape = null };

        var legend = PathRuleLegendText.Build(Program(Cut(5, Tag(kruzna)), Cut(6, Tag(bezOblika))));

        legend.Count.ShouldBe(2);
        legend.Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public void IstoPravilo_NaViseSegmenata_JednaStavka()
    {
        var def = new ConditionRuleDef { Kind = ContourKind.Hole, MaxSize = 20.0, FeedFactor = 0.4 };

        PathRuleLegendText.Build(Program(Cut(5, Tag(def)), Cut(6, Tag(def)), Cut(7, Tag(def))))
            .ShouldHaveSingleItem();
    }

    [Fact]
    public void BezTagova_PraznaLegenda()
        => PathRuleLegendText.Build(Program(Cut(5), Cut(6))).ShouldBeEmpty();
}
