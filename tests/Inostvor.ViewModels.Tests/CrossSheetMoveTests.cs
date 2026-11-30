using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Prelazak preko limova (nalaz s probe: rupe okvira na limu 1 prazne, a sitni komadi na limu 2): komadi s kasnijeg lima
/// sele se u rupe i praznine ranijeg; kasniji lim ostaje prazan.
/// </summary>
public sealed class CrossSheetMoveTests
{
    private static Contour Square(int id, double x, double y, double size, ContourKind kind)
    {
        var a = new Point2(x, y);
        var b = new Point2(x + size, y);
        var c = new Point2(x + size, y + size);
        var d = new Point2(x, y + size);
        return new Contour(id, new Polyline2([new LineSeg(a, b), new LineSeg(b, c), new LineSeg(c, d), new LineSeg(d, a)]), "0", kind, false);
    }

    private static Placement At(Guid partId, Guid sheetId, double x, double y, double size, bool locked = false) => new()
    {
        PartId = partId,
        SheetId = sheetId,
        Position = new Point2(x, y),
        BoundingBox = new Aabb(x, y, x + size, y + size),
        LockedByUser = locked,
    };

    [Fact]
    public void KomadiSKasnijegLima_UlazeURupuOkviraNaRanijem_KasnijiOstajePrazan()
    {
        var okvir = Guid.NewGuid();
        var mali = Guid.NewGuid();
        var prvi = new NestedSheet { SheetStockId = Guid.NewGuid(), Width = 420, Height = 420, PartSpacingMm = 5.0, HoleSpacingPercent = 100.0 };
        var drugi = new NestedSheet { SheetStockId = prvi.SheetStockId, Width = 420, Height = 420, PartSpacingMm = 5.0, HoleSpacingPercent = 100.0 };
        prvi = prvi with { Placements = [At(okvir, prvi.Id, 10, 10, 400)] };
        drugi = drugi with { Placements = [At(mali, drugi.Id, 10, 10, 50), At(mali, drugi.Id, 70, 10, 50), At(mali, drugi.Id, 130, 10, 50)] };
        var konture = new Dictionary<Guid, IReadOnlyList<Contour>>
        {
            [okvir] = [Square(1, 0, 0, 400, ContourKind.Outer), Square(2, 50, 50, 300, ContourKind.Hole)],
            [mali] = [Square(1, 0, 0, 50, ContourKind.Outer)],
        };
        var limovi = new List<NestedSheet> { prvi, drugi };
        var promijenjeni = new HashSet<Guid>();

        var preseljeno = CrossSheetMove.Run(
            limovi, konture, [0.0, 90.0], 20.0, _ => new Aabb(10, 10, 410, 410),
            id => id == okvir ? (400 * 400) - (300 * 300) : 50 * 50, promijenjeni, CancellationToken.None);

        preseljeno.ShouldBe(3);
        limovi[1].Placements.ShouldBeEmpty();
        promijenjeni.ShouldBe([drugi.Id]);
        limovi[0].Placements.Count(p => p.PartId == mali).ShouldBe(3);
        limovi[0].Placements.Where(p => p.PartId == mali).ShouldAllBe(p => p.SheetId == prvi.Id);

        // Svi u rupi okvira (60..360 umanjeno za razmak) i rezani prije okvira.
        var rupa = new Aabb(65 - 1e-6, 65 - 1e-6, 355 + 1e-6, 355 + 1e-6);
        limovi[0].Placements.Where(p => p.PartId == mali).ShouldAllBe(p => rupa.Contains(p.BoundingBox));
        limovi[0].Placements[^1].PartId.ShouldBe(okvir);
    }

    [Fact]
    public void ZakljucaniKomad_OstajeNaSvomLimu()
    {
        var okvir = Guid.NewGuid();
        var mali = Guid.NewGuid();
        var prvi = new NestedSheet { SheetStockId = Guid.NewGuid(), Width = 420, Height = 420, PartSpacingMm = 5.0, HoleSpacingPercent = 100.0 };
        var drugi = new NestedSheet { SheetStockId = prvi.SheetStockId, Width = 420, Height = 420, PartSpacingMm = 5.0, HoleSpacingPercent = 100.0 };
        prvi = prvi with { Placements = [At(okvir, prvi.Id, 10, 10, 400)] };
        drugi = drugi with { Placements = [At(mali, drugi.Id, 10, 10, 50, locked: true)] };
        var konture = new Dictionary<Guid, IReadOnlyList<Contour>>
        {
            [okvir] = [Square(1, 0, 0, 400, ContourKind.Outer), Square(2, 50, 50, 300, ContourKind.Hole)],
            [mali] = [Square(1, 0, 0, 50, ContourKind.Outer)],
        };
        var limovi = new List<NestedSheet> { prvi, drugi };

        CrossSheetMove.Run(
            limovi, konture, [0.0], 20.0, _ => new Aabb(10, 10, 410, 410), _ => 2500, new HashSet<Guid>(), CancellationToken.None)
            .ShouldBe(0);

        limovi[1].Placements.ShouldHaveSingleItem().LockedByUser.ShouldBeTrue();
    }
}
