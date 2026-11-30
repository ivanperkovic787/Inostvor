using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Services;
using Inostvor.Kernel.Primitives;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Parovi „na preklop" (drugi komad zakrenut 180°) za iste nepravokutne komade — nalaz s probe (trokutasta rebra).</summary>
public sealed class PairBlocksTests
{
    private static readonly double[] AllRotations = [0.0, 90.0, 180.0, 270.0];
    private static readonly double[] NoHalfTurn = [0.0, 90.0];

    private static Contour Outer(params Point2[] pts)
    {
        var segments = new List<ISegment>();
        for (var i = 0; i < pts.Length; i++)
        {
            segments.Add(new LineSeg(pts[i], pts[(i + 1) % pts.Length]));
        }

        return new Contour(0, new Polyline2(segments), "0", ContourKind.Outer, false);
    }

    private static Dictionary<(Guid, double), Aabb> Bounds(Guid id, IReadOnlyList<Contour> contours, IEnumerable<double> rotations)
        => rotations.ToDictionary(
            k => (id, k),
            k => PlacementOrientation.Bounds(new Placement { PartId = id, SheetId = Guid.Empty, RotationDegrees = k }, contours)!.Value);

    private static List<Point2> Corners(Placement p, Contour c)
    {
        var t = new PlacementTransform(p);
        return c.Polyline.Select(s => t.Apply(s).StartPoint).ToList();
    }

    private static bool StrictlyInside(List<Point2> tri, Point2 q)
    {
        static double Cross(Point2 a, Point2 b, Point2 c) => ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));
        double d1 = Cross(tri[0], tri[1], q), d2 = Cross(tri[1], tri[2], q), d3 = Cross(tri[2], tri[0], q);
        return (d1 > 1e-6 && d2 > 1e-6 && d3 > 1e-6) || (d1 < -1e-6 && d2 < -1e-6 && d3 < -1e-6);
    }

    [Fact]
    public void TrokutastaRebra_SlazuSeUParove_Zakrenute180_BezPreklapanja()
    {
        var id = Guid.NewGuid();
        IReadOnlyList<Contour> rebro = [Outer(new(0, 0), new(100, 0), new(0, 100))];
        var usable = new Aabb(0, 0, 1000, 1000);
        var placements = PairBlocks.Build(
            Guid.NewGuid(), usable, 5.0, 0.0, [new RemainingPart(id, 4)],
            new Dictionary<Guid, IReadOnlyList<Contour>> { [id] = rebro },
            Bounds(id, rebro, AllRotations), AllRotations);

        placements.Count.ShouldBe(4);
        placements.Select(p => p.RotationDegrees).Distinct().Count().ShouldBe(2);
        var rots = placements.Select(p => p.RotationDegrees).Distinct().OrderBy(r => r).ToList();
        (rots[1] - rots[0]).ShouldBe(180.0, 1e-9);

        // Par zauzima bitno manje od dva samostalna okvira (100 × 100 svaki).
        var first = placements.Take(2).Select(p => p.BoundingBox).ToList();
        var union = first[0].Union(first[1]);
        (union.Width * union.Height).ShouldBeLessThan(0.85 * 2 * 100 * 100);

        // Nijedan vrh jednog trokuta nije unutar drugog (stvarni metal se ne preklapa).
        var tris = placements.Select(p => Corners(p, rebro[0])).ToList();
        for (var i = 0; i < tris.Count; i++)
        {
            for (var j = 0; j < tris.Count; j++)
            {
                if (i != j)
                {
                    tris[j].ShouldAllBe(v => !StrictlyInside(tris[i], v));
                }
            }
        }

        placements.Select(p => p.BoundingBox).ShouldAllBe(b => b.MinX >= -1e-6 && b.MinY >= -1e-6 && b.MaxX <= 1000 + 1e-6);
    }

    [Fact]
    public void Kutovi_ZatvoreniNaPolaOkreta()
    {
        PairBlocks.ClosedUnderHalfTurn([0.0, 180.0]).ShouldBeTrue();
        PairBlocks.ClosedUnderHalfTurn(AllRotations).ShouldBeTrue();
        PairBlocks.ClosedUnderHalfTurn([0.0, 90.0, 180.0]).ShouldBeFalse();
        PairBlocks.ClosedUnderHalfTurn(NoHalfTurn).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(90.0)]
    [InlineData(180.0)]
    [InlineData(270.0)]
    public void Paket_TrokutaPoHipotenuzi_RaspakiraSeUDvaKomadaUnutarLjuske_BezPreklapanja(double theta)
    {
        var id = Guid.NewGuid();
        IReadOnlyList<Contour> rebro = [Outer(new(0, 0), new(100, 0), new(0, 100))];
        var paket = PairBlocks.TryPackage(id, rebro, Bounds(id, rebro, AllRotations), AllRotations, 5.0).ShouldNotBeNull();

        // Ljuska para je bitno manja od dva samostalna okvira (100 × 100 svaki) — par leži hipotenuza uz hipotenuzu.
        var ljuska = paket.Hull[0].Polyline.Bounds;
        (ljuska.Width * ljuska.Height).ShouldBeLessThan(0.85 * 2 * 100 * 100);

        var smjesten = new Placement { PartId = paket.PackageId, SheetId = Guid.Empty, RotationDegrees = theta, Position = new Point2(500, 400) };
        var (a, b) = PairBlocks.Expand(smjesten, paket, rebro);

        a.RotationDegrees.ShouldBe(theta, 1e-9);
        ((b.RotationDegrees - a.RotationDegrees + 360.0) % 360.0).ShouldBe(180.0, 1e-9);
        var ta = Corners(a, rebro[0]);
        var tb = Corners(b, rebro[0]);
        tb.ShouldAllBe(v => !StrictlyInside(ta, v));
        ta.ShouldAllBe(v => !StrictlyInside(tb, v));

        // Svi vrhovi oba komada leže unutar (ili na) ljuske paketa postavljene istom transformacijom.
        var hull = new PlacementTransform(smjesten).Apply(paket.Hull[0]).Polyline.Select(s => s.StartPoint).ToList();
        foreach (var v in ta.Concat(tb))
        {
            for (var i = 0; i < hull.Count; i++)
            {
                var p = hull[i];
                var q = hull[(i + 1) % hull.Count];
                (((q.X - p.X) * (v.Y - p.Y)) - ((q.Y - p.Y) * (v.X - p.X))).ShouldBeGreaterThanOrEqualTo(-1e-6);
            }
        }

        a.BoundingBox.Width.ShouldBeGreaterThan(0);
        b.BoundingBox.Width.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Paket_NemaGaBez180IliZaPravokutnik()
    {
        var tri = Guid.NewGuid();
        var rect = Guid.NewGuid();
        IReadOnlyList<Contour> rebro = [Outer(new(0, 0), new(100, 0), new(0, 100))];
        IReadOnlyList<Contour> ploca = [Outer(new(0, 0), new(100, 0), new(100, 50), new(0, 50))];
        double[] triKuta = [0.0, 90.0, 180.0];

        PairBlocks.TryPackage(tri, rebro, Bounds(tri, rebro, triKuta), triKuta, 5.0).ShouldBeNull();
        PairBlocks.TryPackage(rect, ploca, Bounds(rect, ploca, AllRotations), AllRotations, 5.0).ShouldBeNull();
    }

    [Fact]
    public void KomadSaSupljinom_OtvoreniPrsten_NeUlaziUPaket_AliTrokutDa()
    {
        // „U" 200 × 200 s krakovima debljine 20: ispuna 28 % — šupljina vrijedi više od uštede para, pa ostaje slobodna za druge komade.
        var u = Guid.NewGuid();
        var tri = Guid.NewGuid();
        IReadOnlyList<Contour> oblikU =
        [
            Outer(new(0, 0), new(200, 0), new(200, 200), new(180, 200), new(180, 20), new(20, 20), new(20, 200), new(0, 200)),
        ];
        IReadOnlyList<Contour> rebro = [Outer(new(0, 0), new(100, 0), new(0, 100))];

        PairBlocks.TryPackage(u, oblikU, Bounds(u, oblikU, AllRotations), AllRotations, 5.0).ShouldBeNull();
        PairBlocks.TryPackage(tri, rebro, Bounds(tri, rebro, AllRotations), AllRotations, 5.0).ShouldNotBeNull();

        var placements = PairBlocks.Build(
            Guid.NewGuid(), new Aabb(0, 0, 1000, 1000), 5.0, 0.0, [new RemainingPart(u, 4)],
            new Dictionary<Guid, IReadOnlyList<Contour>> { [u] = oblikU },
            Bounds(u, oblikU, AllRotations), AllRotations);
        placements.ShouldBeEmpty();
    }

    [Fact]
    public void BezZaokretaZa180_IliPravokutnik_NemaParova()
    {
        var tri = Guid.NewGuid();
        var rect = Guid.NewGuid();
        IReadOnlyList<Contour> rebro = [Outer(new(0, 0), new(100, 0), new(0, 100))];
        IReadOnlyList<Contour> ploca = [Outer(new(0, 0), new(100, 0), new(100, 50), new(0, 50))];

        PairBlocks.Build(
            Guid.NewGuid(), new Aabb(0, 0, 1000, 1000), 5.0, 0.0, [new RemainingPart(tri, 4)],
            new Dictionary<Guid, IReadOnlyList<Contour>> { [tri] = rebro },
            Bounds(tri, rebro, NoHalfTurn), NoHalfTurn).ShouldBeEmpty();

        PairBlocks.Build(
            Guid.NewGuid(), new Aabb(0, 0, 1000, 1000), 5.0, 0.0, [new RemainingPart(rect, 4)],
            new Dictionary<Guid, IReadOnlyList<Contour>> { [rect] = ploca },
            Bounds(rect, ploca, AllRotations), AllRotations).ShouldBeEmpty();
    }
}
