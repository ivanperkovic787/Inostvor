using System;
using System.Linq;
using Inostvor.Core.Model.Toolpath;
using Shouldly;
using Xunit;

namespace Inostvor.Integration.Tests;

/// <summary>
/// ADR-040 integracijski checkpoint: PUNI lanac import → CAM → Path Rules → ToolpathProgram → G-kod nad
/// STVARNIM DXF-om, kroz iste implementacije koje aplikacija registrira. Dokazuje da:
/// (#1) aktivno pravilo mijenja feed I ožigosava zahvaćene poteze; (#2) BEZ ruleseta izlaz ostaje
/// BIT-IDENTIČAN (zaštita da A-1..A-6 nisu potajno promijenili CAM); (#3) MIN kombinacija radi u pipelineu;
/// (#8) G-kod nosi modificirani feed, ali NIKAKAV preview metapodatak.
/// </summary>
public sealed class PathRulesEndToEndTests
{
    private const string Dxf = "100x100_20xHF.dxf";

    // Isti default s kojim aplikacija radi bez podešavanja; PathRules se dodaje inline na tehnologiju (A-3).
    private static readonly TechnologySettings BaseTech = TechnologySettings.Default;

    // A-8.2b.3: storage je ConditionRuleDef → legacy defovi se konvertiraju JEDNIM autoritetom (FromLegacy).
    // Produkcijski put (FromLegacy → ResolveConditions → tag) reproducira isti PathRuleTag.Kind kao prije.
    private static TechnologySettings With(string name, params PathRuleDef[] defs)
        => BaseTech with { PathRules = new PathRuleSet { Name = name, Rules = [.. defs.Select(ConditionRuleDef.FromLegacy)] } };

    private static CutMove[] CutMoves(ToolpathProgram p)
        => p.Sequences.SelectMany(s => s.Moves).Where(m => m.Kind == MoveKind.Cut).ToArray();

    // ---- #1: aktivno pravilo → feed override + tag na zahvaćenim potezima ----

    [Fact]
    public void AktivnoPravilo_MaliKrug_OznaciZahvacenePoteze_IFeed()
    {
        var tech = With("Fini", new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.6));

        var program = IntegrationChain.RunFull(IntegrationChain.ByVendor(Dxf), tech).Program;
        var cuts = CutMoves(program);

        var tagged = cuts.Where(m => m.Rule is not null).ToArray();
        tagged.Length.ShouldBeGreaterThan(0);                                   // mali krugovi su pogođeni
        tagged.ShouldAllBe(m => m.Rule!.Kind == PathRuleKind.SmallCircle);
        tagged.ShouldAllBe(m => Math.Abs(m.FeedRate - BaseTech.FeedRate * 0.6) < 1e-6);
        tagged.ShouldAllBe(m => m.Rule!.RuleSetName == "Fini");

        cuts.Any(m => m.Rule is null && Math.Abs(m.FeedRate - BaseTech.FeedRate) < 1e-6)
            .ShouldBeTrue();                                                    // vanjski obris/veliki krugovi NETAKNUTI

        // Legenda iz stvarno pogođenih poteza = 1 stavka (svi imaju identičan tag → dedup).
        PathRuleLegend.From(program).Count.ShouldBe(1);
    }

    // ---- A-7.2: SmallHole kroz cijeli generator (konturni kontekst iz postojeće klasifikacije) ----

    [Fact]
    public void SmallHole_KrozGenerator_OznaciMaleRupe_KoristeciPostojecuKlasifikaciju()
    {
        var tech = With("Rupe", new PathRuleDef(PathRuleKind.SmallHole, 20.0, 0.6));

        var program = IntegrationChain.RunFull(IntegrationChain.ByVendor(Dxf), tech).Program;
        var holeTagged = CutMoves(program).Where(m => m.Rule is { Kind: PathRuleKind.SmallHole }).ToArray();

        holeTagged.Length.ShouldBeGreaterThan(0); // generator je proslijedio Contour.Kind/Bounds pravilima
        holeTagged.ShouldAllBe(m => Math.Abs(m.FeedRate - BaseTech.FeedRate * 0.6) < 1e-6);
    }

    // ---- #2: BEZ ruleseta → BIT-IDENTIČAN izlaz (tvrdi regresijski test) ----

    [Fact]
    public void BezRuleseta_GcodeBitIdentican_IPrazanRulesetNoOp()
    {
        var noRule = IntegrationChain.RunFull(IntegrationChain.ByVendor(Dxf), BaseTech);
        var emptyRule = IntegrationChain.RunFull(
            IntegrationChain.ByVendor(Dxf), BaseTech with { PathRules = PathRuleSet.Empty });

        noRule.GCode.ShouldNotBeNullOrWhiteSpace();
        emptyRule.GCode.ShouldBe(noRule.GCode);                                 // prazan ruleset = no-op, znak-za-znak

        // Nula tagova i feed netaknut → A-1..A-6 nisu promijenili neaktivni CAM izlaz.
        CutMoves(noRule.Program).ShouldAllBe(m => m.Rule == null);
        CutMoves(noRule.Program).ShouldAllBe(m => Math.Abs(m.FeedRate - BaseTech.FeedRate) < 1e-6);
    }

    [Fact]
    public void BezRuleseta_Deterministicki_ZaGranteBitIdenticnosti()
        => IntegrationChain.RunFull(IntegrationChain.ByVendor(Dxf), BaseTech).GCode
            .ShouldBe(IntegrationChain.RunFull(IntegrationChain.ByVendor(Dxf), BaseTech).GCode);

    // ---- #3: dva pravila → MIN faktor u pipelineu ----

    [Fact]
    public void DvaPravila_MinFaktor_Pobjeduje_UPipelineu()
    {
        var one = With("A", new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.6));
        var two = With("A",
            new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.6),
            new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.8)); // slabije (veći faktor) — NE smije pobijediti

        var pOne = IntegrationChain.RunFull(IntegrationChain.ByVendor(Dxf), one).Program;
        var pTwo = IntegrationChain.RunFull(IntegrationChain.ByVendor(Dxf), two).Program;

        // MIN → 0.6 u oba slučaja; dodano slabije pravilo NE mijenja feed ni tag pogođenih poteza.
        var feedsOne = CutMoves(pOne).Where(m => m.Rule is not null).Select(m => m.FeedRate).ToArray();
        var feedsTwo = CutMoves(pTwo).Where(m => m.Rule is not null).Select(m => m.FeedRate).ToArray();

        feedsTwo.Length.ShouldBe(feedsOne.Length);
        feedsTwo.ShouldAllBe(f => Math.Abs(f - BaseTech.FeedRate * 0.6) < 1e-6);
        CutMoves(pTwo).Where(m => m.Rule is not null).ShouldAllBe(m => Math.Abs(m.Rule!.FeedFactor - 0.6) < 1e-9);
    }

    // ---- #8: G-kod nosi modificirani feed, ali NIKAKAV preview metapodatak ----

    [Fact]
    public void Gcode_KoristiModificiraniFeed_BezPreviewMetapodatka()
    {
        const string leakName = "RULE_LEAK_CHECK";
        var tech = With(leakName, new PathRuleDef(PathRuleKind.SmallCircle, 20.0, 0.6));

        var ruled = IntegrationChain.RunFull(IntegrationChain.ByVendor(Dxf), tech);
        var plain = IntegrationChain.RunFull(IntegrationChain.ByVendor(Dxf), BaseTech);

        ruled.GCode.ShouldNotBe(plain.GCode);          // modificirani feed doista je stigao u izlaz
        CutMoves(ruled.Program).Any(m => m.Rule is not null
            && Math.Abs(m.FeedRate - BaseTech.FeedRate * 0.6) < 1e-6).ShouldBeTrue();

        // Metapodatak NE curi u G-kod: ni naziv ruleseta ni ime tag/tipa/koncepta.
        ruled.GCode.ShouldNotContain(leakName);
        ruled.GCode.ShouldNotContain("PathRule");
        ruled.GCode.ShouldNotContain("Mali krug");
    }
}
