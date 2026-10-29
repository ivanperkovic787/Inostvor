using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Shouldly;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>Izrez 7a: <see cref="RenderScene.WithSelection"/> dijeli geometriju i indeks, mijenja samo odabir i okvir.</summary>
public sealed class RenderSceneWithSelectionTests
{
    private static RenderScene Build(out IReadOnlyList<Contour> contours)
    {
        static LineSeg[] Square(double x, double y, double s) =>
        [
            new(new Point2(x, y), new Point2(x + s, y)),
            new(new Point2(x + s, y), new Point2(x + s, y + s)),
            new(new Point2(x + s, y + s), new Point2(x, y + s)),
            new(new Point2(x, y + s), new Point2(x, y)),
        ];

        var entities = new[]
        {
            new ImportedEntity(Square(0, 0, 100), "0", "TEST", null),
            new ImportedEntity(Square(30, 30, 40), "0", "TEST", null),
            new ImportedEntity(Square(200, 0, 50), "0", "TEST", null),
        };
        contours = new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
        return new RenderScene(contours, [], [contours[2].Id])
        {
            Sheet = new Aabb(-10, -10, 400, 300),
            CutBounds = new Aabb(0, 0, 250, 100),
        };
    }

    private static List<SceneSegment> Query(RenderScene scene, Aabb box)
    {
        var results = new List<SceneSegment>();
        scene.QueryVisible(box, results);
        return results;
    }

    [Fact]
    public void DijeliGeometrijuIIndeks_BezNovihSegmenata()
    {
        var scene = Build(out var contours);
        var next = scene.WithSelection([contours[0].Id], null);

        next.ShouldNotBeSameAs(scene);
        next.Segments.ShouldBeSameAs(scene.Segments);
        next.Contours.ShouldBeSameAs(scene.Contours);
        next.Issues.ShouldBeSameAs(scene.Issues);
        next.SegmentCount.ShouldBe(scene.SegmentCount);
        next.Bounds.ShouldBe(scene.Bounds);
    }

    [Fact]
    public void QueryVisible_DajeIsteRezultate()
    {
        var scene = Build(out var contours);
        var next = scene.WithSelection([contours[1].Id], null);

        foreach (var box in new[] { new Aabb(0, 0, 100, 100), new Aabb(25, 25, 75, 75), new Aabb(190, -5, 260, 60), new Aabb(1000, 1000, 1100, 1100) })
        {
            var a = Query(scene, box);
            var b = Query(next, box);
            b.Count.ShouldBe(a.Count);
            foreach (var seg in b)
            {
                a.ShouldContain(x => ReferenceEquals(x, seg));
            }
        }
    }

    [Fact]
    public void NoviOdabirIOkvir_IzvornaScenaNepromijenjena()
    {
        var scene = Build(out var contours);
        var rect = new SceneSelectionRect(new Aabb(0, 0, 10, 10), true);
        var next = scene.WithSelection([contours[0].Id, contours[1].Id], rect);

        next.IsContourSelected(contours[0].Id).ShouldBeTrue();
        next.IsContourSelected(contours[1].Id).ShouldBeTrue();
        next.IsContourSelected(contours[2].Id).ShouldBeFalse();
        next.SelectionRect.ShouldBe(rect);

        scene.SelectedContourIds.ShouldBeEmpty();
        scene.SelectionRect.ShouldBeNull();
    }

    [Fact]
    public void PrenosiLimGabaritIskljucenja()
    {
        var scene = Build(out var contours);
        var next = scene.WithSelection([], null);

        next.Sheet.ShouldBe(scene.Sheet);
        next.CutBounds.ShouldBe(scene.CutBounds);
        next.FillGroups.ShouldBeSameAs(scene.FillGroups);
        next.IsExcluded(contours[2].Id).ShouldBeTrue();
        next.IsExcluded(contours[0].Id).ShouldBeFalse();
        next.ExcludedContours.Count.ShouldBe(scene.ExcludedContours.Count);
    }

    [Fact]
    public void OdabirPrezivljavaPregledIPrikaz()
    {
        var scene = Build(out var contours).WithSelection([contours[0].Id], null);

        var withPreview = scene.WithPreview([new ScenePreviewPath([new Point2(0, 0), new Point2(1, 1)])]);
        var withDisplay = withPreview.WithDisplay(10, true);

        withPreview.IsContourSelected(contours[0].Id).ShouldBeTrue();
        withDisplay.IsContourSelected(contours[0].Id).ShouldBeTrue();
    }

    [Fact]
    public void Null_Odabir_BacaIznimku()
    {
        Should.Throw<ArgumentNullException>(() => RenderScene.Empty.WithSelection(null!, null));
    }
}
