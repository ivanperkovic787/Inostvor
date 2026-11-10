using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace Inostvor.Cad;

/// <summary>
/// Privremeno mjerenje troška gradnje tekstova i razlaganja umetnutih blokova (uključuje se samo pri dijagnostici otvaranja).
/// Ne mijenja nikakav rezultat; služi da se vidi koliko poteza slova se računa i koliko je različitih (redak, font, visina) kombinacija.
/// </summary>
public static class CadBuildProfile
{
    private static long _textBuilds;
    private static long _textTicks;
    private static long _textBytes;
    private static long _lineLayouts;
    private static long _lineTicks;
    private static long _lineBytes;
    private static long _lineCacheHits;
    private static long _insertBuilds;
    private static long _insertTicks;
    private static long _insertBytes;
    private static ConcurrentDictionary<(string Line, string Family, double Height), int> _lineKeys = new();

    [ThreadStatic]
    private static int _insertDepth;

    public static bool Enabled { get; set; }

    public static void Reset()
    {
        _textBuilds = _textTicks = _textBytes = _lineLayouts = _lineTicks = _lineBytes = _lineCacheHits = _insertBuilds = _insertTicks = _insertBytes = 0;
        _lineKeys = new();
    }

    internal readonly record struct Mark(long Ticks, long Bytes);

    internal static Mark Begin() => Enabled ? new Mark(Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread()) : default;

    internal static void EndText(Mark mark)
    {
        if (Enabled)
        {
            Interlocked.Increment(ref _textBuilds);
            Interlocked.Add(ref _textTicks, Stopwatch.GetTimestamp() - mark.Ticks);
            Interlocked.Add(ref _textBytes, GC.GetAllocatedBytesForCurrentThread() - mark.Bytes);
        }
    }

    internal static void EndLine(Mark mark, string line, string family, double height)
    {
        if (Enabled)
        {
            Interlocked.Increment(ref _lineLayouts);
            Interlocked.Add(ref _lineTicks, Stopwatch.GetTimestamp() - mark.Ticks);
            Interlocked.Add(ref _lineBytes, GC.GetAllocatedBytesForCurrentThread() - mark.Bytes);
            _lineKeys.AddOrUpdate((line, family, height), 1, static (_, n) => n + 1);
        }
    }

    internal static void LineCacheHit()
    {
        if (Enabled)
        {
            Interlocked.Increment(ref _lineCacheHits);
        }
    }

    internal static Mark BeginInsert()
    {
        if (!Enabled)
        {
            return default;
        }

        return _insertDepth++ == 0 ? Begin() : new Mark(-1, 0);
    }

    internal static void EndInsert(Mark mark)
    {
        if (!Enabled || _insertDepth == 0)
        {
            return;
        }

        _insertDepth--;
        if (mark.Ticks > 0)
        {
            Interlocked.Add(ref _insertTicks, Stopwatch.GetTimestamp() - mark.Ticks);
            Interlocked.Add(ref _insertBytes, GC.GetAllocatedBytesForCurrentThread() - mark.Bytes);
        }

        Interlocked.Increment(ref _insertBuilds);
    }

    public static string Report()
    {
        static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
        static double Mb(long bytes) => bytes / 1048576.0;
        var distinct = _lineKeys.Count;
        var total = _lineKeys.Values.Sum();
        return string.Create(
            CultureInfo.InvariantCulture,
            $"CadText.Build: {_textBuilds} poziva, {Ms(_textTicks):0} ms, {Mb(_textBytes):0} MB (uklj. LineGeometry) | LineGeometry: {_lineLayouts} izračuna ({_lineCacheHits} iz spremnika), {Ms(_lineTicks):0} ms, {Mb(_lineBytes):0} MB, različitih (redak,font,visina) {distinct} od {total} | CadInsert.Explode (BuildParts, samo vanjska razina): {_insertBuilds} poziva ukupno, {Ms(_insertTicks):0} ms, {Mb(_insertBytes):0} MB (uklj. ugniježđene)");
    }
}
