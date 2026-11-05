using System.Globalization;

namespace Inostvor.Cad;

/// <summary>Što JOIN radi kad se širina polilinije na spoju ne podudara (kraj jednog segmenta ≠ početak sljedećeg, dužina/luk imaju širinu 0).</summary>
public enum CadJoinWidthMode
{
    /// <summary>Zadano: spoj se ne izvodi, jer bi na spoju nastao nagli skok širine koji korisnik možda ne želi.</summary>
    Refuse,

    /// <summary>Širina svakog segmenta se prenosi nepromijenjena, pa na spoju smije nastati skok širine.</summary>
    Keep,
}

/// <summary>Jedan rezultat spajanja: nova polilinija (Id i svojstva prvog objekta po redu) i Id-evi svih objekata koje zamjenjuje.</summary>
/// <param name="SourceIds">Id-evi spojenih objekata, redom kojim su zadani.</param>
/// <param name="Result">Polilinija koja zamjenjuje spojene objekte (nosi Id prvog od njih).</param>
public sealed record CadJoinGroup(IReadOnlyList<int> SourceIds, CadPolyline Result);

/// <summary>Ishod spajanja: nastale polilinije i napomene o onome što nije spojeno i zašto.</summary>
/// <param name="Groups">Spojene skupine (prazno kad ništa nije moguće spojiti).</param>
/// <param name="Notes">Razlozi zbog kojih neki objekti ili spojevi nisu uzeti u obzir.</param>
public sealed record CadJoinOutcome(IReadOnlyList<CadJoinGroup> Groups, IReadOnlyList<string> Notes);

/// <summary>
/// JOIN: spaja povezane dužine, lukove i otvorene polilinije u polilinije. Krajevi se smatraju povezanima kad su unutar tolerancije;
/// objekti se okreću po potrebi (obrnuti luk dobiva suprotan bulge, a početna/završna širina zamjenjuju mjesta). Lukovi ostaju
/// lukovi (bulge). Ako se lanac vrati u početak, rezultat je zatvorena polilinija. Spoj se NE izvodi kad se u istoj točki susreću više
/// od dva kraja (dvosmisleno), kad objekt nije podržan, i (zadano) kad se širina na spoju ne podudara. Nikad se ne mijenja ulaz.
/// </summary>
public static class CadJoin
{
    /// <summary>Zadana tolerancija povezanosti krajeva, u jedinicama crteža.</summary>
    public const double DefaultTolerance = 1e-4;

    private const double WidthEps = 1e-9;

    /// <summary>Spaja zadane objekte u što je moguće više polilinija. Objekti koji se ne mogu spojiti ne ulaze u rezultat.</summary>
    public static CadJoinOutcome Join(IReadOnlyList<CadEntity> entities, double tolerance = DefaultTolerance, CadJoinWidthMode widths = CadJoinWidthMode.Refuse)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var tol = double.IsFinite(tolerance) && tolerance > 0 ? tolerance : DefaultTolerance;
        var notes = new List<string>();
        var pieces = BuildPieces(entities, tol, notes);
        if (pieces.Count == 0)
        {
            return new CadJoinOutcome([], notes);
        }

        var link = BuildLinks(pieces, tol, widths, notes);
        var groups = new List<CadJoinGroup>();
        foreach (var (members, closed) in Chains(pieces, link))
        {
            groups.Add(Build(pieces, members, closed));
        }

        return new CadJoinOutcome(groups, notes);
    }

    /// <summary>Spaja zadane objekte na polilineju <paramref name="target"/> (PEDIT → Join); druge skupine među <paramref name="others"/> se ignoriraju.</summary>
    public static CadJoinOutcome JoinTo(CadPolyline target, IReadOnlyList<CadEntity> others, double tolerance = DefaultTolerance, CadJoinWidthMode widths = CadJoinWidthMode.Refuse)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(others);
        var list = new List<CadEntity>(others.Count + 1) { target };
        list.AddRange(others.Where(o => o.Id != target.Id));
        var outcome = Join(list, tolerance, widths);
        var group = outcome.Groups.FirstOrDefault(g => g.SourceIds.Contains(target.Id));
        return new CadJoinOutcome(group is null ? [] : [group], outcome.Notes);
    }

    // ------------------------------------------------------------------ priprema

    private sealed class Piece(int order, CadEntity source, CadVertex[] vertices)
    {
        public int Order { get; } = order;

        public CadEntity Source { get; } = source;

        /// <summary>Vrhovi u smjeru objekta; zadnji vrh nema podataka segmenta.</summary>
        public CadVertex[] Vertices { get; } = vertices;

        public CadPoint Start => new(Vertices[0].X, Vertices[0].Y);

        public CadPoint End => new(Vertices[^1].X, Vertices[^1].Y);

        public double StartWidth => Math.Max(Vertices[0].StartWidth, 0);

        public double EndWidth => Math.Max(Vertices[^2].EndWidth, 0);

        /// <summary>Samo polilinija s barem 3 vrha može se zatvoriti sama na sebe (dužina ili luk sami ne mogu).</summary>
        public bool CanSelfClose => Source is CadPolyline && Vertices.Length >= 3;

        public CadPoint EndpointAt(int endpoint) => (endpoint & 1) == 0 ? Start : End;

        public double WidthAt(int endpoint) => (endpoint & 1) == 0 ? StartWidth : EndWidth;
    }

    private static List<Piece> BuildPieces(IReadOnlyList<CadEntity> entities, double tol, List<string> notes)
    {
        var pieces = new List<Piece>();
        var skipped = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var seen = new HashSet<int>();
        var order = 0;
        foreach (var entity in entities)
        {
            ArgumentNullException.ThrowIfNull(entity);
            if (!seen.Add(entity.Id))
            {
                continue;
            }

            var vertices = ToVertices(entity, tol, out var why);
            if (vertices is null)
            {
                skipped[why] = skipped.GetValueOrDefault(why) + 1;
            }
            else
            {
                pieces.Add(new Piece(order, entity, vertices));
            }

            order++;
        }

        if (skipped.Count > 0)
        {
            notes.Add("Preskočeno (ne može se spojiti): " + string.Join(", ", skipped.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key} ×{p.Value}"))));
        }

        return pieces;
    }

    private static CadVertex[]? ToVertices(CadEntity entity, double tol, out string why)
    {
        why = string.Empty;
        switch (entity)
        {
            case CadLine line:
                {
                    var dx = line.End.X - line.Start.X;
                    var dy = line.End.Y - line.Start.Y;
                    if (!double.IsFinite(dx) || !double.IsFinite(dy) || Math.Sqrt((dx * dx) + (dy * dy)) <= tol)
                    {
                        why = "LINE nulte duljine";
                        return null;
                    }

                    return [new CadVertex(line.Start.X, line.Start.Y, 0), new CadVertex(line.End.X, line.End.Y, 0)];
                }

            case CadArc arc:
                if (!CadPolylineEdit.TryArcVertices(arc, out var arcVertices))
                {
                    why = "ARC (puni krug)";
                    return null;
                }

                return arcVertices;
            case CadPolyline polyline:
                if (polyline.Closed)
                {
                    why = "zatvorena polilinija";
                    return null;
                }

                if (polyline.Vertices.Count < 2)
                {
                    why = "polilinija s manje od 2 vrha";
                    return null;
                }

                var copy = polyline.Vertices.ToArray();
                copy[^1] = new CadVertex(copy[^1].X, copy[^1].Y, 0, 0, 0);
                return copy;
            default:
                why = entity.TypeName;
                return null;
        }
    }

    // ------------------------------------------------------------------ povezivanje krajeva

    /// <summary>Kraj <c>2·i</c> je početak, <c>2·i+1</c> kraj objekta i. Vraća za svaki kraj kraj s kojim je spojen ili −1.</summary>
    private static int[] BuildLinks(List<Piece> pieces, double tol, CadJoinWidthMode widths, List<string> notes)
    {
        var m = pieces.Count * 2;
        var parent = new int[m];
        for (var i = 0; i < m; i++)
        {
            parent[i] = i;
        }

        var cell = Math.Max(tol, 1e-12);
        var grid = new Dictionary<(long, long), List<int>>();
        for (var ep = 0; ep < m; ep++)
        {
            var p = pieces[ep / 2].EndpointAt(ep);
            var cx = CellOf(p.X, cell);
            var cy = CellOf(p.Y, cell);
            for (var gx = cx - 1; gx <= cx + 1; gx++)
            {
                for (var gy = cy - 1; gy <= cy + 1; gy++)
                {
                    if (!grid.TryGetValue((gx, gy), out var near))
                    {
                        continue;
                    }

                    foreach (var other in near)
                    {
                        var q = pieces[other / 2].EndpointAt(other);
                        var dx = p.X - q.X;
                        var dy = p.Y - q.Y;
                        if (Math.Sqrt((dx * dx) + (dy * dy)) <= tol)
                        {
                            Union(parent, ep, other);
                        }
                    }
                }
            }

            if (!grid.TryGetValue((cx, cy), out var own))
            {
                own = [];
                grid[(cx, cy)] = own;
            }

            own.Add(ep);
        }

        var clusters = new SortedDictionary<int, List<int>>();
        for (var ep = 0; ep < m; ep++)
        {
            var root = Find(parent, ep);
            if (!clusters.TryGetValue(root, out var list))
            {
                list = [];
                clusters[root] = list;
            }

            list.Add(ep);
        }

        var link = new int[m];
        Array.Fill(link, -1);
        var ambiguous = 0;
        var widthRefused = 0;
        foreach (var cluster in clusters.Values)
        {
            if (cluster.Count < 2)
            {
                continue;
            }

            if (cluster.Count > 2)
            {
                ambiguous++;
                continue;
            }

            var a = cluster[0];
            var b = cluster[1];
            if (a / 2 == b / 2 && !pieces[a / 2].CanSelfClose)
            {
                continue;
            }

            if (widths == CadJoinWidthMode.Refuse && Math.Abs(pieces[a / 2].WidthAt(a) - pieces[b / 2].WidthAt(b)) > WidthEps)
            {
                widthRefused++;
                continue;
            }

            link[a] = b;
            link[b] = a;
        }

        if (ambiguous > 0)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"Dvosmislen spoj: u {ambiguous} točaka se susreću više od dva kraja, ti krajevi nisu spojeni."));
        }

        if (widthRefused > 0)
        {
            notes.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"Širine se ne podudaraju na {widthRefused} spoja (kraj jednog segmenta ≠ početak sljedećeg; dužina i luk imaju širinu 0), pa spoj nije izveden. Opcija W (Keep) dopušta spoj sa skokom širine."));
        }

        return link;
    }

    private static long CellOf(double value, double cell) => (long)Math.Clamp(Math.Floor(value / cell), -9e15, 9e15);

    private static int Find(int[] parent, int x)
    {
        while (parent[x] != x)
        {
            parent[x] = parent[parent[x]];
            x = parent[x];
        }

        return x;
    }

    private static void Union(int[] parent, int a, int b)
    {
        var ra = Find(parent, a);
        var rb = Find(parent, b);
        if (ra != rb)
        {
            parent[Math.Max(ra, rb)] = Math.Min(ra, rb);
        }
    }

    // ------------------------------------------------------------------ lanci

    private static List<(List<(int Piece, bool Reversed)> Members, bool Closed)> Chains(List<Piece> pieces, int[] link)
    {
        var chains = new List<(List<(int Piece, bool Reversed)> Members, bool Closed)>();
        var visited = new bool[pieces.Count];
        for (var i = 0; i < pieces.Count; i++)
        {
            if (visited[i])
            {
                continue;
            }

            var free = link[2 * i] < 0 ? 0 : (link[(2 * i) + 1] < 0 ? 1 : -1);
            if (free < 0)
            {
                continue; // sredina lanca ili petlja: obrađuje se s kraja lanca odnosno u drugom prolazu
            }

            var members = new List<(int Piece, bool Reversed)>();
            var current = i;
            var enter = free;
            while (true)
            {
                visited[current] = true;
                members.Add((current, enter == 1));
                var next = link[(2 * current) + (enter ^ 1)];
                if (next < 0 || visited[next / 2])
                {
                    break;
                }

                current = next / 2;
                enter = next % 2;
            }

            if (members.Count >= 2)
            {
                chains.Add((members, false));
            }
        }

        for (var i = 0; i < pieces.Count; i++)
        {
            if (visited[i])
            {
                continue;
            }

            var members = new List<(int Piece, bool Reversed)>();
            var current = i;
            var enter = 0;
            var closed = false;
            while (true)
            {
                visited[current] = true;
                members.Add((current, enter == 1));
                var next = link[(2 * current) + (enter ^ 1)];
                if (next < 0)
                {
                    break;
                }

                if (next / 2 == i && next % 2 == 0)
                {
                    closed = true;
                    break;
                }

                if (visited[next / 2])
                {
                    break;
                }

                current = next / 2;
                enter = next % 2;
            }

            if (closed)
            {
                chains.Add((members, true));
            }
        }

        return chains;
    }

    private static CadJoinGroup Build(List<Piece> pieces, List<(int Piece, bool Reversed)> members, bool closed)
    {
        var vertices = new List<CadVertex>();
        for (var m = 0; m < members.Count; m++)
        {
            var piece = pieces[members[m].Piece];
            var verts = members[m].Reversed ? CadPolylineEdit.ReverseVertices(piece.Vertices, closed: false) : piece.Vertices;
            if (m == 0)
            {
                vertices.AddRange(verts);
                continue;
            }

            var joint = vertices[^1];
            vertices[^1] = new CadVertex(joint.X, joint.Y, verts[0].Bulge, verts[0].StartWidth, verts[0].EndWidth);
            for (var j = 1; j < verts.Length; j++)
            {
                vertices.Add(verts[j]);
            }
        }

        if (closed)
        {
            vertices.RemoveAt(vertices.Count - 1); // zadnji vrh leži na prvom; njegov prethodnik nosi zatvarajući segment
        }

        var primary = members.Select(x => pieces[x.Piece]).OrderBy(p => p.Order).First();
        var result = CadEntityStyle.CopyFrom(new CadPolyline(primary.Source.Id, primary.Source.Layer, vertices, closed), primary.Source);
        var ids = members.Select(x => pieces[x.Piece]).OrderBy(p => p.Order).Select(p => p.Source.Id).ToArray();
        return new CadJoinGroup(ids, result);
    }
}
