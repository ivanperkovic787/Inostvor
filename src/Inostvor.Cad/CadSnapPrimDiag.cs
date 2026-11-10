using System.Diagnostics;
using System.Globalization;

namespace Inostvor.Cad;

/// <summary>
/// Privremena dijagnostika gradnje snap-primitiva (samo brojači po zadnjem Find pozivu na ovoj niti; ne utječe na rezultat).
/// Odgovara: koliko se objekata gradi, po tipu, po pojedinom bloku, koliko je ponovljenih gradnji istog bloka (ARRAY kopije)
/// i koliko vremena/alokacija odlazi na koji tip.
/// </summary>
internal static class CadSnapPrimDiag
{
    private sealed class State
    {
        public int Hits;
        public int Misses;
        public int RepeatedBlockBuilds;
        public int NestedInserts;
        public int MaxDepth;
        public int Depth;
        public readonly HashSet<string> BlockNames = new(StringComparer.Ordinal);
        public readonly Dictionary<string, (long Calls, long Prims, long Ticks, long Bytes)> ByType = new(StringComparer.Ordinal);
        public readonly List<(int Id, string Block, int Parts, int Prims, double Ms, double Mb)> Top = [];
    }

    [ThreadStatic]
    private static State? _s;

    internal static void Reset() => _s = new State();

    internal static void Hit()
    {
        if (_s is { } s)
        {
            s.Hits++;
        }
    }

    /// <summary>Gradnja primitiva za entitet koji nije u spremniku (vanjska razina).</summary>
    internal static List<CadSnap.Prim> BuildTop(CadEntity e, Func<CadEntity, List<CadSnap.Prim>> build)
    {
        var s = _s;
        if (s is null)
        {
            return build(e);
        }

        s.Misses++;
        var t = Stopwatch.GetTimestamp();
        var b = GC.GetAllocatedBytesForCurrentThread();
        var result = build(e);
        var ticks = Stopwatch.GetTimestamp() - t;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - b;
        Add(s, "VANJSKI " + e.GetType().Name, result.Count, ticks, bytes);
        if (e is CadInsert insert)
        {
            if (!s.BlockNames.Add(insert.BlockName))
            {
                s.RepeatedBlockBuilds++;
            }

            s.Top.Add((insert.Id, insert.BlockName, insert.Explode().Count, result.Count, ticks * 1000.0 / Stopwatch.Frequency, bytes / 1048576.0));
        }

        return result;
    }

    /// <summary>Jedan dio razloženog INSERT-a (dolje po razinama): izgradnja i broj primitiva.</summary>
    internal static void AppendPart(CadEntity part, List<CadSnap.Prim> result, Action<CadEntity, List<CadSnap.Prim>> append)
    {
        var s = _s;
        if (s is null)
        {
            append(part, result);
            return;
        }

        var before = result.Count;

        if (part is CadInsert)
        {
            s.NestedInserts++;
        }

        s.Depth++;
        s.MaxDepth = Math.Max(s.MaxDepth, s.Depth);
        var t = Stopwatch.GetTimestamp();
        var b = GC.GetAllocatedBytesForCurrentThread();
        append(part, result);
        var ticks = Stopwatch.GetTimestamp() - t;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - b;
        s.Depth--;
        // Primitivi ugniježđenog INSERT-a već su prebrojani u njegovim dijelovima: ovdje se broje samo pozivi.
        Add(s, "dio " + part.GetType().Name + (part is CadInsert ? " (uklj. ugniježđene)" : string.Empty), part is CadInsert ? 0 : result.Count - before, ticks, bytes);
    }

    private static void Add(State s, string key, int prims, long ticks, long bytes)
    {
        s.ByType.TryGetValue(key, out var v);
        s.ByType[key] = (v.Calls + 1, v.Prims + prims, v.Ticks + ticks, v.Bytes + bytes);
    }

    internal static string Report()
    {
        if (_s is not { } s || s.Hits + s.Misses == 0)
        {
            return string.Empty;
        }

        static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
        static double Mb(long bytes) => bytes / 1048576.0;
        var inv = CultureInfo.InvariantCulture;
        var types = string.Join("; ", s.ByType.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => string.Create(
            inv, $"{kv.Key}: {kv.Value.Calls}x, {kv.Value.Prims} prim, {Ms(kv.Value.Ticks):0.0} ms, {Mb(kv.Value.Bytes):0.0} MB")));
        var top = string.Join("; ", s.Top.OrderByDescending(x => x.Prims).Take(5).Select(x => string.Create(
            inv, $"#{x.Id} '{x.Block}' dijelova {x.Parts}, {x.Prims} prim, {x.Ms:0.0} ms, {x.Mb:0.0} MB")));
        return string.Create(
            inv,
            $" | PRIM-DIJAGNOSTIKA: iz spremnika {s.Hits}, izgrađeno {s.Misses} (ponovljen isti blok po imenu {s.RepeatedBlockBuilds}x, različitih blokova {s.BlockNames.Count}), ugniježđenih INSERT-a {s.NestedInserts}, najveća dubina {s.MaxDepth}; po tipu: {types}; najveći: {top}");
    }
}
