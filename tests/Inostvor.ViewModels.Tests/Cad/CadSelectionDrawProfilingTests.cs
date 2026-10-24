using System.Diagnostics;
using Inostvor.Cad.Dxf;
using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using Inostvor.Rendering;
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
/// Izrez 7d (faza analize) — SAMO MJERENJE, bez promjene produkcijskog koda: koliko <c>Draw</c> kosta s 0, 1 i mnogo
/// odabranih kontura kad je ukljuceno prorjedjivanje iz 7c, i gdje nastaje trosak. Overlay odabira se izolira
/// sloj-prekidacem (<c>Layers = Selection</c>), a "sto-ako" scene (samo neodabrane / samo odabrane konture) pokazuju
/// koliko bi stajao prvi prolaz bez odabranih odnosno prolaz samo s odabranima.
/// </summary>
public sealed class CadSelectionDrawProfilingTests(ITestOutputHelper output)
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

    private static double Median(Action action, int runs = 9)
    {
        action();
        var times = new List<double>();
        for (var i = 0; i < runs; i++)
        {
            var sw = Stopwatch.StartNew();
            action();
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
        }

        times.Sort();
        return times[runs / 2];
    }

    [Theory]
    [InlineData("sub_93x51.dxf")]
    [InlineData("grunf_boljenesto_700x850.dxf")]
    public void Profil_OdabirNaDraw(string file)
    {
        var read = CadDxfReader.Read(TestData("ByVendor", file));
        read.Success.ShouldBeTrue(read.Error);
        var contours = CadSceneBuilder.Build(read.Document!).Scene.Contours;
        var baseScene = new RenderScene(contours, []);

        // Skupovi odabira: nista, jedna (najveca po broju segmenata), prvih 1751, sve (Ctrl+A)
        var biggest = contours.OrderByDescending(c => c.Polyline.Count).First();
        var many = contours.Take(Math.Min(1751, contours.Count)).Select(c => c.Id).ToArray();
        var all = contours.Select(c => c.Id).ToArray();
        var sets = new (string Name, int[] Ids)[]
        {
            ("0 odabranih", []),
            ($"1 odabrana (najveca, {biggest.Polyline.Count} seg)", [biggest.Id]),
            ($"{many.Length} odabranih", many),
            ($"SVE ({all.Length}, Ctrl+A)", all),
        };

        output.WriteLine($"=== {file}: kontura {contours.Count}, segmenata {baseScene.SegmentCount}");

        using var bitmap = new SKBitmap(1920, 1080);
        using var canvas = new SKCanvas(bitmap);
        using var renderer = new SceneRenderer { DecimateSubPixel = true };

        foreach (var zoom in new[] { 1.0, 4.0 })
        {
            var camera = new Camera2D();
            camera.SetViewportSize(1920, 1080);
            camera.ZoomExtents(baseScene.Bounds);
            if (zoom > 1.0)
            {
                camera.ZoomAt(new Point2(960, 540), zoom);
            }

            output.WriteLine($"--- 1920x1080, zoom x{zoom}, DecimateSubPixel=UKLJUCENO, sve slojeve kao u aplikaciji");
            var visible = new List<SceneSegment>();
            baseScene.QueryVisible(camera.VisibleWorldBounds().Inflate(2.0 / camera.Scale), visible);

            foreach (var (name, ids) in sets)
            {
                var selected = new HashSet<int>(ids);
                var scene = baseScene.WithSelection(ids, null);
                var selVisible = visible.Count(s => selected.Contains(s.Contour.Id));
                var selSubPixel = visible.Count(s => selected.Contains(s.Contour.Id) && DisplayTessellation.IsSubPixel(s.Segment, camera.Scale));

                renderer.Layers = ViewportLayers.Fill | ViewportLayers.Geometry | ViewportLayers.Selection | ViewportLayers.Sheet
                    | ViewportLayers.Toolpath | ViewportLayers.Leads | ViewportLayers.Markers | ViewportLayers.Reference | ViewportLayers.Rules;
                var total = Median(() => renderer.Draw(canvas, camera, scene, -1, null));
                renderer.Layers = ViewportLayers.Geometry;
                var geom = Median(() => renderer.Draw(canvas, camera, scene, -1, null));
                renderer.Layers = ViewportLayers.Selection;
                var overlay = Median(() => renderer.Draw(canvas, camera, scene, -1, null));

                // Sto-ako: prvi prolaz samo za NEODABRANE konture, odnosno samo za ODABRANE (bez overlaya)
                double firstWithoutSel = double.NaN;
                double onlySel = double.NaN;
                if (ids.Length > 0 && ids.Length < contours.Count)
                {
                    var unsel = new RenderScene(contours.Where(c => !selected.Contains(c.Id)).ToList(), []);
                    var sel = new RenderScene(contours.Where(c => selected.Contains(c.Id)).ToList(), []);
                    renderer.Layers = ViewportLayers.Geometry;
                    firstWithoutSel = Median(() => renderer.Draw(canvas, camera, unsel, -1, null));
                    onlySel = Median(() => renderer.Draw(canvas, camera, sel, -1, null));
                }

                // Svjez prikaz nakon promjene odabira (WithSelection + Draw), kao u PushScene
                renderer.Layers = ViewportLayers.Fill | ViewportLayers.Geometry | ViewportLayers.Selection | ViewportLayers.Sheet;
                var afterChange = Median(() => renderer.Draw(canvas, camera, baseScene.WithSelection(ids, null), -1, null));

                output.WriteLine($"  {name}");
                output.WriteLine($"     vidljivih segmenata odabranih {selVisible} (sub-pixel {selSubPixel}) od {visible.Count}");
                output.WriteLine($"     Draw ukupno (svi slojevi)                   {total,8:0.0} ms");
                output.WriteLine($"     samo Geometry (1. prolaz, bez overlaya)     {geom,8:0.0} ms");
                output.WriteLine($"     samo Selection (overlay odabira)            {overlay,8:0.0} ms");
                output.WriteLine($"     sto-ako: Geometry samo NEODABRANE           {firstWithoutSel,8:0.0} ms");
                output.WriteLine($"     sto-ako: Geometry samo ODABRANE (norm. linija) {onlySel,5:0.0} ms");
                output.WriteLine($"     WithSelection + Draw (nova scena po frameu) {afterChange,8:0.0} ms");
            }
        }
    }
}
