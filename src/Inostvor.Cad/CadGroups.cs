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

/// <summary>
/// Gripovi grupe: jedan obuhvatni okvir s 9 gripova (središte = pomak; kutovi i polovišta stranica = razmjerno mijenjanje veličine oko
/// suprotne točke). Razmjer je uvijek jednak po obje osi, jer se kružnice i lukovi ne mogu nejednako rastezati.
/// Redoslijed: 0 središte, 1 dolje-lijevo, 2 dolje-sredina, 3 dolje-desno, 4 desno-sredina, 5 gore-desno, 6 gore-sredina, 7 gore-lijevo, 8 lijevo-sredina.
/// </summary>
public static class CadGroupGrips
{
    /// <summary>Broj gripova okvira grupe.</summary>
    public const int Count = 9;

    /// <summary>Položaj grypa <paramref name="index"/> na okviru.</summary>
    public static CadPoint Position(CadBounds box, int index)
    {
        var mx = (box.MinX + box.MaxX) / 2;
        var my = (box.MinY + box.MaxY) / 2;
        return index switch
        {
            1 => new CadPoint(box.MinX, box.MinY),
            2 => new CadPoint(mx, box.MinY),
            3 => new CadPoint(box.MaxX, box.MinY),
            4 => new CadPoint(box.MaxX, my),
            5 => new CadPoint(box.MaxX, box.MaxY),
            6 => new CadPoint(mx, box.MaxY),
            7 => new CadPoint(box.MinX, box.MaxY),
            8 => new CadPoint(box.MinX, my),
            _ => new CadPoint(mx, my),
        };
    }

    /// <summary>Obuhvatni okvir članova grupe.</summary>
    public static CadBounds BoxOf(IEnumerable<CadEntity> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        return members.Select(m => m.Bounds).Aggregate((x, y) => x.Union(y));
    }

    /// <summary>
    /// Članovi nakon povlačenja grypa <paramref name="index"/> na <paramref name="target"/>; <c>null</c> kad rezultat nije valjan
    /// (razmjer nula/beskonačan ili član koji se ne može mijenjati).
    /// </summary>
    public static IReadOnlyList<CadEntity>? Transform(IReadOnlyList<CadEntity> members, CadBounds box, int index, CadPoint target)
    {
        ArgumentNullException.ThrowIfNull(members);
        if (index < 0 || index >= Count || !double.IsFinite(target.X) || !double.IsFinite(target.Y))
        {
            return null;
        }

        var grip = Position(box, index);
        var result = new List<CadEntity>(members.Count);
        if (index == 0)
        {
            foreach (var member in members)
            {
                if (CadTransforms.Move(member, target.X - grip.X, target.Y - grip.Y) is not { } moved)
                {
                    return null;
                }

                result.Add(moved);
            }

            return result;
        }

        var anchor = Position(box, index switch { 1 => 5, 2 => 6, 3 => 7, 4 => 8, 5 => 1, 6 => 2, 7 => 3, _ => 4 });
        double factor;
        if (index is 2 or 6)
        {
            factor = Math.Abs(grip.Y - anchor.Y) > 1e-12 ? Math.Abs(target.Y - anchor.Y) / Math.Abs(grip.Y - anchor.Y) : 0;
        }
        else if (index is 4 or 8)
        {
            factor = Math.Abs(grip.X - anchor.X) > 1e-12 ? Math.Abs(target.X - anchor.X) / Math.Abs(grip.X - anchor.X) : 0;
        }
        else
        {
            var before = Math.Sqrt(Math.Pow(grip.X - anchor.X, 2) + Math.Pow(grip.Y - anchor.Y, 2));
            var after = Math.Sqrt(Math.Pow(target.X - anchor.X, 2) + Math.Pow(target.Y - anchor.Y, 2));
            factor = before > 1e-12 ? after / before : 0;
        }

        if (!double.IsFinite(factor) || factor < 1e-6)
        {
            return null;
        }

        foreach (var member in members)
        {
            if (CadTransforms.Scale(member, anchor, factor) is not { } scaled)
            {
                return null;
            }

            result.Add(scaled);
        }

        return result;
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
        IReadOnlyList<CadEntity> entities, CadEntity anchor, CadAlignMode mode, IReadOnlyList<IReadOnlyCollection<int>>? groups = null,
        IEnumerable<CadEntity>? anchorPool = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(anchor);
        var anchorGroup = groups?.FirstOrDefault(g => g.Contains(anchor.Id));

        // Sidro je cijela grupa (ne samo kliknuti član): obuhvatni pravokutnik svih članova grupe, tražen u cijelom crtežu
        // (anchorPool) jer sidro ne mora biti među odabranim objektima.
        var a = anchor.Bounds;
        if (anchorGroup is not null)
        {
            foreach (var member in (anchorPool ?? entities).Where(e => e.Id != anchor.Id && anchorGroup.Contains(e.Id)))
            {
                a = a.Union(member.Bounds);
            }
        }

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
