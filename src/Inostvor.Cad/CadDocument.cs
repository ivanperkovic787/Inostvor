namespace Inostvor.Cad;

/// <summary>
/// CAD dokument (ADR-048 §4): entiteti, slojevi, evidencija nepodržanih entiteta, putanja izvora i stanje „izmijenjeno".
/// Ne ovisi o netDxf-u ni o JOB-u. Izvorna datoteka nikad se ne mijenja kroz dokument (§1a t. 1).
/// </summary>
public sealed class CadDocument
{
    /// <summary>Sloj koji postoji uvijek (kao u DXF-u).</summary>
    public const string DefaultLayerName = "0";

    /// <summary>Najveći broj korisničkih radnji u povijesti; najstarija se odbacuje.</summary>
    public const int HistoryCapacity = 100;

    private readonly List<CadEntity> _entities = [];
    private readonly List<CadLayer> _layers = [new CadLayer(DefaultLayerName)];
    private readonly List<CadDimStyle> _dimStyles = [CadDimStyle.Default];
    private readonly List<UnsupportedEntity> _unsupported = [];
    private readonly List<string> _warnings = [];
    private readonly List<CadAttributeLossItem> _attributeLoss = [];
    private int _entitiesWithAttributeLoss;
    private int _nextId = 1;
    private long _revision;
    private long _savedRevision;
    private int _removedEntityCount;

    // Identitet stanja: samo revizije nastale Undo/Redo-om imaju zapis (upis jednom); ostale revizije su same svoj identitet.
    private readonly Dictionary<long, long> _restoredStateOfRevision = [];
    private readonly List<CadHistoryStep> _undoSteps = [];
    private readonly List<CadHistoryStep> _redoSteps = [];

    public CadDocument(string? sourcePath = null)
    {
        SourcePath = sourcePath;
        Entities = _entities.AsReadOnly();
        Layers = _layers.AsReadOnly();
        DimStyles = _dimStyles.AsReadOnly();
        Unsupported = _unsupported.AsReadOnly();
        Warnings = _warnings.AsReadOnly();
        AttributeLoss = _attributeLoss.AsReadOnly();
    }

    /// <summary>Putanja izvorne datoteke (ili <c>null</c> za novi crtež). Samo za čitanje i za zabranu prepisivanja.</summary>
    public string? SourcePath { get; }

    public IReadOnlyList<CadEntity> Entities { get; }

    public IReadOnlyList<CadLayer> Layers { get; }

    /// <summary>Stilovi kotiranja (DIMSTYLE); uvijek sadrži barem zadani stil.</summary>
    public IReadOnlyList<CadDimStyle> DimStyles { get; }

    /// <summary>Entiteti iz izvornika koje CAD ne modelira (neće postojati u izvezenom DXF-u).</summary>
    public IReadOnlyList<UnsupportedEntity> Unsupported { get; }

    /// <summary>Upozorenja pri otvaranju (npr. nesklad brojeva entiteta). Nikad se ne briše tiho.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Atributi izvornika koje model ne cuva (entitet/sloj) i koliko ih je zahvaceno; neće postojati u izvezenoj datoteci.</summary>
    public IReadOnlyList<CadAttributeLossItem> AttributeLoss { get; }

    /// <summary>Broj entiteta koji nose barem jedan atribut koji se gubi.</summary>
    public int EntitiesWithAttributeLoss => _entitiesWithAttributeLoss;

    public bool HasAttributeLoss => _attributeLoss.Count > 0;

    /// <summary>
    /// Brojač izmjena modela: raste za 1 pri SVAKOJ stvarnoj izmjeni (entitet dodan/uklonjen, sloj dodan/promijenjen).
    /// Neučinkovite radnje (npr. uklanjanje nepostojećeg, dodavanje postojećeg sloja) i evidencija nepodržanih entiteta, upozorenja i
    /// gubitka atributa ga NE mijenjaju. Undo i Redo ga podižu za 1, a RemoveRange za 1 po uklonjenom entitetu. Nikad se ne smanjuje i ne prelijeva se tiho (provjerena aritmetika).
    /// </summary>
    public long Revision => _revision;

    /// <summary>
    /// Neto broj entiteta uklonjenih (<see cref="Remove"/>, <see cref="RemoveRange"/>) otkako je dokument izgrađen; nepostojeći Id ga ne
    /// mijenja, a <see cref="Undo"/> ga smanjuje za broj vraćenih entiteta. Ne vraća se na nulu spremanjem. Brojke o gubitku atributa (<see cref="AttributeLoss"/>,
    /// <see cref="EntitiesWithAttributeLoss"/>) bilježe se pri otvaranju i ne prate uklanjanje, pa ovaj brojač označava da više ne
    /// odgovaraju trenutnom sadržaju.
    /// </summary>
    public int RemovedEntityCount => _removedEntityCount;

    /// <summary>Revizija koja je zadnja otvorena ili spremljena (vidi <see cref="MarkSaved"/>).</summary>
    public long SavedRevision => _savedRevision;

    /// <summary>
    /// Identitet trenutnog stanja sadržaja. Bez Undo/Redo-a jednak je <see cref="Revision"/>; Undo/Redo daje novu reviziju, ali se
    /// identitet vraća na identitet stanja koje je vraćeno. Isti identitet znači isti sadržaj.
    /// </summary>
    public long StateId => StateOf(_revision);

    /// <summary>
    /// Izmijenjeno od otvaranja/zadnjeg spremanja: <c>StateOf(Revision) != StateOf(SavedRevision)</c>. Bez Undo/Redo-a to je točno
    /// <c>Revision != SavedRevision</c> (dodaj pa ukloni entitet ostaje izmijenjeno). Undo/Redo koji vrati spremljeno stanje
    /// čini dokument čistim; sadržaj dostignut drugim putem NE prepoznaje se kao spremljen (sigurna strana: ostaje izmijenjeno).
    /// </summary>
    public bool IsDirty => StateOf(_revision) != StateOf(_savedRevision);

    private long StateOf(long revision) => _restoredStateOfRevision.TryGetValue(revision, out var state) ? state : revision;

    /// <summary>Ima li radnja koja se može poništiti.</summary>
    public bool CanUndo => _undoSteps.Count > 0;

    /// <summary>Ima li poništena radnja koja se može ponoviti.</summary>
    public bool CanRedo => _redoSteps.Count > 0;

    /// <summary>Opis radnje koju bi Undo poništio (<c>null</c> ako je nema).</summary>
    public string? UndoDescription => _undoSteps.Count > 0 ? _undoSteps[^1].Description : null;

    /// <summary>Opis radnje koju bi Redo ponovio (<c>null</c> ako je nema).</summary>
    public string? RedoDescription => _redoSteps.Count > 0 ? _redoSteps[^1].Description : null;

    /// <summary>
    /// Radna datoteka koju je INOSTVOR zapisao (Spremi kao / Spremi); <c>null</c> dok dokument nije spremljen. Zasebna od
    /// <see cref="SourcePath"/> (izvor se nikad ne pise). Postavlja je ISKLJUCIVO <see cref="MarkSavedTo"/>, zajedno sa spremljenom revizijom.
    /// </summary>
    public string? FilePath { get; private set; }

    /// <summary>SHA-256 (hex, mala slova) zadnje USPJESNO spremljene verzije <see cref="FilePath"/>; ne mijenja se pri neuspjehu.</summary>
    public string? FileSha256 { get; private set; }

    /// <summary>
    /// Podize se tek NAKON potpuno dovrsene promjene i samo na stvarnom prijelazu <see cref="IsDirty"/> ili promjeni <see cref="FilePath"/>
    /// (ne na svaku reviziju). Izvodi se sinkrono na niti koja mijenja dokument; dokument nije thread-safe. Iznimka obrade propagira
    /// pozivatelju PO zavrsetku promjene (stanje ostaje dosljedno).
    /// </summary>
    public event EventHandler? StateChanged;

    public bool HasUnsupported => _unsupported.Count > 0;

    public CadLayer? FindLayer(string name)
        => _layers.Find(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));

    public CadEntity? FindEntity(int id) => _entities.Find(e => e.Id == id);

    /// <summary>Dodaje sloj; ako već postoji (bez obzira na velika/mala slova) vraća postojeći i ništa ne mijenja.</summary>
    public CadLayer AddLayer(CadLayer layer, string? undoDescription = null)
    {
        ArgumentNullException.ThrowIfNull(layer);
        var existing = FindLayer(layer.Name);
        if (existing is not null)
        {
            return existing;
        }

        CommitTableChange(undoDescription, () => _layers.Add(layer));
        return layer;
    }

    /// <summary>Zamjenjuje svojstva postojećeg sloja (boja, vidljivost, zaključanost, zamrznutost). Naziv se ne mijenja.</summary>
    public void UpdateLayer(CadLayer layer, string? undoDescription = null)
    {
        ArgumentNullException.ThrowIfNull(layer);
        var index = _layers.FindIndex(l => string.Equals(l.Name, layer.Name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            throw new InvalidOperationException($"Sloj '{layer.Name}' ne postoji.");
        }

        CommitTableChange(undoDescription, () => _layers[index] = layer with { Name = _layers[index].Name });
    }

    /// <summary>
    /// Briše sloj. Nije dopušteno za sloj „0” i za sloj na kojem ima objekata (poruka kaže zašto). Vraća <c>null</c> kad je obrisan,
    /// inače razlog odbijanja. Povijest se briše kao i kod ostalih izmjena slojeva.
    /// </summary>
    public string? RemoveLayer(string name, string? undoDescription = null)
    {
        var index = _layers.FindIndex(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return $"Sloj '{name}' ne postoji.";
        }

        if (string.Equals(_layers[index].Name, DefaultLayerName, StringComparison.Ordinal))
        {
            return "Sloj 0 se ne može obrisati.";
        }

        if (_entities.Exists(e => string.Equals(e.Layer, _layers[index].Name, StringComparison.OrdinalIgnoreCase)))
        {
            return $"Sloj '{_layers[index].Name}' sadrži objekte pa se ne može obrisati.";
        }

        CommitTableChange(undoDescription, () => _layers.RemoveAt(index));
        return null;
    }

    /// <summary>
    /// Preimenuje sloj i prebacuje sve njegove objekte na novi naziv. Sloj „0” se ne preimenuje, a novi naziv ne smije biti prazan ni
    /// već postojati. Vraća <c>null</c> kad je uspjelo, inače razlog odbijanja.
    /// </summary>
    public string? RenameLayer(string oldName, string newName, string? undoDescription = null)
    {
        newName = (newName ?? string.Empty).Trim();
        var index = _layers.FindIndex(l => string.Equals(l.Name, oldName, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return $"Sloj '{oldName}' ne postoji.";
        }

        var current = _layers[index];
        if (string.Equals(current.Name, DefaultLayerName, StringComparison.Ordinal))
        {
            return "Sloj 0 se ne može preimenovati.";
        }

        if (newName.Length == 0)
        {
            return "Naziv sloja ne smije biti prazan.";
        }

        if (string.Equals(current.Name, newName, StringComparison.Ordinal))
        {
            return null;
        }

        if (_layers.Exists(l => string.Equals(l.Name, newName, StringComparison.OrdinalIgnoreCase)))
        {
            return $"Sloj '{newName}' već postoji.";
        }

        CommitTableChange(undoDescription, () =>
        {
            for (var i = 0; i < _entities.Count; i++)
            {
                if (string.Equals(_entities[i].Layer, current.Name, StringComparison.OrdinalIgnoreCase))
                {
                    _entities[i] = _entities[i] with { Layer = newName };
                }
            }

            _layers[index] = current with { Name = newName };
        });
        return null;
    }

    public CadDimStyle? FindDimStyle(string name)
        => _dimStyles.Find(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Broj kota koje koriste stil.</summary>
    public int DimStyleUsage(string name)
        => _entities.Count(e => e is CadDimension d && string.Equals(d.Style.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Dodaje stil kotiranja; ako već postoji (bez obzira na velika/mala slova) vraća postojeći i ništa ne mijenja.</summary>
    public CadDimStyle AddDimStyle(CadDimStyle style, string? undoDescription = null)
    {
        ArgumentNullException.ThrowIfNull(style);
        if (style.Validate() is { } problem)
        {
            throw new ArgumentException(problem, nameof(style));
        }

        var existing = FindDimStyle(style.Name);
        if (existing is not null)
        {
            return existing;
        }

        CommitTableChange(undoDescription, () => _dimStyles.Add(style));
        return style;
    }

    /// <summary>
    /// Zamjenjuje postavke postojećeg stila (naziv se ne mijenja) i osvježava SVE kote koje ga koriste. Kao i izmjene slojeva briše
    /// povijest (tablica stilova nije dio koraka povijesti). Vraća <c>null</c> kad je uspjelo, inače razlog.
    /// </summary>
    public string? UpdateDimStyle(CadDimStyle style, string? undoDescription = null, bool refreshDimensions = true)
    {
        ArgumentNullException.ThrowIfNull(style);
        var index = _dimStyles.FindIndex(s => string.Equals(s.Name, style.Name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return $"Stil kotiranja '{style.Name}' ne postoji.";
        }

        var updated = style with { Name = _dimStyles[index].Name };
        if (updated.Validate() is { } problem)
        {
            return problem;
        }

        CommitTableChange(undoDescription, () =>
        {
            _dimStyles[index] = updated;
            if (!refreshDimensions)
            {
                return; // samo zadane vrijednosti stila (nove kote); postojeće kote zadržavaju vlastite vrijednosti
            }

            for (var i = 0; i < _entities.Count; i++)
            {
                if (_entities[i] is CadDimension d && string.Equals(d.Style.Name, updated.Name, StringComparison.OrdinalIgnoreCase))
                {
                    _entities[i] = d with { Style = updated };
                }
            }
        });
        return null;
    }

    /// <summary>Briše stil. Nije dopušteno za zadani stil i za stil koji koriste kote. Vraća <c>null</c> kad je obrisan, inače razlog.</summary>
    public string? RemoveDimStyle(string name, string? undoDescription = null)
    {
        var index = _dimStyles.FindIndex(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return $"Stil kotiranja '{name}' ne postoji.";
        }

        if (string.Equals(_dimStyles[index].Name, CadDimStyle.DefaultName, StringComparison.OrdinalIgnoreCase))
        {
            return $"Zadani stil '{CadDimStyle.DefaultName}' se ne može obrisati.";
        }

        if (DimStyleUsage(_dimStyles[index].Name) > 0)
        {
            return $"Stil '{_dimStyles[index].Name}' koriste kote pa se ne može obrisati.";
        }

        CommitTableChange(undoDescription, () => _dimStyles.RemoveAt(index));
        return null;
    }

    /// <summary>Preimenuje stil (i stil zapisan u njegovim kotama). Zadani stil se ne preimenuje. Vraća <c>null</c> kad je uspjelo, inače razlog.</summary>
    public string? RenameDimStyle(string oldName, string newName, string? undoDescription = null)
    {
        newName = (newName ?? string.Empty).Trim();
        var index = _dimStyles.FindIndex(s => string.Equals(s.Name, oldName, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return $"Stil kotiranja '{oldName}' ne postoji.";
        }

        var current = _dimStyles[index];
        if (string.Equals(current.Name, CadDimStyle.DefaultName, StringComparison.OrdinalIgnoreCase))
        {
            return $"Zadani stil '{CadDimStyle.DefaultName}' se ne može preimenovati.";
        }

        if (newName.Length == 0)
        {
            return "Naziv stila ne smije biti prazan.";
        }

        if (string.Equals(current.Name, newName, StringComparison.Ordinal))
        {
            return null;
        }

        if (_dimStyles.Exists(s => string.Equals(s.Name, newName, StringComparison.OrdinalIgnoreCase)))
        {
            return $"Stil '{newName}' već postoji.";
        }

        var renamed = current with { Name = newName };
        CommitTableChange(undoDescription, () =>
        {
            _dimStyles[index] = renamed;
            for (var i = 0; i < _entities.Count; i++)
            {
                if (_entities[i] is CadDimension d && string.Equals(d.Style.Name, current.Name, StringComparison.OrdinalIgnoreCase))
                {
                    _entities[i] = d with { Style = renamed };
                }
            }
        });
        return null;
    }

    /// <summary>Dodaje entitet i dodjeljuje mu novi stabilan Id. Sloj mora postojati. Vraća dodani entitet.</summary>
    public CadEntity Add(CadEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (FindLayer(entity.Layer) is null)
        {
            throw new InvalidOperationException($"Sloj '{entity.Layer}' ne postoji.");
        }

        var before = Snapshot();
        Touch();
        ClearHistory();
        var added = entity with { Id = _nextId++ };
        _entities.Add(added);
        Notify(before);
        return added;
    }

    /// <summary>Uklanja entitet po Id-u; vraća false ako ga nema.</summary>
    public bool Remove(int id)
    {
        var index = _entities.FindIndex(e => e.Id == id);
        if (index < 0)
        {
            return false;
        }

        var before = Snapshot();
        Touch();
        ClearHistory();
        _entities.RemoveAt(index);
        _removedEntityCount++;
        Notify(before);
        return true;
    }

    /// <summary>
    /// Uklanja skup entiteta kao JEDNU evidentiranu korisničku radnju (jedan korak povijesti). Nepostojeći i dupli Id-evi se
    /// preskaču; ako nema što ukloniti, vraća prazno bez revizije i bez koraka. Revizija raste za 1 po uklonjenom entitetu.
    /// Pri nedostatku prostora u reviziji baca <see cref="OverflowException"/> BEZ ikakve promjene. Vraća Id-eve uklonjenih entiteta.
    /// Događaj <see cref="StateChanged"/> podiže se tek nakon potpuno objavljene promjene; iznimka rukovatelja ne poništava promjenu.
    /// </summary>
    public IReadOnlyList<int> RemoveRange(IReadOnlyCollection<int> ids, string description)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        var wanted = new HashSet<int>(ids);
        var items = new List<CadRemovedItem>();
        for (var i = 0; i < _entities.Count; i++)
        {
            if (wanted.Contains(_entities[i].Id))
            {
                items.Add(new CadRemovedItem(i, _entities[i]));
            }
        }

        if (items.Count == 0)
        {
            return [];
        }

        var k = items.Count;
        if (_revision > long.MaxValue - k)
        {
            throw new OverflowException("Brojač izmjena dokumenta je iscrpljen.");
        }

        var removedIds = items.Select(x => x.Entity.Id).ToArray();
        var step = new CadHistoryStep(description, items.AsReadOnly(), StateOf(_revision), _revision + k);
        _undoSteps.EnsureCapacity(Math.Min(_undoSteps.Count + 1, HistoryCapacity + 1));

        var before = Snapshot();
        for (var j = k - 1; j >= 0; j--)
        {
            _entities.RemoveAt(items[j].Index);
        }

        _revision += k;
        _removedEntityCount += k;
        _redoSteps.Clear();
        _undoSteps.Add(step);
        if (_undoSteps.Count > HistoryCapacity)
        {
            _undoSteps.RemoveAt(0);
        }

        Notify(before);
        return removedIds;
    }

    /// <summary>
    /// Poništava zadnju evidentiranu radnju: vraća uklonjene entitete na ISTE položaje s istim Id-evima i instancama.
    /// Revizija raste za 1, a identitet stanja vraća se na stanje prije radnje. Sve se prvo provjeri bez mutacije; pri bilo kojoj
    /// grešci baca iznimku, ništa se ne mijenja, a korak ostaje na stogu. Atomarno do <see cref="StateChanged"/>: iznimka
    /// rukovatelja propagira, ali je promjena tada već potpuno objavljena. Vraća Id-eve vraćenih entiteta.
    /// </summary>
    public IReadOnlyList<int> Undo()
    {
        RestoredViewSettings = null;
        if (_undoSteps.Count == 0)
        {
            throw new InvalidOperationException("Nema radnje za poništavanje.");
        }

        var step = _undoSteps[^1];
        if (step.IsSnapshot)
        {
            return UndoSnapshot(step);
        }

        var items = step.Items;
        var k = items.Count;
        if (StateOf(_revision) != step.StateAfter)
        {
            throw new InvalidOperationException("Stanje dokumenta ne odgovara radnji koja se poništava.");
        }

        var present = new HashSet<int>(_entities.Select(e => e.Id));
        var seen = new HashSet<int>();
        var previousIndex = -1;
        for (var j = 0; j < k; j++)
        {
            var item = items[j];
            if (item.Index <= previousIndex || item.Index > _entities.Count + j)
            {
                throw new InvalidOperationException("Položaj entiteta za vraćanje nije valjan.");
            }

            previousIndex = item.Index;
            if (present.Contains(item.Entity.Id) || !seen.Add(item.Entity.Id) || item.Entity.Id >= _nextId)
            {
                throw new InvalidOperationException("Entitet za vraćanje nije valjan ili već postoji.");
            }

            if (FindLayer(item.Entity.Layer) is null)
            {
                throw new InvalidOperationException($"Sloj '{item.Entity.Layer}' ne postoji.");
            }
        }

        if (k > _removedEntityCount)
        {
            throw new InvalidOperationException("Brojač uklonjenih entiteta nije dosljedan.");
        }

        EnsureRevisionRoom(1);
        var restoredIds = items.Select(x => x.Entity.Id).ToArray();
        _entities.EnsureCapacity(_entities.Count + k);
        _restoredStateOfRevision.EnsureCapacity(_restoredStateOfRevision.Count + 1);
        _redoSteps.EnsureCapacity(_redoSteps.Count + 1);

        var before = Snapshot();
        for (var j = 0; j < k; j++)
        {
            _entities.Insert(items[j].Index, items[j].Entity);
        }

        _revision++;
        _restoredStateOfRevision[_revision] = step.StateBefore;
        _removedEntityCount -= k;
        _undoSteps.RemoveAt(_undoSteps.Count - 1);
        _redoSteps.Add(step);
        Notify(before);
        return restoredIds;
    }

    /// <summary>
    /// Ponavlja zadnju poništenu radnju (ponovno uklanja iste entitete). Pravila atomarnosti i grešaka kao kod <see cref="Undo"/>.
    /// Vraća Id-eve uklonjenih entiteta.
    /// </summary>
    public IReadOnlyList<int> Redo()
    {
        RestoredViewSettings = null;
        if (_redoSteps.Count == 0)
        {
            throw new InvalidOperationException("Nema radnje za ponavljanje.");
        }

        var step = _redoSteps[^1];
        if (step.IsSnapshot)
        {
            return RedoSnapshot(step);
        }

        var items = step.Items;
        var k = items.Count;
        if (StateOf(_revision) != step.StateBefore)
        {
            throw new InvalidOperationException("Stanje dokumenta ne odgovara radnji koja se ponavlja.");
        }

        var indexOfId = new Dictionary<int, int>();
        for (var i = 0; i < _entities.Count; i++)
        {
            indexOfId[_entities[i].Id] = i;
        }

        foreach (var item in items)
        {
            if (!indexOfId.TryGetValue(item.Entity.Id, out var index)
                || index != item.Index
                || !ReferenceEquals(_entities[index], item.Entity))
            {
                throw new InvalidOperationException("Entitet za ponovno uklanjanje ne odgovara zapisu radnje.");
            }
        }

        EnsureRevisionRoom(1);
        var removedIds = items.Select(x => x.Entity.Id).ToArray();
        _restoredStateOfRevision.EnsureCapacity(_restoredStateOfRevision.Count + 1);
        _undoSteps.EnsureCapacity(Math.Min(_undoSteps.Count + 1, HistoryCapacity + 1));

        var before = Snapshot();
        for (var j = k - 1; j >= 0; j--)
        {
            _entities.RemoveAt(items[j].Index);
        }

        _revision++;
        _restoredStateOfRevision[_revision] = step.StateAfter;
        _removedEntityCount += k;
        _redoSteps.RemoveAt(_redoSteps.Count - 1);
        _undoSteps.Add(step);
        if (_undoSteps.Count > HistoryCapacity)
        {
            _undoSteps.RemoveAt(0);
        }

        Notify(before);
        return removedIds;
    }

    /// <summary>
    /// Crtanje i izmjena kao JEDNA evidentirana korisnička radnja (jedan korak Undo/Redo): ukloni <paramref name="removeIds"/>, zamijeni
    /// entitete iz <paramref name="replacements"/> NA ISTOM MJESTU i s ISTIM Id-em, dodaj <paramref name="additions"/> na kraj s novim
    /// stabilnim Id-evima. Sve se prvo provjeri (sloj mora postojati, zamjena mora imati postojeći Id, Id ne smije biti i uklonjen i
    /// zamijenjen); pri grešci se NE mijenja ništa. Bez ikakve stvarne promjene vraća prazno, bez revizije i bez koraka. Revizija raste
    /// za 1 po zahvaćenom entitetu. Vraća dodane entitete (s dodijeljenim Id-evima), istim redom kao <paramref name="additions"/>.
    /// Događaj <see cref="StateChanged"/> podiže se tek nakon potpuno objavljene promjene. S <paramref name="continueGroup"/> se izmjena
    /// pridružuje zadnjem koraku povijesti (ako je izravno prethodni): cijela naredba je tada jedan Undo.
    /// </summary>
    public IReadOnlyList<CadEntity> ApplyEdit(
        IReadOnlyCollection<int> removeIds,
        IReadOnlyCollection<CadEntity> additions,
        IReadOnlyCollection<CadEntity> replacements,
        string description,
        bool continueGroup = false)
    {
        ArgumentNullException.ThrowIfNull(removeIds);
        ArgumentNullException.ThrowIfNull(additions);
        ArgumentNullException.ThrowIfNull(replacements);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        var removeSet = new HashSet<int>(removeIds);
        var replaceMap = new Dictionary<int, CadEntity>();
        foreach (var replacement in replacements)
        {
            ArgumentNullException.ThrowIfNull(replacement);
            if (removeSet.Contains(replacement.Id))
            {
                throw new ArgumentException($"Entitet #{replacement.Id} ne može biti istovremeno uklonjen i zamijenjen.", nameof(replacements));
            }

            if (!replaceMap.TryAdd(replacement.Id, replacement))
            {
                throw new ArgumentException($"Entitet #{replacement.Id} je zamijenjen više puta.", nameof(replacements));
            }

            if (_entities.Find(e => e.Id == replacement.Id) is null)
            {
                throw new InvalidOperationException($"Entitet #{replacement.Id} ne postoji pa se ne može zamijeniti.");
            }

            if (FindLayer(replacement.Layer) is null)
            {
                throw new InvalidOperationException($"Sloj '{replacement.Layer}' ne postoji.");
            }
        }

        foreach (var addition in additions)
        {
            ArgumentNullException.ThrowIfNull(addition);
            if (FindLayer(addition.Layer) is null)
            {
                throw new InvalidOperationException($"Sloj '{addition.Layer}' ne postoji.");
            }
        }

        var removedCount = _entities.Count(e => removeSet.Contains(e.Id));
        var touched = removedCount + replaceMap.Count + additions.Count;
        if (touched == 0)
        {
            return [];
        }

        if (_revision > long.MaxValue - touched)
        {
            throw new OverflowException("Brojač izmjena dokumenta je iscrpljen.");
        }

        var oldList = _entities.ToArray();
        var newList = new List<CadEntity>(oldList.Length - removedCount + additions.Count);
        foreach (var entity in oldList)
        {
            if (removeSet.Contains(entity.Id))
            {
                continue;
            }

            newList.Add(replaceMap.TryGetValue(entity.Id, out var replaced) ? replaced : entity);
        }

        var added = new List<CadEntity>(additions.Count);
        var nextId = _nextId;
        foreach (var addition in additions)
        {
            var withId = addition with { Id = nextId++ };
            added.Add(withId);
            newList.Add(withId);
        }

        // Asocijativne kote: kote čije veze pokazuju na izmijenjene entitete dobivaju nove definicijske točke u ISTOM koraku povijesti.
        touched += RefreshAssociativeDimensions(newList, replaceMap);
        if (_revision > long.MaxValue - touched)
        {
            throw new OverflowException("Brojač izmjena dokumenta je iscrpljen.");
        }

        var step = new CadHistoryStep(description, [], StateOf(_revision), _revision + touched)
        {
            Before = oldList,
            After = newList.ToArray(),
            RemovedCount = removedCount,
        };
        _undoSteps.EnsureCapacity(Math.Min(_undoSteps.Count + 1, HistoryCapacity + 1));
        _entities.EnsureCapacity(newList.Count);

        var before = Snapshot();
        _entities.Clear();
        _entities.AddRange(newList);
        _nextId = nextId;
        _revision += touched;
        _removedEntityCount += removedCount;
        _redoSteps.Clear();
        if (continueGroup && _undoSteps.Count > 0 && _undoSteps[^1] is { IsSnapshot: true } previous && previous.StateAfter == step.StateBefore)
        {
            // Nastavak iste naredbe (npr. sljedeći segment LINE-a): jedan korak povijesti za cijelu naredbu.
            _undoSteps[^1] = previous with
            {
                StateAfter = step.StateAfter,
                After = step.After,
                RemovedCount = previous.RemovedCount + step.RemovedCount,
            };
        }
        else
        {
            _undoSteps.Add(step);
            if (_undoSteps.Count > HistoryCapacity)
            {
                _undoSteps.RemoveAt(0);
            }
        }

        Notify(before);
        return added;
    }

    /// <summary>
    /// Osvježava kote vezane na zamijenjene entitete (osim kota koje su i same zamijenjene u istoj izmjeni). Mijenja <paramref name="list"/>;
    /// vraća broj osvježenih kota.
    /// </summary>
    private static int RefreshAssociativeDimensions(List<CadEntity> list, Dictionary<int, CadEntity> replaced)
    {
        if (replaced.Count == 0 || !list.Exists(e => e is CadDimension))
        {
            return 0;
        }

        var byId = new Dictionary<int, CadEntity>(list.Count);
        foreach (var e in list)
        {
            byId[e.Id] = e;
        }

        CadEntity? Find(int id) => byId.TryGetValue(id, out var found) ? found : null;
        var refreshed = 0;
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is not CadDimension dim || replaced.ContainsKey(dim.Id) || !dim.Links().Any(l => replaced.ContainsKey(l.Link.EntityId)))
            {
                continue;
            }

            var updated = CadDimAssociation.Update(dim, Find);
            if (!ReferenceEquals(updated, dim))
            {
                list[i] = updated;
                byId[updated.Id] = updated;
                refreshed++;
            }
        }

        return refreshed;
    }

    private int[] UndoSnapshot(CadHistoryStep step)
    {
        if (StateOf(_revision) != step.StateAfter || !SameInstances(_entities, step.After!))
        {
            throw new InvalidOperationException("Stanje dokumenta ne odgovara radnji koja se poništava.");
        }

        if (step.RemovedCount > _removedEntityCount)
        {
            throw new InvalidOperationException("Brojač uklonjenih entiteta nije dosljedan.");
        }

        foreach (var entity in step.Before!)
        {
            if (!HasLayer(step.LayersBefore, entity.Layer))
            {
                throw new InvalidOperationException($"Sloj '{entity.Layer}' ne postoji.");
            }
        }

        EnsureRevisionRoom(1);
        _entities.EnsureCapacity(step.Before!.Count);
        _restoredStateOfRevision.EnsureCapacity(_restoredStateOfRevision.Count + 1);
        _redoSteps.EnsureCapacity(_redoSteps.Count + 1);

        var changed = ChangedIds(step.After!, step.Before!);
        var before = Snapshot();
        _entities.Clear();
        _entities.AddRange(step.Before!);
        RestoreTables(step.LayersBefore, step.StylesBefore);
        _revision++;
        _restoredStateOfRevision[_revision] = step.StateBefore;
        _removedEntityCount -= step.RemovedCount;
        _undoSteps.RemoveAt(_undoSteps.Count - 1);
        _redoSteps.Add(step);
        RestoredViewSettings = step.SettingsBefore;
        Notify(before);
        return changed;
    }

    private int[] RedoSnapshot(CadHistoryStep step)
    {
        if (StateOf(_revision) != step.StateBefore || !SameInstances(_entities, step.Before!))
        {
            throw new InvalidOperationException("Stanje dokumenta ne odgovara radnji koja se ponavlja.");
        }

        foreach (var entity in step.After!)
        {
            if (!HasLayer(step.LayersAfter, entity.Layer))
            {
                throw new InvalidOperationException($"Sloj '{entity.Layer}' ne postoji.");
            }
        }

        EnsureRevisionRoom(1);
        _entities.EnsureCapacity(step.After!.Count);
        _restoredStateOfRevision.EnsureCapacity(_restoredStateOfRevision.Count + 1);
        _undoSteps.EnsureCapacity(Math.Min(_undoSteps.Count + 1, HistoryCapacity + 1));

        var changed = ChangedIds(step.Before!, step.After!);
        var before = Snapshot();
        _entities.Clear();
        _entities.AddRange(step.After!);
        RestoreTables(step.LayersAfter, step.StylesAfter);
        _revision++;
        _restoredStateOfRevision[_revision] = step.StateAfter;
        _removedEntityCount += step.RemovedCount;
        _redoSteps.RemoveAt(_redoSteps.Count - 1);
        _undoSteps.Add(step);
        if (_undoSteps.Count > HistoryCapacity)
        {
            _undoSteps.RemoveAt(0);
        }

        RestoredViewSettings = step.SettingsAfter;
        Notify(before);
        return changed;
    }

    private static bool SameInstances(List<CadEntity> current, IReadOnlyList<CadEntity> expected)
    {
        if (current.Count != expected.Count)
        {
            return false;
        }

        for (var i = 0; i < current.Count; i++)
        {
            if (!ReferenceEquals(current[i], expected[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Id-evi entiteta koje <paramref name="after"/> ima, a <paramref name="before"/> nema ili ih ima kao drugu instancu.</summary>
    private static int[] ChangedIds(IReadOnlyList<CadEntity> before, IReadOnlyList<CadEntity> after)
    {
        var previous = new Dictionary<int, CadEntity>(before.Count);
        foreach (var entity in before)
        {
            previous[entity.Id] = entity;
        }

        return [.. after.Where(e => !previous.TryGetValue(e.Id, out var old) || !ReferenceEquals(old, e)).Select(e => e.Id)];
    }

    private void EnsureRevisionRoom(int needed)
    {
        if (_revision > long.MaxValue - needed || _restoredStateOfRevision.ContainsKey(_revision + needed))
        {
            throw new OverflowException("Brojač izmjena dokumenta je iscrpljen.");
        }
    }

    /// <summary>
    /// Izmjena tablice slojeva/stilova kotiranja (i entiteta koje ona povlači: preimenovanje, stil kota). Bez opisa (<c>null</c>, čitač
    /// datoteke) izmjena nije korak povijesti i briše je; s opisom je JEDAN korak Undo/Redo koji vraća i tablice i entitete.
    /// </summary>
    private void CommitTableChange(string? undoDescription, Action mutate)
    {
        var before = Snapshot();
        if (undoDescription is null)
        {
            Touch();
            ClearHistory();
            mutate();
            Notify(before);
            return;
        }

        var oldEntities = _entities.ToArray();
        var oldLayers = _layers.ToArray();
        var oldStyles = _dimStyles.ToArray();
        var stateBefore = StateOf(_revision);
        _undoSteps.EnsureCapacity(Math.Min(_undoSteps.Count + 1, HistoryCapacity + 1));
        Touch();
        mutate();
        var step = new CadHistoryStep(undoDescription, [], stateBefore, _revision)
        {
            Before = oldEntities,
            After = _entities.ToArray(),
            LayersBefore = oldLayers,
            LayersAfter = _layers.ToArray(),
            StylesBefore = oldStyles,
            StylesAfter = _dimStyles.ToArray(),
        };
        _redoSteps.Clear();
        _undoSteps.Add(step);
        if (_undoSteps.Count > HistoryCapacity)
        {
            _undoSteps.RemoveAt(0);
        }

        Notify(before);
    }

    /// <summary>
    /// Postavke crtanja koje je vratio ZADNJI Undo/Redo kad je poništen/ponovljen korak promjene postavki; inače <c>null</c>
    /// (pozivatelj ih tada primjenjuje na prikaz).
    /// </summary>
    public CadViewSettings? RestoredViewSettings { get; private set; }

    /// <summary>
    /// Bilježi promjenu postavki crtanja kao korak povijesti. Sadržaj se ne mijenja: identitet stanja ostaje isti pa crtež ne postaje
    /// „izmijenjen“, a Ponovi (Redo) ostaje valjan. Nema promjene (<paramref name="before"/> jednako <paramref name="after"/>) = ništa.
    /// </summary>
    public void RecordViewSettings(CadViewSettings before, CadViewSettings after, string description)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        if (before == after)
        {
            return;
        }

        _undoSteps.EnsureCapacity(Math.Min(_undoSteps.Count + 1, HistoryCapacity + 1));

        // Revizija se NE mijenja (sadržaj je isti): spremanje u tijeku i druge provjere revizije ostaju netaknuti.
        var state = StateOf(_revision);
        var entities = _entities.ToArray();
        var snapshot = Snapshot();
        _undoSteps.Add(new CadHistoryStep(description, [], state, state)
        {
            Before = entities,
            After = entities,
            SettingsBefore = before,
            SettingsAfter = after,
        });
        if (_undoSteps.Count > HistoryCapacity)
        {
            _undoSteps.RemoveAt(0);
        }

        Notify(snapshot);
    }

    private bool HasLayer(IReadOnlyList<CadLayer>? table, string name)
        => (table ?? _layers).Any(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));

    private void RestoreTables(IReadOnlyList<CadLayer>? layers, IReadOnlyList<CadDimStyle>? styles)
    {
        if (layers is not null)
        {
            _layers.Clear();
            _layers.AddRange(layers);
        }

        if (styles is not null)
        {
            _dimStyles.Clear();
            _dimStyles.AddRange(styles);
        }
    }

    /// <summary>Briše povijest (nakon neevidentirane mutacije). Rječnik identiteta se NIKAD ne briše.</summary>
    private void ClearHistory()
    {
        _undoSteps.Clear();
        _redoSteps.Clear();
    }

    /// <summary>Evidentira nepodržani entitet (čitač). Ne označava dokument izmijenjenim.</summary>
    public void RegisterUnsupported(UnsupportedEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        _unsupported.Add(entity);
    }

    /// <summary>Evidentira da jedan entitet nosi navedene atribute koje model ne cuva (citac). Ne oznacava dokument izmijenjenim.</summary>
    public void RegisterEntityAttributeLoss(IReadOnlyCollection<string> attributes)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        if (attributes.Count == 0)
        {
            return;
        }

        _entitiesWithAttributeLoss++;
        foreach (var a in attributes.Distinct(StringComparer.Ordinal))
        {
            AddLoss(CadAttributeLossScope.Entity, a);
        }
    }

    /// <summary>Evidentira da jedan sloj nosi svojstvo koje model ne cuva (citac).</summary>
    public void RegisterLayerAttributeLoss(string attribute)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(attribute);
        AddLoss(CadAttributeLossScope.Layer, attribute);
    }

    /// <summary>
    /// Jedinice izvorne datoteke (<c>$INSUNITS</c>) ili <c>null</c> kad dokument ne potječe iz datoteke koja ih je čitala (npr. ručno
    /// izgrađen dokument). Samo informacija: ne skalira geometriju, ne ulazi u reviziju, stanje „izmijenjeno" ni povijest.
    /// </summary>
    public CadDrawingUnits? SourceUnits { get; private set; }

    /// <summary>
    /// Pogled iz datoteke (čitač) odnosno pogled koji se zapisuje pri spremanju; <c>null</c> = nema. Ne ulazi u reviziju ni povijest,
    /// pa mijenjanje pogleda ne čini crtež „izmijenjenim".
    /// </summary>
    public CadSavedView? SavedView { get; set; }

    /// <summary>Korisnik je mijenjao pogled (zoom/pan) od zadnjeg otvaranja/spremanja; pita se za spremanje, ali nije u povijesti ni reviziji.</summary>
    public bool ViewChanged { get; set; }

    /// <summary>Ime jedinica kad je <see cref="SourceUnits"/> jednako <see cref="CadDrawingUnits.Other"/> (inače <c>null</c>).</summary>
    public string? SourceUnitsName { get; private set; }

    /// <summary>
    /// Izvorni numerički kod <c>$INSUNITS</c>, ili <c>null</c> kad ga nema (<see cref="CadDrawingUnits.Undeclared"/>, ili dokument bez
    /// podatka o jedinicama). Za poznate jedinice jednak je kodu iz <see cref="CadDrawingUnitsInfo.KnownInsUnitsCode"/>; za
    /// <see cref="CadDrawingUnits.Other"/> je vjerno sačuvan izvorni kod (npr. 99) i piše se u datoteku bez rekonstrukcije iz naziva.
    /// </summary>
    public int? SourceUnitsCode { get; private set; }

    /// <summary>
    /// Postavlja jedinice izvora (čitač, jednom, prije objave dokumenta). Ne mijenja <see cref="Revision"/>, <see cref="IsDirty"/> ni povijest.
    /// Drugi poziv je programska greška. Za <see cref="CadDrawingUnits.Other"/> izvorni <paramref name="code"/> je obavezan; za poznate
    /// jedinice, ako je naveden, mora odgovarati <see cref="CadDrawingUnitsInfo.KnownInsUnitsCode"/>; za
    /// <see cref="CadDrawingUnits.Undeclared"/> ne smije biti naveden.
    /// </summary>
    public void SetSourceUnits(CadDrawingUnits units, string? name = null, int? code = null)
    {
        if (!Enum.IsDefined(units))
        {
            throw new ArgumentOutOfRangeException(nameof(units));
        }

        if (SourceUnits is not null)
        {
            throw new InvalidOperationException("Jedinice izvora su već postavljene.");
        }

        int? resolved;
        if (units == CadDrawingUnits.Other)
        {
            resolved = code ?? throw new ArgumentException("Za nepodržane jedinice obavezan je izvorni kod $INSUNITS.", nameof(code));
            if (CadDrawingUnitsInfo.FromInsUnitsCode(resolved) != CadDrawingUnits.Other)
            {
                throw new ArgumentException("Kod pripada poznatim jedinicama; koristi ih umjesto Other.", nameof(code));
            }
        }
        else
        {
            resolved = CadDrawingUnitsInfo.KnownInsUnitsCode(units);
            if (code is not null && code != resolved)
            {
                throw new ArgumentException("Kod $INSUNITS ne odgovara navedenim jedinicama.", nameof(code));
            }
        }

        SourceUnits = units;
        SourceUnitsName = name;
        SourceUnitsCode = resolved;
    }

    /// <summary>
    /// Korisnička promjena jedinica crteža (Opcije → Jedinice). Samo mijenja deklaraciju (<c>$INSUNITS</c> pri spremanju); ne skalira
    /// geometriju, ne ulazi u reviziju ni povijest. Označava promjenu pogleda da se crtež ponudi za spremanje.
    /// </summary>
    public void ChangeSourceUnits(CadDrawingUnits units)
    {
        if (!Enum.IsDefined(units) || units is CadDrawingUnits.Other or CadDrawingUnits.Undeclared)
        {
            throw new ArgumentOutOfRangeException(nameof(units));
        }

        if (SourceUnits == units)
        {
            return;
        }

        SourceUnits = units;
        SourceUnitsName = null;
        SourceUnitsCode = CadDrawingUnitsInfo.KnownInsUnitsCode(units);
        ViewChanged = true;
    }

    /// <summary>Stil teksta (TEXT/MTEXT) spremljen s crtežom; <c>null</c> = crtež ga nema (vrijedi korisnikov zadani). Ne ulazi u reviziju ni povijest.</summary>
    public CadTextStyle? TextStyle { get; private set; }

    /// <summary>Postavlja stil teksta pročitan iz datoteke (čitač, prije objave dokumenta); ne mijenja stanje „izmijenjeno".</summary>
    public void SetTextStyle(CadTextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        TextStyle = style;
    }

    /// <summary>Korisnička promjena stila teksta (Opcije → Stil teksta); ponudi crtež za spremanje, ne ulazi u povijest.</summary>
    public void ChangeTextStyle(CadTextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        if (!style.IsValid)
        {
            throw new ArgumentException("Neispravan stil teksta.", nameof(style));
        }

        if (TextStyle == style)
        {
            return;
        }

        TextStyle = style;
        ViewChanged = true;
    }

    private readonly List<CadBlockDefinition> _blockDefinitions = [];

    /// <summary>Definicije blokova (BLOCK/WBLOCK/INSERT); ne ulaze u reviziju ni povijest (kao SourceUnits, TextStyle).</summary>
    public IReadOnlyList<CadBlockDefinition> BlockDefinitions => _blockDefinitions;

    /// <summary>Definicija bloka po imenu (bez razlike velikih/malih slova) ili <c>null</c>.</summary>
    public CadBlockDefinition? FindBlockDefinition(string name)
        => _blockDefinitions.Find(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Dodaje ili zamjenjuje definiciju bloka. <paramref name="fromFile"/> = čitač datoteke (ne označava crtež izmijenjenim);
    /// inače je korisnička promjena (BLOCK) i crtež se nudi za spremanje.
    /// </summary>
    public void DefineBlock(CadBlockDefinition definition, bool fromFile = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var index = _blockDefinitions.FindIndex(b => string.Equals(b.Name, definition.Name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            _blockDefinitions[index] = definition;
        }
        else
        {
            _blockDefinitions.Add(definition);
        }

        if (!fromFile)
        {
            ViewChanged = true;
        }
    }

    private void AddLoss(CadAttributeLossScope scope, string attribute)
    {
        var i = _attributeLoss.FindIndex(x => x.Scope == scope && string.Equals(x.Attribute, attribute, StringComparison.Ordinal));
        if (i < 0)
        {
            _attributeLoss.Add(new CadAttributeLossItem(scope, attribute, 1));
        }
        else
        {
            _attributeLoss[i] = _attributeLoss[i] with { Count = _attributeLoss[i].Count + 1 };
        }
    }

    /// <summary>Dodaje upozorenje pri otvaranju (čitač).</summary>
    public void AddWarning(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        _warnings.Add(message);
    }

    /// <summary>
    /// Označava spremljenom NAVEDENU reviziju (čitač nakon izgradnje modela). Ako je dokument u međuvremenu izmijenjen,
    /// <see cref="IsDirty"/> ostaje true. Revizija veća od trenutne je nemoguća i odbija se; revizija manja od već spremljene
    /// ne vraća spremljeno stanje unatrag. Ne dira <see cref="FilePath"/>.
    /// </summary>
    public void MarkSaved(long revision)
    {
        ValidateRevision(revision);
        var before = Snapshot();
        if (revision > _savedRevision)
        {
            _savedRevision = revision;
        }

        Notify(before);
    }

    /// <summary>
    /// ATOMARNO povezuje dokument s uspješno zapisanom datotekom: postavlja <see cref="FilePath"/>, <see cref="FileSha256"/> i spremljenu
    /// reviziju. Sve se najprije validira (putanja, hash, revizija); pri grešci se NE mijenja ništa. Ako je revizija zastarjela
    /// (dokument je mijenjan tijekom zapisa), datoteka JE zapisana pa se putanja veže, ali <see cref="SavedRevision"/> je samo stvarno
    /// zapisana revizija, pa dokument ostaje dirty. Događaj se podiže tek nakon što je cijelo stanje dosljedno.
    /// </summary>
    public void MarkSavedTo(string path, long revision, string sha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256);
        ValidateRevision(revision);
        var full = Path.GetFullPath(path);

        var before = Snapshot();
        FilePath = full;
        FileSha256 = sha256;
        if (revision > _savedRevision)
        {
            _savedRevision = revision;
        }

        Notify(before);
    }

    private void ValidateRevision(long revision)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(revision);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(revision, _revision);
    }

    private (bool Dirty, string? Path) Snapshot() => (IsDirty, FilePath);

    private void Notify((bool Dirty, string? Path) before)
    {
        if (IsDirty != before.Dirty || !string.Equals(FilePath, before.Path, StringComparison.Ordinal))
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Povećava reviziju PRIJE promjene modela; pri prelijevanju baca <see cref="OverflowException"/> bez ikakve promjene.</summary>
    private void Touch() => _revision = checked(_revision + 1);

    /// <summary>Nepodržani entiteti grupirani po tipu, poredani po nazivu — za upozorenje s popisom i brojem.</summary>
    public IReadOnlyList<UnsupportedTypeCount> UnsupportedSummary()
        => [.. _unsupported
            .GroupBy(u => u.TypeName, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new UnsupportedTypeCount(g.Key, g.Count()))];

    /// <summary>Okvir svih nacrtanih (vidljivih, nezamrznutih) entiteta; <c>null</c> ako ih nema.</summary>
    public CadBounds? DrawnBounds()
    {
        CadBounds? box = null;
        foreach (var e in _entities)
        {
            if (FindLayer(e.Layer) is not { IsDrawn: true })
            {
                continue;
            }

            box = box is null ? e.Bounds : box.Value.Union(e.Bounds);
        }

        return box;
    }
}
