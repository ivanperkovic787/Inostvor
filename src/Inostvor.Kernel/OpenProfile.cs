using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Inostvor.Kernel;

/// <summary>
/// Dijagnostika otvaranja crteža (Paket 3): trajanje, alocirani bajtovi, GC broj i GC pauza po fazama te brojači objekata. Samo MJERI:
/// ne forsira GC, ne mijenja podatke, a kad je isključena svaki poziv je gotovo besplatan. Faze se pokreću slijedno (jedan otvaranje u
/// jednom trenutku); ugniježđene faze se uvlače u izvještaju. Alokacije su procesne (<see cref="GC.GetTotalAllocatedBytes(bool)"/>),
/// pa uključuju i pomoćne dretve (netDxf parser, paralelna izgradnja indeksa).
/// </summary>
public static class OpenProfile
{
    private sealed class Entry
    {
        public string Name = string.Empty;
        public int Depth;
        public long StartTicks;
        public long StartAlloc;
        public long StartThreadAlloc;
        public int StartG0;
        public int StartG1;
        public int StartG2;
        public TimeSpan StartPause;
        public double Ms;
        public double AllocMb;
        public double ThreadAllocMb;
        public int G0;
        public int G1;
        public int G2;
        public double PauseMs;
        public bool Done;
    }

    private sealed class Scope(Entry entry) : IDisposable
    {
        public void Dispose()
        {
            var now = Stopwatch.GetTimestamp();
            entry.Ms = Stopwatch.GetElapsedTime(entry.StartTicks, now).TotalMilliseconds;
            entry.AllocMb = (GC.GetTotalAllocatedBytes(false) - entry.StartAlloc) / 1048576.0;
            entry.ThreadAllocMb = (GC.GetAllocatedBytesForCurrentThread() - entry.StartThreadAlloc) / 1048576.0;
            entry.G0 = GC.CollectionCount(0) - entry.StartG0;
            entry.G1 = GC.CollectionCount(1) - entry.StartG1;
            entry.G2 = GC.CollectionCount(2) - entry.StartG2;
            entry.PauseMs = (GC.GetTotalPauseDuration() - entry.StartPause).TotalMilliseconds;
            entry.Done = true;
            lock (Gate)
            {
                _depth = Math.Max(0, _depth - 1);
            }
        }
    }

    private sealed class NoScope : IDisposable
    {
        public void Dispose()
        {
        }
    }

    private static readonly object Gate = new();
    private static readonly NoScope Off = new();
    private static readonly List<Entry> Entries = [];
    private static readonly List<string> Notes = [];
    private static int _depth;
    private static string _label = string.Empty;
    private static long _startTicks;
    private static long _startAlloc;
    private static int _startG0;
    private static int _startG1;
    private static int _startG2;
    private static TimeSpan _startPause;
    private static bool _enabled;

    /// <summary>Dodatno (INOSTVOR_TRACE_RETAINED=1): 3 s nakon otvaranja jednom prisilno skupi smeće i zapiše stvarno zadržanu memoriju. Nikad se ne radi unutar faza.</summary>
    private static readonly bool RetainedProbe = Environment.GetEnvironmentVariable("INOSTVOR_TRACE_RETAINED") == "1";

    /// <summary>Je li mjerenje trenutno uključeno (postavlja ga <see cref="Begin"/>).</summary>
    public static bool Enabled => _enabled;

    /// <summary>Započinje novo mjerenje i briše prethodno. Kad je <paramref name="enabled"/> false, sve ostalo je bez učinka.</summary>
    public static void Begin(string label, bool enabled)
    {
        lock (Gate)
        {
            Entries.Clear();
            Notes.Clear();
            _depth = 0;
            _enabled = enabled;
            if (!enabled)
            {
                return;
            }

            _label = label;
            _startTicks = Stopwatch.GetTimestamp();
            _startAlloc = GC.GetTotalAllocatedBytes(false);
            _startG0 = GC.CollectionCount(0);
            _startG1 = GC.CollectionCount(1);
            _startG2 = GC.CollectionCount(2);
            _startPause = GC.GetTotalPauseDuration();
        }
    }

    /// <summary>Mjeri blok koda do <c>Dispose</c>. Poziva se u <c>using</c>; kad je mjerenje isključeno vraća objekt bez učinka.</summary>
    public static IDisposable Phase(string name)
    {
        if (!_enabled)
        {
            return Off;
        }

        Entry entry;
        lock (Gate)
        {
            entry = new Entry { Name = name, Depth = _depth };
            Entries.Add(entry);
            _depth++;
        }

        entry.StartAlloc = GC.GetTotalAllocatedBytes(false);
        entry.StartThreadAlloc = GC.GetAllocatedBytesForCurrentThread();
        entry.StartG0 = GC.CollectionCount(0);
        entry.StartG1 = GC.CollectionCount(1);
        entry.StartG2 = GC.CollectionCount(2);
        entry.StartPause = GC.GetTotalPauseDuration();
        entry.StartTicks = Stopwatch.GetTimestamp();
        return new Scope(entry);
    }

    /// <summary>Bilješka (npr. broj entiteta ili segmenata) uz izvještaj.</summary>
    public static void Note(string text)
    {
        if (!_enabled)
        {
            return;
        }

        lock (Gate)
        {
            Notes.Add(text);
        }
    }

    /// <summary>Zaključuje mjerenje i vraća izvještaj (prazan tekst ako je isključeno). Ne poziva GC.</summary>
    public static string End()
    {
        if (!_enabled)
        {
            return string.Empty;
        }

        var totalMs = Stopwatch.GetElapsedTime(_startTicks).TotalMilliseconds;
        var totalMb = (GC.GetTotalAllocatedBytes(false) - _startAlloc) / 1048576.0;
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        lock (Gate)
        {
            sb.Append(ci, $"OTVARANJE {_label}: ukupno {totalMs:F0} ms, alocirano {totalMb:F0} MB, GC g0/g1/g2 +{GC.CollectionCount(0) - _startG0}/+{GC.CollectionCount(1) - _startG1}/+{GC.CollectionCount(2) - _startG2}, GC pauza {(GC.GetTotalPauseDuration() - _startPause).TotalMilliseconds:F0} ms");
            foreach (var e in Entries)
            {
                sb.AppendLine();
                sb.Append(' ', 2 + (e.Depth * 2));
                if (!e.Done)
                {
                    sb.Append(ci, $"{e.Name}: (nije završeno)");
                    continue;
                }

                sb.Append(ci, $"{e.Name}: {e.Ms:F0} ms, +{e.AllocMb:F0} MB (ova nit {e.ThreadAllocMb:F0} MB), GC +{e.G0}/+{e.G1}/+{e.G2}, pauza {e.PauseMs:F0} ms");
            }

            foreach (var note in Notes)
            {
                sb.AppendLine();
                sb.Append("  # ").Append(note);
            }
        }

        var info = GC.GetGCMemoryInfo(GCKind.FullBlocking);
        var current = GC.GetGCMemoryInfo(GCKind.Any);
        using var process = Process.GetCurrentProcess();
        sb.AppendLine();
        sb.Append(ci, $"  MEMORIJA (bez prisilnog GC-a): gomila sada {GC.GetTotalMemory(false) / 1048576.0:F0} MB, working set {process.WorkingSet64 / 1048576.0:F0} MB, privatno {process.PrivateMemorySize64 / 1048576.0:F0} MB, commit gomile {current.TotalCommittedBytes / 1048576.0:F0} MB");
        if (info.Index > 0)
        {
            var gens = string.Join('/', info.GenerationInfo.ToArray().Select(g => (g.SizeAfterBytes / 1048576.0).ToString("F0", ci)));
            sb.AppendLine();
            sb.Append(ci, $"  zadnji puni (gen2) GC #{info.Index}: gomila poslije {info.HeapSizeBytes / 1048576.0:F0} MB (gen0/gen1/gen2/LOH/POH poslije: {gens} MB), preživjelo {info.PromotedBytes / 1048576.0:F0} MB, pauza {(info.PauseDurations.Length > 0 ? info.PauseDurations[0].TotalMilliseconds : 0.0):F0} ms");
        }

        _enabled = false;
        if (RetainedProbe)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(3000).ConfigureAwait(false);
                GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                using var after = Process.GetCurrentProcess();
                Report?.Invoke(string.Create(ci, $"OTVARANJE {_label}: ZADRŽANO nakon prisilnog GC-a (3 s poslije otvaranja): gomila {GC.GetTotalMemory(true) / 1048576.0:F0} MB, working set {after.WorkingSet64 / 1048576.0:F0} MB, privatno {after.PrivateMemorySize64 / 1048576.0:F0} MB"));
            });
        }

        return sb.ToString();
    }

    /// <summary>Odredište za naknadni izvještaj o zadržanoj memoriji (INOSTVOR_TRACE_RETAINED=1); postavlja ga aplikacija uz dijagnostiku.</summary>
    public static Action<string>? Report { get; set; }
}
