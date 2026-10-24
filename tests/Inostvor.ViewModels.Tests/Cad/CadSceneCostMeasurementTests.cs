using System.Diagnostics;
using Inostvor.Cad.Dxf;
using Inostvor.Kernel.Primitives;
using Inostvor.Kernel.Spatial;
using Inostvor.Rendering.Scene;
using Inostvor.Rendering.Skia;
using Inostvor.Rendering.Viewport;
using Inostvor.ViewModels.Cad;
using Shouldly;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Izrez 7 — MJERENJE (bez pragova, bez promjene ponasanja): gdje se trosi vrijeme pri promjeni odabira u CAD-u.
/// Put promjene odabira u <c>CadViewerViewModel.PushScene</c> NE zove <c>CadSceneBuilder.Build</c> (koristi se kesirani
/// <c>_built</c>); on gradi NOVI <c>RenderScene</c> iz istih kontura (segmenti + AabbTree), a renderer pri novoj sceni
/// odbacuje svoj display kes. Ovdje se mjeri svaki od tih dijelova zasebno.
/// </summary>
public sealed class CadSceneCostMeasurementTests(ITestOutputHelper output)
{
    private static string TestData(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Inostvor.sln")))
            {
                return Path.Combine(dir.FullName, "tests", "TestData", Path.Combine(parts));
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Korijen repozitorija (Inostvor.sln) nije pronadjen.");
    }

    private static (double MedianMs, long AllocKb) Measure(Action action, int runs = 7)
    {
        action(); // zagrijavanje (JIT)
        var times = new List<double>();
        var allocs = new List<long>();
        for (var i = 0; i < runs; i++)
        {
            var a0 = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            action();
            sw.Stop();
            allocs.Add(GC.GetAllocatedBytesForCurrentThread() - a0);
            times.Add(sw.Elapsed.TotalMilliseconds);
        }

        times.Sort();
        allocs.Sort();
        return (times[runs / 2], allocs[runs / 2] / 1024);
    }

    [Theory]
    [InlineData("sub_93x51.dxf")]
    [InlineData("grunf_boljenesto_700x850.dxf")]
    public void Mjerenje_TrosakPromjeneOdabira_PoDijelovima(string file)
    {
        var read = CadDxfReader.Read(TestData("ByVendor", file));
        read.Success.ShouldBeTrue(read.Error);
        var doc = read.Document!;

        CadSceneResult built = null!;
        var buildCad = Measure(() => built = CadSceneBuilder.Build(doc));
        var contours = built.Scene.Contours;
        var segmentCount = built.Scene.SegmentCount;

        // 1) stvaranje SceneSegment objekata + granice (prvi dio RenderScene konstruktora)
        List<(Aabb Box, SceneSegment Item)> items = [];
        var segments = Measure(() =>
        {
            items = new List<(Aabb Box, SceneSegment Item)>();
            foreach (var contour in contours)
            {
                for (var i = 0; i < contour.Polyline.Count; i++)
                {
                    var seg = new SceneSegment(contour, i, contour.Polyline[i]);
                    items.Add((seg.Segment.Bounds, seg));
                }
            }
        });

        // 2) izgradnja prostornog indeksa (AabbTree.Build) nad istim stavkama
        var tree = Measure(() => new AabbTree<SceneSegment>().Build(items));

        // 3) cijeli RenderScene kakav gradi PushScene: bez odabira, s 1 odabranim, s mnogo odabranih
        var sceneNone = Measure(() => _ = new RenderScene(contours, []));
        var firstId = contours[0].Id;
        var sceneOne = Measure(() => _ = new RenderScene(contours, []) { SelectedContourIds = [firstId] });
        var manyIds = contours.Take(1751).Select(c => c.Id).ToArray();
        var sceneMany = Measure(() => _ = new RenderScene(contours, []) { SelectedContourIds = manyIds });

        // 3b) izrez 7a: WithSelection nad vec izgradjenom scenom (dijeli segmente i indeks)
        var baseScene = new RenderScene(contours, []);
        var withSel = Measure(() => _ = baseScene.WithSelection([firstId], null));
        var withSelMany = Measure(() => _ = baseScene.WithSelection(manyIds, null));

        // 4) crtanje jednog framea 1920x1080: NOVA scena (prazan display kes) naspram ISTE scene (topao kes)
        var scene = new RenderScene(contours, []) { SelectedContourIds = [firstId] };
        var camera = new Camera2D();
        camera.SetViewportSize(1920, 1080);
        camera.ZoomExtents(scene.Bounds);
        using var bitmap = new SKBitmap(1920, 1080);
        using var canvas = new SKCanvas(bitmap);
        using var renderer = new SceneRenderer();
        renderer.Draw(canvas, camera, scene, -1, null); // zagrijavanje
        var drawSame = Measure(() => renderer.Draw(canvas, camera, scene, -1, null));
        var drawNewScene = Measure(() =>
        {
            var fresh = new RenderScene(contours, []) { SelectedContourIds = [firstId] };
            renderer.Draw(canvas, camera, fresh, -1, null);
        });

        output.WriteLine($"{file}: entiteta {doc.Entities.Count}; kontura {contours.Count}; segmenata scene {segmentCount}");
        output.WriteLine($"  CadSceneBuilder.Build (NE zove se pri odabiru)      {buildCad.MedianMs,8:0.0} ms  {buildCad.AllocKb,8} KB");
        output.WriteLine($"  RenderScene: SceneSegment + granice                  {segments.MedianMs,8:0.0} ms  {segments.AllocKb,8} KB");
        output.WriteLine($"  RenderScene: AabbTree.Build                          {tree.MedianMs,8:0.0} ms  {tree.AllocKb,8} KB");
        output.WriteLine($"  new RenderScene (bez odabira)                        {sceneNone.MedianMs,8:0.0} ms  {sceneNone.AllocKb,8} KB");
        output.WriteLine($"  new RenderScene (1 odabran)                          {sceneOne.MedianMs,8:0.0} ms  {sceneOne.AllocKb,8} KB");
        output.WriteLine($"  new RenderScene (1751 odabranih)                     {sceneMany.MedianMs,8:0.0} ms  {sceneMany.AllocKb,8} KB");
        output.WriteLine($"  7a WithSelection (1 odabran)                         {withSel.MedianMs,8:0.0} ms  {withSel.AllocKb,8} KB");
        output.WriteLine($"  7a WithSelection (1751 odabranih)                    {withSelMany.MedianMs,8:0.0} ms  {withSelMany.AllocKb,8} KB");
        output.WriteLine($"  Draw 1920x1080, ISTA scena (topao display kes)       {drawSame.MedianMs,8:0.0} ms  {drawSame.AllocKb,8} KB");
        var drawWithSel = Measure(() => renderer.Draw(canvas, camera, baseScene.WithSelection([firstId], null), -1, null));
        output.WriteLine($"  7a WithSelection + Draw (nakon promjene odabira)     {drawWithSel.MedianMs,8:0.0} ms  {drawWithSel.AllocKb,8} KB");
        output.WriteLine($"  new RenderScene + Draw (kao nakon promjene odabira)  {drawNewScene.MedianMs,8:0.0} ms  {drawNewScene.AllocKb,8} KB");
    }
}
