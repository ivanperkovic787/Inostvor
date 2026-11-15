using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.Core.Tests;

/// <summary>ADR-049: smještaj komada u rupe postavljenih komada (pravi oblik, razmak, redoslijed rezanja).</summary>
public sealed class PartInHoleFillerTests
{
    private static Contour Square(int id, double x, double y, double size, ContourKind kind)
    {
        var a = new Point2(x, y);
        var b = new Point2(x + size, y);
        var c = new Point2(x + size, y + size);
        var d = new Point2(x, y + size);
        return new Contour(id, new Polyline2([new LineSeg(a, b), new LineSeg(b, c), new LineSeg(c, d), new LineSeg(d, a)]), "0", kind, false);
    }

    private static (NestedSheet Sheet, Placement Host, Guid HostPart, IReadOnlyList<Contour> HostContours) Scene(double holeSize)
    {
        var hostPart = Guid.NewGuid();
        var sheet = new NestedSheet { SheetStockId = Guid.NewGuid(), Width = 500, Height = 500, PartSpacingMm = 5.0 };
        var host = new Placement
        {
            PartId = hostPart,
            SheetId = sheet.Id,
            Position = new Point2(100, 100),
            BoundingBox = new Aabb(100, 100, 200, 200),
        };
        IReadOnlyList<Contour> contours =
        [
            Square(1, 0, 0, 100, ContourKind.Outer),
            Square(2, 20, 20, holeSize, ContourKind.Hole),
        ];
        return (sheet with { Placements = [host] }, host, hostPart, contours);
    }

    private static PartInHoleResult Run(double holeSize, double candidateSize, int count, out Guid candidatePart, out Placement host)
    {
        var (sheet, h, hostPart, hostContours) = Scene(holeSize);
        host = h;
        candidatePart = Guid.NewGuid();
        IReadOnlyList<Contour> small = [Square(1, 0, 0, candidateSize, ContourKind.Outer)];
        var contours = new Dictionary<Guid, IReadOnlyList<Contour>> { [hostPart] = hostContours };
        return PartInHoleFiller.Fill(
            sheet,
            contours,
            [new PartInHoleCandidate(candidatePart, small, count)],
            [0.0, 90.0],
            20.0,
            new Aabb(10, 10, 490, 490));
    }

    [Fact]
    public void Several_parts_fit_in_one_hole_without_overlap_and_are_cut_before_the_host()
    {
        var result = Run(60, 20, 3, out var part, out var host);

        result.PlacedTotal.ShouldBe(3);
        result.PlacedByPart[part].ShouldBe(3);
        result.Placements.Count.ShouldBe(4);
        result.Placements.Take(3).ShouldAllBe(p => p.PartId == part);
        result.Placements[3].Id.ShouldBe(host.Id);

        // Unutar rupe (120..180) umanjene za razmak 5.
        var allowed = new Aabb(125 - 1e-6, 125 - 1e-6, 175 + 1e-6, 175 + 1e-6);
        result.Placements.Take(3).ShouldAllBe(p => allowed.Contains(p.BoundingBox));

        var small = new[] { Square(1, 0, 0, 20, ContourKind.Outer) };
        var metals = result.Placements.Take(3).Select(p => PlacedMetal.From(p, small)).ToList();
        for (var i = 0; i < metals.Count; i++)
        {
            for (var j = i + 1; j < metals.Count; j++)
            {
                metals[i].Overlaps(metals[j]).ShouldBeFalse();
                metals[i].MinimumDistance(metals[j], 5.0).ShouldBeGreaterThanOrEqualTo(5.0 - 1e-6);
            }
        }
    }

    [Fact]
    public void Hole_below_the_minimum_usable_size_is_ignored()
    {
        // Rupa 24 mm, razmak 5 + 5 → uporabivo 14 mm < 20 mm.
        var result = Run(24, 10, 2, out _, out var host);

        result.PlacedTotal.ShouldBe(0);
        result.Placements.Count.ShouldBe(1);
        result.Placements[0].Id.ShouldBe(host.Id);
    }

    [Fact]
    public void Part_larger_than_the_free_space_is_not_placed()
    {
        // Slobodno 50 mm (60 − 2×5), komad 60 mm.
        var result = Run(60, 60, 1, out _, out _);

        result.PlacedTotal.ShouldBe(0);
        result.Placements.Count.ShouldBe(1);
    }

    /// <summary>Lim 500×500 s jednim punim komadom 100×100 (bez rupa) na (100,100); kandidat 20×20.</summary>
    private static PartInHoleResult RunGaps(bool includeGaps, double candidateSize, int count, out Placement host, out Guid candidatePart)
    {
        var hostPart = Guid.NewGuid();
        var sheet = new NestedSheet { SheetStockId = Guid.NewGuid(), Width = 500, Height = 500, PartSpacingMm = 5.0 };
        host = new Placement
        {
            PartId = hostPart,
            SheetId = sheet.Id,
            Position = new Point2(100, 100),
            BoundingBox = new Aabb(100, 100, 200, 200),
        };
        candidatePart = Guid.NewGuid();
        var contours = new Dictionary<Guid, IReadOnlyList<Contour>> { [hostPart] = [Square(1, 0, 0, 100, ContourKind.Outer)] };
        return PartInHoleFiller.Fill(
            sheet with { Placements = [host] },
            contours,
            [new PartInHoleCandidate(candidatePart, [Square(1, 0, 0, candidateSize, ContourKind.Outer)], count)],
            [0.0],
            20.0,
            new Aabb(10, 10, 490, 490),
            includeGaps);
    }

    [Fact]
    public void Gaps_are_ignored_unless_requested()
    {
        var result = RunGaps(includeGaps: false, 20, 2, out _, out _);

        result.PlacedTotal.ShouldBe(0);
        result.GapPlaced.ShouldBe(0);
    }

    [Fact]
    public void Parts_go_into_free_gaps_between_parts_without_overlap_and_are_cut_last()
    {
        var result = RunGaps(includeGaps: true, 20, 3, out var host, out var part);

        result.PlacedTotal.ShouldBe(3);
        result.GapPlaced.ShouldBe(3);
        result.Placements.Count.ShouldBe(4);
        result.Placements[0].Id.ShouldBe(host.Id);   // domaćin prvi, komadi u prazninama na kraju
        result.Placements.Skip(1).ShouldAllBe(p => p.PartId == part);

        var all = new List<PlacedMetal> { PlacedMetal.From(host, [Square(1, 0, 0, 100, ContourKind.Outer)]) };
        var small = new[] { Square(1, 0, 0, 20, ContourKind.Outer) };
        all.AddRange(result.Placements.Skip(1).Select(p => PlacedMetal.From(p, small)));
        for (var i = 0; i < all.Count; i++)
        {
            new Aabb(10 - 1e-6, 10 - 1e-6, 490 + 1e-6, 490 + 1e-6).Contains(all[i].Bounds).ShouldBeTrue();
            for (var j = i + 1; j < all.Count; j++)
            {
                all[i].Overlaps(all[j]).ShouldBeFalse();
                all[i].MinimumDistance(all[j], 5.0).ShouldBeGreaterThanOrEqualTo(5.0 - 1e-6);
            }
        }
    }

    [Fact]
    public void Part_that_does_not_fit_anywhere_is_not_placed_even_with_gaps()
    {
        var result = RunGaps(includeGaps: true, 600, 1, out _, out _);

        result.PlacedTotal.ShouldBe(0);
    }

    private static (NestedSheet Sheet, Guid SmallPart, Placement Small, Placement Host, Dictionary<Guid, IReadOnlyList<Contour>> Contours) RelocScene(bool lockSmall = false)
    {
        var (sheet, host, hostPart, hostContours) = Scene(60);
        var smallPart = Guid.NewGuid();
        var small = new Placement
        {
            PartId = smallPart,
            SheetId = sheet.Id,
            Position = new Point2(300, 300),
            BoundingBox = new Aabb(300, 300, 320, 320),
            LockedByUser = lockSmall,
        };
        IReadOnlyList<Contour> smallContours = [Square(1, 0, 0, 20, ContourKind.Outer)];
        var contours = new Dictionary<Guid, IReadOnlyList<Contour>> { [hostPart] = hostContours, [smallPart] = smallContours };
        return (sheet with { Placements = [host, small] }, smallPart, small, host, contours);
    }

    [Fact]
    public void Relocate_moves_a_free_part_into_the_hole_and_cuts_it_before_the_host()
    {
        var (sheet, _, small, host, contours) = RelocScene();

        var result = PartInHoleFiller.Relocate(sheet, contours, [0.0, 90.0], 20.0, new Aabb(10, 10, 490, 490));

        result.PlacedTotal.ShouldBe(1);
        result.Placements.Count.ShouldBe(2);
        result.Placements[0].Id.ShouldBe(small.Id);
        result.Placements[1].Id.ShouldBe(host.Id);
        result.MovedIds.ShouldBe([small.Id]);
        result.HostIds.ShouldBe([host.Id]);
        new Aabb(125 - 1e-6, 125 - 1e-6, 175 + 1e-6, 175 + 1e-6).Contains(result.Placements[0].BoundingBox).ShouldBeTrue();
    }

    [Fact]
    public void Relocate_leaves_locked_parts_alone()
    {
        var (sheet, _, small, _, contours) = RelocScene(lockSmall: true);

        var result = PartInHoleFiller.Relocate(sheet, contours, [0.0], 20.0, new Aabb(10, 10, 490, 490));

        result.PlacedTotal.ShouldBe(0);
        result.Placements.Select(p => p.Id).ShouldBe(sheet.Placements.Select(p => p.Id));
        result.Placements.Single(p => p.Id == small.Id).Position.ShouldBe(small.Position);
    }

    [Fact]
    public void Relocate_does_not_move_immovable_parts()
    {
        var (sheet, _, small, _, contours) = RelocScene();

        var result = PartInHoleFiller.Relocate(sheet, contours, [0.0], 20.0, new Aabb(10, 10, 490, 490), [small.Id]);

        result.PlacedTotal.ShouldBe(0);
        result.Placements.Single(p => p.Id == small.Id).Position.ShouldBe(small.Position);
    }

    [Fact]
    public void InnerBeforeHost_puts_a_part_lying_in_a_hole_before_its_host()
    {
        var (sheet, _, small, host, contours) = RelocScene();
        var inside = small with { Position = new Point2(125, 125), BoundingBox = new Aabb(125, 125, 145, 145) };
        var ordered = PartInHoleFiller.InnerBeforeHost(sheet with { Placements = [host, inside] }, contours);

        ordered.Select(p => p.Id).ShouldBe([inside.Id, host.Id]);

        // Komad izvan rupe ne mijenja poredak.
        PartInHoleFiller.InnerBeforeHost(sheet, contours).Select(p => p.Id).ShouldBe([host.Id, small.Id]);
    }

    [Fact]
    public void Relocate_does_nothing_when_the_hole_is_below_the_minimum()
    {
        var (sheet, _, _, _, contours) = RelocScene();

        var result = PartInHoleFiller.Relocate(sheet, contours, [0.0], 80.0, new Aabb(10, 10, 490, 490));

        result.PlacedTotal.ShouldBe(0);
    }

    [Fact]
    public void Settings_default_to_off_and_twenty_millimetres_and_round_trip()
    {
        var profile = NestingProfile.Default;
        PartInHoleSettings.IsEnabled(profile).ShouldBeFalse();
        PartInHoleSettings.MinSizeMm(profile).ShouldBe(20.0);

        var changed = PartInHoleSettings.WithMinSizeMm(PartInHoleSettings.WithEnabled(profile, true), 35.5);

        PartInHoleSettings.IsEnabled(changed).ShouldBeTrue();
        PartInHoleSettings.MinSizeMm(changed).ShouldBe(35.5);
        PartInHoleSettings.IsEnabled(profile).ShouldBeFalse();   // izvorni profil se ne mijenja
        Should.Throw<ArgumentOutOfRangeException>(() => PartInHoleSettings.WithMinSizeMm(profile, 0.0));
    }
}
