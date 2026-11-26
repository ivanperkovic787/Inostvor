using Inostvor.Core.Model.Geometry;
using Inostvor.Core.Model.Import;
using Inostvor.Geometry.Contours;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering.Scene;
using Inostvor.Rendering.Skia;
using Inostvor.Rendering.Viewport;
using Shouldly;
using SkiaSharp;
using Xunit;

namespace Inostvor.Rendering.Tests;

/// <summary>
/// ADR-016: sirovi dio se prikazuje kao ISPUNJENA zatvorena kontura s izrezanim rupama (even-odd).
/// Pixel-test: interijer vanjske konture je ispunjen, središte rupe ostaje prozirno (pozadina).
/// </summary>
public sealed class SceneRendererFillTests
{
    private static RenderScene SquareWithHole()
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
        };
        var contours = new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
        return new RenderScene(contours, []);
    }

    [Fact]
    public void Fill_VanjskaIspunjena_RupaProzirna()
    {
        var scene = SquareWithHole();
        var camera = new Camera2D();
        camera.SetViewportSize(200, 200);
        camera.ZoomExtents(scene.Bounds);

        using var bitmap = new SKBitmap(200, 200);
        using (var canvas = new SKCanvas(bitmap))
        using (var renderer = new SceneRenderer())
        {
            renderer.Draw(canvas, camera, scene, -1, null);
        }

        // Interijer (unutar vanjske, izvan rupe) → ispunjeno (zeleni kanal osjetno iznad pozadine 0x1E).
        Sample(bitmap, camera, new Point2(10, 50)).Green.ShouldBeGreaterThan((byte)0x30);
        // Središte rupe → prozirno (pozadina).
        Sample(bitmap, camera, new Point2(50, 50)).Green.ShouldBeLessThan((byte)0x28);
    }

    /// <summary>
    /// Nesting N1: nedefinirana pozicija crta se SAMO obrisom (`ViewportLayers.Geometry`, bez `Fill`) — isti
    /// oblik, bez ispune. `ThumbnailRenderer` to postiže prosljeđivanjem slojeva ovom rendereru.
    ///
    /// Zašto baš ovaj test: da parametar slojeva postoji a ne djeluje, sličice definiranih i nedefiniranih
    /// pozicija bile bi IDENTIČNE i cijeli vizualni signal ne bi radio — a build i ostali testovi to ne bi
    /// primijetili. Ovo je jedino mjesto koje bi.
    /// </summary>
    [Fact]
    public void BezFillSloja_InterijerOstajePrazan()
    {
        var scene = SquareWithHole();
        var camera = new Camera2D();
        camera.SetViewportSize(200, 200);
        camera.ZoomExtents(scene.Bounds);

        using var bitmap = new SKBitmap(200, 200);
        using (var canvas = new SKCanvas(bitmap))
        using (var renderer = new SceneRenderer())
        {
            renderer.Layers = ViewportLayers.Geometry; // bez Fill
            renderer.Draw(canvas, camera, scene, -1, null);
        }

        // Ista točka koja je u testu iznad ISPUNJENA ovdje mora ostati pozadina.
        Sample(bitmap, camera, new Point2(10, 50)).Green.ShouldBeLessThan((byte)0x28);
    }

    /// <summary>
    /// Nesting N1: <see cref="SceneRenderer.FillOverride"/> mijenja boju ispune. Bez ovoga bi svaka
    /// pozicija ostala u zadanom tealu i „svaka pozicija svoja boja" ne bi radilo, a ništa drugo u
    /// testovima to ne bi vidjelo.
    /// </summary>
    [Fact]
    public void FillOverride_BojaIspuneSePostuje()
    {
        var scene = SquareWithHole();
        var camera = new Camera2D();
        camera.SetViewportSize(200, 200);
        camera.ZoomExtents(scene.Bounds);

        using var bitmap = new SKBitmap(200, 200);
        using (var canvas = new SKCanvas(bitmap))
        using (var renderer = new SceneRenderer())
        {
            renderer.FillOverride = new SKColor(0xFF, 0x00, 0x00); // neprozirno crvena
            renderer.Draw(canvas, camera, scene, -1, null);
        }

        var interior = Sample(bitmap, camera, new Point2(10, 50));
        interior.Red.ShouldBe((byte)0xFF);
        interior.Green.ShouldBe((byte)0x00); // zadani teal bi ovdje dao zeleni kanal — dokaz da override djeluje
    }

    /// <summary>
    /// Nesting N2b-1: ploha lima. Dvije stvari koje moraju vrijediti, a build ih ne bi primijetio:
    /// lim je SVJETLIJI od podloge (inače se obojene pozicije na njemu ne vide), i granice scene ga
    /// UKLJUČUJU — bez toga bi Zoom Extents na praznom limu pao na zamjenski (0,0,1,1) i lim bi bio
    /// izvan kadra, dakle nevidljiv iako je „nacrtan".
    /// </summary>
    [Fact]
    public void Lim_JeSvjetlijiOdPodlogeIUlaziUGraniceScene()
    {
        var scene = new RenderScene([], []) { Sheet = new Aabb(0, 0, 2000, 1000) };

        scene.Bounds.Width.ShouldBe(2000.0, 0.001);
        scene.Bounds.Height.ShouldBe(1000.0, 0.001);

        var camera = new Camera2D();
        camera.SetViewportSize(200, 200);
        camera.ZoomExtents(scene.Bounds);

        using var bitmap = new SKBitmap(200, 200);
        using (var canvas = new SKCanvas(bitmap))
        using (var renderer = new SceneRenderer())
        {
            renderer.Draw(canvas, camera, scene, -1, null);
        }

        var naLimu = Sample(bitmap, camera, new Point2(1000, 500));
        naLimu.Red.ShouldBeGreaterThan((byte)0x1E);   // podloga je 0x1E — lim MORA biti svjetliji
        naLimu.Red.ShouldBeLessThan((byte)0x50);      // ali i dalje neutralan, ne natkriljuje geometriju
    }

    /// <summary>
    /// Scena BEZ lima mora izgledati točno kao prije — sloj je uključen po zadanom, pa bi svaki trag lima
    /// ovdje značio da smo promijenili Job i Single Part prikaze koje nitko nije tražio da se mijenjaju.
    /// </summary>
    [Fact]
    public void ScenaBezLima_NemaPlohu()
    {
        var scene = SquareWithHole();  // nema Sheet
        var camera = new Camera2D();
        camera.SetViewportSize(200, 200);
        camera.ZoomExtents(scene.Bounds);

        using var bitmap = new SKBitmap(200, 200);
        using (var canvas = new SKCanvas(bitmap))
        using (var renderer = new SceneRenderer())
        {
            renderer.Layers = ViewportLayers.Sheet; // SAMO sloj lima → ne smije se nacrtati ništa osim podloge
            renderer.Draw(canvas, camera, scene, -1, null);
        }

        Sample(bitmap, camera, new Point2(10, 50)).Red.ShouldBe((byte)0x1E);
    }

    private static (RenderScene Scene, int PlateId) PlateWithFarSquares(bool keepSheet)
    {
        static LineSeg[] Square(double x, double y, double s) =>
        [
            new(new Point2(x, y), new Point2(x + s, y)),
            new(new Point2(x + s, y), new Point2(x + s, y + s)),
            new(new Point2(x + s, y + s), new Point2(x, y + s)),
            new(new Point2(x, y + s), new Point2(x, y)),
        ];

        // Dva sitna kvadrata daleko lijevo/desno samo proširuju gabarit scene, da okvir „lima" stane u prikaz.
        var entities = new[]
        {
            new ImportedEntity(Square(0, 0, 100), "0", "TEST", null),
            new ImportedEntity(Square(-40, 0, 5), "0", "TEST", null),
            new ImportedEntity(Square(135, 0, 5), "0", "TEST", null),
        };
        var contours = new ContourClassifier().Classify(
            new ContourBuilder().Build(entities, ContourBuildSettings.Default).Contours);
        var plate = contours.Single(c => c.Bounds.MaxX - c.Bounds.MinX > 50);
        var scene = new RenderScene(contours, []) { KeepSheetContourIds = keepSheet ? [plate.Id] : [] };
        return (scene, plate.Id);
    }

    private static (SKColor Inside, SKColor Outside) RenderPlate(bool keepSheet)
    {
        var (scene, _) = PlateWithFarSquares(keepSheet);
        var camera = new Camera2D();
        camera.SetViewportSize(200, 200);
        camera.ZoomExtents(scene.Bounds);

        using var bitmap = new SKBitmap(200, 200);
        using (var canvas = new SKCanvas(bitmap))
        using (var renderer = new SceneRenderer())
        {
            renderer.Draw(canvas, camera, scene, -1, null);
        }

        return (Sample(bitmap, camera, new Point2(50, 50)), Sample(bitmap, camera, new Point2(-10, 50)));
    }

    /// <summary>
    /// „Zadrži lim": vanjska kontura je rub lima, a unutarnje se režu normalno — ispuna se NE mijenja (lim ispunjen,
    /// ništa izvan konture se ne boji). Razlika je samo boja obruba.
    /// </summary>
    [Fact]
    public void KeepSheet_IspunaNepromijenjena_NistaIzvanKonture()
    {
        var normal = RenderPlate(keepSheet: false);
        var sheet = RenderPlate(keepSheet: true);

        sheet.Inside.ShouldBe(normal.Inside);    // lim unutar ruba je i dalje ispunjen bojom komada
        sheet.Outside.ShouldBe(normal.Outside);  // izvan konture je pozadina (nema okvira/inverzije)
        sheet.Outside.Green.ShouldBeLessThan((byte)0x28);
    }

    [Fact]
    public void RenderScene_KeepSheet_RazlikujeBazuIIsKeepSheetVrijedi()
    {
        var (a, id) = PlateWithFarSquares(keepSheet: true);
        var (b, _) = PlateWithFarSquares(keepSheet: false);

        a.IsKeepSheet(id).ShouldBeTrue();
        b.IsKeepSheet(id).ShouldBeFalse();
        a.SameBaseAs(b).ShouldBeFalse();
    }

    private static SKColor Sample(SKBitmap bitmap, Camera2D camera, Point2 world)
    {
        var s = camera.WorldToScreen(world);
        return bitmap.GetPixel((int)s.X, (int)s.Y);
    }
}
