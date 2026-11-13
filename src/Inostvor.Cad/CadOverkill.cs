namespace Inostvor.Cad;

/// <summary>Ishod čišćenja: Id-evi za uklanjanje, nove zamjene i broj obrisanih duplikata i spojenih preklapanja.</summary>
public sealed record CadCleanupResult(IReadOnlyList<int> Remove, IReadOnlyList<CadEntity> Add, int Duplicates, int Merged)
{
    /// <summary>Je li išta za promijeniti.</summary>
    public bool HasChanges => Remove.Count > 0 || Add.Count > 0;
}

/// <summary>
/// OVERKILL: briše duplikate (dužine, lukovi, kružnice, polilinije koje leže točno jedna preko druge) i spaja preklapajuće ili
/// dodirne kolinearne dužine u jednu. Samo objekti istog sloja se uspoređuju. Tolerancija je u jedinicama crteža.
/// </summary>
public static class CadOverkill
{
    /// <summary>Zadana tolerancija.</summary>
    public const double DefaultTolerance = 1e-4;

    /// <summary>Čisti zadane objekte.</summary>
    public static CadCleanupResult Process(IReadOnlyList<CadEntity> entities, double tolerance = DefaultTolerance)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var tol = double.IsFinite(tolerance) && tolerance > 0 ? tolerance : DefaultTolerance;
        var remove = new List<int>();
        var add = new List<CadEntity>();
        var duplicates = 0;
        var merged = 0;

        // 1) točni duplikati
        var kept = new List<CadEntity>();
        foreach (var e in entities)
        {
            if (kept.Any(k => SameShape(k, e, tol)))
            {
                remove.Add(e.Id);
                duplicates++;
            }
            else
            {
                kept.Add(e);
            }
        }

        // 1b) dužine koje leže u cijelosti na ravnom segmentu polilinije (npr. kratka linija preko stranice pravokutnika)
        var polylines = kept.OfType<CadPolyline>().ToList();
        if (polylines.Count > 0)
        {
            foreach (var line in kept.OfType<CadLine>().ToList())
            {
                if (polylines.Any(p => string.Equals(p.Layer, line.Layer, StringComparison.Ordinal) && LieOnPolyline(line, p, tol)))
                {
                    remove.Add(line.Id);
                    _ = kept.Remove(line);
                    duplicates++;
                }
            }
        }

        // 2) kolinearne dužine koje se preklapaju ili dodiruju → jedna dužina
        var lines = kept.OfType<CadLine>().ToList();
        var used = new HashSet<int>();
        foreach (var seed in lines)
        {
            if (used.Contains(seed.Id))
            {
                continue;
            }

            var group = new List<CadLine> { seed };
            var changed = true;
            while (changed)
            {
                changed = false;
                foreach (var other in lines)
                {
                    if (used.Contains(other.Id) || group.Contains(other) || !string.Equals(other.Layer, seed.Layer, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (group.Any(g => Collinear(g, other, tol) && Touches(g, other, tol)))
                    {
                        group.Add(other);
                        changed = true;
                    }
                }
            }

            if (group.Count < 2)
            {
                continue;
            }

            foreach (var g in group)
            {
                _ = used.Add(g.Id);
                remove.Add(g.Id);
            }

            add.Add(Union(seed, group));
            merged += group.Count - 1;
        }

        return new CadCleanupResult(remove, add, duplicates, merged);
    }

    private static bool SameShape(CadEntity a, CadEntity b, double tol)
    {
        if (!string.Equals(a.Layer, b.Layer, StringComparison.Ordinal))
        {
            return false;
        }

        switch (a)
        {
            case CadLine la when b is CadLine lb:
                return (Near(la.Start, lb.Start, tol) && Near(la.End, lb.End, tol)) || (Near(la.Start, lb.End, tol) && Near(la.End, lb.Start, tol));
            case CadCircle ca when b is CadCircle cb:
                return Near(ca.Center, cb.Center, tol) && Math.Abs(ca.Radius - cb.Radius) <= tol;
            case CadArc aa when b is CadArc ab:
                return Near(aa.Center, ab.Center, tol) && Math.Abs(aa.Radius - ab.Radius) <= tol
                    && Math.Abs(aa.StartAngle - ab.StartAngle) <= 1e-6 && Math.Abs(aa.EndAngle - ab.EndAngle) <= 1e-6;
            case CadPolyline pa when b is CadPolyline pb:
                if (pa.Closed != pb.Closed || pa.Vertices.Count != pb.Vertices.Count)
                {
                    return false;
                }

                for (var i = 0; i < pa.Vertices.Count; i++)
                {
                    var va = pa.Vertices[i];
                    var vb = pb.Vertices[i];
                    if (Math.Abs(va.X - vb.X) > tol || Math.Abs(va.Y - vb.Y) > tol || Math.Abs(va.Bulge - vb.Bulge) > 1e-9)
                    {
                        return false;
                    }
                }

                return true;
            default:
                return false;
        }
    }

    private static bool LieOnPolyline(CadLine line, CadPolyline poly, double tol)
    {
        var n = poly.Vertices.Count;
        var count = poly.Closed ? n : n - 1;
        for (var i = 0; i < count; i++)
        {
            var v0 = poly.Vertices[i];
            var v1 = poly.Vertices[(i + 1) % n];
            if (Math.Abs(v0.Bulge) > 1e-12)
            {
                continue;
            }

            var dx = v1.X - v0.X;
            var dy = v1.Y - v0.Y;
            var len = Math.Sqrt((dx * dx) + (dy * dy));
            if (len < tol)
            {
                continue;
            }

            var ok = true;
            foreach (var p in new[] { line.Start, line.End })
            {
                var t = (((p.X - v0.X) * dx) + ((p.Y - v0.Y) * dy)) / len;
                var d = Math.Abs((dx * (v0.Y - p.Y)) - (dy * (v0.X - p.X))) / len;
                if (d > tol || t < -tol || t > len + tol)
                {
                    ok = false;
                    break;
                }
            }

            if (ok)
            {
                return true;
            }
        }

        return false;
    }

    private static bool Near(CadPoint a, CadPoint b, double tol) => Math.Abs(a.X - b.X) <= tol && Math.Abs(a.Y - b.Y) <= tol;

    private static bool Collinear(CadLine a, CadLine b, double tol)
    {
        var dx = a.End.X - a.Start.X;
        var dy = a.End.Y - a.Start.Y;
        var len = Math.Sqrt((dx * dx) + (dy * dy));
        if (len < tol)
        {
            return false;
        }

        return Dist(a, b.Start) <= tol && Dist(a, b.End) <= tol;
    }

    /// <summary>Okomita udaljenost točke od BESKONAČNOG pravca kroz dužinu.</summary>
    private static double Dist(CadLine l, CadPoint p)
    {
        var dx = l.End.X - l.Start.X;
        var dy = l.End.Y - l.Start.Y;
        var len = Math.Sqrt((dx * dx) + (dy * dy));
        return Math.Abs((dx * (l.Start.Y - p.Y)) - (dy * (l.Start.X - p.X))) / len;
    }

    private static bool Touches(CadLine a, CadLine b, double tol)
    {
        var dx = a.End.X - a.Start.X;
        var dy = a.End.Y - a.Start.Y;
        var len = Math.Sqrt((dx * dx) + (dy * dy));
        var ux = dx / len;
        var uy = dy / len;
        double T(CadPoint p) => ((p.X - a.Start.X) * ux) + ((p.Y - a.Start.Y) * uy);
        var a0 = Math.Min(0, len);
        var a1 = Math.Max(0, len);
        var b0 = Math.Min(T(b.Start), T(b.End));
        var b1 = Math.Max(T(b.Start), T(b.End));
        return b0 <= a1 + tol && b1 >= a0 - tol;
    }

    private static CadLine Union(CadLine seed, List<CadLine> group)
    {
        var dx = seed.End.X - seed.Start.X;
        var dy = seed.End.Y - seed.Start.Y;
        var len = Math.Sqrt((dx * dx) + (dy * dy));
        var ux = dx / len;
        var uy = dy / len;
        var lo = double.MaxValue;
        var hi = double.MinValue;
        foreach (var g in group)
        {
            foreach (var p in new[] { g.Start, g.End })
            {
                var t = ((p.X - seed.Start.X) * ux) + ((p.Y - seed.Start.Y) * uy);
                lo = Math.Min(lo, t);
                hi = Math.Max(hi, t);
            }
        }

        return new CadLine(0, seed.Layer, new CadPoint(seed.Start.X + (ux * lo), seed.Start.Y + (uy * lo)), new CadPoint(seed.Start.X + (ux * hi), seed.Start.Y + (uy * hi)));
    }
}
