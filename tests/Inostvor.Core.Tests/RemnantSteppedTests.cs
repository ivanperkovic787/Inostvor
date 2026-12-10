using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// Stepenasta crta ostatka (<see cref="RemnantMode.Stepped"/>): rez se NE smije voditi uz sam rub lima (komad koji dodiruje rub
/// je prije vukao liniju duž gornjeg/desnog ruba bez odmaka) i mora poštovati minimalnu širinu trake.
/// </summary>
public sealed class RemnantSteppedTests
{
    private const double W = 1000;

    private static RemnantPlan Plan(double height, params Aabb[] boxes)
        => RemnantGeometry.Plan(RemnantMode.Stepped, W, height, boxes, new RemnantOptions());

    private static void Je(Point2 p, double x, double y)
    {
        p.X.ShouldBe(x, 1e-9);
        p.Y.ShouldBe(y, 1e-9);
    }

    [Fact]
    public void Obicne_Stepenice_NepromijenjenoPonasanje()
    {
        var plan = Plan(800, new Aabb(0, 0, 300, 400), new Aabb(0, 0, 600, 200));

        plan.CutLines.Count.ShouldBe(1);
        var l = plan.CutLines[0];
        l.Count.ShouldBe(5);
        Je(l[0], 0, 410);
        Je(l[1], 310, 410);
        Je(l[2], 310, 210);
        Je(l[3], 610, 210);
        Je(l[4], 610, 0);
        plan.AreaMm2.ShouldBe(609900, 1e-6);
    }

    [Fact]
    public void Stepenice_Bounds_JeNajmanjiPravokutnikSMaxSirinomIVisinom()
    {
        var plan = Plan(800, new Aabb(0, 0, 300, 400), new Aabb(0, 0, 600, 200));

        plan.Bounds.ShouldNotBeNull();
        var b = plan.Bounds.Value;
        b.MinX.ShouldBe(0, 1e-9);
        b.MinY.ShouldBe(0, 1e-9);
        b.MaxX.ShouldBe(W, 1e-9);
        b.MaxY.ShouldBe(800, 1e-9);
    }

    [Fact]
    public void KomadNaGornjemIDesnomRubu_LinijaNeIdeUzRub()
    {
        // Uski komad uz lijevi i gornji rub (visina 2000), široki komad do desnog ruba (odmak 10 → rub lima).
        var plan = Plan(2000, new Aabb(0, 0, 40, 2000), new Aabb(50, 0, 990, 1000));

        plan.CutLines.Count.ShouldBe(1);
        var l = plan.CutLines[0];
        l.Count.ShouldBe(3);
        Je(l[0], 50, 2000);     // počinje na gornjem rubu desno od uskog komada, bez vodoravne crte duž ruba
        Je(l[1], 50, 1010);
        Je(l[2], W, 1010);      // završava na desnom rubu, bez okomite crte duž ruba
        plan.AreaMm2.ShouldBe(940500, 1e-6);

        for (var i = 0; i + 1 < l.Count; i++)
        {
            (Math.Abs(l[i].Y - 2000) < 1e-9 && Math.Abs(l[i + 1].Y - 2000) < 1e-9).ShouldBeFalse("nema segmenta uz gornji rub");
            (Math.Abs(l[i].X - W) < 1e-9 && Math.Abs(l[i + 1].X - W) < 1e-9).ShouldBeFalse("nema segmenta uz desni rub");
        }
    }

    [Fact]
    public void PretankaGornjaTraka_NemaVodoravnogReza()
    {
        // Komad do 1950 od 2000: traka iznad 40 mm (+ odmak) je ispod minimuma 100 → bez vodoravnog reza.
        var plan = Plan(2000, new Aabb(0, 0, 500, 1950));

        plan.CutLines.Count.ShouldBe(1);
        var l = plan.CutLines[0];
        l.Count.ShouldBe(2);
        Je(l[0], 510, 2000);
        Je(l[1], 510, 0);
        plan.AreaMm2.ShouldBe(980000, 1e-6);
    }

    [Fact]
    public void PretankaDesnaTraka_NemaOkomitogReza()
    {
        // Komad do 950 od 1000: desna traka 40 mm je ispod minimuma 100 → crta samo gornji vodoravni rez.
        var plan = Plan(2000, new Aabb(0, 0, 950, 500));

        plan.CutLines.Count.ShouldBe(1);
        var l = plan.CutLines[0];
        l.Count.ShouldBe(2);
        Je(l[0], 0, 510);
        Je(l[1], W, 510);
        plan.AreaMm2.ShouldBe(W * (2000 - 510), 1e-6);
    }

    [Fact]
    public void KomadiPopunjavajuLim_NemaOstatka()
    {
        var plan = Plan(2000, new Aabb(0, 0, 1000, 2000));

        plan.CutLines.ShouldBeEmpty();
        plan.AreaMm2.ShouldBe(0.0);
    }
}
