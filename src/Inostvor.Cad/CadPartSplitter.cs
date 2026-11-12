namespace Inostvor.Cad;

/// <summary>Jedan part: vanjska kontura (<see cref="Outer"/>) i njezine rupe, te točan obuhvatni pravokutnik vanjske konture.</summary>
public sealed record CadPart(CadEntity Outer, IReadOnlyList<CadEntity> Holes, CadBounds Bounds)
{
    /// <summary>Svi objekti dijela: vanjska kontura pa rupe.</summary>
    public IEnumerable<CadEntity> Entities => new[] { Outer }.Concat(Holes);
}

/// <summary>Ishod razdvajanja: partovi (poredani slijeva udesno, pa odozgo prema dolje) i broj preskočenih objekata.</summary>
/// <param name="Parts">Partovi redom numeriranja.</param>
/// <param name="SkippedOpen">Objekti koji čine otvorene lance (ne zatvaraju konturu) ili se ne mogu spojiti.</param>
/// <param name="SkippedDuplicates">Konture koje leže točno jedna preko druge (zadržana je samo jedna).</param>
public sealed record CadPartSplit(IReadOnlyList<CadPart> Parts, int SkippedOpen, int SkippedDuplicates);

/// <summary>
/// WB+: razdvaja odabrane zatvorene konture na partove. Zatvorene konture (polilinije, kružnice, elipse, spline) uzimaju se izravno,
/// otvorene dužine, lukovi i polilinije spajaju se u lance (JOIN), a lanci koji se zatvore također postaju konture. Zatim se gradi stablo
/// sadržavanja: kontura na parnoj dubini je vanjska kontura parta, na neparnoj dubini je rupa svog roditelja (otok unutar rupe opet je
/// novi part). Samo geometrija: kote, tekst i slično se ne uzimaju.
/// </summary>
public static class CadPartSplitter
{
    private sealed class Contour(CadEntity entity, IReadOnlyList<CadPoint> ring)
    {
        public CadEntity Entity { get; } = entity;

        public IReadOnlyList<CadPoint> Ring { get; } = ring;

        public double Area { get; } = CadHatchFill.Area(ring);

        public CadBounds Bounds { get; } = entity.Bounds;

        public Contour? Parent { get; set; }

        public int Depth { get; set; }
    }

    /// <summary>Razdvaja zadane objekte na partove.</summary>
    public static CadPartSplit Split(IReadOnlyList<CadEntity> entities, double tolerance = CadJoin.DefaultTolerance)
    {
        ArgumentNullException.ThrowIfNull(entities);

        var contours = new List<Contour>();
        var openPieces = new List<CadEntity>();
        foreach (var entity in entities)
        {
            if (entity is CadDimension or CadText)
            {
                continue;
            }

            if (CadHatchFill.RingOf(entity) is { Count: >= 3 } ring)
            {
                contours.Add(new Contour(entity, ring));
            }
            else if (entity is CadLine or CadArc or CadPolyline)
            {
                openPieces.Add(entity);
            }
        }

        var skippedOpen = 0;
        if (openPieces.Count > 0)
        {
            var joined = CadJoin.Join(openPieces, tolerance);
            var used = new HashSet<int>();
            foreach (var group in joined.Groups)
            {
                if (group.Result.Closed && CadHatchFill.RingOf(group.Result) is { Count: >= 3 } ring)
                {
                    contours.Add(new Contour(group.Result, ring));
                }
                else
                {
                    skippedOpen += group.SourceIds.Count;
                }

                foreach (var id in group.SourceIds)
                {
                    _ = used.Add(id);
                }
            }

            skippedOpen += openPieces.Count(p => !used.Contains(p.Id));
        }

        // Konture koje leže točno jedna preko druge (isti obuhvat i ploština): zadrži jednu.
        var distinct = new List<Contour>(contours.Count);
        var duplicates = 0;
        foreach (var c in contours.OrderByDescending(c => c.Area))
        {
            if (distinct.Any(d => IsSameShape(d, c)))
            {
                duplicates++;
            }
            else
            {
                distinct.Add(c);
            }
        }

        // distinct je već poredan po ploštini silazno: roditelj je najmanja veća kontura koja sadrži točku manje.
        for (var i = 0; i < distinct.Count; i++)
        {
            var c = distinct[i];
            var probe = Probe(c);
            for (var j = i - 1; j >= 0; j--)
            {
                var candidate = distinct[j];
                if (candidate.Bounds.Contains(c.Bounds) && CadHatchFill.Contains(candidate.Ring, probe))
                {
                    c.Parent = candidate;
                    break;
                }
            }

            c.Depth = c.Parent is null ? 0 : c.Parent.Depth + 1;
        }

        var parts = new List<CadPart>();
        foreach (var outer in distinct.Where(c => c.Depth % 2 == 0))
        {
            var holes = distinct.Where(c => c.Depth % 2 == 1 && ReferenceEquals(c.Parent, outer)).Select(c => c.Entity).ToList();
            parts.Add(new CadPart(outer.Entity, holes, outer.Bounds));
        }

        return new CadPartSplit(Order(parts), skippedOpen, duplicates);
    }

    /// <summary>Redoslijed čitanja: redovi odozgo prema dolje (red = dijelovi čija se visina preklapa sa središtem), unutar reda slijeva udesno.</summary>
    internal static IReadOnlyList<CadPart> Order(IReadOnlyList<CadPart> parts)
    {
        var byCentreY = parts.OrderByDescending(p => (p.Bounds.MinY + p.Bounds.MaxY) / 2).ToList();
        var result = new List<CadPart>(parts.Count);
        var row = new List<CadPart>();
        double rowMin = 0;
        double rowMax = 0;
        foreach (var part in byCentreY)
        {
            var cy = (part.Bounds.MinY + part.Bounds.MaxY) / 2;
            if (row.Count > 0 && (cy > rowMax || cy < rowMin))
            {
                result.AddRange(row.OrderBy(p => p.Bounds.MinX));
                row.Clear();
            }

            if (row.Count == 0)
            {
                rowMin = part.Bounds.MinY;
                rowMax = part.Bounds.MaxY;
            }
            else
            {
                rowMin = Math.Min(rowMin, part.Bounds.MinY);
                rowMax = Math.Max(rowMax, part.Bounds.MaxY);
            }

            row.Add(part);
        }

        result.AddRange(row.OrderBy(p => p.Bounds.MinX));
        return result;
    }

    private static bool IsSameShape(Contour a, Contour b)
    {
        var scale = Math.Max(1e-9, Math.Max(a.Bounds.Width, a.Bounds.MaxY - a.Bounds.MinY));
        var eps = scale * 1e-6;
        return Math.Abs(a.Bounds.MinX - b.Bounds.MinX) <= eps && Math.Abs(a.Bounds.MaxX - b.Bounds.MaxX) <= eps
            && Math.Abs(a.Bounds.MinY - b.Bounds.MinY) <= eps && Math.Abs(a.Bounds.MaxY - b.Bounds.MaxY) <= eps
            && Math.Abs(a.Area - b.Area) <= Math.Max(1e-12, a.Area * 1e-6);
    }

    /// <summary>Točka konture za test sadržavanja: sredina prvog brida pomaknuta malo prema unutra nije potrebna, vrh na rubu se izbjegava sredinom brida.</summary>
    private static CadPoint Probe(Contour c)
    {
        var a = c.Ring[0];
        var b = c.Ring[1];
        return new CadPoint((a.X + b.X) / 2, (a.Y + b.Y) / 2);
    }
}
