using Inostvor.Cam.Leads;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Cam.Tests;

/// <summary>
/// ADR-043: lead-PRAVILA izdvojena u <see cref="DefaultLeadPolicy"/> — unit-testabilna bez geometrije
/// ni generatora. Zaključavaju semantiku preseljenu 1:1 iz LeadPlacera (behavior-preserving refaktor).
/// </summary>
public sealed class LeadPolicyTests
{
    private readonly ILeadPolicy _policy = new DefaultLeadPolicy();

    [Theory]
    [InlineData(1, false, true)]   // jednoprstenasta + oštar start → proboj na sredinu brida
    [InlineData(1, true, false)]   // jednoprstenasta + gladak start (krug) → bez reanchora
    [InlineData(2, false, false)]  // kerf-split (>1 prsten) → konzervativno, bez reanchora
    [InlineData(2, true, false)]
    public void PreferReanchor_SamoJednoprstenastaINeglatka(int ringCount, bool startSmooth, bool expected)
        => _policy.PreferReanchor(ringCount, startSmooth).ShouldBe(expected);

    [Fact]
    public void AcceptLeadIn_JednoprstenastaAntiTangent_Odbija()
    {
        // dot(izlaz, tangenta) < 0 → 180° preokret na spoju lead-in→rez → odbij (G1 kontinuitet).
        var d = new LeadInDecision(1, new Vector2(1, 0), new Vector2(-1, 0), IsReanchor: false, GeometricScore: 0.0);
        _policy.AcceptLeadIn(d).ShouldBeFalse();
    }

    [Fact]
    public void AcceptLeadIn_JednoprstenastaTangent_Prihvaca()
    {
        var d = new LeadInDecision(1, new Vector2(1, 0), new Vector2(1, 0), IsReanchor: false, GeometricScore: 0.0);
        _policy.AcceptLeadIn(d).ShouldBeTrue();
    }

    [Fact]
    public void AcceptLeadIn_KerfSplitAntiTangent_NeFiltrira()
    {
        // >1 prsten: sadržavanje u slugu dominira; anti-tangentni ali VALJANI lead se NE gubi (rule #5).
        var d = new LeadInDecision(2, new Vector2(1, 0), new Vector2(-1, 0), IsReanchor: false, GeometricScore: 0.0);
        _policy.AcceptLeadIn(d).ShouldBeTrue();
    }

    [Theory]
    [InlineData(true, true, 1.25)]    // preferReanchor == isReanchor → +0.25 bonus
    [InlineData(false, false, 1.25)]  // oboje false → i dalje poklapanje → bonus
    [InlineData(true, false, 1.0)]    // ne poklapa se → bez bonusa
    [InlineData(false, true, 1.0)]
    public void ScoreLeadIn_BonusKadSePoklapaReanchor(bool prefer, bool isReanchor, double expected)
    {
        var d = new LeadInDecision(1, new Vector2(1, 0), new Vector2(1, 0), isReanchor, GeometricScore: 1.0);
        _policy.ScoreLeadIn(d, prefer).ShouldBe(expected, 1e-9);
    }

    // ADR-043 B-1: „V" pravilo (#122) vrijedi SAMO za kutni proboj — zato ovi testovi nose IsCornerPierce: true.
    // Glatka kontura ima vlastito pravilo (tangencijalni nastavak) i pokrivena je u LeadOutContinuationTests.
    private static LeadOutDecision Corner(double dist, double score)
        => new(IsTangentContinuation: false, IsCornerPierce: true, dist, score);

    [Fact]
    public void LeadOutIsBetter_KutniProboj_DaljeOdLeadIna_Bolje()
        => _policy.LeadOutIsBetter(Corner(5.0, 0.0), Corner(3.0, 10.0)).ShouldBeTrue(); // dist primarno

    [Fact]
    public void LeadOutIsBetter_KutniProboj_IstiDist_BoljiScore_Bolje()
        => _policy.LeadOutIsBetter(Corner(3.0, 5.0), Corner(3.0, 1.0)).ShouldBeTrue();

    [Fact]
    public void LeadOutIsBetter_KutniProboj_BlizeILosiji_NijeBolje()
        => _policy.LeadOutIsBetter(Corner(2.0, 0.0), Corner(5.0, 1.0)).ShouldBeFalse();
}
