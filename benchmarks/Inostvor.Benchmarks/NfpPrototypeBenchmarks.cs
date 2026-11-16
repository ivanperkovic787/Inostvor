using BenchmarkDotNet.Attributes;
using Inostvor.Cam.Offset;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Benchmarks;

/// <summary>NFP: Clipper blokovi vs konvolucija na konkavnim obrisima (~60 i ~150 vrhova).</summary>
[MemoryDiagnoser]
public class NfpPrototypeBenchmarks
{
    private List<Point2> _a = [];
    private List<Point2> _b = [];

    [Params(60, 150)]
    public int Vertices { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _a = Wavy(Vertices, 40, 0.0);
        _b = Wavy(Vertices, 30, 0.7);
    }

    private static List<Point2> Wavy(int n, double radius, double phase)
    {
        var r = new List<Point2>(n);
        for (var i = 0; i < n; i++)
        {
            var t = 2 * Math.PI * i / n;
            var rad = radius * (1 + (0.25 * Math.Sin((7 * t) + phase)));
            r.Add(new Point2(Math.Round(rad * Math.Cos(t), 3), Math.Round(rad * Math.Sin(t), 3)));
        }

        return r;
    }

    [Benchmark(Baseline = true)]
    public int Blocks() => ClipperAdapter.MinkowskiDiffBlocks(_b, _a).Count;

    [Benchmark]
    public int Convolution() => ClipperAdapter.MinkowskiDiffConvolutionOuter(_b, _a, out _)?.Count ?? -1;
}
