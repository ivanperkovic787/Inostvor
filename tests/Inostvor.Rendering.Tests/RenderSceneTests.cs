using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Shouldly;
using Xunit;

namespace Inostvor.Rendering.Tests;

public sealed class RenderSceneTests
{
    private static RenderScene Scene()
    {
        // Ista geometrija kao CAM: konture iz stvarnog ContourBuildera/Classifiera.
        var builder = new ContourBuilder();
        var classifier = new ContourClassifier();
        var entities = new[]
        {
            new ImportedEntity(
            [
                new LineSeg(new Point2(0, 0), new Point2(100, 0)),
                new LineSeg(new Point2(100, 0), new Point2(100, 50)),
                new LineSeg(new Point2(100, 50), new Point2(0, 50)),
                new LineSeg(new Point2(0, 50), new Point2(0, 0)),
            ], "0", "TEST", null),
            new ImportedEntity([new ArcSeg(new Point2(500, 500), 10, 0, Math.Tau)], "0", "TEST", null),
        };
        var contours = classifier.Classify(builder.Build(entities, ContourBuildSettings.Default).Contours);
        return new RenderScene(contours, []);
    }

    [Fact]
    public void IzostavljeneKonture_PoInstanci_NeMijesajuIsteIdeveRazlicitihKomada()
    {
        // Nesting lim: dva komada, oba imaju konturu Id 2. Izostavljena je samo ona prvog komada.
        static Contour Rupa(double x0) => new(2, new Polyline2(
        [
            new LineSeg(new Point2(x0, 0), new Point2(x0 + 5, 0)),
            new LineSeg(new Point2(x0 + 5, 0), new Point2(x0 + 5, 5)),
            new LineSeg(new Point2(x0 + 5, 5), new Point2(x0, 5)),
            new LineSeg(new Point2(x0, 5), new Point2(x0, 0)),
        ]), "0", ContourKind.Hole, false);

        var prvi = Rupa(0);
        var drugi = Rupa(50);
        var scene = new RenderScene([prvi, drugi], []) { ExcludedContours = [prvi] };

        scene.IsExcluded(prvi).ShouldBeTrue();
        scene.IsExcluded(drugi).ShouldBeFalse("isti Id, drugi komad — ne smije se pomiješati");
        scene.IsExcluded(2).ShouldBeFalse("skup po Id-u je prazan");
    }

    [Fact]
    public void IzostavljeneKonture_PoIdu_JedanDio()
    {
        var scene = new RenderScene(Scene().Contours, [], [Scene().Contours[0].Id]);
        scene.IsExcluded(scene.Contours[0]).ShouldBeTrue();
    }

    [Fact]
    public void Bounds_ObuhvacajuSvuGeometriju()
    {
        var scene = Scene();
        scene.Bounds.Contains(new Point2(0, 0), 1e-9).ShouldBeTrue();
        scene.Bounds.Contains(new Point2(510, 510), 1e-9).ShouldBeTrue();
        scene.SegmentCount.ShouldBe(5);
    }

    /// <summary>
    /// Korak B: gabarit reza je PRIJENOS, ne izračun — scena ga nosi takav kakav je dobila i ne dira ga.
    /// </summary>
    [Fact]
    public void CutBounds_ScenaGaSamoPrenosi()
    {
        var cut = new Aabb(-15, 20, 115, 80);

        var scene = new RenderScene([], []) { CutBounds = cut };

        scene.CutBounds.ShouldBe(cut);
    }

    /// <summary>
    /// Gabarit reza NE ULAZI u <c>Bounds</c>. Bounds hrani Zoom Extents, a gabarit je izveden iz iste
    /// geometrije koja je već u sceni — da ulazi, pogled bi se preslagivao na svaku promjenu rasporeda, što je
    /// bolest koju je N2b-2 već jednom liječio.
    /// </summary>
    [Fact]
    public void CutBounds_NeUlaziUBounds()
    {
        var bezGabarita = Scene().Bounds;

        var sGabaritom = new RenderScene(Scene().Contours, [])
        {
            CutBounds = new Aabb(-5000, -5000, 5000, 5000),   // daleko izvan scene
        };

        sGabaritom.Bounds.ShouldBe(bezGabarita);
    }

    /// <summary>Bez putanje nema gabarita — prazna scena ne izmišlja okvir.</summary>
    [Fact]
    public void CutBounds_PoZadanomNemaGabarita()
        => Scene().CutBounds.ShouldBeNull();

    [Fact]
    public void QueryVisible_VracaSamoSegmenteUProzoru()
    {
        var scene = Scene();
        var results = new List<SceneSegment>();

        scene.QueryVisible(new Aabb(-10, -10, 120, 60), results);

        results.Count.ShouldBe(4); // samo pravokutnik; krug je na (500, 500)
        results.All(s => s.Contour.Layer == "0").ShouldBeTrue();
    }

    [Fact]
    public void QueryVisible_PrazanProzor_NistaNeVraca()
    {
        var scene = Scene();
        var results = new List<SceneSegment>();

        scene.QueryVisible(new Aabb(2000, 2000, 2100, 2100), results);

        results.ShouldBeEmpty();
    }

    [Fact]
    public void PraznaScena_ValjaneGranice()
    {
        RenderScene.Empty.SegmentCount.ShouldBe(0);
        RenderScene.Empty.Bounds.Width.ShouldBeGreaterThan(0);
    }
}
