using System.Globalization;
using Inostvor.Cad;
using Inostvor.Core.Abstractions;

namespace Inostvor.ViewModels.Cad;

/// <summary>Što korisnik želi napraviti s izmijenjenom pozicijom koja je otvorena kroz „Uredi u CAD-u".</summary>
public enum CadEditSaveChoice
{
    /// <summary>Odustao: ništa se ne sprema, crtež ostaje otvoren.</summary>
    Cancel = 0,

    /// <summary>Prepiši postojeću JOB poziciju (isti <c>Part.Id</c>) i vrati se u JOB.</summary>
    OverwritePosition = 1,

    /// <summary>Spremi kao NOVU JOB poziciju (novi naziv, klasifikacija se preuzima od izvorne) i vrati se u JOB.</summary>
    SaveAsNewPosition = 2,

    /// <summary>Spremi kao običan crtež u neku mapu, bez povratka u JOB i bez dodira JOB pozicije.</summary>
    SaveAsDrawing = 3,
}

/// <summary>Odluka korisnika iz dijaloga spremanja izmijenjene pozicije.</summary>
public sealed class CadEditSaveDecision
{
    public CadEditSaveDecision(CadEditSaveChoice choice, string? newName = null)
    {
        Choice = choice;
        NewName = newName;
    }

    public CadEditSaveChoice Choice { get; }

    /// <summary>Naziv nove pozicije (samo uz <see cref="CadEditSaveChoice.SaveAsNewPosition"/>).</summary>
    public string? NewName { get; }
}

/// <summary>Sesija uređivanja JOB pozicije: privremena kopija crteža vezana uz stabilni <c>Part.Id</c>.</summary>
internal sealed class CadEditSession
{
    public CadEditSession(Guid partId, string partName, string workDir, bool convertsShape)
    {
        PartId = partId;
        PartName = partName;
        WorkDir = workDir;
        ConvertsShape = convertsShape;
    }

    public Guid PartId { get; }

    public string PartName { get; }

    /// <summary>Privremena mapa sesije (kopija crteža i izvezene verzije); briše se kad se crtež zatvori.</summary>
    public string WorkDir { get; }

    /// <summary>Parametarska pozicija koja će spremanjem postati DXF pozicija.</summary>
    public bool ConvertsShape { get; }
}

/// <summary>
/// „Uredi u CAD-u" (JOB → CAD) i „Dodaj crtež u JOB" (CAD → JOB). CAD radi ISKLJUČIVO na privremenoj kopiji; izvorna JOB pozicija i
/// izvorna DXF/DWG datoteka se ne mijenjaju otvaranjem ni uređivanjem. Pozicija se prepoznaje po stabilnom <c>Part.Id</c>.
/// </summary>
public sealed partial class CadViewerViewModel
{
    private readonly Dictionary<CadDocument, CadEditSession> _editSessions = new(ReferenceEqualityComparer.Instance);
    private CadDocument? _lastCommittedEditDocument;

    /// <summary>
    /// Dijalog spremanja izmijenjene pozicije (aplikacija): naziv pozicije, je li parametarska (gubi parametre) i predloženi naziv nove
    /// pozicije. <c>null</c> = nema dijaloga, pa se Spremi ponaša kao Spremi kao običan crtež.
    /// </summary>
    public Func<string, bool, string, Task<CadEditSaveDecision>>? EditSavePrompt { get; set; }

    /// <summary>
    /// Primjena izmjene na JOB (postavlja MainViewModel): <c>Part.Id</c>, odabir, putanja privremene DXF datoteke i naziv.
    /// Vraća <c>true</c> samo ako je JOB doista izmijenjen.
    /// </summary>
    public Func<Guid, CadEditSaveChoice, string, string, Task<bool>>? EditCommitHandler { get; set; }

    /// <summary>Upit za naziv crteža bez naziva pri „Dodaj crtež u JOB" (predloženi naziv → uneseni; <c>null</c> = odustao).</summary>
    public Func<string, Task<string?>>? DrawingNamePrompt { get; set; }

    /// <summary>Preuzimanje privremeno izvezenog crteža kao nove JOB pozicije (postavlja MainViewModel).</summary>
    public Func<string, Task>? AddDrawingToJobHandler { get; set; }

    /// <summary>Postoji otvoren, nespremljen crtež koji uređuje JOB poziciju (stvarne promjene crteža, ne samo pogleda).</summary>
    public bool HasDirtyEditSessions => _tabs.Any(t => _editSessions.ContainsKey(t.Document) && t.Document.IsDirty);

    /// <summary>Aktivira karticu koja već uređuje poziciju s tim <c>Part.Id</c> (jedna pozicija = jedna kartica).</summary>
    public bool TryActivateEditSession(Guid partId)
    {
        var tab = _tabs.FirstOrDefault(t => _editSessions.TryGetValue(t.Document, out var s) && s.PartId == partId);
        return tab is not null && ActivateTab(tab);
    }

    /// <summary>
    /// Otvara privremenu kopiju geometrije pozicije u novoj kartici. DXF izvor se kopira (sačuvani slojevi i entiteti); ako ga nema
    /// (DWG, parametarski oblik) kopija se izvozi iz obrađene geometrije pozicije. Pozicija koja se već uređuje samo se aktivira.
    /// </summary>
    public async Task<bool> OpenPartForEditAsync(
        Guid partId, string partName, string? sourceDxfPath, Func<CadDocument?>? fallbackDocument, bool convertsShape)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partName);
        if (TryActivateEditSession(partId))
        {
            return true;
        }

        if (_isLoading || _isSaving || _decisionPending)
        {
            return false;
        }

        var workDir = Path.Combine(Path.GetTempPath(), "Inostvor", "cad-edit", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(workDir, SafeFileName(partName) + ".dxf");
        try
        {
            Directory.CreateDirectory(workDir);
            if (sourceDxfPath is not null
                && string.Equals(Path.GetExtension(sourceDxfPath), ".dxf", StringComparison.OrdinalIgnoreCase)
                && File.Exists(sourceDxfPath))
            {
                File.Copy(sourceDxfPath, path, overwrite: true);
            }
            else
            {
                var seed = fallbackDocument?.Invoke();
                if (seed is null || _saver is null)
                {
                    TryDeleteDirectory(workDir);
                    await ShowEditErrorAsync("Geometrija pozicije se ne može pripremiti za CAD.").ConfigureAwait(true);
                    return false;
                }

                var written = _saver.Save(seed, path, new CadSaveRequest(CadSaveMode.ExportCopy, AcknowledgeLoss: true));
                if (!written.Success)
                {
                    TryDeleteDirectory(workDir);
                    await ShowEditErrorAsync(written.Error ?? "Zapis privremene kopije nije uspio.").ConfigureAwait(true);
                    return false;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteDirectory(workDir);
            await ShowEditErrorAsync(ex.Message).ConfigureAwait(true);
            return false;
        }

        var opened = await OpenInNewTabAsync(path).ConfigureAwait(true);
        if (!opened || _activeTab is not { } tab || !string.Equals(SafeFullPath(tab.DisplayPath), SafeFullPath(path), StringComparison.OrdinalIgnoreCase))
        {
            TryDeleteDirectory(workDir);
            return false;
        }

        _editSessions[tab.Document] = new CadEditSession(partId, partName, workDir, convertsShape);
        Log("Uredi u CAD-u: " + partName);
        EditSessionOpened?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Nova kartica za uređivanje pozicije je otvorena (aplikacija uklapa pogled; platno je do ulaska u CAD bilo skriveno).</summary>
    public event EventHandler? EditSessionOpened;

    private Task ShowEditErrorAsync(string text)
        => _messages is null ? Task.CompletedTask : _messages.ShowAsync("Uredi u CAD-u", text);

    /// <summary>
    /// Izlazak iz CAD-a prema JOB-u: za svaki crtež koji uređuje poziciju i ima promjene pita želi li ih korisnik spremiti u JOB.
    /// „Ne spremaj" ostavlja crtež parkiran (promjene propadaju tek kad se crtež konačno zatvori); Odustani ili neuspjelo spremanje
    /// vraća <c>false</c> i ostaje u CAD-u.
    /// </summary>
    public async Task<bool> OfferSaveEditSessionsAsync()
    {
        if (_messages is null)
        {
            return true;
        }

        var pending = _tabs
            .Where(t => _editSessions.ContainsKey(t.Document) && t.Document.IsDirty)
            .OrderBy(t => ReferenceEquals(t, _activeTab) ? 0 : 1)
            .ToList();

        foreach (var tab in pending)
        {
            if (!_tabs.Contains(tab) || !tab.Document.IsDirty || !_editSessions.TryGetValue(tab.Document, out var session))
            {
                continue;
            }

            if (!ActivateTab(tab))
            {
                return false;
            }

            var choice = await _messages.AskUnsavedChangesAsync(
                "Promjene pozicije",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Pozicija \"{session.PartName}\" u CAD-u ima promjene. Želite li ih spremiti u JOB?")).ConfigureAwait(true);

            switch (choice)
            {
                case UnsavedChangesChoice.Save:
                    if (!await SaveAsync().ConfigureAwait(true))
                    {
                        return false;
                    }

                    break;
                case UnsavedChangesChoice.Discard:
                    break; // JOB zadržava izvornik; crtež ostaje parkiran
                default:
                    return false;
            }
        }

        return true;
    }

    private async Task<bool> SaveEditSessionAsync(CadDocument document, CadEditSession session)
    {
        if (EditSavePrompt is not { } prompt || _messages is null)
        {
            return await SaveAsCoreAsync(offerAddToJob: false).ConfigureAwait(true);
        }

        var version = _openVersion;
        var decision = await prompt(session.PartName, session.ConvertsShape, session.PartName + " (izmjena)").ConfigureAwait(true);
        if (!StillCurrent(document, version))
        {
            return false;
        }

        switch (decision.Choice)
        {
            case CadEditSaveChoice.SaveAsDrawing:
                _editSessions.Remove(document); // običan crtež: više ne uređuje poziciju
                var saved = await SaveAsCoreAsync(offerAddToJob: false).ConfigureAwait(true);
                if (!saved)
                {
                    _editSessions[document] = session;
                }
                else
                {
                    TryDeleteDirectory(session.WorkDir);
                }

                return saved;

            case CadEditSaveChoice.OverwritePosition:
            case CadEditSaveChoice.SaveAsNewPosition:
                return await CommitEditAsync(document, session, version, decision).ConfigureAwait(true);

            default:
                return false;
        }
    }

    private async Task<bool> CommitEditAsync(CadDocument document, CadEditSession session, int version, CadEditSaveDecision decision)
    {
        var name = decision.Choice == CadEditSaveChoice.OverwritePosition ? session.PartName : (decision.NewName ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            await _messages!.ShowAsync("Nova pozicija", "Naziv nove pozicije ne smije biti prazan.").ConfigureAwait(true);
            return false;
        }

        if (EditCommitHandler is not { } commit)
        {
            return false;
        }

        IsSaving = true;
        SaveStatus = string.Empty;
        try
        {
            var outPath = Path.Combine(session.WorkDir, "out", Guid.NewGuid().ToString("N"), SafeFileName(name) + ".dxf");
            StampCurrentView(document);
            if (!await WriteCopyAsync(document, outPath).ConfigureAwait(true) || !StillCurrent(document, version))
            {
                return false;
            }

            if (!await commit(session.PartId, decision.Choice, outPath, name).ConfigureAwait(true))
            {
                return false;
            }

            _lastCommittedEditDocument = document;
            if (_tabs.FirstOrDefault(t => ReferenceEquals(t.Document, document)) is { } tab)
            {
                RemoveTab(tab); // privremena kopija je odradila svoje; pozicija u JOB-u je izvor istine
            }

            return true;
        }
        finally
        {
            IsSaving = false;
        }
    }

    /// <summary>Zapisuje kopiju dokumenta (izvoz: ne veže putanju i ne mijenja spremljenu reviziju) uz uobičajenu procjenu i potvrdu gubitka.</summary>
    private async Task<bool> WriteCopyAsync(CadDocument document, string path)
    {
        var saver = _saver!;
        var messages = _messages!;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await messages.ShowAsync("Spremanje nije uspjelo", ex.Message).ConfigureAwait(true);
            return false;
        }

        var assessment = saver.Assess(document, path);
        if (!assessment.Allowed)
        {
            await messages.ShowAsync("Spremanje nije moguće", assessment.RefusalReason ?? "Odredište nije dopušteno.").ConfigureAwait(true);
            return false;
        }

        var acknowledgeLoss = false;
        if (assessment.RequiresAcknowledgement)
        {
            var proceed = await messages.ConfirmAsync(
                "Spremanje gubi dio crteža",
                string.Join(Environment.NewLine, assessment.Warnings) + Environment.NewLine + Environment.NewLine + "Nastaviti sa spremanjem?").ConfigureAwait(true);
            if (!proceed)
            {
                return false;
            }

            acknowledgeLoss = true;
        }

        var result = saver.Save(document, path, new CadSaveRequest(CadSaveMode.ExportCopy, acknowledgeLoss));
        if (!result.Success)
        {
            await messages.ShowAsync("Spremanje nije uspjelo", result.Error ?? "Zapis nije uspio.").ConfigureAwait(true);
            return false;
        }

        return true;
    }

    /// <summary>
    /// „Odabrano u JOB": odabrani objekti (npr. kontura s rupama) postaju NOVA JOB pozicija; korisnik je imenuje.
    /// Izvorni crtež se ne mijenja. Bez odabira ili bez imena ne radi ništa.
    /// </summary>
    public async Task<bool> AddSelectionToJobAsync()
    {
        if (!SavingPossible || AddDrawingToJobHandler is not { } handler)
        {
            return false;
        }

        var source = _document!;
        var picked = SelectedEntities();
        if (picked.Length == 0)
        {
            await _messages!.ShowAsync("Odabrano u JOB", "Najprije odaberi konturu (i njezine rupe).").ConfigureAwait(true);
            return false;
        }

        var asked = DrawingNamePrompt is { } ask ? await ask("Pozicija").ConfigureAwait(true) : "Pozicija";
        if (string.IsNullOrWhiteSpace(asked))
        {
            return false;
        }

        var baseName = asked.Trim();
        var copy = new CadDocument();
        foreach (var layer in source.Layers)
        {
            copy.AddLayer(layer);
        }

        foreach (var style in source.DimStyles)
        {
            copy.AddDimStyle(style);
        }

        foreach (var block in source.BlockDefinitions)
        {
            copy.DefineBlock(block, fromFile: true);
        }

        if (source.SourceUnits is { } units && units is not (CadDrawingUnits.Other or CadDrawingUnits.Undeclared))
        {
            copy.SetSourceUnits(units);
        }

        foreach (var entity in picked)
        {
            copy.Add(entity);
        }

        var dir = Path.Combine(Path.GetTempPath(), "Inostvor", "cad-add", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, SafeFileName(baseName) + ".dxf");
        IsSaving = true;
        try
        {
            if (!await WriteCopyAsync(copy, path).ConfigureAwait(true))
            {
                TryDeleteDirectory(dir);
                return false;
            }
        }
        finally
        {
            IsSaving = false;
        }

        try
        {
            await handler(path).ConfigureAwait(true);
        }
        finally
        {
            TryDeleteDirectory(dir);
        }

        return true;
    }

    /// <summary>
    /// „Dodaj crtež u JOB": aktivni crtež (spremljen ili ne, i bez dodira izvorne datoteke) postaje NOVA JOB pozicija. Radi i kad je JOB
    /// potpuno prazan. Izvoz ne mijenja dokument, njegovu vezu s datotekom ni spremljenu reviziju.
    /// </summary>
    public async Task<bool> AddDrawingToJobAsync()
    {
        if (!SavingPossible || AddDrawingToJobHandler is not { } handler)
        {
            return false;
        }

        var document = _document!;
        if (document.Entities.Count == 0)
        {
            await _messages!.ShowAsync("Dodaj crtež u JOB", "Crtež je prazan — nema što dodati.").ConfigureAwait(true);
            return false;
        }

        string baseName;
        if (_editSessions.TryGetValue(document, out var session))
        {
            baseName = session.PartName + " (izmjena)";
        }
        else if (Path.GetFileNameWithoutExtension(document.FilePath ?? document.SourcePath) is { Length: > 0 } title)
        {
            baseName = title;
        }
        else
        {
            // Crtež bez naziva (novi, nespremljen): korisnik ga imenuje; odustajanje prekida dodavanje.
            var asked = DrawingNamePrompt is { } ask ? await ask("Crtez").ConfigureAwait(true) : "Crtez";
            if (string.IsNullOrWhiteSpace(asked))
            {
                return false;
            }

            baseName = asked.Trim();
        }

        var dir = Path.Combine(Path.GetTempPath(), "Inostvor", "cad-add", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, SafeFileName(baseName) + ".dxf");
        IsSaving = true;
        try
        {
            if (!await WriteCopyAsync(document, path).ConfigureAwait(true))
            {
                TryDeleteDirectory(dir);
                return false;
            }
        }
        finally
        {
            IsSaving = false;
        }

        try
        {
            await handler(path).ConfigureAwait(true);
        }
        finally
        {
            TryDeleteDirectory(dir); // JOB je već napravio vlastitu kopiju
        }

        return true;
    }

    private void ForgetEditSession(CadDocument document)
    {
        if (_editSessions.Remove(document, out var session))
        {
            TryDeleteDirectory(session.WorkDir);
        }
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string([.. name.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c)]).Trim().TrimEnd('.');
        return cleaned.Length == 0 ? "pozicija" : cleaned;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // privremena mapa: ostaje u temp-u, ne smeta radu
        }
    }
}
