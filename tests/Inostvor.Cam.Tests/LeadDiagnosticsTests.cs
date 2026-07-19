using Inostvor.Cam.Fitting;
using Inostvor.Cam.Generation;
using Inostvor.Cam.Leads;
using Inostvor.Cam.Offset;
using Inostvor.Cam.Review;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Core.Model.Validation;
using Shouldly;
using Xunit;
using static Inostvor.Cam.Tests.CamTestHelpers;

namespace Inostvor.Cam.Tests;

/// <summary>
/// Dijagnostika leadova (ADR-007): izostavljeni/skraćeni leadovi postaju vidljivi
/// nalazi. Otkriveno na LUBANJA — uski prorez (#9) ostane bez leada, a operater
/// to inače ne vidi (pierce na rezu oštećuje rub).
/// </summary>
public sealed class LeadDiagnosticsTests
{
    private static readonly TechnologySettings Tech = TechnologySettings.Default with
    {
        KerfWidth = 1.5,
        LeadInStyle = LeadStyle.Arc,
        LeadInLength = 4.0,
    };

    private static ToolpathGenerator Generator() => new(
        new KerfOffsetService(),
        new ArcFitter(),
        new LeadGeneratorService([new LineLeadStrategy(), new ArcLeadStrategy()]),
        new OvercutService(),
        new CutOrderStrategyProvider([new DefaultCutOrderStrategy()]));

    [Fact]
    public void MalaRupa_LeadIzostavljen_NalazLeadOmitted()
    {
        // Rupa ⌀2 → ring ⌀0.5 (r 1.0 − kerf/2 0.75 = 0.25): ni minimalni 0.5 mm lead
        // ne stane u tako mali slug → lead se IZOSTAVLJA (pierce na rezu).
        var contours = Contours(("0", SquareLines(0, 0, 60)), ("0", [FullCircle(30, 30, 1.0)]));
        var holeId = contours.Single(c => c.Kind == Core.Model.Geometry.ContourKind.Hole).Id;
        var program = Generator().Generate(contours, Tech);

        var findings = new LeadDiagnostics().Analyze(program, Tech, contours);

        var finding = findings.ShouldHaveSingleItem();
        finding.Code.ShouldBe("LEAD_OMITTED");
        finding.Severity.ShouldBe(ValidationSeverity.Warning);
        finding.ContourId.ShouldBe(holeId);
        finding.Message.ShouldContain("NA REZU");
        finding.Location.ShouldNotBeNull();
    }

    [Fact]
    public void VelikaRupa_LeadCijeli_BezNalaza()
    {
        // Rupa ⌀40: lead 4 mm komotno stane → nema nalaza.
        var contours = Contours(("0", SquareLines(0, 0, 100)), ("0", [FullCircle(50, 50, 20.0)]));
        var program = Generator().Generate(contours, Tech);

        new LeadDiagnostics().Analyze(program, Tech, contours).ShouldBeEmpty();
    }

    [Fact]
    public void BezLeadStila_BezNalaza()
    {
        var contours = Contours(("0", SquareLines(0, 0, 60)), ("0", [FullCircle(30, 30, 1.5)]));
        var tech = Tech with { LeadInStyle = LeadStyle.None };
        var program = Generator().Generate(contours, tech);

        new LeadDiagnostics().Analyze(program, tech, contours).ShouldBeEmpty();
    }
}
