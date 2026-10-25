namespace Inostvor.Cad;

/// <summary>
/// CAD dokument (ADR-048 §4): entiteti, slojevi, evidencija nepodržanih entiteta, putanja izvora i stanje „izmijenjeno".
/// Ne ovisi o netDxf-u ni o JOB-u. Izvorna datoteka nikad se ne mijenja kroz dokument (§1a t. 1).
/// </summary>
public sealed class CadDocument
{
    /// <summary>Sloj koji postoji uvijek (kao u DXF-u).</summary>
    public const string DefaultLayerName = "0";

    private readonly List<CadEntity> _entities = [];
    private readonly List<CadLayer> _layers = [new CadLayer(DefaultLayerName)];
    private readonly List<UnsupportedEntity> _unsupported = [];
    private readonly List<string> _warnings = [];
    private readonly List<CadAttributeLossItem> _attributeLoss = [];
    private int _entitiesWithAttributeLoss;
    private int _nextId = 1;
    private long _revision;
    private long _savedRevision;
    private int _removedEntityCount;

    public CadDocument(string? sourcePath = null)
    {
        SourcePath = sourcePath;
        Entities = _entities.AsReadOnly();
        Layers = _layers.AsReadOnly();
        Unsupported = _unsupported.AsReadOnly();
        Warnings = _warnings.AsReadOnly();
        AttributeLoss = _attributeLoss.AsReadOnly();
    }

    /// <summary>Putanja izvorne datoteke (ili <c>null</c> za novi crtež). Samo za čitanje i za zabranu prepisivanja.</summary>
    public string? SourcePath { get; }

    public IReadOnlyList<CadEntity> Entities { get; }

    public IReadOnlyList<CadLayer> Layers { get; }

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
    /// gubitka atributa ga NE mijenjaju. Nikad se ne smanjuje i ne prelijeva se tiho (provjerena aritmetika).
    /// </summary>
    public long Revision => _revision;

    /// <summary>
    /// Koliko je entiteta USPJEŠNO uklonjeno (<see cref="Remove"/>) otkako je dokument izgrađen; nepostojeći Id ga ne mijenja. Ne
    /// smanjuje se i ne vraća se na nulu spremanjem. Brojke o gubitku atributa (<see cref="AttributeLoss"/>,
    /// <see cref="EntitiesWithAttributeLoss"/>) bilježe se pri otvaranju i ne prate uklanjanje, pa ovaj brojač označava da više ne
    /// odgovaraju trenutnom sadržaju.
    /// </summary>
    public int RemovedEntityCount => _removedEntityCount;

    /// <summary>Revizija koja je zadnja otvorena ili spremljena (vidi <see cref="MarkSaved"/>).</summary>
    public long SavedRevision => _savedRevision;

    /// <summary>
    /// Izmijenjeno od otvaranja/zadnjeg spremanja: <c>Revision != SavedRevision</c>. Znači „promijenjeno od spremanja", ne usporedba sadržaja
    /// (dodaj pa ukloni entitet ostaje izmijenjeno).
    /// </summary>
    public bool IsDirty => _revision != _savedRevision;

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
    public CadLayer AddLayer(CadLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        var existing = FindLayer(layer.Name);
        if (existing is not null)
        {
            return existing;
        }

        var before = Snapshot();
        Touch();
        _layers.Add(layer);
        Notify(before);
        return layer;
    }

    /// <summary>Zamjenjuje svojstva postojećeg sloja (boja, vidljivost, zaključanost, zamrznutost). Naziv se ne mijenja.</summary>
    public void UpdateLayer(CadLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        var index = _layers.FindIndex(l => string.Equals(l.Name, layer.Name, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            throw new InvalidOperationException($"Sloj '{layer.Name}' ne postoji.");
        }

        var before = Snapshot();
        Touch();
        _layers[index] = layer with { Name = _layers[index].Name };
        Notify(before);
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
        _entities.RemoveAt(index);
        _removedEntityCount++;
        Notify(before);
        return true;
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
