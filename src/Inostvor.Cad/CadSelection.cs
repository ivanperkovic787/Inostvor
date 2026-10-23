using System.Collections.ObjectModel;

namespace Inostvor.Cad;

/// <summary>Odabir entiteta po Id-u. Ne mijenja dokument.</summary>
public sealed class CadSelection
{
    private readonly HashSet<int> _ids = [];

    public CadSelection()
    {
        Ids = new ReadOnlySet<int>(_ids);
    }

    /// <summary>Pogled samo za čitanje na odabrane Id-eve (živ; ne može se pretvoriti u promjenjivu kolekciju).</summary>
    public IReadOnlyCollection<int> Ids { get; }

    public int Count => _ids.Count;

    public bool Contains(int id) => _ids.Contains(id);

    public void Clear() => _ids.Clear();

    public void Set(IEnumerable<int> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        _ids.Clear();
        _ids.UnionWith(ids);
    }

    public void Add(int id) => _ids.Add(id);

    /// <summary>Dodaje ako nije odabran, inače uklanja (Shift/Ctrl klik).</summary>
    public void Toggle(int id)
    {
        if (!_ids.Remove(id))
        {
            _ids.Add(id);
        }
    }

    /// <summary>Uklanja odabrane Id-eve kojih više nema u dokumentu (nakon brisanja).</summary>
    public void Prune(CadDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _ids.RemoveWhere(id => document.FindEntity(id) is null);
    }
}
