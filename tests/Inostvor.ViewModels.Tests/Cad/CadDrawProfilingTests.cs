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
/// Izrez 7b — SAMO MJERENJE (bez pragova, bez promjene produkcijskog koda): gdje se trosi vrijeme u
/// <c>SceneRenderer.Draw</c> na CAD sceni. Faze se odvajaju (a) javnim <c>Layers</c> prekidacima renderera i
/// (b) ponovljenim istim koracima izvana (upit, cull/boje, WorldToScreen, DrawLine) nad istom scenom i kamerom.
/// Varijante AA/batch su SAMO "sto-ako" mikro-mjerenje na vlastitom SKPaint-u u testu; renderer se ne dira.
/// </summary>
public sealed class CadDrawProfilingTests(ITestOutputHelper output)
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
        action(); // zagrijavanje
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
    public void Profil_Draw_PoFazama(string file)
    {
        var read = CadDxfReader.Read(TestData("ByVendor", file));
        read.Success.ShouldBeTrue(read.Error);
        var built = CadSceneBuilder.Build(read.Document!);
        var contours = built.Scene.Contours;
        var baseScene = new RenderScene(contours, []);
        var manyIds = contours.Take(1751).Select(c => c.Id).ToArray();
        var selScene = baseScene.WithSelection(manyIds, null);

        output.WriteLine($"=== {file}: kontura {contours.Count}, segmenata {baseScene.SegmentCount}, bounds {baseScene.Bounds.Width:0.#} x {baseScene.Bounds.Height:0.#}");

        foreach (var (w, h) in new[] { (1920, 1080), (1280, 720) })
        {
            using var bitmap = new SKBitmap(w, h);
            using var canvas = new SKCanvas(bitmap);
            foreach (var zoom in new[] { 1.0, 4.0, 20.0 })
            {
                if (w == 1280 && zoom != 1.0)
                {
                    continue; // druga velicina prozora samo za pun pogled
                }

                var camera = new Camera2D();
                camera.SetViewportSize(w, h);
                camera.ZoomExtents(baseScene.Bounds);
                if (zoom > 1.0)
                {
                    camera.ZoomAt(new Point2(w / 2.0, h / 2.0), zoom);
                }

                using var renderer = new SceneRenderer();
                var visible = new List<SceneSegment>();
                var query = camera.VisibleWorldBounds().Inflate(2.0 / camera.Scale);
                baseScene.QueryVisible(query, visible);

                // Struktura onoga sto ulazi u crtanje
                var lines = visible.Count(s => s.Segment is LineSeg);
                var arcs = visible.Count(s => s.Segment is ArcSeg);
                var cullable = visible.Count(s => DisplayTessellation.ShouldCull(s.Contour.Kind, s.Segment, camera.Scale));
                var unclassified = visible.Count(s => s.Contour.Kind == ContourKind.Unclassified);
                var subPixel = visible.Count(s => DisplayTessellation.IsSubPixel(s.Segment, camera.Scale));
                var lenPx = visible.Select(s => Math.Sqrt((s.Segment.Bounds.Width * s.Segment.Bounds.Width) + (s.Segment.Bounds.Height * s.Segment.Bounds.Height)) * camera.Scale).OrderBy(x => x).ToArray();
                var p50 = lenPx.Length > 0 ? lenPx[lenPx.Length / 2] : 0;
                var p90 = lenPx.Length > 0 ? lenPx[(int)(lenPx.Length * 0.9)] : 0;
                var outsideView = visible.Count(s =>
                {
                    var b = s.Segment.Bounds;
                    var v = camera.VisibleWorldBounds();
                    return b.MaxX < v.MinX || b.MinX > v.MaxX || b.MaxY < v.MinY || b.MinY > v.MaxY;
                });
                var display = new DisplayTessellation();
                var primitives = 0;
                foreach (var s in visible)
                {
                    if (s.Segment is LineSeg)
                    {
                        primitives++;
                    }
                    else if (s.Segment is ArcSeg a)
                    {
                        primitives += display.GetArcPoints((s.Contour.Id << 16) | (s.SegmentIndex & 0xFFFF), a, camera.Scale).Count - 1;
                    }
                }

                // Draw po slojevima (ista scena => topao display kes)
                double DrawMs(RenderScene scene, ViewportLayers layers)
                {
                    renderer.Layers = layers;
                    return Median(() => renderer.Draw(canvas, camera, scene, -1, null));
                }

                // Izrez 7c: Draw s i bez prorjedjivanja (isti renderer, ista scena i kamera) + broj primitiva
                renderer.Layers = ViewportLayers.Geometry;
                renderer.DecimateSubPixel = false;
                var dOff = Median(() => renderer.Draw(canvas, camera, baseScene, -1, null));
                var primOffR = renderer.LastPrimitiveCount;
                renderer.DecimateSubPixel = true;
                var dOn = Median(() => renderer.Draw(canvas, camera, baseScene, -1, null));
                var primOnR = renderer.LastPrimitiveCount;
                var dOnSel = Median(() => renderer.Draw(canvas, camera, selScene, -1, null));
                renderer.DecimateSubPixel = false;

                var dNone = DrawMs(baseScene, ViewportLayers.None);
                var dGeom = DrawMs(baseScene, ViewportLayers.Geometry);
                var dFill = DrawMs(baseScene, ViewportLayers.Fill);
                var dAll = DrawMs(baseScene, ViewportLayers.Fill | ViewportLayers.Geometry | ViewportLayers.Selection | ViewportLayers.Sheet);
                var dGeomSel = DrawMs(selScene, ViewportLayers.Geometry | ViewportLayers.Selection);
                var dGeomSelOff = DrawMs(selScene, ViewportLayers.Geometry);

                // Koraci izvana (bez crtanja)
                var tQuery = Median(() =>
                {
                    visible.Clear();
                    baseScene.QueryVisible(query, visible);
                });
                visible.Clear();
                baseScene.QueryVisible(query, visible);
                var tPerItem = Median(() =>
                {
                    var n = 0;
                    foreach (var item in visible)
                    {
                        if (DisplayTessellation.ShouldCull(item.Contour.Kind, item.Segment, camera.Scale))
                        {
                            continue;
                        }

                        if (baseScene.IsExcluded(item.Contour))
                        {
                            continue;
                        }

                        n++;
                    }

                    GC.KeepAlive(n);
                });
                var tProject = Median(() =>
                {
                    double acc = 0;
                    foreach (var item in visible)
                    {
                        if (item.Segment is LineSeg l)
                        {
                            var a = camera.WorldToScreen(l.StartPoint);
                            var b = camera.WorldToScreen(l.EndPoint);
                            acc += a.X + b.Y;
                        }
                    }

                    GC.KeepAlive(acc);
                });

                // Crtanje samih primitiva istim stilom kao renderer (AA, 1.2 px), pa "sto-ako" varijante
                SKPaint Make(bool aa) => new() { IsAntialias = aa, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f, Color = new SKColor(0x80, 0x80, 0x80) };
                using var aaPaint = Make(true);
                using var noAaPaint = Make(false);
                double DrawLoop(SKPaint paint) => Median(() =>
                {
                    canvas.Clear(SKColors.Black);
                    foreach (var item in visible)
                    {
                        if (item.Segment is LineSeg l)
                        {
                            var a = camera.WorldToScreen(l.StartPoint);
                            var b = camera.WorldToScreen(l.EndPoint);
                            canvas.DrawLine((float)a.X, (float)a.Y, (float)b.X, (float)b.Y, paint);
                        }
                        else if (item.Segment is ArcSeg arc)
                        {
                            var pts = display.GetArcPoints((item.Contour.Id << 16) | (item.SegmentIndex & 0xFFFF), arc, camera.Scale);
                            var prev = camera.WorldToScreen(pts[0]);
                            for (var i = 1; i < pts.Count; i++)
                            {
                                var cur = camera.WorldToScreen(pts[i]);
                                canvas.DrawLine((float)prev.X, (float)prev.Y, (float)cur.X, (float)cur.Y, paint);
                                prev = cur;
                            }
                        }
                    }
                });
                var tDrawAa = DrawLoop(aaPaint);
                var tDrawNoAa = DrawLoop(noAaPaint);

                // Batch: sve tocke u jedan DrawPoints(Lines) (AA i bez), samo za usporedbu reda velicine
                var pointsBuf = new List<SKPoint>(primitives * 2);
                void Fill()
                {
                    pointsBuf.Clear();
                    foreach (var item in visible)
                    {
                        if (item.Segment is LineSeg l)
                        {
                            var a = camera.WorldToScreen(l.StartPoint);
                            var b = camera.WorldToScreen(l.EndPoint);
                            pointsBuf.Add(new SKPoint((float)a.X, (float)a.Y));
                            pointsBuf.Add(new SKPoint((float)b.X, (float)b.Y));
                        }
                        else if (item.Segment is ArcSeg arc)
                        {
                            var pts = display.GetArcPoints((item.Contour.Id << 16) | (item.SegmentIndex & 0xFFFF), arc, camera.Scale);
                            for (var i = 1; i < pts.Count; i++)
                            {
                                var p0 = camera.WorldToScreen(pts[i - 1]);
                                var p1 = camera.WorldToScreen(pts[i]);
                                pointsBuf.Add(new SKPoint((float)p0.X, (float)p0.Y));
                                pointsBuf.Add(new SKPoint((float)p1.X, (float)p1.Y));
                            }
                        }
                    }
                }

                double BatchLoop(SKPaint paint) => Median(() =>
                {
                    canvas.Clear(SKColors.Black);
                    Fill();
                    canvas.DrawPoints(SKPointMode.Lines, pointsBuf.ToArray(), paint);
                });
                var tBatchAa = BatchLoop(aaPaint);
                var tBatchNoAa = BatchLoop(noAaPaint);
                var tClear = Median(() => canvas.Clear(SKColors.Black));

                output.WriteLine($"--- {w}x{h}, zoom x{zoom}: scale {camera.Scale:0.###} px/mm");
                output.WriteLine($"  u upitu {visible.Count} (linija {lines}, lukova {arcs}); Unclassified {unclassified}; sub-pixel {subPixel}, od toga ShouldCull=true {cullable}; izvan prozora {outsideView}");
                output.WriteLine($"  crtanih primitiva (DrawLine poziva) {primitives}; duljina px: medijan {p50:0.00}, p90 {p90:0.00}");
                output.WriteLine($"  7c Draw Geometry, DecimateSubPixel ISKLJUCENO     {dOff,8:0.0} ms  primitiva {primOffR}");
                output.WriteLine($"  7c Draw Geometry, DecimateSubPixel UKLJUCENO      {dOn,8:0.0} ms  primitiva {primOnR}");
                output.WriteLine($"  7c Draw Geometry, UKLJUCENO, scena s 1751 odabranih {dOnSel,8:0.0} ms");
                output.WriteLine($"  Draw Layers=None (Clear + QueryVisible + buffer)  {dNone,8:0.0} ms");
                output.WriteLine($"  Draw Layers=Geometry                              {dGeom,8:0.0} ms");
                output.WriteLine($"  Draw Layers=Fill (CAD: nema Outer/Hole)           {dFill,8:0.0} ms");
                output.WriteLine($"  Draw Fill|Geometry|Selection|Sheet                {dAll,8:0.0} ms");
                output.WriteLine($"  Draw Geometry+Selection, 1751 odabranih           {dGeomSel,8:0.0} ms  (bez Selection {dGeomSelOff:0.0})");
                output.WriteLine($"  izvana: canvas.Clear                              {tClear,8:0.0} ms");
                output.WriteLine($"  izvana: QueryVisible                              {tQuery,8:0.0} ms");
                output.WriteLine($"  izvana: cull+IsExcluded po stavci                 {tPerItem,8:0.0} ms");
                output.WriteLine($"  izvana: WorldToScreen (samo linije)               {tProject,8:0.0} ms");
                output.WriteLine($"  izvana: petlja DrawLine, AA (kao renderer)        {tDrawAa,8:0.0} ms");
                output.WriteLine($"  izvana: petlja DrawLine, bez AA                   {tDrawNoAa,8:0.0} ms");
                output.WriteLine($"  sto-ako: jedan DrawPoints(Lines), AA              {tBatchAa,8:0.0} ms");
                output.WriteLine($"  sto-ako: jedan DrawPoints(Lines), bez AA          {tBatchNoAa,8:0.0} ms");
            }
        }
    }
}
