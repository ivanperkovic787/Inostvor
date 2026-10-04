using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>
/// N6.1 korak 1 (<c>docs/design/N6-1-MINIPLAN-POPUNI.md</c> §2): Row <c>Fill</c> — ista petlja kao <c>Arrange</c>, ali
/// komad koji ne stane (sam ili uz ostale) ide u preostale, a slaganje nastavlja. PARITET: kad sve stane, Fill daje
/// isti raspored kao Arrange.
/// </summary>
public sealed class RowSheetFillTests
{
    private const double Spacing = 5.0;

    private static readonly double[] Rot0 = [0.0];
    private static readonly double[] Rot0Then90 = [0.0, 90.0];
    private static readonly double[] Rot90Then0 = [90.0, 0.0];

    // ---- Paritet ------------------------------------------------------------------------------------

    public static TheoryData<string> Skupovi => ["isti", "mjesoviti", "redovi", "rotacija90", "fiksni"];

    [Theory]
    [MemberData(nameof(Skupovi))]
    public void SveStane_FillIstiKaoArrange(string skup)
    {
        var input = Skup(skup);

        var arrange = new RowSheetArrangeStrategy().Arrange(input);
        var fill = new RowSheetArrangeStrategy().Fill(input);

        arrange.Outcome.ShouldBe(SheetArrangeOutcome.Success, "preduvjet: sve stane");
        fill.Outcome.ShouldBe(SheetFillOutcome.AllPlaced);
        fill.Remaining.ShouldBeEmpty();
        fill.Placements.Count.ShouldBe(arrange.Placements.Count);
        for (var i = 0; i < arrange.Placements.Count; i++)
        {
            fill.Placements[i].ShouldBe(arrange.Placements[i], FormattableString.Invariant($"komad {i}"));
        }
    }

    // ---- Djelomično ---------------------------------------------------------------------------------

    [Fact]
    public void KomadNeStaneSam_UPreostale_OstaliSmjesteni()
    {
        var input = Ulaz(Lim(100, 50), Rot0Then90, (20, 20, null), (200, 10, null), (30, 20, null));
        var veliki = input.Placements[1];

        new RowSheetArrangeStrategy().Arrange(input).Outcome.ShouldBe(SheetArrangeOutcome.PieceDoesNotFit, "preduvjet");
        var fill = new RowSheetArrangeStrategy().Fill(input);

        fill.Outcome.ShouldBe(SheetFillOutcome.Partial);
        fill.Placements.Select(p => p.Id).ShouldBe([input.Placements[0].Id, input.Placements[2].Id]);
        fill.Remaining.ShouldBe([new RemainingPart(veliki.PartId, 1)]);
    }

    [Fact]
    public void KolektivniNeuspjeh_PreskaceIManjiSeSmjesti()
    {
        // 100 × 100: 60, 60 (ne stane uz prvi), 30 (stane desno od prvog).
        var input = Ulaz(Lim(100, 100), Rot0, (60, 60, null), (60, 60, null), (30, 30, null));

        new RowSheetArrangeStrategy().Arrange(input).Outcome.ShouldBe(SheetArrangeOutcome.CannotArrangeAll, "preduvjet");
        var fill = new RowSheetArrangeStrategy().Fill(input);

        fill.Outcome.ShouldBe(SheetFillOutcome.Partial);
        fill.Placements.Count.ShouldBe(2);
        fill.Remaining.Sum(r => r.Quantity).ShouldBe(1);
        var okviri = fill.Placements.Select(p => p.BoundingBox).ToList();
        okviri.ShouldAllBe(b => b.MinX >= -1e-9 && b.MinY >= -1e-9 && b.MaxX <= 100 + 1e-9 && b.MaxY <= 100 + 1e-9);
        Udaljenost(okviri[0], okviri[1]).ShouldBeGreaterThanOrEqualTo(Spacing - 1e-9);
    }

    [Fact]
    public void NistaNeStane_NonePlaced()
    {
        var input = Ulaz(Lim(50, 50), Rot0, (80, 80, null), (90, 10, null));

        var fill = new RowSheetArrangeStrategy().Fill(input);

        fill.Outcome.ShouldBe(SheetFillOutcome.NonePlaced);
        fill.Placements.ShouldBeEmpty();
        fill.Remaining.Sum(r => r.Quantity).ShouldBe(2);
    }

    [Fact]
    public void Preostali_ZbrojeniPoDijelu_PoredakPrvePojave()
    {
        var dioA = Guid.NewGuid();
        var dioB = Guid.NewGuid();
        var input = Ulaz(Lim(100, 100), Rot0, (120, 80, dioB), (120, 80, dioA), (120, 80, dioB), (120, 80, dioA));

        var fill = new RowSheetArrangeStrategy().Fill(input);

        fill.Placements.ShouldBeEmpty();
        fill.Remaining.ShouldBe([new RemainingPart(dioB, 2), new RemainingPart(dioA, 2)]);
    }

    [Fact]
    public void PrazanUlaz_AllPlacedBezIcega()
    {
        var fill = new RowSheetArrangeStrategy().Fill(Ulaz(Lim(100, 100), Rot0));

        fill.Outcome.ShouldBe(SheetFillOutcome.AllPlaced);
        fill.Placements.ShouldBeEmpty();
        fill.Remaining.ShouldBeEmpty();
    }

    // ---- Graditelji ---------------------------------------------------------------------------------

    private static SheetArrangeInput Skup(string naziv) => naziv switch
    {
        "isti" => Ulaz(Lim(300, 200), Rot0, (40, 30, null), (40, 30, null), (40, 30, null)),
        "mjesoviti" => Ulaz(Lim(400, 300), Rot0Then90, (120, 40, null), (30, 90, null), (60, 60, null), (20, 10, null)),
        "redovi" => Ulaz(Lim(200, 400), Rot0, (90, 50, null), (90, 50, null), (90, 50, null), (90, 30, null), (40, 40, null)),
        "rotacija90" => Ulaz(Lim(300, 300), Rot90Then0, (150, 40, null), (60, 20, null)),
        "fiksni" => SFiksnim(Ulaz(Lim(400, 300), Rot0, (60, 40, null), (60, 40, null), (30, 30, null)), new Aabb(0, 0, 100, 100)),
        _ => throw new ArgumentOutOfRangeException(nameof(naziv)),
    };

    private static Aabb Lim(double w, double h) => new(0.0, 0.0, w, h);

    /// <summary>Lokalni gabarit s pomakom ishodišta (ne počinje u 0,0), 90° zamjenjuje stranice.</summary>
    private static Aabb Lokalni(double w, double h, double rotacija)
        => rotacija is 0.0 or 180.0 ? new Aabb(17.0, 23.0, 17.0 + w, 23.0 + h) : new Aabb(-41.0, 5.0, -41.0 + h, 5.0 + w);

    private static SheetArrangeInput Ulaz(Aabb ploha, double[] rotacije, params (double W, double H, Guid? PartId)[] komadi)
    {
        var sheetId = Guid.NewGuid();
        var placements = new List<Placement>();
        var bounds = new Dictionary<SheetArrangeOrientationKey, Aabb>();
        foreach (var (w, h, partId) in komadi)
        {
            var p = new Placement { PartId = partId ?? Guid.NewGuid(), SheetId = sheetId };
            placements.Add(p);
            foreach (var r in rotacije)
            {
                bounds[new SheetArrangeOrientationKey(p.Id, r)] = Lokalni(w, h, r);
            }
        }

        return new SheetArrangeInput
        {
            UsableSheetBounds = ploha,
            SpacingBetweenPartsMm = Spacing,
            AllowedRotationsDegrees = rotacije,
            Placements = placements,
            OrientedBounds = bounds,
        };
    }

    /// <summary>Fiksni komad u donjem lijevom kutu (0°), okvir zadan izravno.</summary>
    private static SheetArrangeInput SFiksnim(SheetArrangeInput ulaz, Aabb okvir)
    {
        var fiksni = new Placement
        {
            PartId = Guid.NewGuid(),
            SheetId = Guid.NewGuid(),
            Position = new Point2(okvir.MinX - 17.0, okvir.MinY - 23.0),
            LockedByUser = true,
        };
        var bounds = new Dictionary<SheetArrangeOrientationKey, Aabb>(ulaz.OrientedBounds)
        {
            [new SheetArrangeOrientationKey(fiksni.Id, 0.0)] = Lokalni(okvir.Width, okvir.Height, 0.0),
        };
        return ulaz with { Fixed = [fiksni], OrientedBounds = bounds };
    }

    private static double Udaljenost(Aabb a, Aabb b)
    {
        var dx = Math.Max(Math.Max(a.MinX - b.MaxX, b.MinX - a.MaxX), 0.0);
        var dy = Math.Max(Math.Max(a.MinY - b.MaxY, b.MinY - a.MaxY), 0.0);
        return Math.Sqrt((dx * dx) + (dy * dy));
    }
}
