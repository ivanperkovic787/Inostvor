using Inostvor.Cad;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;

namespace Inostvor.ViewModels.Tests;

/// <summary>Umetnuti blok s mnogo članova: scena mora imati konturu za svaki član (sve kružnice niza), a BLOCK smije zamijeniti postojeći blok.</summary>
public sealed class CadInsertSceneTests
{
    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

    private static CadViewerViewModel Open(CadDocument doc)
    {
        doc.MarkSaved(doc.Revision);
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(doc, null)));
        vm.Open("a.dxf");
        vm.Viewport.SetViewportSize(1000, 1000);
        vm.Fit();
        return vm;
    }

    private static CadDocument Circles(int count)
    {
        var doc = new CadDocument("a.dxf");
        for (var i = 0; i < count; i++)
        {
            doc.Add(new CadCircle(0, "0", new CadPoint(i * 30, (i % 7) * 30), 10));
        }

        return doc;
    }

    [Fact]
    public void Scena_umetnutog_bloka_ima_konturu_za_svaki_clan()
    {
        var doc = Circles(256);
        var definition = new CadBlockDefinition("NIZ", new CadPoint(0, 0), [.. doc.Entities.Select(e => e with { Id = 0 })]);
        var target = new CadDocument("b.dxf");
        target.Add(new CadInsert(0, "0", definition, new CadPoint(0, 0)));

        var built = CadSceneBuilder.Build(target);

        built.Scene.Contours.Count.ShouldBe(256);
        built.Scene.Contours.Select(c => c.Polyline.Count).ShouldAllBe(n => n > 0);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)] // kontrola: iste kružnice BEZ bloka
    [InlineData(false, false, false)]
    public void Renderer_crta_svaku_kruznicu_umetnutog_bloka_na_pikselima(bool decimate, bool selected, bool asInsert)
    {
        var doc = Circles(256);
        var definition = new CadBlockDefinition("NIZ", new CadPoint(0, 0), [.. doc.Entities.Select(e => e with { Id = 0 })]);
        var target = asInsert ? new CadDocument("b.dxf") : doc;
        var insert = asInsert ? target.Add(new CadInsert(0, "0", definition, new CadPoint(0, 0))) : doc.Entities[0];
        var scene = CadSceneBuilder.Build(target).Scene;
        if (selected)
        {
            scene = scene.WithSelection(new[] { insert.Id }, null);
        }

        using var bitmap = new SkiaSharp.SKBitmap(1600, 900);
        using var canvas = new SkiaSharp.SKCanvas(bitmap);
        var camera = new Inostvor.Rendering.Viewport.Camera2D();
        camera.SetViewportSize(1600, 900);
        camera.ZoomExtents(scene.Bounds);
        using var renderer = new Inostvor.Rendering.Skia.SceneRenderer { DecimateSubPixel = decimate };

        renderer.Draw(canvas, camera, scene, -1, null);

        var background = bitmap.GetPixel(0, 0);
        var missing = new List<int>();
        for (var i = 0; i < 256; i++)
        {
            var p = camera.WorldToScreen(new Inostvor.Kernel.Primitives.Point2((i * 30) + 10, (i % 7) * 30));
            var found = false;
            for (var dx = -2; dx <= 2 && !found; dx++)
            {
                for (var dy = -2; dy <= 2 && !found; dy++)
                {
                    var x = (int)Math.Round(p.X) + dx;
                    var y = (int)Math.Round(p.Y) + dy;
                    found = x >= 0 && y >= 0 && x < bitmap.Width && y < bitmap.Height && bitmap.GetPixel(x, y) != background;
                }
            }

            if (!found)
            {
                missing.Add(i);
            }
        }

        var inked = 0;
        for (var x = 0; x < bitmap.Width; x += 1)
        {
            for (var y = 0; y < bitmap.Height; y += 1)
            {
                if (bitmap.GetPixel(x, y) != background)
                {
                    inked++;
                }
            }
        }

        missing.Count.ShouldBe(0, $"Nenacrtane kružnice: {missing.Count} (prve: {string.Join(",", missing.Take(8))}); obojenih piksela {inked}; kontura {scene.Contours.Count}; granice {scene.Bounds.MinX:0.#},{scene.Bounds.MinY:0.#}..{scene.Bounds.MaxX:0.#},{scene.Bounds.MaxY:0.#}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Renderer_crta_sve_konture_umetnutog_bloka(bool decimate)
    {
        var doc = Circles(256);
        var definition = new CadBlockDefinition("NIZ", new CadPoint(0, 0), [.. doc.Entities.Select(e => e with { Id = 0 })]);
        var target = new CadDocument("b.dxf");
        target.Add(new CadInsert(0, "0", definition, new CadPoint(0, 0)));
        var scene = CadSceneBuilder.Build(target).Scene;

        using var bitmap = new SkiaSharp.SKBitmap(1000, 1000);
        using var canvas = new SkiaSharp.SKCanvas(bitmap);
        var camera = new Inostvor.Rendering.Viewport.Camera2D();
        camera.SetViewportSize(1000, 1000);
        camera.ZoomExtents(scene.Bounds);
        using var renderer = new Inostvor.Rendering.Skia.SceneRenderer { DecimateSubPixel = decimate };

        renderer.Draw(canvas, camera, scene, -1, null);

        var contourCount = scene.Contours.Count;
        contourCount.ShouldBe(256);
        renderer.LastVisibleCount.ShouldBe(scene.SegmentCount);
        renderer.LastDrawnCount.ShouldBe(scene.SegmentCount);
    }

    [Fact]
    public void Clan_umetnutog_bloka_zadrzava_vlastitu_boju()
    {
        var yellow = new CadCircle(0, "0", new CadPoint(0, 0), 10) with { Color = 2 };
        var plain = new CadCircle(0, "0", new CadPoint(50, 0), 10);
        var definition = new CadBlockDefinition("B", new CadPoint(0, 0), [yellow, plain]);
        var target = new CadDocument("b.dxf");
        target.Add(new CadInsert(0, "0", definition, new CadPoint(0, 0)));

        var scene = CadSceneBuilder.Build(target).Scene;

        var yellowLayer = scene.Contours.Select(c => c.Layer).Single(l => l != "0");
        scene.LayerColors[yellowLayer].ShouldBe(Inostvor.Cad.CadAci.ToRgb(2));
        scene.Contours.Count(c => c.Layer == "0").ShouldBe(1);
    }

    [Fact]
    public void Blok_od_niza_od_256_krugova_prikazuje_svih_256()
    {
        var vm = Open(Circles(256));
        var ids = vm.Document!.Entities.Select(e => e.Id).ToList();

        vm.CreateBlock(new CadBlockDialogState { Name = "NIZ", ObjectIds = ids }).ShouldBeNull();

        vm.Document.Entities.ShouldHaveSingleItem().ShouldBeOfType<CadInsert>().Definition.Entities.Count.ShouldBe(256);
        vm.Viewport.Scene.Contours.Count.ShouldBe(256);
    }

    [Fact]
    public void CreateBlock_zamjena_azurira_postojeca_umetanja()
    {
        var vm = Open(Circles(3));
        var ids = vm.Document!.Entities.Select(e => e.Id).ToList();
        vm.CreateBlock(new CadBlockDialogState { Name = "B", ObjectIds = ids }).ShouldBeNull();
        var insert = vm.Document.Entities.ShouldHaveSingleItem().ShouldBeOfType<CadInsert>();
        insert.Definition.Entities.Count.ShouldBe(3);

        var line = vm.Document.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(5, 5)));
        var state = new CadBlockDialogState { Name = "b", ObjectIds = [line.Id], Retention = CadBlockRetention.Retain };

        vm.CreateBlock(state).ShouldNotBeNull(); // bez potvrde zamjene: i dalje odbijeno
        state.ReplaceExisting = true;
        vm.CreateBlock(state).ShouldBeNull();

        vm.Document.Entities.OfType<CadInsert>().Single().Definition.Entities.Count.ShouldBe(1);
        vm.Document.FindBlockDefinition("B").ShouldNotBeNull().Entities.Count.ShouldBe(1);
    }
}
