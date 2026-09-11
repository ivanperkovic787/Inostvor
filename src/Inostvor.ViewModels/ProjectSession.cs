using Inostvor.Core.Model.Project;

namespace Inostvor.ViewModels;

/// <summary>
/// Kratkoživući držač AKTUALNOG <see cref="ProjectDocument"/> (ADR-013, načela #2/#8) — JEDINI
/// izvor istine dok je projekt otvoren. Stvara se pri otvaranju projekta, potpuno dispose-a pri
/// zatvaranju (otpušta sve pretplate). UI (Explorer, Properties, paneli) se pretplaćuje na
/// <see cref="DocumentChanged"/> i PROJICIRA iz dokumenta — nikad ne drži vlastito stanje.
///
/// Mutacije zamjenjuju dokument (record → novi record) i javljaju promjenu; ne mutira se
/// backend domena, samo se drži referenca na trenutnu verziju. Thread-agnostičan: pozivatelj
/// mutira s UI threada (ADR-013: notifikacije na UI threadu).
/// </summary>
public sealed class ProjectSession : IDisposable
{
    private ProjectDocument _document;
    private bool _disposed;

    public ProjectSession(ProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
    }

    /// <summary>Aktualni dokument — izvor istine.</summary>
    public ProjectDocument Document => _document;

    /// <summary>Je li sesija zatvorena (dispose-ana).</summary>
    public bool IsDisposed => _disposed;

    /// <summary>
    /// Ima li nespremljenih promjena od zadnjeg <see cref="MarkClean"/> (nakon spremanja/učitavanja).
    /// Infrastruktura (ADR-013 rev.2); UI prikaz (nalaz 6.4) čita ISKLJUČIVO ovo svojstvo i prati
    /// <see cref="DirtyChanged"/> — nigdje drugdje nema paralelne „prljavosti".
    /// </summary>
    public bool IsDirty { get; private set; }

    /// <summary>Javlja se nakon svake zamjene dokumenta (nova verzija istine).</summary>
    public event EventHandler? DocumentChanged;

    /// <summary>
    /// Nalaz 6.4: javlja se SAMO na stvarnom prijelazu <see cref="IsDirty"/> (false↔true), ne na svakoj
    /// mutaciji — <see cref="Update"/> se zove na svaku izmjenu dokumenta, pa bi bezuvjetna emisija
    /// bila šum. Prijelaz natrag u „prljavo" nakon <see cref="MarkClean"/> je stvarni prijelaz i JAVLJA se.
    /// </summary>
    public event EventHandler? DirtyChanged;

    /// <summary>
    /// Jedini put kojim se <see cref="IsDirty"/> mijenja — sva mjesta idu ovuda da emisija ostane
    /// na jednom mjestu i da se ne može zaboraviti.
    /// </summary>
    private void SetDirty(bool value)
    {
        if (IsDirty == value)
        {
            return;
        }

        IsDirty = value;
        DirtyChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Zamjenjuje dokument novom verzijom, označava „prljavim" i javlja promjenu.</summary>
    public void Update(ProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _document = document;
        SetDirty(true);
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Primjenjuje mutaciju (stari → novi dokument) i javlja promjenu.</summary>
    public void Mutate(Func<ProjectDocument, ProjectDocument> mutation)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        ObjectDisposedException.ThrowIf(_disposed, this);
        Update(mutation(_document));
    }

    /// <summary>Označava sesiju „prljavom" bez zamjene dokumenta (za vanjske urednike stanja).</summary>
    public void MarkDirty()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SetDirty(true);
    }

    /// <summary>
    /// Nalaz 10.2b — postoji li nespremljena izmjena koja NIJE predstavljena korakom Undo povijesti.
    /// „Ljepljiva": jednom postavljena ostaje do <see cref="MarkClean"/> (Save / Open / Novi projekt).
    ///
    /// Bez nje bi Undo/Redo natrag na spremljenu poziciju proglasio projekt čistim iako je npr. rotacija
    /// i dalje nespremljena — laž u opasnom smjeru (obrnuto od one koju smo imali prije 10.2b).
    /// </summary>
    public bool HasChangesOutsideHistory { get; private set; }

    /// <summary>
    /// Nalaz 10.2b: prljanje izmjenom koja NEMA svoj korak u Undo povijesti — rotacija (ADR-035 P2),
    /// potvrda odstupanja (7.5) i Layer-2 toolpath cache. Sve troje mijenjaju stanje bez reobrade,
    /// pa ih koordinator ne može vidjeti kroz <c>Reprocessed</c>.
    /// </summary>
    public void MarkDirtyOutsideHistory()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        HasChangesOutsideHistory = true;
        SetDirty(true);
    }

    /// <summary>Poništava „prljavost" — poziva se nakon spremanja ili učitavanja.</summary>
    public void MarkClean()
    {
        HasChangesOutsideHistory = false; // 10.2b: spremanje/učitavanje briše i ljepljivu zastavicu
        SetDirty(false);
    }

    // ADR-035 6b-2 — Layer 2: sesija drži per-part Single Part toolpath cache (SheetProgram + SinglePartFingerprint,
    // preko PartToolpathEntry). SinglePartViewModel ga NE posjeduje — samo traži valjan entry (restore) i predaje
    // novi (nakon „Kreiraj putanju"). Puni se iz LoadedProject.PartToolpaths na Open, snapshota na Save.
    private readonly Dictionary<Guid, PartToolpathEntry> _partToolpaths = [];

    /// <summary>Puni Layer-2 cache iz učitanog snapshota (ProjectStore ga je već PipelineVersion-gate-ao).</summary>
    public void SeedPartToolpaths(PartToolpathCache? cache)
    {
        _partToolpaths.Clear();
        if (cache is null)
        {
            return;
        }

        foreach (var entry in cache.Entries)
        {
            _partToolpaths[entry.PartId] = entry;
        }
    }

    /// <summary>Vraća valjan Layer-2 entry za dio SAMO ako se fingerprint podudara; inače <c>null</c> (ponovni izračun).</summary>
    public PartToolpathEntry? FindValidToolpath(Guid partId, string validityFingerprint)
    {
        ArgumentNullException.ThrowIfNull(validityFingerprint);
        return _partToolpaths.TryGetValue(partId, out var entry)
            && string.Equals(entry.ValidityFingerprint, validityFingerprint, StringComparison.Ordinal)
            ? entry
            : null;
    }

    /// <summary>Predaje/zamjenjuje Layer-2 entry za dio (nakon „Kreiraj putanju"). Označava sesiju „prljavom".</summary>
    public void StoreToolpath(PartToolpathEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _partToolpaths[entry.PartId] = entry;

        // 10.2b: svjesna iznimka — „Kreiraj putanju" prlja projekt, ali Layer-2 cache NIJE dio
        // ProjectDocumenta, pa nema svoj korak u povijesti. Pitanje je li izvedeni cache uopće
        // „nespremljeni rad" ostaje otvoreno; dotad je ljepljivo prljav.
        MarkDirtyOutsideHistory();
    }

    /// <summary>Snapshot Layer-2 cachea za spremanje (<c>null</c> ako prazan). Stamp aktualni PipelineVersion.</summary>
    public PartToolpathCache? SnapshotPartToolpaths()
        => _partToolpaths.Count == 0 ? null : new PartToolpathCache(CacheKey.PipelineVersion, [.. _partToolpaths.Values]);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DocumentChanged = null; // otpusti sve pretplate (načelo #8)
        DirtyChanged = null;
    }
}
