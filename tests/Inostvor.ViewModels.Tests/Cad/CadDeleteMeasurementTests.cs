using System.Diagnostics;
using Inostvor.Cad;
using Inostvor.Cad.Dxf;
using Inostvor.Kernel.Primitives;
using Inostvor.ViewModels.Cad;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.ViewModels.Tests;

/// <summary>
/// MJERENJE (bez pragova, bez promjene ponasanja): trosak ponovne izgradnje scene i cijele naredbe brisanja na velikim crtezima.
/// Vremena se samo ISPISUJU (medijan, minimum, maksimum u ms; 1 zagrijavanje + 7 ponavljanja); prihvatljivost ocjenjuje vlasnik.
/// NE mjeri Skia iscrtavanje na UI niti (to se procjenjuje rucno). Svako ponavljanje brise na SVJEZOJ kopiji dokumenta.
/// </summary>
public sealed class CadDeleteMeasurementTests(ITestOutputHelper output)
{
    private const int Runs = 7;

    private sealed class FuncLoader(Func<string, CadLoadResult> load) : ICadDocumentLoader
    {
        public CadLoadResult Load(string path) => load(path);
    }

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

    /// <summary>Svjeza, cista kopija geometrije (slojevi + entiteti) da svako ponavljanje brise na netaknutom dokumentu.</summary>
    private static CadDocument Clone(CadDocument source)
    {
        var copy = new CadDocument(source.SourcePath);
        foreach (var layer in source.Layers)
        {
            copy.AddLayer(layer);
        }

        foreach (var entity in source.Entities)
        {
            copy.Add(entity);
        }

        copy.MarkSaved(copy.Revision);
        return copy;
    }

    private static (double Median, double Min, double Max) Stats(List<double> times)
    {
        times.Sort();
        return (times[times.Count / 2], times[0], times[^1]);
    }

    private static (double Median, double Min, double Max) Time(Action action)
    {
        action(); // zagrijavanje (JIT)
        var times = new List<double>();
        for (var i = 0; i < Runs; i++)
        {
            var sw = Stopwatch.StartNew();
            action();
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
        }

        return Stats(times);
    }

    private static string Fmt((double Median, double Min, double Max) s)
        => FormattableString.Invariant($"medijan {s.Median:0.00} ms (min {s.Min:0.00}, max {s.Max:0.00})");

    private static CadViewerViewModel OpenClone(CadDocument source)
    {
        var vm = new CadViewerViewModel(new FuncLoader(_ => new CadLoadResult(Clone(source), null)));
        vm.Open("x.dxf");
        vm.Viewport.SetViewportSize(1920, 1080);
        vm.Fit();
        return vm;
    }

    /// <summary>Vrijeme JEDNE naredbe brisanja (od poziva do kraja ponovne izgradnje scene i pushanja u viewport) na svjezoj kopiji.</summary>
    private static ((double Median, double Min, double Max) Stats, int Selected, int Remaining) TimeDelete(CadDocument source, bool all)
    {
        var times = new List<double>();
        var selected = 0;
        var remaining = 0;
        for (var i = 0; i < Runs + 1; i++) // prvi prolaz je zagrijavanje i ne ulazi u statistiku
        {
            var vm = OpenClone(source);
            if (all)
            {
                vm.SelectAll();
            }
            else
            {
                var line = vm.Document!.Entities.OfType<CadLine>().First();
                vm.PointerPressed(new Point2(line.Start.X, line.Start.Y), ctrl: false, shift: false);
                vm.PointerReleased(new Point2(line.Start.X, line.Start.Y));
            }

            selected = vm.SelectedCount;
            selected.ShouldBeGreaterThan(0, "preduvjet mjerenja: odabran je barem jedan entitet");
            var before = vm.Document!.Entities.Count;

            var sw = Stopwatch.StartNew();
            vm.DeleteRequested();
            sw.Stop();

            remaining = vm.Document.Entities.Count;
            remaining.ShouldBe(before - selected);
            if (i > 0)
            {
                times.Add(sw.Elapsed.TotalMilliseconds);
            }
        }

        return (Stats(times), selected, remaining);
    }

    [Theory]
    [InlineData("sub_93x51.dxf")]
    [InlineData("grunf_boljenesto_700x850.dxf")]
    public void Mjerenje_TrosakBrisanja_PoDijelovimaICijelojNaredbi(string file)
    {
        var read = CadDxfReader.Read(TestData("ByVendor", file));
        read.Success.ShouldBeTrue(read.Error);
        var source = read.Document!;

        var build = Time(() => _ = CadSceneBuilder.Build(source));
        var bounds = Time(() => _ = source.DrawnBounds());
        var one = TimeDelete(source, all: false);
        var all = TimeDelete(source, all: true);

        output.WriteLine($"=== {file}: entiteta {source.Entities.Count} ===");
        output.WriteLine("CadSceneBuilder.Build(dokument):   " + Fmt(build));
        output.WriteLine("DrawnBounds() (gabarit):           " + Fmt(bounds));
        output.WriteLine($"Naredba brisanja, odabrano {one.Selected} (ostaje {one.Remaining}): " + Fmt(one.Stats));
        output.WriteLine($"Naredba brisanja, odabrano {all.Selected} (ostaje {all.Remaining}): " + Fmt(all.Stats));
        output.WriteLine("Napomena: Skia iscrtavanje na UI niti nije obuhvaceno; procjenjuje se rucno.");

        source.Entities.Count.ShouldBeGreaterThan(0);
    }
}
