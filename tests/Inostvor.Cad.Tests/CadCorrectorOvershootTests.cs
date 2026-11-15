using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>CORRECTOR: prelazak preko sjecišta veći od zadane tolerancije prelaska, a manji od razmaka krpanja (uzorak corrector.dxf).</summary>
public sealed class CadCorrectorOvershootTests
{
    private static CadLine Line(int id, double x0, double y0, double x1, double y1)
        => new(id, "0", new CadPoint(x0, y0), new CadPoint(x1, y1));

    /// <summary>Sedam dužina iz corrector.dxf: kontura s dva križa kojima krajevi prelaze sjecište za 0,2014 mm.</summary>
    private static List<CadEntity> Sample() =>
    [
        Line(1, 138.0, 101.874992370605, 267.409989013672, 123.795003814697),
        Line(2, 267.409989013672, 123.795003814697, 434.09, 45.6750093078613),
        Line(3, 38.6265946755627, 2.50158704616818, 38.5963043156851, 2.61271804252793),
        Line(4, 243.649989013672, -50.4449906921387, 38.5963043156852, 2.61271804252792),
        Line(5, 38.6265946755627, 2.50158704616818, 138.0, 101.874992370605),
        Line(6, 445.451384601387, -51.1657319959787, 243.649989013672, -50.4449906921387),
        Line(7, 434.089460670185, 45.6796893091079, 445.273035941255, -51.3650962925892),
    ];

    [Fact]
    public void Gap_1mm_AlsoTrimsOvershootOf_0_2mm_WithDefaultTrimTolerance()
    {
        var small = CadCorrector.Repair(Sample(), new CadCorrectorSettings(GapTolerance: 0.05, TrimTolerance: 0.1));
        var r = CadCorrector.Repair(Sample(), new CadCorrectorSettings(GapTolerance: 1.0));

        // Razmak 1 mm sada reže i prekoračenje od 0,2 mm, koje je pri razmaku 0,05 mm ostajalo.
        r.Trimmed.ShouldBeGreaterThan(small.Trimmed);
        r.Add.OfType<CadPolyline>().Count(p => p.Closed).ShouldBe(1);
    }

    [Fact]
    public void Overshoot_BeyondTolerances_IsLeftAlone()
    {
        var small = CadCorrector.Repair(Sample(), new CadCorrectorSettings(GapTolerance: 0.05, TrimTolerance: 0.1));
        var big = CadCorrector.Repair(Sample(), new CadCorrectorSettings(GapTolerance: 1.0));

        // Pri malim tolerancijama prekoračenje od 0,2 mm se ne dira (reže se samo ono unutar 0,1 mm).
        small.Trimmed.ShouldBeLessThan(big.Trimmed);
        small.Add.OfType<CadPolyline>().Count(p => p.Closed).ShouldBe(0);
    }
}
