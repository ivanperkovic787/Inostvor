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

    /// <summary>Izmijenjeno od otvaranja/zadnjeg izvoza.</summary>
    public bool IsDirty { get; private set; }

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

        _layers.Add(layer);
        IsDirty = true;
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

        _layers[index] = layer with { Name = _layers[index].Name };
        IsDirty = true;
    }

    /// <summary>Dodaje entitet i dodjeljuje mu novi stabilan Id. Sloj mora postojati. Vraća dodani entitet.</summary>
    public CadEntity Add(CadEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (FindLayer(entity.Layer) is null)
        {
            throw new InvalidOperationException($"Sloj '{entity.Layer}' ne postoji.");
        }

        var added = entity with { Id = _nextId++ };
        _entities.Add(added);
        IsDirty = true;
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

        _entities.RemoveAt(index);
        IsDirty = true;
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

    /// <summary>Označava da je trenutno stanje izvezeno (npr. u novu DXF datoteku).</summary>
    public void MarkExported() => IsDirty = false;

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
