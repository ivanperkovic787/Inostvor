using Inostvor.Cam.Offset;
using Inostvor.Cam.Review;
using Inostvor.Core.Model.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;
using static Inostvor.Cam.Tests.CamTestHelpers;

namespace Inostvor.Cam.Tests;

/// <summary>
/// Manufacturing Review (ADR-007): kerf mijenja topologiju → nalaz s prijedlozima.
/// Sintetska geometrija zrcali stvarni slučaj s LUBANJA_VW_200x190.dxf (uska
/// suzasta rupa razdvojena na 2 pierca).
/// </summary>
public sealed class KerfTopologyReviewerTests
{
    private static readonly TechnologySettings Tech = TechnologySettings.Default with { KerfWidth = 1.5 };

    private static KerfTopologyReviewer Reviewer() => new(new KerfOffsetService());

    /// <summary>Bučica: dva kvadrata 10×10 spojena kanalom 20×1.0 — kanal uži od kerfa 1.5.</summary>
    private static ISegment[] DumbbellHole() =>
    [
        L(10, 25, 20, 25),
        L(20, 25, 20, 29.5),
        L(20, 29.5, 40, 29.5),
        L(40, 29.5, 40, 25),
        L(40, 25, 50, 25),
        L(50, 25, 50, 35),
        L(50, 35, 40, 35),
        L(40, 35, 40, 30.5),
        L(40, 30.5, 20, 30.5),
        L(20, 30.5, 20, 35),
        L(20, 35, 10, 35),
        L(10, 35, 10, 25),
    ];

    [Fact]
    public void UskiKanal_RaspadNaDvaOtoka_NalazSPrijedlozima()
    {
        var contours = Contours(("0", SquareLines(0, 0, 60)), ("0", DumbbellHole()));

        var findings = Reviewer().Review(contours, Tech);

        var finding = findings.ShouldHaveSingleItem();
        finding.Code.ShouldBe("KERF_SPLITS_CONTOUR");
        finding.Severity.ShouldBe(ValidationSeverity.Warning);
        finding.Message.ShouldContain("2 odvojena reza");
        finding.Message.ShouldContain("NEIZREZAN");

        // Lokacija = mjesto propadanja offseta: sredina kanala (x ~30, y ~30).
        finding.Location.ShouldNotBeNull();
        finding.Location.Value.X.ShouldBe(30.0, 5.0);
        finding.Location.Value.Y.ShouldBe(30.0, 1.5);

        // Prijedlozi (RC1: samo prikaz; V2: Apply) — BridgeIslands mora biti ponuđen.
        finding.Suggestions.ShouldContain(s => s.Kind == RepairKind.BridgeIslands);
        finding.Suggestions.ShouldContain(s => s.Kind == RepairKind.WidenChannelToKerf);
    }

    [Fact]
    public void RupaUzaOdKerfa_Nestaje_NalazSPrijedlozima()
    {
        // Rupa 1.0×1.0 mm; kerf 1.5 → inward offset nestaje: rupa se tiho NE reže.
        var contours = Contours(("0", SquareLines(0, 0, 60)), ("0", SquareLines(30, 30, 1.0)));

        var findings = Reviewer().Review(contours, Tech);

        var finding = findings.ShouldHaveSingleItem();
        finding.Code.ShouldBe("KERF_REMOVES_CONTOUR");
        finding.Severity.ShouldBe(ValidationSeverity.Warning);
        finding.Message.ShouldContain("NEĆE se izrezati");
        finding.Location.ShouldNotBeNull();
        finding.Suggestions.ShouldContain(s => s.Kind == RepairKind.RemoveTinyHole);
        finding.Suggestions.ShouldContain(s => s.Kind == RepairKind.WidenChannelToKerf);
    }

    [Fact]
    public void NormalnaGeometrija_BezNalaza()
    {
        var contours = Contours(("0", SquareLines(0, 0, 100)), ("0", SquareLines(40, 40, 20)));

        Reviewer().Review(contours, Tech).ShouldBeEmpty();
    }

    [Fact]
    public void KerfNula_BezNalaza()
    {
        var contours = Contours(("0", SquareLines(0, 0, 60)), ("0", SquareLines(30, 30, 1.0)));

        Reviewer().Review(contours, Tech with { KerfWidth = 0.0 }).ShouldBeEmpty();
    }

    [Fact]
    public void Determinizam_DvaPoziva_IdenticniNalazi()
    {
        var contours = Contours(("0", SquareLines(0, 0, 60)), ("0", DumbbellHole()));
        var reviewer = Reviewer();

        var first = reviewer.Review(contours, Tech);
        var second = reviewer.Review(contours, Tech);

        // Record s IReadOnlyList svojstvom nema dubinsku jednakost — usporedba po sadržaju.
        second.Count.ShouldBe(first.Count);
        for (var i = 0; i < first.Count; i++)
        {
            second[i].Code.ShouldBe(first[i].Code);
            second[i].ContourId.ShouldBe(first[i].ContourId);
            second[i].Message.ShouldBe(first[i].Message);
            second[i].Location.ShouldBe(first[i].Location);
            second[i].Suggestions.Select(s => s.Kind).ShouldBe(first[i].Suggestions.Select(s => s.Kind));
        }
    }
}
