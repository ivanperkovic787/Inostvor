using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>HATCH: zatvoreni oblik od VIŠE odvojenih objekata (npr. dva luka kao leća) mora biti otok, kao i objekt koji je sam zatvoren.</summary>
public sealed class CadHatchChainTests
{
    private static CadPolyline Frame()
        => new(0, "0", [new CadVertex(0, 0, 0), new CadVertex(100, 0, 0), new CadVertex(100, 100, 0), new CadVertex(0, 100, 0)], true);

    // Leća između dviju kružnica polumjera 25 sa središtima (50,30) i (50,70): sjecišta (35,50) i (65,50).
    private static CadArc[] Lens() =>
    [
        new CadArc(0, "0", new CadPoint(50, 30), 25, 53.13010235415598, 126.86989764584402),
        new CadArc(0, "0", new CadPoint(50, 70), 25, 233.13010235415598, 306.86989764584402),
    ];

    [Fact]
    public void Dva_luka_cine_zatvoreni_lanac()
    {
        var chains = CadHatchBoundary.ClosedChains(Lens());

        chains.Count.ShouldBe(1);
        CadHatchFill.Area(chains[0]).ShouldBe(204.4, 10.0);
    }

    [Fact]
    public void Leca_od_dva_luka_je_otok_u_sarafi()
    {
        CadEntity[] entities = [Frame(), .. Lens()];

        var region = CadHatchFill.RegionAt(entities, new CadPoint(10, 10), CadHatchIslands.Normal);

        region.ShouldNotBeNull();
        region.Count.ShouldBe(2); // vanjski okvir + leća kao rupa
        CadHatchFill.Area(region[1]).ShouldBe(204.4, 10.0);
    }

    [Fact]
    public void Otvoreni_lanac_ili_razgranati_lanac_nije_kontura()
    {
        var open = new CadEntity[]
        {
            new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)),
            new CadLine(0, "0", new CadPoint(10, 0), new CadPoint(10, 10)),
        };
        var branched = new CadEntity[]
        {
            new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)),
            new CadLine(0, "0", new CadPoint(10, 0), new CadPoint(10, 10)),
            new CadLine(0, "0", new CadPoint(10, 10), new CadPoint(0, 0)),
            new CadLine(0, "0", new CadPoint(10, 0), new CadPoint(20, 5)),
        };

        CadHatchBoundary.ClosedChains(open).ShouldBeEmpty();
        CadHatchBoundary.ClosedChains(branched).ShouldBeEmpty();
    }

    [Fact]
    public void Tri_linije_cine_zatvoreni_trokut()
    {
        var triangle = new CadEntity[]
        {
            new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)),
            new CadLine(0, "0", new CadPoint(10, 0), new CadPoint(0, 10)),
            new CadLine(0, "0", new CadPoint(0, 10), new CadPoint(0, 0)),
        };

        var chains = CadHatchBoundary.ClosedChains(triangle);

        chains.Count.ShouldBe(1);
        CadHatchFill.Area(chains[0]).ShouldBe(50.0, 1e-6);
    }
}
