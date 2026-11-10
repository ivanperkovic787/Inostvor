using System.Runtime.CompilerServices;

namespace Inostvor.Cad;

/// <summary>
/// Ograničeni (LRU) spremnik primitiva za skupe entitete (INSERT, BLOCK). Vrijednosti se grade iz nepromjenjivih entiteta, pa izbacivanje
/// i ponovna izgradnja daju identičnu listu (isti primitivi, isti redoslijed). Pozivatelj koji je već dobio listu zadržava je
/// nepromijenjenu: izbacivanje samo uklanja zapis iz tablice, a lista živi dok je netko referencira.
/// <para>
/// Proračun je PROCJENA memorije primitiva (kapacitet liste × veličina <see cref="CadSnap.Prim"/>), a ne jamstvo da će cijeli procesni heap
/// ostati ispod tog iznosa. Zapis veći od proračuna se ne pamti (lista se vrati pozivatelju, ali se odmah izbaci).
/// </para>
/// <para>
/// Sinkronizacija: pogodak je bez lock-a (<see cref="ConditionalWeakTable{TKey,TValue}"/> čitanje + atomsko ažuriranje ticka).
/// Dodavanje, izbacivanje i računovodstvo bajtova idu pod jednim lockom; nakon ulaska u lock zapis se ponovno traži, pa dvije niti ne
/// registriraju isti entitet niti dvaput uračunaju bajtove. Registar drži samo slabe reference (ne drži entitete ni liste).
/// </para>
/// </summary>
internal sealed class CadPrimLru(long budgetBytes)
{
    private sealed class Entry(List<CadSnap.Prim> list, long bytes)
    {
        internal readonly List<CadSnap.Prim> List = list;
        internal readonly long Bytes = bytes;
        internal long Tick;
    }

    private sealed class Node(CadEntity owner, Entry entry)
    {
        internal readonly WeakReference<CadEntity> Owner = new(owner);
        internal readonly WeakReference<Entry> Entry = new(entry);
        internal readonly long Bytes = entry.Bytes;
    }

    private readonly ConditionalWeakTable<CadEntity, Entry> _table = new();
    private readonly List<Node> _registry = [];
    private readonly object _gate = new();
    private long _clock;
    private long _bytes;
    private long _budget = budgetBytes;
    private long _evictions;

    /// <summary>Proračun u bajtovima (procjena memorije primitiva). Smanjenje odmah izbacuje višak.</summary>
    internal long Budget
    {
        get => Interlocked.Read(ref _budget);
        set
        {
            lock (_gate)
            {
                Interlocked.Exchange(ref _budget, value);
                EvictLocked();
            }
        }
    }

    /// <summary>Zbroj bajtova zapisa u registru (nakon zadnjeg čišćenja mrtvih).</summary>
    internal long TotalBytes => Interlocked.Read(ref _bytes);

    internal long Evictions => Interlocked.Read(ref _evictions);

    /// <summary>Broj zapisa u registru (uključuje još nepočišćene mrtve).</summary>
    internal int Count
    {
        get
        {
            lock (_gate)
            {
                return _registry.Count;
            }
        }
    }

    /// <summary>Zbroj bajtova preračunat iz registra (za provjeru računovodstva u testovima).</summary>
    internal long RecomputeBytes()
    {
        lock (_gate)
        {
            return _registry.Sum(static n => n.Bytes);
        }
    }

    /// <summary>Entiteti koji su trenutno u tablici, od najstarijeg do najnovijeg korištenja.</summary>
    internal IReadOnlyList<CadEntity> LiveByAge()
    {
        lock (_gate)
        {
            var live = new List<(long Tick, CadEntity Owner)>();
            foreach (var node in _registry)
            {
                if (node.Owner.TryGetTarget(out var owner) && node.Entry.TryGetTarget(out var entry))
                {
                    live.Add((Interlocked.Read(ref entry.Tick), owner));
                }
            }

            return live.OrderBy(static x => x.Tick).Select(static x => x.Owner).ToList();
        }
    }

    internal bool Contains(CadEntity e) => _table.TryGetValue(e, out _);

    /// <summary>Čisti zapise čiji je entitet pokupio GC i ispravlja bajtove.</summary>
    internal void PurgeDead()
    {
        lock (_gate)
        {
            PurgeDeadLocked();
        }
    }

    /// <summary>Vraća listu za entitet; ako je nema, gradi je s <paramref name="build"/> (izvan locka) i registrira.</summary>
    internal List<CadSnap.Prim> GetOrAdd(CadEntity e, Func<CadEntity, List<CadSnap.Prim>> build)
    {
        if (_table.TryGetValue(e, out var hit))
        {
            Touch(hit);
            return hit.List;
        }

        var built = build(e);
        lock (_gate)
        {
            // Druga nit je mogla registrirati isti entitet dok smo gradili: vrijedi njezin zapis (jedan zapis, jedan obračun bajtova).
            if (_table.TryGetValue(e, out hit))
            {
                Touch(hit);
                return hit.List;
            }

            var entry = new Entry(built, (long)built.Capacity * Unsafe.SizeOf<CadSnap.Prim>());
            Touch(entry);
            _table.Add(e, entry);
            _registry.Add(new Node(e, entry));
            _ = Interlocked.Add(ref _bytes, entry.Bytes);
            EvictLocked();
        }

        return built;
    }

    private void Touch(Entry entry) => Interlocked.Exchange(ref entry.Tick, Interlocked.Increment(ref _clock));

    private void PurgeDeadLocked()
    {
        for (var i = _registry.Count - 1; i >= 0; i--)
        {
            var node = _registry[i];
            if (node.Owner.TryGetTarget(out _) && node.Entry.TryGetTarget(out _))
            {
                continue;
            }

            Interlocked.Add(ref _bytes, -node.Bytes);
            _registry.RemoveAt(i);
        }
    }

    private void EvictLocked()
    {
        PurgeDeadLocked();
        while (Interlocked.Read(ref _bytes) > Interlocked.Read(ref _budget) && _registry.Count > 0)
        {
            var oldest = -1;
            var oldestTick = long.MaxValue;
            for (var i = 0; i < _registry.Count; i++)
            {
                if (!_registry[i].Entry.TryGetTarget(out var entry))
                {
                    continue;
                }

                var tick = Interlocked.Read(ref entry.Tick);
                if (tick < oldestTick)
                {
                    oldestTick = tick;
                    oldest = i;
                }
            }

            if (oldest < 0)
            {
                PurgeDeadLocked();
                break;
            }

            var node = _registry[oldest];
            if (node.Owner.TryGetTarget(out var owner))
            {
                _ = _table.Remove(owner);
            }

            Interlocked.Add(ref _bytes, -node.Bytes);
            _registry.RemoveAt(oldest);
            Interlocked.Increment(ref _evictions);
        }
    }
}
