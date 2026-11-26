using Inostvor.Cad;
using Inostvor.Kernel.Primitives;

namespace Inostvor.ViewModels.Cad;

/// <summary>Što se događa s odabranim objektima nakon stvaranja bloka (BLOCK/WBLOCK dijalog, kao u AutoCAD-u).</summary>
public enum CadBlockRetention
{
    /// <summary>Retain: objekti ostaju kao zasebni objekti.</summary>
    Retain,

    /// <summary>Convert to block: objekti postaju umetanje bloka.</summary>
    ConvertToBlock,

    /// <summary>Delete: objekti nestaju iz crteža.</summary>
    Delete,
}

/// <summary>Izvor WBLOCK dijaloga.</summary>
public enum CadWblockSource
{
    /// <summary>Postojeći blok crteža.</summary>
    Block,

    /// <summary>Cijeli crtež.</summary>
    EntireDrawing,

    /// <summary>Odabrani objekti.</summary>
    Objects,
}

/// <summary>Stanje BLOCK dijaloga; pamti se između otvaranja (točka i objekti se biraju na crtežu dok je dijalog skriven).</summary>
public sealed class CadBlockDialogState
{
    public string Name { get; set; } = string.Empty;

    public double BaseX { get; set; }

    public double BaseY { get; set; }

    public CadBlockRetention Retention { get; set; } = CadBlockRetention.ConvertToBlock;

    public CadDrawingUnits Units { get; set; } = CadDrawingUnits.Millimeters;

    public string Description { get; set; } = string.Empty;

    /// <summary>Korisnik je potvrdio zamjenu postojećeg bloka istog naziva (vrijedi za sljedeći poziv <c>CreateBlock</c>).</summary>
    public bool ReplaceExisting { get; set; }

    /// <summary>Id-jevi odabranih objekata.</summary>
    public IReadOnlyList<int> ObjectIds { get; set; } = [];

    /// <summary>Briše naziv, bazu, opis i objekte prethodnog bloka; novo pokretanje BLOCK-a počinje prazno (postavke jedinica i ponašanja ostaju).</summary>
    public void Reset()
    {
        Name = string.Empty;
        BaseX = 0;
        BaseY = 0;
        Description = string.Empty;
        ObjectIds = [];
    }
}

/// <summary>Stanje INSERT dijaloga.</summary>
public sealed class CadInsertDialogState
{
    /// <summary>Naziv bloka iz crteža ili datoteke (Browse).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Putanja .dxf/.dwg datoteke kad je blok odabran s diska; prazno kad je iz crteža.</summary>
    public string FilePath { get; set; } = string.Empty;

    public bool SpecifyOnScreen { get; set; } = true;

    public double X { get; set; }

    public double Y { get; set; }

    public double Scale { get; set; } = 1.0;

    public bool Mirrored { get; set; }

    public double RotationDegrees { get; set; }

    public bool SpecifyRotationOnScreen { get; set; }

    public bool Explode { get; set; }
}

/// <summary>Stanje WBLOCK dijaloga.</summary>
public sealed class CadWblockDialogState
{
    public CadWblockSource Source { get; set; } = CadWblockSource.Objects;

    public string BlockName { get; set; } = string.Empty;

    public double BaseX { get; set; }

    public double BaseY { get; set; }

    public CadBlockRetention Retention { get; set; } = CadBlockRetention.Retain;

    public IReadOnlyList<int> ObjectIds { get; set; } = [];

    public string FilePath { get; set; } = string.Empty;

    public CadDrawingUnits Units { get; set; } = CadDrawingUnits.Millimeters;

    /// <summary>Zapisanu datoteku odmah dodaj u tekući JOB (uz klasifikaciju).</summary>
    public bool AddToJob { get; set; }
}

/// <summary>Stanje dijaloga WB+ (WBLOCKP): svaka zatvorena kontura (s rupama) odabranih objekata postaje zasebna datoteka u mapi.</summary>
public sealed class CadPartExportDialogState
{
    public IReadOnlyList<int> ObjectIds { get; set; } = [];

    /// <summary>Mapa u koju se zapisuju partovi.</summary>
    public string Folder { get; set; } = string.Empty;

    /// <summary>Osnovni naziv; datoteka je <c>naziv_nnnn.dxf</c>.</summary>
    public string BaseName { get; set; } = "part";

    /// <summary>Redni broj prvog parta.</summary>
    public int StartNumber { get; set; } = 1;

    /// <summary>Svaki part počinje u (0,0) (donji lijevi kut obuhvatnog pravokutnika); inače zadržava položaj iz crteža.</summary>
    public bool OriginAtCorner { get; set; } = true;

    /// <summary>Zapisane partove odmah dodaj u tekući JOB (uz jednu klasifikaciju za sve).</summary>
    public bool AddToJob { get; set; }
}

/// <summary>Način primjene Quick Select-a na postojeći odabir.</summary>
public enum CadQuickSelectMode
{
    /// <summary>Zamijeni trenutni odabir.</summary>
    Replace,

    /// <summary>Dodaj trenutnom odabiru.</summary>
    Append,
}

/// <summary>
/// Kriterij Quick Select-a: svako polje koje je zadano (nije <c>null</c>) mora odgovarati. <see cref="Exclude"/> = „Not equal"
/// (odabiru se objekti koji NE odgovaraju svim zadanim poljima). Boja i vrsta linije su svojstva sloja objekta.
/// </summary>
public sealed record CadQuickSelectCriteria(
    string? TypeName = null,
    string? Layer = null,
    int? ColorIndex = null,
    string? Linetype = null,
    bool Exclude = false,
    CadQuickSelectMode Mode = CadQuickSelectMode.Replace,
    double? MinArea = null,
    double? MaxArea = null)
{
    /// <summary>Odgovara li entitet kriteriju (prije obrtanja za <see cref="Exclude"/>).</summary>
    public bool Matches(CadEntity entity, CadLayer? layer)
    {
        ArgumentNullException.ThrowIfNull(entity);

        // Boja je stvarna boja objekta: vlastita ako je zadana, inače boja sloja (ByLayer).
        var effectiveColor = entity.Color == CadEntity.ByLayerColor ? layer?.ColorIndex : entity.Color;
        var hit = (TypeName is null || string.Equals(entity.TypeName, TypeName, StringComparison.OrdinalIgnoreCase))
            && (Layer is null || string.Equals(entity.Layer, Layer, StringComparison.OrdinalIgnoreCase))
            && (ColorIndex is null || effectiveColor == ColorIndex)
            && (Linetype is null || string.Equals(layer?.Linetype, Linetype, StringComparison.OrdinalIgnoreCase))
            && AreaMatches(entity);
        return hit != Exclude;
    }

    private bool AreaMatches(CadEntity entity)
    {
        if (MinArea is null && MaxArea is null)
        {
            return true;
        }

        var area = AreaOf(entity);
        return area is { } a && (MinArea is null || a >= MinArea) && (MaxArea is null || a <= MaxArea);
    }

    /// <summary>Površina zatvorenog objekta (kružnica, zatvorena polilinija i sl.); <c>null</c> za otvorene objekte.</summary>
    public static double? AreaOf(CadEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (entity is CadCircle c)
        {
            return Math.PI * c.Radius * c.Radius;
        }

        return CadHatchFill.RingOf(entity) is { Count: >= 3 } ring ? Math.Abs(CadHatchFill.Area(ring)) : null;
    }
}

/// <summary>Odabir jedne točke klikom na crtežu za dijalog (bazna točka, točka umetanja). Ne mijenja dokument.</summary>
internal sealed class CadPickPointTool(string command, string prompt, Action<Point2> picked) : CadTool
{
    public override string Name => command;

    public override CadToolWants Wants => CadToolWants.Point;

    public override string Prompt => prompt;

    public override CadToolOutcome Point(CadToolEnv env, Point2 point)
    {
        picked(point);
        return new CadToolOutcome(null, null, End: true);
    }

    public override CadToolOutcome Finish(CadToolEnv env) => new(null, null, End: true);
}

/// <summary>Odabir objekata za dijalog (klik, okvir, ALL, P), pa Enter. Ne mijenja dokument; dijalog dobiva Id-jeve.</summary>
internal sealed class CadPickObjectsTool(string command, Action<IReadOnlyList<int>> picked) : CadSelectTool([])
{
    public override string Name => command;

    public override string Prompt => SelectPrompt;

    public override bool ClearsSelectionOnEnd => false;

    public override bool ClearsSelectionOnAbort => false;

    public override CadToolOutcome Finish(CadToolEnv env)
    {
        picked([.. env.Selected.Select(e => e.Id)]);
        return new CadToolOutcome(null, null, End: true);
    }
}

public sealed partial class CadViewerViewModel
{
    /// <summary>Zatražen je BLOCK dijalog (naredba BLOCK/B); sučelje ga otvara nad <see cref="BlockDialog"/>.</summary>
    public event EventHandler? BlockDialogRequested;

    /// <summary>Zatražen je INSERT dijalog (naredba INSERT/I).</summary>
    public event EventHandler? InsertDialogRequested;

    /// <summary>Zatražen je WBLOCK dijalog (naredba WBLOCK/W).</summary>
    public event EventHandler? WblockDialogRequested;

    /// <summary>Zatražen je dijalog WB+ (naredba WBLOCKP/WBP).</summary>
    public event EventHandler? PartExportDialogRequested;

    /// <summary>Zatražen je Quick Select dijalog (naredba QSELECT).</summary>
    public event EventHandler? QuickSelectRequested;

    public CadPartExportDialogState PartExportDialog { get; } = new();

    /// <summary>Datoteke koje je CAD upravo zapisao i koje treba predati JOB-u (Spremi, WBLOCK, WB+ uz uključenu opciju).</summary>
    public event EventHandler<IReadOnlyList<string>>? FilesWritten;

    /// <summary>Svako uspješno Spremi / Spremi kao dodaje datoteku u tekući JOB.</summary>
    public bool AddSavesToJob { get; set; }

    private void RaiseFilesWritten(IReadOnlyList<string> paths) => FilesWritten?.Invoke(this, paths);

    public CadBlockDialogState BlockDialog { get; } = new();

    public CadInsertDialogState InsertDialog { get; } = new();

    public CadWblockDialogState WblockDialog { get; } = new();

    /// <summary>Vrste objekata u crtežu (za Quick Select), sortirano.</summary>
    public IReadOnlyList<string> QuickSelectTypes()
        => _document is null ? [] : [.. _document.Entities.Select(e => e.TypeName).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Naziv blokova crteža koji nisu anonimni, sortirano.</summary>
    public IReadOnlyList<string> BlockNames()
        => _document is null ? [] : [.. _document.BlockDefinitions.Where(b => !b.IsAnonymous).Select(b => b.Name).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Quick Select: odabire objekte crteža prema kriteriju (vidljivi i otključani slojevi). Vraća broj odabranih.</summary>
    public int QuickSelect(CadQuickSelectCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        if (_document is null)
        {
            return 0;
        }

        var ids = new List<int>();
        foreach (var entity in _document.Entities)
        {
            var layer = _document.FindLayer(entity.Layer);
            if (layer is { Visible: false } or { Locked: true } or { Frozen: true })
            {
                continue;
            }

            if (criteria.Matches(entity, layer))
            {
                ids.Add(entity.Id);
            }
        }

        if (criteria.Mode == CadQuickSelectMode.Append)
        {
            ids.AddRange(_selection.Ids);
        }

        _selection.Set(ids.Distinct());
        OnSelectionChanged();
        Log(FormattableString.Invariant($"QSELECT: odabrano {_selection.Count}"));
        return _selection.Count;
    }

    /// <summary>Trenutni odabir (za predispunu dijaloga).</summary>
    public IReadOnlyList<int> SelectedIdList() => [.. _selection.Ids.OrderBy(id => id)];

    /// <summary>Odabir objekata za dijalog: korisnik bira na crtežu; po Enteru se dijalog ponovno otvara s Id-jevima.</summary>
    public bool StartDialogObjectPick(string command, Action<IReadOnlyList<int>> picked)
    {
        ArgumentNullException.ThrowIfNull(picked);
        return StartDialogTool(command, new CadPickObjectsTool(command, picked));
    }

    /// <summary>Odabir točke za dijalog (bazna točka ili točka umetanja).</summary>
    public bool StartDialogPointPick(string command, string prompt, Action<double, double> picked)
    {
        ArgumentNullException.ThrowIfNull(picked);
        return StartDialogTool(command, new CadPickPointTool(command, prompt, p => picked(p.X, p.Y)));
    }

    private bool StartDialogTool(string command, CadTool tool)
    {
        if (_document is null)
        {
            return false;
        }

        ResetInquiry();
        _tool = tool;
        _toolDocument = _document;
        _lastToolName = command; // Enter ponavlja naredbu (dijalog), ne odabir
        Log("Naredba: " + command);
        Announce(tool);
        RaiseToolState();
        return true;
    }

    private bool RequestBlockDialog(string command, EventHandler? handler)
    {
        _lastToolName = command;
        if (_document is null || handler is null)
        {
            Log(command + ": nema otvorenog crteža.");
            return false;
        }

        ResetInquiry();
        if (command == "BLOCK")
        {
            // Svako pokretanje počinje prazno; objekti dolaze iz odabira (PICKFIRST) ili se traže prije dijaloga (Esc = odustani).
            BlockDialog.Reset();
            if (_selection.Count == 0)
            {
                return StartDialogObjectPick(command, ids =>
                {
                    if (ids.Count == 0)
                    {
                        Log("BLOCK: nije odabran nijedan objekt.");
                        return;
                    }

                    BlockDialog.ObjectIds = ids;
                    Log("BLOCK: dijalog");
                    handler(this, EventArgs.Empty);
                });
            }

            BlockDialog.ObjectIds = SelectedIdList();
            Log("BLOCK: dijalog");
            handler(this, EventArgs.Empty);
            return true;
        }

        if (command != "INSERT" && _selection.Count > 0)
        {
            // PICKFIRST: već odabrani objekti postaju sadržaj dijaloga.
            WblockDialog.ObjectIds = SelectedIdList();
        }

        Log(command + ": dijalog");
        handler(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Blok s tim nazivom već postoji u crtežu (neovisno o velikim/malim slovima).</summary>
    public bool BlockNameExists(string name)
        => _document is not null && _document.FindBlockDefinition((name ?? string.Empty).Trim()) is not null;

    /// <summary>BLOCK dijalog → stvara blok (jedan korak povijesti). Vraća poruku greške ili <c>null</c>.</summary>
    public string? CreateBlock(CadBlockDialogState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (_document is null)
        {
            return "Nema otvorenog crteža.";
        }

        var name = state.Name.Trim();
        if (!CadBlockDefinition.IsValidName(name))
        {
            return "Neispravan naziv bloka (prazan ili sadrži < > / \\ \" : ; ? * | , = `).";
        }

        var exists = _document.FindBlockDefinition(name) is not null;
        if (exists && !state.ReplaceExisting)
        {
            return "Blok naziva " + name + " već postoji. Odaberite drugi naziv.";
        }

        var chosen = EntitiesOf(state.ObjectIds);
        if (chosen.Count == 0)
        {
            return "Odaberite barem jedan objekt.";
        }

        var basePoint = new CadPoint(state.BaseX, state.BaseY);
        var definition = new CadBlockDefinition(name, basePoint, [.. chosen.Select(e => e with { Id = 0 })], state.Units);
        _document.DefineBlock(definition);
        state.ReplaceExisting = false;
        var description = FormattableString.Invariant($"BLOCK {name} ({chosen.Count})");
        var remove = state.Retention == CadBlockRetention.Retain ? [] : chosen.Select(e => e.Id).ToList();
        var add = state.Retention == CadBlockRetention.ConvertToBlock
            ? new List<CadEntity> { new CadInsert(0, ActiveLayerOrDefault(), definition, basePoint) }
            : [];

        // Zamjena postojećeg bloka: sva dosadašnja umetanja dobivaju novu definiciju (kao REDEFINE u AutoCAD-u).
        var replaced = exists
            ? _document.Entities.OfType<CadInsert>()
                .Where(i => string.Equals(i.BlockName, name, StringComparison.OrdinalIgnoreCase) && !remove.Contains(i.Id))
                .Select(i => (CadEntity)(i with { Definition = definition }))
                .ToList()
            : [];
        if (remove.Count > 0 || add.Count > 0 || replaced.Count > 0)
        {
            _ = CommitToolEdit(new CadToolEdit(remove, add, replaced, description), selectAdded: false);
        }

        _selection.Clear();
        OnSelectionChanged();
        Log("  " + description);
        return null;
    }

    /// <summary>INSERT dijalog → učitava blok iz datoteke (ako je zadana) i vraća definiciju; <c>null</c> + greška ako ne uspije.</summary>
    public CadBlockDefinition? ResolveInsertBlock(CadInsertDialogState state, out string? error)
    {
        ArgumentNullException.ThrowIfNull(state);
        error = null;
        if (_document is null)
        {
            error = "Nema otvorenog crteža.";
            return null;
        }

        if (state.FilePath.Length > 0)
        {
            return LoadBlockFromFile(state, out error);
        }

        if (_document.FindBlockDefinition(state.Name.Trim()) is { } found)
        {
            return found;
        }

        error = "Blok '" + state.Name.Trim() + "' ne postoji.";
        return null;
    }

    private CadBlockDefinition? LoadBlockFromFile(CadInsertDialogState state, out string? error)
    {
        error = null;
        var name = state.Name.Trim();
        if (name.Length == 0)
        {
            name = Path.GetFileNameWithoutExtension(state.FilePath);
        }

        if (!CadBlockDefinition.IsValidName(name))
        {
            error = "Naziv bloka '" + name + "' nije ispravan. Promijenite ga.";
            return null;
        }

        try
        {
            var result = _loader.Load(state.FilePath);
            if (!result.Succeeded || result.Document is not { } loaded)
            {
                error = string.IsNullOrWhiteSpace(result.Error) ? "Datoteka se ne može učitati." : result.Error;
                return null;
            }

            if (loaded.Entities.Count == 0)
            {
                error = "Datoteka nema objekata.";
                return null;
            }

            // Blok iz datoteke: bazna točka je ishodište datoteke (kao WBLOCK), ugniježđene definicije se prenose u crtež.
            foreach (var nested in loaded.BlockDefinitions)
            {
                _document!.DefineBlock(nested, fromFile: true);
            }

            var definition = new CadBlockDefinition(name, new CadPoint(0, 0), [.. loaded.Entities.Select(e => e with { Id = 0 })], loaded.SourceUnits ?? CadDrawingUnits.Unitless);
            foreach (var layer in loaded.Layers)
            {
                if (_document!.FindLayer(layer.Name) is null)
                {
                    _document.AddLayer(layer);
                }
            }

            AfterLayerChange();
            _document!.DefineBlock(definition);
            return definition;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            error = "Datoteka se ne može učitati: " + ex.Message;
            return null;
        }
    }

    /// <summary>
    /// Faktor mjerila zbog razlike jedinica bloka i crteža (kao „insert units" u AutoCAD-u); 1 kad je nepoznat ili jednak.
    /// </summary>
    public double InsertUnitsFactor(CadBlockDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (_document is null
            || CadDrawingUnitsInfo.MillimetersPerUnit(definition.Units) is not { } from
            || CadDrawingUnitsInfo.MillimetersPerUnit(_document.SourceUnits ?? CadDrawingUnits.Unitless) is not { } to
            || to <= 0.0)
        {
            return 1.0;
        }

        return from / to;
    }

    /// <summary>INSERT dijalog → umeće blok (jedan korak povijesti). Vraća poruku greške ili <c>null</c>.</summary>
    public string? InsertBlock(CadInsertDialogState state, double x, double y, double rotationDegrees)
    {
        ArgumentNullException.ThrowIfNull(state);
        var definition = ResolveInsertBlock(state, out var error);
        if (definition is null)
        {
            return error;
        }

        if (!double.IsFinite(state.Scale) || Math.Abs(state.Scale) < 1e-9)
        {
            return "Mjerilo mora biti različito od nule.";
        }

        var scale = Math.Abs(state.Scale) * InsertUnitsFactor(definition);
        var mirrored = state.Mirrored != (state.Scale < 0);
        var rotation = ((rotationDegrees % 360.0) + 360.0) % 360.0;
        var insert = new CadInsert(0, ActiveLayerOrDefault(), definition, new CadPoint(x, y), scale, rotation, mirrored);
        var description = "INSERT " + definition.Name;
        if (state.Explode)
        {
            var parts = CadExplode.Of(insert, insert.Layer);
            if (parts is null || parts.Count == 0)
            {
                return "Blok je prazan.";
            }

            _ = CommitToolEdit(new CadToolEdit([], [.. parts], [], description + " (razbijeno)"), selectAdded: true);
        }
        else
        {
            _ = CommitToolEdit(new CadToolEdit([], [insert], [], description), selectAdded: true);
        }

        Log("  " + description);
        return null;
    }

    /// <summary>WBLOCK dijalog → zapisuje datoteku. Vraća poruku greške ili <c>null</c>.</summary>
    public string? WriteWblock(CadWblockDialogState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (_document is null)
        {
            return "Nema otvorenog crteža.";
        }

        var path = state.FilePath.Trim().Trim('"');
        if (path.Length == 0 || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return "Zadajte ispravnu putanju datoteke.";
        }

        if (!path.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase))
        {
            path += ".dwg";
        }

        List<CadEntity> chosen;
        var basePoint = new CadPoint(state.BaseX, state.BaseY);
        switch (state.Source)
        {
            case CadWblockSource.Block:
            {
                if (_document.FindBlockDefinition(state.BlockName.Trim()) is not { } block)
                {
                    return "Blok '" + state.BlockName.Trim() + "' ne postoji.";
                }

                basePoint = block.BasePoint;
                chosen = [.. block.Entities.Select(e => e with { Id = 0 })];
                break;
            }

            case CadWblockSource.EntireDrawing:
                chosen = [.. _document.Entities];
                basePoint = new CadPoint(state.BaseX, state.BaseY);
                break;
            default:
                chosen = EntitiesOf(state.ObjectIds);
                break;
        }

        if (chosen.Count == 0)
        {
            return "Nema objekata za zapis.";
        }

        var error = WriteBlockFile(path, basePoint, chosen);
        if (error is not null)
        {
            return error;
        }

        if (state.Source == CadWblockSource.Objects && state.Retention != CadBlockRetention.Retain)
        {
            var ids = chosen.Select(e => e.Id).ToList();
            var add = state.Retention == CadBlockRetention.ConvertToBlock
                ? [new CadInsert(0, ActiveLayerOrDefault(), new CadBlockDefinition(Path.GetFileNameWithoutExtension(path), basePoint, [.. chosen.Select(e => e with { Id = 0 })], state.Units), basePoint)]
                : new List<CadEntity>();
            _ = CommitToolEdit(new CadToolEdit(ids, add, [], "WBLOCK " + Path.GetFileName(path)), selectAdded: false);
        }

        Log(FormattableString.Invariant($"  WBLOCK: zapisano {chosen.Count} objekata u {path}"));
        if (state.AddToJob)
        {
            RaiseFilesWritten([path]);
        }

        return null;
    }

    private bool RequestPartExportDialog()
    {
        _lastToolName = "WBLOCKP";
        var handler = PartExportDialogRequested;
        if (_document is null || handler is null)
        {
            Log("WBLOCKP: nema otvorenog crteža.");
            return false;
        }

        ResetInquiry();
        if (_selection.Count == 0)
        {
            return StartDialogObjectPick("WBLOCKP", ids =>
            {
                if (ids.Count == 0)
                {
                    Log("WBLOCKP: nije odabran nijedan objekt.");
                    return;
                }

                PartExportDialog.ObjectIds = ids;
                handler(this, EventArgs.Empty);
            });
        }

        PartExportDialog.ObjectIds = SelectedIdList();
        Log("WBLOCKP: dijalog");
        handler(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// WB+ dijalog → svaki part (zatvorena kontura s rupama) zapisuje u <c>mapa\naziv_nnnn.dxf</c>. Osi i kote se ne uzimaju. Postojeće
    /// datoteke se ne prepisuju. Vraća poruku greške ili <c>null</c>.
    /// </summary>
    public string? WritePartFiles(CadPartExportDialogState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (_document is null)
        {
            return "Nema otvorenog crteža.";
        }

        var folder = state.Folder.Trim().Trim('"');
        if (folder.Length == 0 && state.AddToJob)
        {
            // „Dodaj u JOB” bez mape: partovi idu izravno u JOB; datoteke ostaju u internoj mapi aplikacije (izvor pozicija), ne u korisnikovoj mapi.
            folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Inostvor",
                "JobParts",
                FormattableString.Invariant($"{DateTime.Now:yyyyMMdd-HHmmss}"));
        }

        if (folder.Length == 0 || folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return "Odaberite ispravnu mapu (ili uključite „Dodaj u JOB” i ostavite mapu praznom).";
        }

        var name = state.BaseName.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return "Osnovni naziv je prazan ili sadrži nedopuštene znakove.";
        }

        if (state.StartNumber < 0 || state.StartNumber > 9999)
        {
            return "Početni broj mora biti od 0 do 9999.";
        }

        var chosen = EntitiesOf(state.ObjectIds)
            .Where(e => !string.Equals(e.Layer, CadDimension.AxisLayerName, StringComparison.OrdinalIgnoreCase) && e is not CadDimension)
            .ToList();
        var split = CadPartSplitter.Split(chosen);
        if (split.Parts.Count == 0)
        {
            return "Među odabranim objektima nema zatvorenih kontura.";
        }

        if (state.StartNumber + split.Parts.Count - 1 > 9999)
        {
            return "Redni brojevi prelaze 9999.";
        }

        var paths = new List<string>(split.Parts.Count);
        for (var i = 0; i < split.Parts.Count; i++)
        {
            var path = Path.Combine(folder, FormattableString.Invariant($"{name}_{state.StartNumber + i:D4}.dxf"));
            if (File.Exists(path))
            {
                return "Datoteka već postoji: " + Path.GetFileName(path) + ". Promijenite naziv, početni broj ili mapu.";
            }

            paths.Add(path);
        }

        try
        {
            _ = Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }

        for (var i = 0; i < split.Parts.Count; i++)
        {
            var part = split.Parts[i];
            var origin = state.OriginAtCorner ? new CadPoint(part.Bounds.MinX, part.Bounds.MinY) : new CadPoint(0, 0);
            var error = WriteBlockFile(paths[i], origin, [.. part.Entities]);
            if (error is not null)
            {
                return Path.GetFileName(paths[i]) + ": " + error;
            }
        }

        Log(FormattableString.Invariant($"  WBLOCKP: zapisano {paths.Count} partova u {folder}"));
        if (state.AddToJob)
        {
            RaiseFilesWritten(paths);
        }

        if (split.SkippedOpen > 0)
        {
            Log(FormattableString.Invariant($"  WBLOCKP: preskočeno {split.SkippedOpen} objekata koji ne čine zatvorenu konturu."));
        }

        if (split.SkippedDuplicates > 0)
        {
            Log(FormattableString.Invariant($"  WBLOCKP: preskočeno {split.SkippedDuplicates} kontura koje leže točno jedna preko druge."));
        }

        return null;
    }

    private List<CadEntity> EntitiesOf(IReadOnlyList<int> ids)
        => _document is null ? [] : [.. ids.Select(_document.FindEntity).OfType<CadEntity>()];

    private string ActiveLayerOrDefault() => _activeLayerName ?? CadDocument.DefaultLayerName;
}
