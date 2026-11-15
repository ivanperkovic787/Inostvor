namespace Inostvor.Cad;

/// <summary>Postavke CORRECTOR-a: tolerancije u jedinicama crteža.</summary>
/// <param name="GapTolerance">Najveći razmak između krajeva koji se krpa (spajanje lanaca, zatvaranje otvorenih kontura).</param>
/// <param name="LoopTolerance">Najveći opseg omče (sitne samopresjecajuće petlje) koja se uklanja.</param>
/// <param name="TrimTolerance">Najveći prelazak preko sjecišta koji se odreže i najveći nedostatak koji se produži do sjecišta (slobodni krajevi dužina).</param>
/// <param name="PointTolerance">Točke bliže od ovoga smatraju se istom točkom (dvostruki vrhovi, degenerirani objekti).</param>
public sealed record CadCorrectorSettings(double GapTolerance = 0.05, double LoopTolerance = 0.5, double PointTolerance = 1e-4, double TrimTolerance = 0.1);

/// <summary>Što je CORRECTOR popravio.</summary>
public sealed record CadCorrectorReport(
    IReadOnlyList<int> Remove,
    IReadOnlyList<CadEntity> Add,
    int Degenerate,
    int DuplicateVertices,
    int Closed,
    int Joined,
    int LoopsRemoved,
    int Trimmed = 0,
    int Extended = 0)
{
    /// <summary>Je li išta popravljeno.</summary>
    public bool HasChanges => Remove.Count > 0 || Add.Count > 0;

    /// <summary>Kratak opis za naredbeni redak.</summary>
    public string Summary()
        => string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"degeneriranih: {Degenerate}, dvostrukih vrhova: {DuplicateVertices}, zatvorenih kontura: {Closed}, spojenih lanaca: {Joined}, uklonjenih omči: {LoopsRemoved}, odrezanih prelazaka: {Trimmed}, produženih do sjecišta: {Extended}");
}

/// <summary>
/// CORRECTOR (ArtCAM stil): automatsko krpanje mikrogrešaka vektora. Uklanja degenerirane objekte (nulte duljine), dvostruke vrhove,
/// zatvara gotovo zatvorene polilinije, spaja lance dužina/lukova kojima se krajevi gotovo dodiruju (razmak do tolerancije) i uklanja sitne
/// omči (petlje) u polilinijama sastavljenim od dužina. Ne dira ništa što je veće od zadanih tolerancija.
/// </summary>
public static class CadCorrector
{
    /// <summary>Popravlja zadane objekte.</summary>
    public static CadCorrectorReport Repair(IReadOnlyList<CadEntity> entities, CadCorrectorSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var s = settings ?? new CadCorrectorSettings();
        var pt = s.PointTolerance > 0 ? s.PointTolerance : 1e-4;
        var gap = Math.Max(s.GapTolerance, pt);
        var remove = new List<int>();
        var add = new List<CadEntity>();
        int degenerate = 0, dupVertices = 0, closed = 0, joined = 0, loops = 0;

        var survivors = new List<CadEntity>();
        foreach (var e in entities)
        {
            switch (e)
            {
                case CadLine l when Dist(l.Start, l.End) <= pt:
                case CadCircle { Radius: var r } when !(r > pt):
                case CadArc { Radius: var ar } when !(ar > pt):
                    remove.Add(e.Id);
                    degenerate++;
                    break;
                case CadPolyline p:
                {
                    var vertices = p.Vertices.ToList();
                    var changed = false;

                    // dvostruki vrhovi (nulta duljina segmenta)
                    for (var i = vertices.Count - 1; i >= 1; i--)
                    {
                        if (Math.Abs(vertices[i - 1].X - vertices[i].X) <= pt && Math.Abs(vertices[i - 1].Y - vertices[i].Y) <= pt)
                        {
                            vertices.RemoveAt(i - 1);
                            dupVertices++;
                            changed = true;
                        }
                    }

                    var closedFlag = p.Closed;
                    if (closedFlag && vertices.Count >= 2
                        && Math.Abs(vertices[0].X - vertices[^1].X) <= pt && Math.Abs(vertices[0].Y - vertices[^1].Y) <= pt)
                    {
                        vertices.RemoveAt(vertices.Count - 1);
                        dupVertices++;
                        changed = true;
                    }

                    // gotovo zatvorena otvorena polilinija
                    if (!closedFlag && vertices.Count >= 3 && Dist(new CadPoint(vertices[0].X, vertices[0].Y), new CadPoint(vertices[^1].X, vertices[^1].Y)) <= gap)
                    {
                        // zadnji vrh je (gotovo) početni: ukloni ga, a zatvaranje spaja posljednji segment s početkom
                        vertices.RemoveAt(vertices.Count - 1);
                        closedFlag = true;
                        closed++;
                        changed = true;
                    }

                    // omče (samo polilinije bez lukova)
                    if (vertices.All(v => Math.Abs(v.Bulge) < 1e-12) && RemoveLoops(vertices, closedFlag, s.LoopTolerance, out var removedLoops))
                    {
                        loops += removedLoops;
                        changed = true;
                    }

                    if (vertices.Count < 2)
                    {
                        remove.Add(p.Id);
                        degenerate++;
                        break;
                    }

                    if (changed)
                    {
                        remove.Add(p.Id);
                        var fixedPoly = new CadPolyline(0, p.Layer, vertices, closedFlag);
                        add.Add(fixedPoly);
                        survivors.Add(fixedPoly);
                    }
                    else
                    {
                        survivors.Add(e);
                    }

                    break;
                }

                default:
                    survivors.Add(e);
                    break;
            }
        }

        // odrezivanje prelazaka i produživanje do sjecišta (slobodni krajevi dužina); izmijenjene dužine dobivaju privremeni negativni Id
        var trimmed = 0;
        var extended = 0;
        var synthetic = new Dictionary<int, CadLine>();
        if (s.TrimTolerance > 0)
        {
            // Slobodni kraj koji se spaja do `gap` mora se moći i odrezati/produžiti do `gap`: inače prelazak veći od zadane
            // tolerancije prelaska ostaje, a razmak se zatvara špicom (nalaz: razmak 1 mm, prelazak 0,2 mm nije popravljen).
            TrimExtendLines(survivors, pt, Math.Max(s.TrimTolerance, gap), remove, synthetic, out trimmed, out extended);
        }

        // spajanje lanaca kojima se krajevi gotovo dodiruju (samo izvorni objekti s Id-em, ne tek nastale zamjene)
        var open = survivors.Where(e => e.Id != 0 && (e is CadLine or CadArc || (e is CadPolyline { Closed: false }))).ToList();
        if (open.Count >= 2)
        {
            var join = CadJoin.Join(open, gap);
            foreach (var group in join.Groups)
            {
                if (group.SourceIds.Count < 2)
                {
                    continue;
                }

                foreach (var id in group.SourceIds)
                {
                    if (id > 0)
                    {
                        remove.Add(id);
                    }
                    else
                    {
                        _ = synthetic.Remove(id); // privremena dužina je ušla u spojenu poliliniju
                    }
                }

                add.Add(group.Result with { Id = 0 });
                joined += group.SourceIds.Count;
                if (group.Result.Closed)
                {
                    closed++;
                }
            }
        }

        // preostale izmijenjene dužine ulaze u crtež kao nove (Id 0)
        foreach (var line in synthetic.Values)
        {
            add.Add(line with { Id = 0 });
        }

        // jedan Id se uklanja samo jednom
        var distinctRemove = remove.Where(id => id > 0).Distinct().ToList();
        return new CadCorrectorReport(distinctRemove, add, degenerate, dupVertices, closed, joined, loops, trimmed, extended);
    }


    /// <summary>
    /// Slobodni kraj dužine (ne dodiruje ni jedan drugi kraj) koji prelazi preko druge dužine/ravnog segmenta polilinije za najviše
    /// <paramref name="tol"/> odreže se u sjecištu; kraj koji ne dosegne segment za najviše toliko produži se do sjecišta.
    /// Pravi križ (obje strane nastavljaju) se ne dira jer se mijenja samo slobodni kraj s kratkim ostatkom.
    /// </summary>
    private static void TrimExtendLines(
        List<CadEntity> survivors, double pt, double tol, List<int> remove, Dictionary<int, CadLine> synthetic, out int trimmed, out int extended)
    {
        trimmed = 0;
        extended = 0;
        var lines = survivors.OfType<CadLine>().Where(l => l.Id > 0).ToList();
        if (lines.Count == 0)
        {
            return;
        }

        // sve točke krajeva (za provjeru je li kraj slobodan) i ravni segmenti (a, b, vlasnik)
        var endpoints = new List<(CadPoint P, int Owner)>();
        var segments = new List<(CadPoint A, CadPoint B, int Owner)>();
        foreach (var e in survivors)
        {
            switch (e)
            {
                case CadLine l:
                    endpoints.Add((l.Start, l.Id));
                    endpoints.Add((l.End, l.Id));
                    segments.Add((l.Start, l.End, l.Id));
                    break;
                case CadArc a:
                    var sa = a.StartAngle * Math.PI / 180;
                    var ea = a.EndAngle * Math.PI / 180;
                    endpoints.Add((new CadPoint(a.Center.X + (a.Radius * Math.Cos(sa)), a.Center.Y + (a.Radius * Math.Sin(sa))), a.Id));
                    endpoints.Add((new CadPoint(a.Center.X + (a.Radius * Math.Cos(ea)), a.Center.Y + (a.Radius * Math.Sin(ea))), a.Id));
                    break;
                case CadPolyline p:
                    var n = p.Vertices.Count;
                    for (var i = 0; i < n; i++)
                    {
                        endpoints.Add((new CadPoint(p.Vertices[i].X, p.Vertices[i].Y), e.Id));
                    }

                    var count = p.Closed ? n : n - 1;
                    for (var i = 0; i < count; i++)
                    {
                        var v0 = p.Vertices[i];
                        var v1 = p.Vertices[(i + 1) % n];
                        if (Math.Abs(v0.Bulge) < 1e-12)
                        {
                            segments.Add((new CadPoint(v0.X, v0.Y), new CadPoint(v1.X, v1.Y), e.Id));
                        }
                    }

                    break;
            }
        }

        var nextSynthetic = -1;
        foreach (var line in lines)
        {
            var current = line;
            var changed = false;
            for (var end = 0; end < 2; end++)
            {
                var p = end == 0 ? current.Start : current.End;
                var q = end == 0 ? current.End : current.Start;
                if (endpoints.Any(ep => ep.Owner != line.Id && Dist(ep.P, p) <= pt))
                {
                    continue; // kraj se dodiruje s drugim objektom: nije slobodan
                }

                var dx = p.X - q.X;
                var dy = p.Y - q.Y;
                var len = Math.Sqrt((dx * dx) + (dy * dy));
                if (len < 1e-9)
                {
                    continue;
                }

                CadPoint? best = null;
                var bestDist = double.MaxValue;
                foreach (var (a, b, owner) in segments)
                {
                    if (owner == line.Id)
                    {
                        continue;
                    }

                    var rx = p.X - q.X;
                    var ry = p.Y - q.Y;
                    var sx = b.X - a.X;
                    var sy = b.Y - a.Y;
                    var den = (rx * sy) - (ry * sx);
                    if (Math.Abs(den) < 1e-12)
                    {
                        continue;
                    }

                    var t = (((a.X - q.X) * sy) - ((a.Y - q.Y) * sx)) / den;
                    var u = (((a.X - q.X) * ry) - ((a.Y - q.Y) * rx)) / den;
                    if (t <= 1e-6 || u < -1e-9 || u > 1 + 1e-9)
                    {
                        continue;
                    }

                    var d = Math.Abs(t - 1) * len;
                    if (d <= pt || d > tol || d >= bestDist)
                    {
                        continue;
                    }

                    best = new CadPoint(q.X + (t * rx), q.Y + (t * ry));
                    bestDist = d;
                }

                if (best is not { } x)
                {
                    continue;
                }

                var overshoot = Dist(q, x) < len;
                current = end == 0 ? current with { Start = x } : current with { End = x };
                changed = true;
                if (overshoot)
                {
                    trimmed++;
                }
                else
                {
                    extended++;
                }
            }

            if (!changed)
            {
                continue;
            }

            remove.Add(line.Id);
            var id = nextSynthetic--;
            var replacement = current with { Id = id };
            synthetic[id] = replacement;
            var index = survivors.FindIndex(e => e.Id == line.Id);
            if (index >= 0)
            {
                survivors[index] = replacement;
            }
        }
    }

    private static double Dist(CadPoint a, CadPoint b)
        => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    /// <summary>Ukloni sitne petlje: dva nesusjedna segmenta se sijeku, a opseg petlje je manji od tolerancije; petlja se zamijeni točkom presjeka.</summary>
    private static bool RemoveLoops(List<CadVertex> v, bool closed, double tolerance, out int removed)
    {
        removed = 0;
        if (tolerance <= 0)
        {
            return false;
        }

        var any = false;
        var again = true;
        var guard = 0;
        while (again && guard++ < 1000)
        {
            again = false;
            var n = v.Count;
            var segCount = closed ? n : n - 1;
            for (var i = 0; i < segCount && !again; i++)
            {
                for (var j = i + 2; j < segCount && !again; j++)
                {
                    if (closed && i == 0 && j == segCount - 1)
                    {
                        continue; // susjedni preko zatvaranja
                    }

                    var a = new CadPoint(v[i].X, v[i].Y);
                    var b = new CadPoint(v[(i + 1) % n].X, v[(i + 1) % n].Y);
                    var c = new CadPoint(v[j].X, v[j].Y);
                    var d = new CadPoint(v[(j + 1) % n].X, v[(j + 1) % n].Y);
                    if (!Intersect(a, b, c, d, out var x))
                    {
                        continue;
                    }

                    // petlja: x -> v[i+1] ... v[j] -> x
                    var perimeter = Dist(x, b);
                    for (var k = i + 1; k < j; k++)
                    {
                        perimeter += Dist(new CadPoint(v[k].X, v[k].Y), new CadPoint(v[k + 1].X, v[k + 1].Y));
                    }

                    perimeter += Dist(c, x);
                    if (perimeter > tolerance)
                    {
                        continue;
                    }

                    // vrhovi i+1..j zamijenjeni jednim vrhom u presjeku
                    var keep = v[i + 1];
                    v.RemoveRange(i + 1, j - i);
                    v.Insert(i + 1, keep with { X = x.X, Y = x.Y, Bulge = 0 });
                    removed++;
                    any = true;
                    again = true;
                }
            }
        }

        return any;
    }

    private static bool Intersect(CadPoint a, CadPoint b, CadPoint c, CadPoint d, out CadPoint p)
    {
        p = default;
        var r = new CadPoint(b.X - a.X, b.Y - a.Y);
        var q = new CadPoint(d.X - c.X, d.Y - c.Y);
        var den = (r.X * q.Y) - (r.Y * q.X);
        if (Math.Abs(den) < 1e-12)
        {
            return false;
        }

        var t = (((c.X - a.X) * q.Y) - ((c.Y - a.Y) * q.X)) / den;
        var u = (((c.X - a.X) * r.Y) - ((c.Y - a.Y) * r.X)) / den;
        if (t <= 1e-9 || t >= 1 - 1e-9 || u <= 1e-9 || u >= 1 - 1e-9)
        {
            return false;
        }

        p = new CadPoint(a.X + (t * r.X), a.Y + (t * r.Y));
        return true;
    }
}
