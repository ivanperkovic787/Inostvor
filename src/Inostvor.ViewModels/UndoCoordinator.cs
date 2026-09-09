using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;

namespace Inostvor.ViewModels;

/// <summary>
/// Nalaz 10.2a — jedino mjesto koje zna KADA se snima i KADA se vraća. Prije ovoga
/// <c>IUndoService.Execute</c> nije bio pozvan nigdje u produkcijskom kodu i u cijelom repou nije
/// postojala nijedna konkretna <see cref="IUndoableCommand"/>: motor je bio ispravan i prazan, pa su
/// gumbi ↶ ↷ točno prikazivali istinu (prazan stog), a djelovali su kao kvar.
///
/// Snima se na <c>JobViewModel.Reprocessed</c> — isti seam kojim nalaz 6.2 prlja projekt, jer su SVI
/// pozivatelji <c>Reprocess()</c> mutacije dokumenta. Događaj se javlja NAKON izmjene, pa „prije"
/// dolazi iz zapamćenog <see cref="_last"/>.
/// </summary>
public sealed class UndoCoordinator
{
    private readonly IUndoService _undo;
    private readonly Func<ProjectDocument> _capture;
    private readonly Action<ProjectDocument> _apply;

    /// <summary>Zadnje viđeno stanje — „prije" sljedeće izmjene. <c>null</c> dok ne padne prvi snapshot.</summary>
    private ProjectDocument? _last;

    /// <summary>
    /// INVARIJANTA: restore ide kroz isti <c>LoadDocument</c> koji okida <c>Reprocessed</c>. Bez ovog
    /// guarda svaki bi Undo gurnuo novi korak i povijest bi rasla umjesto da se troši. Test
    /// „N ciklusa Undo→Redo ne mijenja dubinu povijesti" čuva upravo ovo.
    /// </summary>
    private bool _restoring;

    /// <summary>
    /// Traje dok se izvodi <see cref="Transaction"/>: guši MEĐUkorake, ali ne i završni snapshot.
    /// Razlikuje se od <see cref="_restoring"/>, koji guši sve.
    /// </summary>
    private bool _batching;

    public UndoCoordinator(IUndoService undo, JobViewModel job, Func<ProjectDocument> capture, Action<ProjectDocument> apply)
    {
        ArgumentNullException.ThrowIfNull(undo);
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(apply);

        _undo = undo;
        _capture = capture;
        _apply = apply;
        job.Reprocessed += (_, _) => OnReprocessed();
    }

    /// <summary>
    /// Novi projekt / otvoren projekt: povijest prethodnog projekta se BRIŠE i uzima se nova polazna
    /// točka. Bez ovoga bi Undo nakon otvaranja drugog projekta vraćao poteze iz prethodnog — latentna
    /// greška koja je dosad bila bezopasna samo zato što na stog nikad ništa nije došlo.
    ///
    /// Namjerno se NE suspendira učitavanje: snapshot koji tijekom njega eventualno padne odbacuje
    /// <see cref="IUndoService.Clear"/> koji slijedi, a njegov <c>Execute</c> je no-op (bez nuspojava).
    /// </summary>
    public void Reset()
    {
        _undo.Clear();
        _last = _capture();
    }

    /// <summary>
    /// JEDNA korisnička gesta = JEDAN korak povijesti. Uvoz DXF-a je jedna gesta, ali dva reobradna
    /// poziva (<c>AddDxfPart</c> pa <c>ClassifyImportedParts</c>), pa je bez ovoga davao dva koraka:
    /// prvi ↶ vratio bi neklasificirani dio, drugi tek uklonio uvoz. Nađeno u smokeu 10.2a.
    ///
    /// Ugniježđeni poziv ne otvara novu transakciju — vlasnik ostaje najvanjskija.
    /// </summary>
    public void Transaction(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);

        if (_batching || _restoring)
        {
            work();
            return;
        }

        _batching = true;
        try
        {
            work();
        }
        finally
        {
            _batching = false;
        }

        OnReprocessed(); // jedan snapshot: stanje prije geste → stanje poslije geste
    }

    private void OnReprocessed()
    {
        if (_restoring || _batching)
        {
            return;
        }

        var after = _capture();
        if (_last is null)
        {
            _last = after; // prva reobrada u životu VM-a: nema „prije", samo polazna točka
            return;
        }

        _undo.Execute(new DocumentSnapshotCommand(
            "Izmjena projekta", _last, after, Restore, alreadyApplied: true));
        _last = after;
    }

    /// <summary>Primjena snapshota (Undo ili Redo) — jedini put koji smije mijenjati dokument iz povijesti.</summary>
    private void Restore(ProjectDocument document)
    {
        _restoring = true;
        try
        {
            _apply(document);
        }
        finally
        {
            _restoring = false;
        }

        // Nakon restorea vraćeno stanje postaje „prije" sljedeće izmjene. Bez ovoga bi se sljedeća
        // izmjena uspoređivala sa zastarjelom bazom i snimila korak koji preskače restore.
        _last = document;
    }
}
