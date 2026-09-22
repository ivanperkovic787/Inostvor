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
    private readonly JobViewModel _job;
    private readonly ProjectSession _session;
    private readonly Func<ProjectDocument> _capture;
    private readonly Action<ProjectDocument> _apply;

    /// <summary>
    /// Ime geste za korak koji se upravo sprema. Preuzima se iz <see cref="JobViewModel"/> čim signal stigne —
    /// i kad se korak NE stvara — jer bi inače ime jedne geste završilo na sljedećoj, nepovezanoj.
    /// Preživljava <see cref="Transaction"/>: ondje signal stiže usred batcha, a korak nastaje tek na kraju.
    /// </summary>
    private string? _pendingDescription;

    /// <summary>Natpis koraka kojem gesta nije dala ime (Job/Single Part izmjene — vidi ADR-045 nastavak).</summary>
    private const string GenericDescription = "Izmjena projekta";

    /// <summary>
    /// Nalaz 10.2b — REDNI BROJ zadnjeg primijenjenog koraka, ne indeks u stogu. Raste guranjem i Redoom,
    /// pada Undoom. Ne vodi se paralelni „najstariji dostupni" brojač: kad povijest prekorači kapacitet i
    /// najstarija naredba ispadne, izgubi se mogućnost da se dođe do stanja PRIJE nje, a ne do stanja
    /// POSLIJE nje — pa <see cref="_position"/> nikad ne padne ispod dosega stvarne povijesti. To je
    /// dokazano testovima s malim kapacitetom, a ne pretpostavljeno.
    /// </summary>
    private int _position;

    /// <summary>
    /// Pozicija na kojoj je projekt zadnji put spremljen; <c>null</c> = spremljena točka je NEDOSTIŽNA
    /// (nova izmjena nakon Undo-a odsjekla je granu na kojoj je bila) i projekt ostaje prljav do
    /// sljedećeg spremanja.
    /// </summary>
    private int? _savePoint;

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

    public UndoCoordinator(
        IUndoService undo,
        JobViewModel job,
        ProjectSession session,
        Func<ProjectDocument> capture,
        Action<ProjectDocument> apply)
    {
        ArgumentNullException.ThrowIfNull(undo);
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(apply);

        _undo = undo;
        _job = job;
        _session = session;
        _capture = capture;
        _apply = apply;
        job.Reprocessed += (_, _) => OnReprocessed();

        // 10.2c: izmjene koje NE traže reobradu (rotacija pripreme) idu kroz ISTI put — dakle nasljeđuju
        // guardove `_restoring` i `_batching` i ne mogu stvoriti korak tijekom restorea.
        job.EditedWithoutReprocess += (_, _) => OnReprocessed();
    }

    /// <summary>
    /// Nalaz 10.2b — Undo MORA ići ovuda, ne izravno na <see cref="IUndoService"/>: inače koordinator
    /// vidi guranje, ali ne i kretanje po povijesti, pa ne može voditi poziciju ni odlučivati o čistoći.
    /// </summary>
    public void Undo()
    {
        _undo.Undo();
        _position--;
        EvaluateClean();
    }

    /// <summary>Vidi <see cref="Undo"/> — isti razlog.</summary>
    public void Redo()
    {
        _undo.Redo();
        _position++;
        EvaluateClean();
    }

    /// <summary>Nalaz 10.2b: spremanje označava TRENUTNU poziciju kao spremljenu.</summary>
    public void MarkSavePoint() => _savePoint = _position;

    /// <summary>
    /// Nalaz 10.2b — JEDINO mjesto koje smije proglasiti projekt čistim.
    ///
    /// Zove se NAKON <c>Undo</c>/<c>Redo</c>, dakle nakon što je restore kroz
    /// <c>ApplyDocumentCore → ProjectSession.Update</c> već zaprljao sesiju. Redoslijed je bitan iz istog
    /// razloga kao u 10.2a: tko zadnji govori, taj odlučuje.
    ///
    /// Prljanje se NE mijenja (nalaz 6.2 ostaje netaknut) — dodaje se samo mogućnost povratka u čisto.
    /// </summary>
    private void EvaluateClean()
    {
        var clean = !_session.HasChangesOutsideHistory
                    && _savePoint.HasValue
                    && _savePoint.Value == _position;

        if (clean)
        {
            _session.MarkClean();
        }
        else
        {
            _session.MarkDirty();
        }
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
        _pendingDescription = null;
        _last = _capture();

        // 10.2b: nakon Open/New pozivatelj odmah zove MarkClean(), pa je polazna pozicija ujedno spremljena.
        _position = 0;
        _savePoint = 0;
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
        // Ime geste se preuzima PRVO i uvijek — i kad korak ne nastaje. Da se preuzima tek pri stvaranju
        // koraka, ime potisnute izmjene (restore, međukorak batcha) ostalo bi u Jobu i sjelo na sljedeću,
        // posve nepovezanu gestu. `??=` čuva prvo ime unutar `Transaction`, gdje korak nastaje tek na kraju.
        _pendingDescription = _job.ConsumePendingEditDescription() ?? _pendingDescription;

        if (_restoring)
        {
            _pendingDescription = null;   // restore nije izmjena; njegovo ime ne smije preživjeti
            return;
        }

        if (_batching)
        {
            return;   // završni snapshot transakcije uzima zapamćeno ime
        }

        var after = _capture();
        if (_last is null)
        {
            _last = after; // prva reobrada u životu VM-a: nema „prije", samo polazna točka
            _pendingDescription = null;
            return;
        }

        // 10.2b: nova izmjena nakon Undo-a odsijeca redo granu. Ako je spremljena točka bila NA njoj,
        // trajno je nedostižna i projekt ostaje prljav do sljedećeg spremanja.
        if (_savePoint > _position)
        {
            _savePoint = null;
        }

        var description = _pendingDescription ?? GenericDescription;
        _pendingDescription = null;

        _undo.Execute(new DocumentSnapshotCommand(
            description, _last, after, Restore, alreadyApplied: true));
        _position++;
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
