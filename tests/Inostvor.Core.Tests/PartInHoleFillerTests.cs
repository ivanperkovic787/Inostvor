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
        var sheet = new NestedSheet { SheetStockId = Guid.NewGuid(), Width = 500, Height = 500, PartSpacingMm = 5.0, HoleSpacingPercent = 100.0 };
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
        var sheet = new NestedSheet { SheetStockId = Guid.NewGuid(), Width = 500, Height = 500, PartSpacingMm = 5.0, HoleSpacingPercent = 100.0 };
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
    public void Relocate_moves_a_part_with_its_own_empty_hole_into_a_frame()
    {
        // Nalaz s probe: okviri su ostali prazni jer svi sitni komadi (prirubnice, ušice) imaju rupu, a komad s rupom se nije
        // smio premjestiti. Komad čija je rupa PRAZNA sada smije u rupu okvira.
        var (sheet, host, hostPart, hostContours) = Scene(60);
        var flangePart = Guid.NewGuid();
        var flange = new Placement
        {
            PartId = flangePart,
            SheetId = sheet.Id,
            Position = new Point2(300, 300),
            BoundingBox = new Aabb(300, 300, 340, 340),
        };
        IReadOnlyList<Contour> flangeContours = [Square(1, 0, 0, 40, ContourKind.Outer), Square(2, 10, 10, 20, ContourKind.Hole)];
        var contours = new Dictionary<Guid, IReadOnlyList<Contour>> { [hostPart] = hostContours, [flangePart] = flangeContours };

        var result = PartInHoleFiller.Relocate(sheet with { Placements = [host, flange] }, contours, [0.0], 5.0, new Aabb(10, 10, 490, 490));

        result.PlacedTotal.ShouldBe(1);
        result.MovedIds.ShouldBe([flange.Id]);
        result.Placements.Select(p => p.Id).ShouldBe([flange.Id, host.Id]);
        new Aabb(125 - 1e-6, 125 - 1e-6, 175 + 1e-6, 175 + 1e-6).Contains(result.Placements[0].BoundingBox).ShouldBeTrue();
    }

    [Fact]
    public void Relocate_does_not_move_a_host_whose_hole_already_holds_a_part()
    {
        // Veliki okvir (rupa 300) i mali okvir s komadom u svojoj rupi: mali okvir bi stao u veliki, ali nosi komad — ostaje.
        var sheet = new NestedSheet { SheetStockId = Guid.NewGuid(), Width = 1000, Height = 1000, PartSpacingMm = 5.0, HoleSpacingPercent = 100.0 };
        var bigPart = Guid.NewGuid();
        var smallFramePart = Guid.NewGuid();
        var innerPart = Guid.NewGuid();
        var big = new Placement { PartId = bigPart, SheetId = sheet.Id, Position = new Point2(20, 20), BoundingBox = new Aabb(20, 20, 420, 420) };
        var smallFrame = new Placement { PartId = smallFramePart, SheetId = sheet.Id, Position = new Point2(500, 500), BoundingBox = new Aabb(500, 500, 600, 600) };
        var inner = new Placement { PartId = innerPart, SheetId = sheet.Id, Position = new Point2(530, 530), BoundingBox = new Aabb(530, 530, 550, 550) };
        var contours = new Dictionary<Guid, IReadOnlyList<Contour>>
        {
            [bigPart] = [Square(1, 0, 0, 400, ContourKind.Outer), Square(2, 50, 50, 300, ContourKind.Hole)],
            [smallFramePart] = [Square(1, 0, 0, 100, ContourKind.Outer), Square(2, 20, 20, 60, ContourKind.Hole)],
            [innerPart] = [Square(1, 0, 0, 20, ContourKind.Outer)],
        };

        var result = PartInHoleFiller.Relocate(
            sheet with { Placements = [big, inner, smallFrame] }, contours, [0.0], 20.0, new Aabb(10, 10, 990, 990));

        result.MovedIds.ShouldNotContain(smallFrame.Id);
        result.Placements.Single(p => p.Id == smallFrame.Id).Position.ShouldBe(smallFrame.Position);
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
    private static Contour Polygon(int id, ContourKind kind, params (double X, double Y)[] pts)
    {
        var segs = new List<ISegment>();
        for (var i = 0; i < pts.Length; i++)
        {
            var a = new Point2(pts[i].X, pts[i].Y);
            var b = new Point2(pts[(i + 1) % pts.Length].X, pts[(i + 1) % pts.Length].Y);
            segs.Add(new LineSeg(a, b));
        }

        return new Contour(id, new Polyline2(segs), "0", kind, false);
    }

    private static PartInHoleResult RunPocket(IReadOnlyList<Contour> hostContours, double candidateSize, int count, out Guid candidatePart)
    {
        var hostPart = Guid.NewGuid();
        var sheet = new NestedSheet { SheetStockId = Guid.NewGuid(), Width = 500, Height = 500, PartSpacingMm = 5.0, HoleSpacingPercent = 100.0 };
        var host = new Placement
        {
            PartId = hostPart,
            SheetId = sheet.Id,
            Position = new Point2(100, 100),
            BoundingBox = new Aabb(100, 100, 200, 200),
        };
        candidatePart = Guid.NewGuid();
        IReadOnlyList<Contour> small = [Square(1, 0, 0, candidateSize, ContourKind.Outer)];
        return PartInHoleFiller.Fill(
            sheet with { Placements = [host] },
            new Dictionary<Guid, IReadOnlyList<Contour>> { [hostPart] = hostContours },
            [new PartInHoleCandidate(candidatePart, small, count)],
            [0.0, 90.0],
            20.0,
            new Aabb(10, 10, 490, 490));
    }

    [Fact]
    public void Part_is_placed_into_the_pocket_of_a_U_shaped_host()
    {
        // „U": utor 50 x 70 otvoren prema gore (površina 65 % okvira) — nije rupa, ali je udubina.
        IReadOnlyList<Contour> u =
        [
            Polygon(1, ContourKind.Outer, (0, 0), (100, 0), (100, 100), (75, 100), (75, 30), (25, 30), (25, 100), (0, 100)),
        ];

        var result = RunPocket(u, 20, 2, out var part);

        result.PlacedTotal.ShouldBe(2);
        var placed = result.Placements.Where(p => p.PartId == part).ToList();
        placed.Count.ShouldBe(2);

        // Unutar utora (x 125..175, y 130..200) uz razmak 5 od stijenki.
        placed.ShouldAllBe(p => p.BoundingBox.MinX >= 130 - 1e-6 && p.BoundingBox.MaxX <= 170 + 1e-6 && p.BoundingBox.MinY >= 135 - 1e-6);

        var host = new[] { u[0] };
        var hostMetal = PlacedMetal.From(result.Placements.First(p => p.PartId != part), host);
        var small = new[] { Square(1, 0, 0, 20, ContourKind.Outer) };
        foreach (var p in placed)
        {
            var metal = PlacedMetal.From(p, small);
            metal.Overlaps(hostMetal).ShouldBeFalse();
            metal.MinimumDistance(hostMetal, 5.0).ShouldBeGreaterThanOrEqualTo(5.0 - 1e-6);
        }
    }

    [Fact]
    public void Compact_host_without_holes_gives_no_pocket()
    {
        IReadOnlyList<Contour> square = [Square(1, 0, 0, 100, ContourKind.Outer)];

        var result = RunPocket(square, 20, 2, out _);

        result.PlacedTotal.ShouldBe(0);
    }

    [Fact]
    public void Relocate_still_moves_a_part_that_lies_inside_the_bounding_box_of_a_concave_host()
    {
        // Okvir udubljenog komada obuhvaća komad, ali komad time NIJE „već u rupi": mora se premjestiti u pravu rupu.
        var (sheet, _, small, _, contours) = RelocScene();
        var uPart = Guid.NewGuid();
        var u = new Placement
        {
            PartId = uPart,
            SheetId = sheet.Id,
            Position = new Point2(300, 300),
            BoundingBox = new Aabb(300, 300, 400, 400),
        };
        contours[uPart] =
        [
            Polygon(1, ContourKind.Outer, (0, 0), (100, 0), (100, 100), (75, 100), (75, 30), (25, 30), (25, 100), (0, 100)),
        ];
        var inNotch = small with { Position = new Point2(335, 340), BoundingBox = new Aabb(335, 340, 355, 360) };
        var scene = sheet with { Placements = [sheet.Placements[0], u, inNotch] };

        var result = PartInHoleFiller.Relocate(scene, contours, [0.0, 90.0], 20.0, new Aabb(10, 10, 490, 490));

        result.PlacedTotal.ShouldBe(1);
        result.MovedIds.ShouldBe([small.Id]);
        new Aabb(125 - 1e-6, 125 - 1e-6, 175 + 1e-6, 175 + 1e-6)
            .Contains(result.Placements.Single(p => p.Id == small.Id).BoundingBox).ShouldBeTrue();
    }

    [Fact]
    public void Relocate_can_move_a_concave_part_itself_into_a_hole()
    {
        // Udubljen komad (omjer ispune 65 %) nije nepomičan domaćin: smije se premjestiti u rupu većeg komada.
        var (sheet, _, _, _, contours) = RelocScene();
        var uPart = Guid.NewGuid();
        var u = new Placement
        {
            PartId = uPart,
            SheetId = sheet.Id,
            Position = new Point2(300, 300),
            BoundingBox = new Aabb(300, 300, 340, 340),
        };
        contours[uPart] =
        [
            Polygon(1, ContourKind.Outer, (0, 0), (40, 0), (40, 40), (30, 40), (30, 12), (10, 12), (10, 40), (0, 40)),
        ];
        var scene = sheet with { Placements = [sheet.Placements[0], u] };

        var result = PartInHoleFiller.Relocate(scene, contours, [0.0, 90.0], 20.0, new Aabb(10, 10, 490, 490));

        result.PlacedTotal.ShouldBe(1);
        result.MovedIds.ShouldBe([u.Id]);
        new Aabb(125 - 1e-6, 125 - 1e-6, 175 + 1e-6, 175 + 1e-6)
            .Contains(result.Placements.Single(p => p.Id == u.Id).BoundingBox).ShouldBeTrue();
        result.Placements.Count.ShouldBe(2);
    }

    // ---- Razmak: 90 % samo prema domaćinu, prema ostalim komadima puni razmak lima -----------------------------

    /// <summary>
    /// Domaćin u obliku slova C na (100,100), 100×100 (udubina prema desno, ispuna 52 %), komad 62×20 koji u udubini stane samo
    /// uz desni rub (x 129..191). Susjed 40×40 izvan gabarita domaćina, <paramref name="neighbourX"/> je njegov lijevi rub.
    /// Razmak lima 10, razmak u rupi 90 % = 9.
    /// </summary>
    private static PartInHoleResult RunPocketWithNeighbour(double neighbourX)
    {
        var hostPart = Guid.NewGuid();
        var neighbourPart = Guid.NewGuid();
        var sheet = new NestedSheet { SheetStockId = Guid.NewGuid(), Width = 500, Height = 500, PartSpacingMm = 10.0, HoleSpacingPercent = 90.0 };
        var host = new Placement
        {
            PartId = hostPart,
            SheetId = sheet.Id,
            Position = new Point2(100, 100),
            BoundingBox = new Aabb(100, 100, 200, 200),
        };
        var neighbour = new Placement
        {
            PartId = neighbourPart,
            SheetId = sheet.Id,
            Position = new Point2(neighbourX, 130),
            BoundingBox = new Aabb(neighbourX, 130, neighbourX + 40, 170),
        };
        var contours = new Dictionary<Guid, IReadOnlyList<Contour>>
        {
            [hostPart] = [Polygon(1, ContourKind.Outer, (0, 0), (100, 0), (100, 20), (20, 20), (20, 80), (100, 80), (100, 100), (0, 100))],
            [neighbourPart] = [Square(1, 0, 0, 40, ContourKind.Outer)],
        };
        var guest = Guid.NewGuid();
        IReadOnlyList<Contour> guestContours = [Polygon(1, ContourKind.Outer, (0, 0), (62, 0), (62, 20), (0, 20))];

        return PartInHoleFiller.Fill(
            sheet with { Placements = [host, neighbour] },
            contours,
            [new PartInHoleCandidate(guest, guestContours, 1)],
            [0.0],
            20.0,
            new Aabb(10, 10, 490, 490));
    }

    [Fact]
    public void Guest_in_pocket_keeps_full_spacing_from_a_neighbour_outside_the_host()
    {
        // Susjed 9 mm od gosta: prije je prolazilo (razmak u rupi 9 vrijedio je prema SVIM komadima), sad treba puni razmak 10.
        RunPocketWithNeighbour(neighbourX: 200.0).PlacedTotal.ShouldBe(0);
    }

    [Fact]
    public void Guest_in_pocket_is_placed_when_the_neighbour_is_far_enough()
    {
        // Susjed 19 mm od gosta: puni razmak je zadovoljen, a prema domaćinu i dalje vrijedi 9 mm.
        RunPocketWithNeighbour(neighbourX: 210.0).PlacedTotal.ShouldBe(1);
    }
}
