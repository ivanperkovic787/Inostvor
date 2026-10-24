using System.Diagnostics;
using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// Izrez 9a (analiza) — SAMO MJERENJE, bez promjene produkcijskog koda: trajanje faza otvaranja CAD datoteke koje
/// danas sve idu na UI niti (<c>OnCadOpenClick</c> poziva <c>CadViewer.Open</c> nakon <c>await</c> pickera, tj. na UI
/// niti): citanje DXF-a, izgradnja scene (tesselacija + SceneSegmenti + AabbTree), te "ostatak" (obavijesti,
/// postavljanje u VM i viewport). Uz to provjera da se citanje + izgradnja mogu izvoditi paralelno na vise niti s
/// jednakim rezultatom (nema dijeljenog promjenjivog stanja).
/// </summary>
public sealed class CadOpenPhaseMeasurementTests(ITestOutputHelper output)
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

    private sealed class PreloadedLoader(CadDocument doc) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => new(doc, null);
    }

    private static double Time(Action action)
    {
        var sw = Stopwatch.StartNew();
        action();
        sw.Stop();
        return sw.Elapsed.TotalMilliseconds;
    }

    private static double Median(Action action, int runs = 5)
    {
        var times = new List<double>();
        for (var i = 0; i < runs; i++)
        {
            times.Add(Time(action));
        }

        times.Sort();
        return times[runs / 2];
    }

    [Theory]
    [InlineData("sub_93x51.dxf")]
    [InlineData("grunf_boljenesto_700x850.dxf")]
    public async Task Mjerenje_FazeOtvaranja(string file)
    {
        var path = TestData("ByVendor", file);
        var loader = new DxfCadDocumentLoader();

        // Hladno (prvi poziv u procesu za tu fazu; ukljucuje JIT) i toplo (medijan 5)
        CadLoadResult loaded = null!;
        var loadCold = Time(() => loaded = loader.Load(path));
        loaded.Succeeded.ShouldBeTrue(loaded.Error);
        var doc = loaded.Document!;
        var loadWarm = Median(() => _ = loader.Load(path));

        CadSceneResult built = null!;
        var buildCold = Time(() => built = CadSceneBuilder.Build(doc));
        var buildWarm = Median(() => _ = CadSceneBuilder.Build(doc));

        var contours = built.Scene.Contours;
        var sceneCtorWarm = Median(() => _ = new Inostvor.Rendering.Scene.RenderScene(contours, []));

        // Cijeli VM.Open s pravim loaderom (kao danas na UI niti) i s vec ucitanim dokumentom (bez citanja)
        var vmReal = new CadViewerViewModel(loader);
        var openRealCold = Time(() => vmReal.Open(path));
        var openRealWarm = Median(() => vmReal.Open(path));
        var vmPre = new CadViewerViewModel(new PreloadedLoader(doc));
        var openPreWarm = Median(() => vmPre.Open(path));

        // Paralelno citanje + izgradnja (4 niti): isti rezultat, bez iznimki
        var results = Enumerable.Range(0, 4)
            .Select(_ => Task.Run(() =>
            {
                var r = new DxfCadDocumentLoader().Load(path);
                var b = CadSceneBuilder.Build(r.Document!);
                return (b.DrawnEntities, b.SkippedDegenerate, b.Scene.SegmentCount, r.Document!.Entities.Count);
            }))
            .ToArray();
        var parallel = await Task.WhenAll(results);
        var distinct = parallel.Distinct().Count();

        output.WriteLine($"=== {file}: entiteta {doc.Entities.Count}, kontura {built.DrawnEntities}, segmenata {built.Scene.SegmentCount}");
        output.WriteLine($"  citanje DXF-a (loader.Load)                     hladno {loadCold,7:0.0} ms   toplo {loadWarm,7:0.0} ms");
        output.WriteLine($"  izgradnja scene (CadSceneBuilder.Build)         hladno {buildCold,7:0.0} ms   toplo {buildWarm,7:0.0} ms");
        output.WriteLine($"     od toga samo new RenderScene (segm.+AabbTree)                  toplo {sceneCtorWarm,7:0.0} ms");
        output.WriteLine($"  VM.Open s pravim loaderom (sve na jednoj niti)  hladno {openRealCold,7:0.0} ms   toplo {openRealWarm,7:0.0} ms");
        output.WriteLine($"  VM.Open s vec ucitanim dokumentom (bez citanja)                toplo {openPreWarm,7:0.0} ms");
        output.WriteLine($"     => ostatak izvan citanja i Build-a (obavijesti, VM, viewport)  ~{Math.Max(0.0, openPreWarm - buildWarm),5:0.0} ms");
        output.WriteLine($"  paralelno 4 niti (citanje + izgradnja): razlicitih rezultata {distinct} (ocekivano 1)");
        distinct.ShouldBe(1);
    }
}
