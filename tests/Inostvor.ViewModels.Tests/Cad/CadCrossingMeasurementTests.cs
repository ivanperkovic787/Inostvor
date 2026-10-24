using System.Diagnostics;
using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Izrez 8b — MJERENJE (bez pragova): trosak Crossing odabira po stvarnoj geometriji na grunfu. Ponavlja korake iz
/// <c>CadViewerViewModel.RefineCrossing</c> (predodabir po boxu + Touches nad konturom iz scene) uz brojanje kandidata,
/// segmenata u kandidatima koje je trebalo provjeriti (gornja granica pregledanih segmenata) i razlike u rezultatu.
/// </summary>
public sealed class CadCrossingMeasurementTests(ITestOutputHelper output)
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
    public void Mjerenje_Crossing_PoBoxuNaspramStvarneGeometrije(string file)
    {
        var read = CadDxfReader.Read(TestData("ByVendor", file));
        read.Success.ShouldBeTrue(read.Error);
        var doc = read.Document!;
        var scene = CadSceneBuilder.Build(doc).Scene;
        var all = scene.Bounds;

        // Najveca kontura po povrsini boxa i sredina njezina boxa — "mali prozor unutar velike konture"
        var big = scene.Contours.OrderByDescending(c => c.Bounds.Width * c.Bounds.Height).First();
        var centre = big.Bounds.Center;
        var small = 0.01 * Math.Max(all.Width, all.Height);

        var windows = new (string Name, CadBounds Window)[]
        {
            ("mali prozor (1 %) u sredini najvece konture", new CadBounds(centre.X - small, centre.Y - small, centre.X + small, centre.Y + small)),
            ("uobicajeni (10 % sirine crteza)", Around(all, 0.10)),
            ("veliki (50 % sirine crteza)", Around(all, 0.50)),
        };

        output.WriteLine($"=== {file}: entiteta {doc.Entities.Count}, kontura {scene.Contours.Count}, segmenata {scene.SegmentCount}");
        output.WriteLine($"    najveca kontura #{big.Id}: segmenata {big.Polyline.Count}, box {big.Bounds.Width:0.#} x {big.Bounds.Height:0.#}");

        foreach (var (name, w) in windows)
        {
            var band = new Aabb(w.MinX, w.MinY, w.MaxX, w.MaxY);
            IReadOnlyList<CadEntity> byBox = [];
            var tBox = Median(() => byBox = CadHitTester.PickWindow(doc, w, crossing: true));

            List<CadEntity> refined = [];
            var needTest = 0;
            long segmentsInCandidates = 0;
            var tRefine = Median(() =>
            {
                var contours = new Dictionary<int, Contour>(scene.Contours.Count);
                foreach (var c in scene.Contours)
                {
                    contours[c.Id] = c;
                }

                var result = new List<CadEntity>(byBox.Count);
                needTest = 0;
                segmentsInCandidates = 0;
                foreach (var e in byBox)
                {
                    if (w.Contains(e.Bounds) || !contours.TryGetValue(e.Id, out var found))
                    {
                        result.Add(e);
                        continue;
                    }

                    needTest++;
                    segmentsInCandidates += found.Polyline.Count;
                    if (ContourSelection.Touches(found, band))
                    {
                        result.Add(e);
                    }
                }

                refined = result;
            });

            output.WriteLine($"  {name}");
            output.WriteLine($"     po boxu (PickWindow, danas):  {byBox.Count,5} entiteta, {tBox,7:0.00} ms");
            output.WriteLine($"     predodabir + stvarna geometrija: {refined.Count,5} entiteta, {tBox + tRefine,7:0.00} ms (od toga provjera {tRefine:0.00} ms)");
            output.WriteLine($"     kandidata koje je trebalo provjeriti {needTest}, njihovih segmenata (gornja granica pregledanih) {segmentsInCandidates}");
            output.WriteLine($"     lazno pozitivnih uklonjeno {byBox.Count - refined.Count}");
        }
    }

    private static CadBounds Around(Aabb all, double fraction)
    {
        var half = fraction * Math.Max(all.Width, all.Height) / 2.0;
        var c = all.Center;
        return new CadBounds(c.X - half, c.Y - half, c.X + half, c.Y + half);
    }
}
