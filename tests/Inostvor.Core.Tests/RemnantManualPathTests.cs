using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>Prostoručna polilinija ostatka: produženje do rubova, trim, strana ostatka i površina.</summary>
public sealed class RemnantManualPathTests
{
    private const double W = 1000.0;
    private const double H = 500.0;

    private static RemnantPlan Plan(params Point2[] path)
        => RemnantGeometry.Plan(
            RemnantMode.Manual, W, H, [], new RemnantOptions { ManualPath = path });

    [Fact]
    public void Okomita_crta_kroz_dvije_tocke_ostatak_desno()
    {
        // Kratka crta usred lima: produžuje se do gornjeg i donjeg ruba (x = 600).
        var plan = Plan(new Point2(600, 100), new Point2(600, 200));

        plan.CutLines.Count.ShouldBe(1);
        plan.CutLines[0][0].X.ShouldBe(600.0, 1e-6);
        plan.CutLines[0][^1].X.ShouldBe(600.0, 1e-6);
        plan.AreaMm2.ShouldBe(400.0 * H, 1e-3);
    }

    [Fact]
    public void Polilinija_se_odrezuje_na_limu_i_krivuda()
    {
        // Krivudava crta: ulaz s lijevog ruba, zavoj, izlaz na gornji rub. Točke izvan lima ne smiju ostati u rezu.
        var plan = Plan(new Point2(-50, 100), new Point2(500, 100), new Point2(500, 300), new Point2(700, 300), new Point2(700, 600));

        plan.CutLines.Count.ShouldBe(1);
        foreach (var p in plan.CutLines[0])
        {
            p.X.ShouldBeInRange(-1e-6, W + 1e-6);
            p.Y.ShouldBeInRange(-1e-6, H + 1e-6);
        }

        plan.AreaMm2.ShouldBeGreaterThan(0.0);
        plan.AreaMm2.ShouldBeLessThan(W * H);
    }

    [Fact]
    public void Ostatak_je_strana_dalje_od_ishodista()
    {
        // Vodoravna crta na y = 400: ostatak je gornja traka (visine 100), ne donja.
        var plan = Plan(new Point2(100, 400), new Point2(300, 400));

        plan.AreaMm2.ShouldBe(W * 100.0, 1e-3);
    }

    [Fact]
    public void Crta_kroz_ishodiste_daje_stranu_s_gornjim_desnim_kutom()
    {
        // Dijagonala (0,0) → (W,H) dijeli lim na dvije jednake polovice; mora vratiti jednu od njih.
        var plan = Plan(new Point2(0, 0), new Point2(W, H));

        plan.AreaMm2.ShouldBe(W * H / 2.0, 1e-3);
    }

    [Fact]
    public void Jedna_tocka_ili_crta_izvan_lima_nema_ostatka()
    {
        Plan(new Point2(100, 100)).AreaMm2.ShouldBe(0.0);
        Plan(new Point2(2000, 100), new Point2(2000, 300)).AreaMm2.ShouldBe(0.0);
    }
}
