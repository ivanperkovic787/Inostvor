using System.Diagnostics;
using Serilog;

namespace Inostvor.App.Controls;

/// <summary>
/// Dijagnostika brzine pomaka miša (samo uz INOSTVOR_TRACE=1): zbraja trajanje obrade pomaka, punog crtanja scene i crtanja samo križa
/// te jednom u sekundi zapisuje sažetak u dnevnik. Bez varijable ne radi ništa.
/// </summary>
internal static class PerfProbe
{
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("INOSTVOR_TRACE") == "1";
    private static readonly string[] Names = ["hover", "scena", "križ", "model"];
    private static readonly int[] Counts = new int[4];
    private static readonly double[] Totals = new double[4];
    private static readonly double[] Maxima = new double[4];
    private static int _gc0;
    private static int _gc1;
    private static int _gc2;
    private static long _allocated;
    private static long _windowStart = Stopwatch.GetTimestamp();

    public static long Begin() => Enabled ? Stopwatch.GetTimestamp() : 0;

    private static readonly long[] FrameBytes = new long[3];

    /// <summary>Alokacija niti pri crtanju kadra po fazama (0 = pozadina/kopija scene, 1 = križ i oznake, 2 = upis u bitmapu); bez traga kad je dijagnostika isključena.</summary>
    public static long Bytes() => Enabled ? GC.GetAllocatedBytesForCurrentThread() : 0;

    public static void AddBytes(int phase, long startBytes)
    {
        if (Enabled)
        {
            FrameBytes[phase] += GC.GetAllocatedBytesForCurrentThread() - startBytes;
        }
    }

    private static int _traced;
    private static readonly HashSet<string> Seen = [];

    /// <summary>Istina dok traje obrada pomaka miša (zahtjevi za crtanje izvan nje se ne bilježe).</summary>
    public static bool InHover { get; set; }

    /// <summary>Zapisuje stog poziva prvih nekoliko zahtjeva za puno crtanje (da se vidi tko ga traži pri pomaku miša).</summary>
    public static void TraceInvalidate()
    {
        if (!Enabled || _traced >= 40)
        {
            return;
        }

        // Svaki RAZLIČIT pozivatelj (prvih 7 okvira stoga) bilježi se jednom, bez obzira dolazi li iz hovera ili ne.
        var lines = Environment.StackTrace.Split('\n');
        var key = string.Join(" <- ", lines.Skip(3).Take(7).Select(l => l.Trim()));
        if (Seen.Add(key))
        {
            _traced++;
            Log.Information("PerfProbe/Invalidate #{N} (hover={Hover}): {Key}", _traced, InHover, key);
        }
    }

    /// <summary>Kind: 0 = obrada pomaka (hover), 1 = puno crtanje scene, 2 = crtanje samo križa.</summary>
    public static void End(long start, int kind)
    {
        if (!Enabled)
        {
            return;
        }

        var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        Counts[kind]++;
        Totals[kind] += ms;
        Maxima[kind] = Math.Max(Maxima[kind], ms);

        if (Stopwatch.GetElapsedTime(_windowStart).TotalSeconds >= 1)
        {
            _windowStart = Stopwatch.GetTimestamp();
            var parts = new List<string>();
            for (var i = 0; i < Counts.Length; i++)
            {
                if (Counts[i] > 0)
                {
                    parts.Add(FormattableString.Invariant($"{Names[i]}: {Counts[i]}x, prosjek {Totals[i] / Counts[i]:F1} ms, max {Maxima[i]:F1} ms"));
                }

                Counts[i] = 0;
                Totals[i] = 0;
                Maxima[i] = 0;
            }

            var g0 = GC.CollectionCount(0);
            var g1 = GC.CollectionCount(1);
            var g2 = GC.CollectionCount(2);
            if (parts.Count > 0)
            {
                var allocated = GC.GetTotalAllocatedBytes(false);
                var allocMb = (allocated - _allocated) / 1048576.0;
                _allocated = allocated;
                parts.Add(FormattableString.Invariant($"GC g0/g1/g2: {g0 - _gc0}/{g1 - _gc1}/{g2 - _gc2}, alocirano {allocMb:F0} MB"));
                parts.Add(FormattableString.Invariant($"kadar MB (scena/križ/bitmapa): {FrameBytes[0] / 1048576.0:F0}/{FrameBytes[1] / 1048576.0:F0}/{FrameBytes[2] / 1048576.0:F0}"));
                Array.Clear(FrameBytes);
                Log.Information("PerfProbe/s: {Summary}", string.Join(" | ", parts));
            }

            _gc0 = g0;
            _gc1 = g1;
            _gc2 = g2;
        }
    }
}
