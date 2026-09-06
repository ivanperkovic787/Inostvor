using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Validation;
using Inostvor.Core.Services;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Nalaz 7.5 (G7): dio čije rupe kerf ne može izrezati više ne smije tiho izaći na stroj kao „Spremno za rez".
///
/// Zatečeno stanje: `KerfTopologyReviewer` je nalaze ISPRAVNO detektirao i ispisao („Rupa #5 (2.0×2.0 mm) uža je
/// od kerfa 5.0 mm — offset nestaje i detalj se NEĆE izrezati"), ali oni nikad nisu stizali do odluke o
/// spremnosti: `SinglePartReadinessInput` ih nije imao, a G1 broji samo `Validation.Issues` težine `Error`, dok
/// su svi `ManufacturingFinding` težine `Warning`.
///
/// Odluka korisnika NIJE tvrda zabrana nego IZRIČITA POTVRDA: operater ponekad svjesno reže komad znajući da
/// sitni detalji otpadaju. Ali UI više ne smije reći „Spremno za rez" dok G-kod radi nešto drugo od DXF-a.
///
/// `Severity` nalaza NIJE dirán (ADR-007: Warning) — gejt je zasebna odluka nad KLASOM nalaza.
/// </summary>
public sealed class DeviationGateTests
{
    private static ManufacturingFinding Finding(string code) =>
        new(ValidationSeverity.Warning, code, "poruka", ContourId: 5, Location: null, Suggestions: []);

    private static SinglePartReadinessInput Ready(int deviating = 0, bool acknowledged = false) => new()
    {
        Validation = new ValidationReport([]),
        ExcludedContourIds = [],
        HasTechnology = true,
        TechnologyCompatible = true,
        Material = "Čelik",
        ThicknessMm = 5.0,
        MachineId = Guid.NewGuid(),
        FitsOnSheet = true,
        IsFresh = true,
        HasToolpath = true,
        DeviatingFindingCount = deviating,
        DeviationAcknowledged = acknowledged,
    };

    // ---- Klasifikacija: što uopće ulazi u gejt ----

    [Theory]
    [InlineData(FindingClassification.KerfRemovesContour)]
    [InlineData(FindingClassification.KerfSplitsContour)]
    public void KerfNalazi_MijenjajuTopologiju(string code)
        => FindingClassification.ChangesResultTopology(Finding(code)).ShouldBeTrue();

    /// <summary>
    /// Odluka korisnika: lead nalazi NE ulaze u gejt. Geometrija je kod njih ispravna — postoji samo rizik
    /// oštećenja ruba (probod na rezu). To je upozorenje, ne odstupanje od crteža.
    /// </summary>
    [Theory]
    [InlineData("LEAD_OMITTED")]
    [InlineData("LEAD_SHORTENED")]
    [InlineData("BILO_STO_DRUGO")]
    public void LeadIOstaliNalazi_NeMijenjajuTopologiju(string code)
        => FindingClassification.ChangesResultTopology(Finding(code)).ShouldBeFalse();

    [Fact]
    public void Brojanje_UzimaSamoTopoloske()
    {
        ManufacturingFinding[] findings =
        [
            Finding(FindingClassification.KerfRemovesContour),
            Finding("LEAD_OMITTED"),
            Finding(FindingClassification.KerfRemovesContour),
            Finding(FindingClassification.KerfSplitsContour),
        ];

        FindingClassification.CountTopologyChanging(findings).ShouldBe(3);
    }

    // ---- G7 ----

    [Fact]
    public void BezNalaza_G7Prolazi()
    {
        var result = ReadyForGCodeEvaluator.Evaluate(Ready());

        result.ReadyForGCode.ShouldBeTrue();
        result.Gates.ShouldContain(g => g.Code == "G7" && g.Passed);
    }

    /// <summary>Jezgra 7.5: prije popravka je ovo stanje bilo zeleno i izvoz dopušten.</summary>
    [Fact]
    public void NalaziBezPotvrde_G7Pada_NijeSpremno()
    {
        var result = ReadyForGCodeEvaluator.Evaluate(Ready(deviating: 4));

        result.ReadyForGCode.ShouldBeFalse();
        var g7 = result.Gates.Single(g => string.Equals(g.Code, "G7", StringComparison.Ordinal));
        g7.Passed.ShouldBeFalse();
        g7.Message.ShouldContain("potrebna potvrda");
        g7.Message.ShouldContain("4");
    }

    [Fact]
    public void NalaziSPotvrdom_G7Prolazi()
    {
        var result = ReadyForGCodeEvaluator.Evaluate(Ready(deviating: 4, acknowledged: true));

        result.ReadyForGCode.ShouldBeTrue();
        result.Gates.ShouldContain(g => g.Code == "G7" && g.Passed && g.Message.Contains("potvrđeno", StringComparison.Ordinal));
    }

    /// <summary>Potvrda vrijedi SAMO uz nalaze — ne smije ništa maskirati kad nalaza nema.</summary>
    [Fact]
    public void PotvrdaBezNalaza_NeMijenjaNista()
    {
        var result = ReadyForGCodeEvaluator.Evaluate(Ready(deviating: 0, acknowledged: true));

        result.ReadyForGCode.ShouldBeTrue();
        result.Gates.ShouldContain(g => g.Code == "G7" && g.Message.Contains("odgovara DXF-u", StringComparison.Ordinal));
    }

    /// <summary>Potvrda NE smije nadjačati ostale gate-ove — ona govori samo o odstupanju od DXF-a.</summary>
    [Fact]
    public void Potvrda_NePreskaceOstaleGateove()
    {
        var input = Ready(deviating: 2, acknowledged: true) with { TechnologyCompatible = false };

        var result = ReadyForGCodeEvaluator.Evaluate(input);

        result.ReadyForGCode.ShouldBeFalse();                                // G2 i dalje pada
        result.Gates.ShouldContain(g => g.Code == "G7" && g.Passed);         // ali G7 je zadovoljen
    }

    [Fact]
    public void Gateova_ImaSedam()
        => ReadyForGCodeEvaluator.Evaluate(Ready()).Gates.Count.ShouldBe(7);
}
