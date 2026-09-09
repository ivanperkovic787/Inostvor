using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

namespace Inostvor.ViewModels;

/// <summary>
/// Nalaz 10.2a — JEDINA undo naredba u sustavu. Umjesto naredbe po mutaciji (kojih bi bilo ~18, i svaka
/// buduća mutacija morala bi se „sjetiti" da napiše svoju), pamti se cijeli <see cref="ProjectDocument"/>
/// prije i poslije. Sve dokumentarne mutacije ionako završe u dokumentu preko <c>JobViewModel.ToDocument</c>,
/// pa je to jedan seam umjesto osamnaest.
///
/// IZVAN povijesti su namjerno: generiranje toolpatha, Layer-2 cache i izvedene statistike — to su
/// izvedeni rezultati, ne dokumentarni edit. Potvrda odstupanja (ADR/nalaz 7.5) NEMA svoj korak, ali
/// PUTUJE s dokumentom jer je vezana za fingerprint stanja: Undo na stanje A vraća potvrdu koju je
/// operater doista dao za A. Suprotno (nošenje potvrde iz C u A) bilo bi nesigurno i snapshot ga
/// sam po sebi sprječava.
/// </summary>
public sealed class DocumentSnapshotCommand : IUndoableCommand
{
    private readonly ProjectDocument _before;
    private readonly ProjectDocument _after;
    private readonly Action<ProjectDocument> _apply;

    /// <summary>
    /// KLJUČNO: mutacija se dogodila PRIJE nego je naredba ušla u povijest (snapshot se hvata na
    /// <c>Reprocessed</c>, dakle nakon izmjene). <see cref="IUndoService.Execute"/> ipak zove
    /// <see cref="Execute"/>, pa bi bez ovoga prvi prolaz ponovno primijenio već primijenjeno stanje —
    /// nepotreban <c>LoadDocument</c> i rušenje selekcije na SVAKU izmjenu. Zato je prvi
    /// <see cref="Execute"/> no-op; svaki sljedeći (Redo) doista primjenjuje.
    /// </summary>
    private bool _alreadyApplied;

    public DocumentSnapshotCommand(
        string description,
        ProjectDocument before,
        ProjectDocument after,
        Action<ProjectDocument> apply,
        bool alreadyApplied)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(apply);

        Description = description;
        _before = before;
        _after = after;
        _apply = apply;
        _alreadyApplied = alreadyApplied;
    }

    public string Description { get; }

    public void Execute()
    {
        if (_alreadyApplied)
        {
            _alreadyApplied = false; // potrošen samo prvi put; Redo od sada doista primjenjuje
            return;
        }

        _apply(_after);
    }

    public void Undo() => _apply(_before);
}
