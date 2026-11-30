using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>„Domaćin prvi": okvir s velikom rupom + komadi koji u nju stanu = jedan kruti blok za NFP.</summary>
public sealed class HostBlocksTests
{
    private static readonly double[] AllRotations = [0.0, 90.0, 180.0, 270.0];

    private static Contour Rect(int index, double x0, double y0, double x1, double y1, ContourKind kind)
    {
        Point2[] pts = [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];
        var segments = new List<ISegment>();
        for (var i = 0; i < pts.Length; i++)
        {
            segments.Add(new LineSeg(pts[i], pts[(i + 1) % pts.Length]));
        }

        return new Contour(index, new Polyline2(segments), "0", kind, false);
    }

    private static (Guid Host, Guid Plate, Dictionary<Guid, IReadOnlyList<Contour>> Contours) Setup(bool withHole = true)
    {
        var host = Guid.NewGuid();
        var plate = Guid.NewGuid();
        var hostContours = withHole
            ? new List<Contour> { Rect(0, 0, 0, 300, 200, ContourKind.Outer), Rect(1, 30, 30, 270, 170, ContourKind.Hole) }
            : [Rect(0, 0, 0, 300, 200, ContourKind.Outer)];
        return (host, plate, new Dictionary<Guid, IReadOnlyList<Contour>>
        {
            [host] = hostContours,
            [plate] = [Rect(0, 0, 0, 100, 80, ContourKind.Outer)],
        });
    }

    private static PairBlocks.HostBlock? Build(Guid host, Guid plate, Dictionary<Guid, IReadOnlyList<Contour>> contours, int count = 1)
        => PairBlocks.TryHostBlock(
            host, contours, new Dictionary<Guid, int> { [plate] = count }, AllRotations, AllRotations, 10.0, 90.0, 20.0);

    [Fact]
    public void Okvir_PrimaPloceUSvojuRupu_ObrisBlokaJeLjuskaDomacina()
    {
        var (host, plate, contours) = Setup();

        var block = Build(host, plate, contours);

        block.ShouldNotBeNull();
        block.HostId.ShouldBe(host);
        block.Guests.Count.ShouldBeGreaterThanOrEqualTo(1);
        block.Guests.ShouldAllBe(g => g.PartId == plate);
        var hull = block.Hull[0].Polyline.Bounds;
        hull.Width.ShouldBe(300.0, 0.5);
        hull.Height.ShouldBe(200.0, 0.5);
    }

    [Fact]
    public void BezRupe_BlokSeNeGradi()
    {
        var (host, plate, contours) = Setup(withHole: false);

        Build(host, plate, contours).ShouldBeNull();
    }

    [Fact]
    public void Raspakiravanje_Rotacija90_GostiSuUnutarDomacinaIRezuSePrvi()
    {
        var (host, plate, contours) = Setup();
        var block = Build(host, plate, contours)!;
        var placed = new Placement
        {
            PartId = block.BlockId,
            SheetId = Guid.NewGuid(),
            RotationDegrees = 90.0,
            Position = new Point2(500.0, 100.0),
        };

        var result = PairBlocks.ExpandBlock(placed, block, contours, out var returned);

        returned.ShouldBeEmpty();
        result.Count.ShouldBe(block.Guests.Count + 1);
        result[^1].PartId.ShouldBe(host);   // domaćin zadnji: unutarnje se reže prije vanjskog
        result[^1].RotationDegrees.ShouldBe(90.0, 1e-9);
        result[^1].Position.ShouldBe(placed.Position);
        var hostBox = result[^1].BoundingBox;
        foreach (var guest in result.Take(block.Guests.Count))
        {
            guest.PartId.ShouldBe(plate);
            guest.RotationDegrees.ShouldBe((90.0 + block.Guests[0].RotationDegrees) % 360.0, 1e-9);
            guest.BoundingBox.MinX.ShouldBeGreaterThan(hostBox.MinX);
            guest.BoundingBox.MaxX.ShouldBeLessThan(hostBox.MaxX);
            guest.BoundingBox.MinY.ShouldBeGreaterThan(hostBox.MinY);
            guest.BoundingBox.MaxY.ShouldBeLessThan(hostBox.MaxY);
        }
    }

    [Fact]
    public void Raspakiravanje_Rotacija0_GostJeNaRelativnomPolozajuPomaknutomZaBlok()
    {
        var (host, plate, contours) = Setup();
        var block = Build(host, plate, contours)!;
        var placed = new Placement { PartId = block.BlockId, SheetId = Guid.NewGuid(), Position = new Point2(40.0, 25.0) };

        var result = PairBlocks.ExpandBlock(placed, block, contours, out _);

        result[0].Position.X.ShouldBe(block.Guests[0].Position.X + 40.0, 1e-9);
        result[0].Position.Y.ShouldBe(block.Guests[0].Position.Y + 25.0, 1e-9);
    }

    [Fact]
    public void ZrcaljeniBlok_VracaSamoDomacina_GostiSeVracajuUPreostalo()
    {
        var (host, plate, contours) = Setup();
        var block = Build(host, plate, contours)!;
        var placed = new Placement { PartId = block.BlockId, SheetId = Guid.NewGuid(), Mirror = MirrorMode.Horizontal };

        var result = PairBlocks.ExpandBlock(placed, block, contours, out var returned);

        result.Count.ShouldBe(1);
        result[0].PartId.ShouldBe(host);
        returned.Count.ShouldBe(block.Guests.Count);
    }

    [Fact]
    public void SamoKut0_GostSeNeRotira_AliBlokSeGradi()
    {
        var (host, plate, contours) = Setup();

        var block = PairBlocks.TryHostBlock(
            host, contours, new Dictionary<Guid, int> { [plate] = 1 }, [0.0], [0.0], 10.0, 90.0, 20.0);

        block.ShouldNotBeNull();
        block.Guests.ShouldAllBe(g => Math.Abs(g.RotationDegrees) < 1e-9);
    }

    [Fact]
    public void KutoviBezZatvaranja_GostSeNeSmijeRotiratiIzvanDopustenih()
    {
        var (host, plate, contours) = Setup();

        // Dopušteni kutovi lima {0, 180}: gost zakrenut za 90° dao bi θ + 90° koji nije dopušten.
        var block = PairBlocks.TryHostBlock(
            host, contours, new Dictionary<Guid, int> { [plate] = 1 }, AllRotations, [0.0, 180.0], 10.0, 90.0, 20.0);

        block.ShouldNotBeNull();
        block.Guests.ShouldAllBe(g => Math.Abs(g.RotationDegrees) < 1e-9 || Math.Abs(g.RotationDegrees - 180.0) < 1e-9);
    }
}
