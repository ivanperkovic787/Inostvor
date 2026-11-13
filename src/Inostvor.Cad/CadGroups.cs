namespace Inostvor.Cad;

/// <summary>
/// GROUP (LightBurn stil): privremeno grupiranje objekata. Klik na jedan član odabire cijelu grupu, pa se grupa miče, rotira i
/// poravnava kao jedan objekt. Grupe nisu dio crteža (ne spremaju se u DXF/DWG), vrijede samo dok je crtež otvoren. Objekt je
/// uvijek u najviše jednoj grupi: grupiranje već grupiranog objekta prvo ga izvadi iz stare grupe.
/// </summary>
public sealed class CadGroups
{
    private readonly List<HashSet<int>> _groups = [];

    /// <summary>Broj grupa.</summary>
    public int Count => _groups.Count;

    /// <summary>Grupira zadane Id-eve (najmanje dva). Vraća Id-eve grupe ili prazno kad grupa ne nastaje.</summary>
    public IReadOnlyCollection<int> Group(IEnumerable<int> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var set = ids.ToHashSet();
        if (set.Count < 2)
        {
            return [];
        }

        // Objekt je u najviše jednoj grupi: stari članovi se vade iz starih grupa; grupa koja ostane s manje od dva člana nestaje.
        foreach (var group in _groups)
        {
            _ = group.RemoveWhere(set.Contains);
        }

        _ = _groups.RemoveAll(g => g.Count < 2);
        _groups.Add(set);
        return set;
    }

    /// <summary>Raspušta grupe kojima pripada bilo koji od zadanih Id-eva. Vraća broj raspuštenih grupa.</summary>
    public int Ungroup(IEnumerable<int> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var set = ids.ToHashSet();
        return _groups.RemoveAll(g => g.Overlaps(set));
    }

    /// <summary>Raspušta sve grupe. Vraća broj raspuštenih grupa.</summary>
    public int UngroupAll()
    {
        var n = _groups.Count;
        _groups.Clear();
        return n;
    }

    /// <summary>Zadani Id-evi proširen članovima njihovih grupa.</summary>
    public IReadOnlyCollection<int> Expand(IEnumerable<int> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var result = ids.ToHashSet();
        if (_groups.Count == 0)
        {
            return result;
        }

        foreach (var group in _groups)
        {
            if (group.Overlaps(result))
            {
                result.UnionWith(group);
            }
        }

        return result;
    }

    /// <summary>Presliku svih grupa (Id-evi članova), za poravnanje.</summary>
    public IReadOnlyList<IReadOnlyCollection<int>> Snapshot()
        => [.. _groups.Select(g => (IReadOnlyCollection<int>)[.. g])];

    /// <summary>Je li objekt u nekoj grupi.</summary>
    public bool IsGrouped(int id) => _groups.Any(g => g.Contains(id));

    /// <summary>Ukloni Id-eve kojih više nema u crtežu; grupe s manje od dva člana nestaju.</summary>
    public void Prune(Func<int, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        foreach (var group in _groups)
        {
            _ = group.RemoveWhere(id => !exists(id));
        }

        _ = _groups.RemoveAll(g => g.Count < 2);
    }
}

/// <summary>Strana ili središte kojim ALIGNGROUP poravnava objekte prema sidru.</summary>
public enum CadAlignMode
{
    Left,
    Right,
    Top,
    Bottom,
    CenterX,
    CenterY,
    Center,
}

/// <summary>ALIGNGROUP: pomiče objekte (svaki kao cjelinu) tako da im obuhvatni pravokutnik odgovara sidru po zadanoj strani ili središtu.</summary>
public static class CadAlign
{
    /// <summary>
    /// Pomaci za poravnanje: za svaki objekt (osim sidra) vektor pomaka. Sidro se ne pomiče. Objekti iste grupe pomiču se zajedno, ako
    /// ih je pozivatelj dao kao jednu skupinu (<paramref name="groups"/>), inače svaki za sebe.
    /// </summary>
    public static IReadOnlyList<(CadEntity Entity, double Dx, double Dy)> Offsets(
        IReadOnlyList<CadEntity> entities, CadEntity anchor, CadAlignMode mode, IReadOnlyList<IReadOnlyCollection<int>>? groups = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(anchor);
        var a = anchor.Bounds;
        var anchorGroup = groups?.FirstOrDefault(g => g.Contains(anchor.Id));
        var result = new List<(CadEntity, double, double)>();
        var handled = new HashSet<int>();
        foreach (var entity in entities)
        {
            if (entity.Id == anchor.Id || (anchorGroup is not null && anchorGroup.Contains(entity.Id)) || !handled.Add(entity.Id))
            {
                continue;
            }

            var members = groups?.FirstOrDefault(g => g.Contains(entity.Id));
            var cluster = members is null ? [entity] : entities.Where(e => members.Contains(e.Id)).ToList();
            foreach (var m in cluster)
            {
                _ = handled.Add(m.Id);
            }

            var b = cluster.Select(c => c.Bounds).Aggregate((x, y) => x.Union(y));
            var (dx, dy) = Delta(a, b, mode);
            foreach (var m in cluster)
            {
                result.Add((m, dx, dy));
            }
        }

        return result;
    }

    private static (double Dx, double Dy) Delta(CadBounds anchor, CadBounds b, CadAlignMode mode)
    {
        var acx = (anchor.MinX + anchor.MaxX) / 2;
        var acy = (anchor.MinY + anchor.MaxY) / 2;
        var bcx = (b.MinX + b.MaxX) / 2;
        var bcy = (b.MinY + b.MaxY) / 2;
        return mode switch
        {
            CadAlignMode.Left => (anchor.MinX - b.MinX, 0),
            CadAlignMode.Right => (anchor.MaxX - b.MaxX, 0),
            CadAlignMode.Top => (0, anchor.MaxY - b.MaxY),
            CadAlignMode.Bottom => (0, anchor.MinY - b.MinY),
            CadAlignMode.CenterX => (acx - bcx, 0),
            CadAlignMode.CenterY => (0, acy - bcy),
            _ => (acx - bcx, acy - bcy),
        };
    }
}
